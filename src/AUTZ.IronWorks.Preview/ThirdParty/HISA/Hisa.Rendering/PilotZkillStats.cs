using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Globalization;

namespace Hisa.Rendering;

/// <summary>Fetches zKillboard danger stats for pilots with a single rate-limited queue.
/// Interactive (hover) requests are promoted ahead of background Intel lookups, and every
/// request has an explicit state so a tooltip can show "loading" instead of a false "Unavailable".</summary>
public static class PilotZkillStats
{
    public enum DangerState { Unknown, Loading, Ready, NoData, Failed }

    private sealed record Entry(int Status, string? Danger, DangerState State, DateTime RetryAt);
    private static readonly ConcurrentDictionary<int, Entry> Cache = new();
    private static readonly object QueueLock = new();
    private static readonly LinkedList<int> HighPriorityQueue = new();
    private static readonly LinkedList<int> BackgroundQueue = new();
    private static readonly Dictionary<int, LinkedListNode<int>> Queued = new();
    private static readonly HttpClient Http = new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(8) };
    private static long _revision;
    private static DateTime _nextRequestAt = DateTime.MinValue;
    private static DateTime _backoffUntil = DateTime.MinValue;
    private static bool _workerStarted;
    public static long Revision => Interlocked.Read(ref _revision);
    /// <summary>Raised after a request completes or fails. UI surfaces post a redraw from this event.</summary>
    public static event Action? Updated;
    static PilotZkillStats() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("EVE-IW-Preview (https://github.com/Mune-Su)");
    public static int Status(int id) => Cache.TryGetValue(id, out var e) ? e.Status : 0;
    public static string? Danger(int id) => Cache.TryGetValue(id, out var e) ? e.Danger : null;
    public static DangerState State(int id)
    {
        lock (QueueLock)
            if (Queued.ContainsKey(id)) return DangerState.Loading;
        return Cache.TryGetValue(id, out var e) ? e.State : DangerState.Unknown;
    }
    /// <summary>Queue a stats lookup. Hover requests pass <paramref name="priority"/> so they jump
    /// ahead of background pilot validation work and are never dropped by the background queue cap.</summary>
    public static void Request(int id, bool priority = false)
    {
        if (id <= 0) return;
        var now = DateTime.UtcNow;
        if (Cache.TryGetValue(id, out var cached) && cached.RetryAt > now) return;
        lock (QueueLock)
        {
            if (Queued.TryGetValue(id, out var existing))
            {
                if (priority && existing.List == BackgroundQueue)
                {
                    BackgroundQueue.Remove(existing);
                    HighPriorityQueue.AddLast(existing);
                }
                return;
            }
            if (!priority && Queued.Count >= 100) return;
            var target = priority ? HighPriorityQueue : BackgroundQueue;
            Queued[id] = target.AddLast(id);
            if (!_workerStarted)
            {
                _workerStarted = true;
                _ = Task.Run(WorkerLoop);
            }
        }
    }
    private static async Task WorkerLoop()
    {
        while (true)
        {
            int id;
            lock (QueueLock)
            {
                var queue = HighPriorityQueue.Count > 0 ? HighPriorityQueue : BackgroundQueue;
                if (queue.Count == 0)
                {
                    _workerStarted = false;
                    return;
                }
                id = queue.First!.Value;
                queue.RemoveFirst();
            }
            while (true)
            {
                DateTime allowed;
                lock (QueueLock) allowed = _nextRequestAt > _backoffUntil ? _nextRequestAt : _backoffUntil;
                var delay = allowed - DateTime.UtcNow;
                if (delay <= TimeSpan.Zero) break;
                await Task.Delay(delay).ConfigureAwait(false);
            }
            await FetchAsync(id).ConfigureAwait(false);
            lock (QueueLock) Queued.Remove(id);
        }
    }
    private static async Task FetchAsync(int id)
    {
        try
        {
            using var response = await Http.GetAsync($"https://zkillboard.com/api/stats/characterID/{id}/").ConfigureAwait(false);
            var now = DateTime.UtcNow;
            if (response.StatusCode == HttpStatusCode.NotFound)
                Store(id, new(404, null, DangerState.NoData, now.AddHours(1)));
            else if (response.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                var root = doc.RootElement;
                if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("error", out _))
                {
                    // zKill answers 200 {"error":"Invalid type or id"} for characters with no
                    // killboard record. That is a definitive answer, not a transient failure.
                    Store(id, new(404, null, DangerState.NoData, now.AddHours(1)));
                }
                else if (root.ValueKind == JsonValueKind.Object)
                {
                    var danger = ReadDanger(root);
                    Store(id, new(200, danger, danger is null ? DangerState.NoData : DangerState.Ready, now.AddMinutes(15)));
                }
                else Retry(id, now.AddSeconds(30));
            }
            else
            {
                if ((int)response.StatusCode == 429)
                {
                    var retryAt = response.Headers.RetryAfter?.Date?.UtcDateTime
                        ?? now.Add(response.Headers.RetryAfter?.Delta ?? TimeSpan.FromMinutes(1));
                    lock (QueueLock)
                        if (retryAt > _backoffUntil) _backoffUntil = retryAt;
                }
                Retry(id, now.AddSeconds(30));
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            Retry(id, DateTime.UtcNow.AddSeconds(30));
        }
        finally
        {
            lock (QueueLock) _nextRequestAt = DateTime.UtcNow.AddMilliseconds(1100);
        }
    }
    private static void Retry(int id, DateTime at)
    {
        if (Cache.TryGetValue(id, out var old) && old.Status != 0) Cache[id] = old with { RetryAt = at };
        else Cache[id] = new(0, null, DangerState.Failed, at);
        Interlocked.Increment(ref _revision);
        Updated?.Invoke();
    }
    private static void Store(int id, Entry entry)
    {
        if (Cache.Count > 12000) foreach (var pair in Cache.Where(p => p.Value.RetryAt <= DateTime.UtcNow).Take(1000)) Cache.TryRemove(pair.Key, out _);
        Cache[id] = entry;
        Interlocked.Increment(ref _revision);
        Updated?.Invoke();
    }
    private static double? Number(JsonElement obj, string key)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(key, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double n)) return n;
        if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString()?.TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out n)) return n;
        return null;
    }
    private static double? Score(JsonElement obj)
    {
        var score = Number(obj, "dangerRatio") ?? Number(obj, "danger_ratio") ?? Number(obj, "dangerous") ?? Number(obj, "danger");
        if (score is >= 0 and <= 100) return score;
        var snug = Number(obj, "snuggly") ?? Number(obj, "snugglyRatio");
        if (snug is >= 0 and <= 100) return 100 - snug;
        return null;
    }
    private static double? RatioFromCounts(JsonElement obj)
    {
        var kills = Number(obj, "shipsDestroyed");
        var losses = Number(obj, "shipsLost");
        if (kills is null && losses is null) return null;
        double k = Math.Max(0, kills ?? 0), l = Math.Max(0, losses ?? 0);
        return k + l > 0 ? 100 * k / (k + l) : 0;
    }
    public static string? ReadDanger(JsonElement obj)
    {
        if (obj.ValueKind != JsonValueKind.Object) return null;
        var score = Score(obj);
        if (score is null && obj.TryGetProperty("stats", out var stats)) score = Score(stats);
        if (score is null && obj.TryGetProperty("alltime", out var all)) score = Score(all);
        if (score is null) score = RatioFromCounts(obj);
        if (score is null && obj.TryGetProperty("stats", out stats)) score = RatioFromCounts(stats);
        if (score is null && obj.TryGetProperty("alltime", out all)) score = RatioFromCounts(all);
        return score is >= 0 and <= 100 ? score.Value.ToString("0", CultureInfo.InvariantCulture) + "%" : null;
    }
}
