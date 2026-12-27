using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Globalization;

namespace Hisa.Rendering;

public static class PilotZkillStats
{
    private sealed record Entry(int Status, string? Danger, DateTime RetryAt);
    private static readonly ConcurrentDictionary<int, Entry> Cache = new();
    private static readonly ConcurrentDictionary<int, byte> Pending = new();
    private static readonly SemaphoreSlim Gate = new(1);
    private static readonly HttpClient Http = new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(8) };
    private static long _revision;
    private static DateTime _backoff;
    public static long Revision => Interlocked.Read(ref _revision);
    static PilotZkillStats() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("EVE-IW-Preview (https://github.com/Mune-Su)");
    public static int Status(int id) => Cache.TryGetValue(id, out var e) ? e.Status : 0;
    public static string? Danger(int id) => Cache.TryGetValue(id, out var e) ? e.Danger : null;
    public static void Request(int id)
    {
        if (id <= 0 || DateTime.UtcNow < _backoff || (Cache.TryGetValue(id, out var e) && e.RetryAt > DateTime.UtcNow)) return;
        if (Pending.Count >= 100 || !Pending.TryAdd(id, 0)) return;
        _ = Task.Run(async () =>
        {
            await Gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (DateTime.UtcNow < _backoff) return;
                using var response = await Http.GetAsync($"https://zkillboard.com/api/stats/characterID/{id}/").ConfigureAwait(false);
                var now = DateTime.UtcNow;
                if (response.StatusCode == HttpStatusCode.NotFound) Store(id, new(404, null, now.AddHours(1)));
                else if (response.IsSuccessStatusCode)
                {
                    using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                    if (doc.RootElement.ValueKind == JsonValueKind.Object && !doc.RootElement.TryGetProperty("error", out _))
                        Store(id, new(200, ReadDanger(doc.RootElement), now.AddMinutes(15)));
                    else Retry(id, now.AddSeconds(30));
                }
                else
                {
                    if ((int)response.StatusCode == 429) _backoff = response.Headers.RetryAfter?.Date?.UtcDateTime ?? now.Add(response.Headers.RetryAfter?.Delta ?? TimeSpan.FromMinutes(1));
                    Retry(id, now.AddSeconds(30));
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException) { Retry(id, DateTime.UtcNow.AddSeconds(30)); }
            finally { await Task.Delay(1100).ConfigureAwait(false); Pending.TryRemove(id, out _); Gate.Release(); }
        });
    }
    private static void Retry(int id, DateTime at)
    {
        if (Cache.TryGetValue(id, out var old) && old.Status != 0) Cache[id] = old with { RetryAt = at };
        else Cache[id] = new(0, null, at);
    }
    private static void Store(int id, Entry entry)
    {
        if (Cache.Count > 12000) foreach (var pair in Cache.Where(p => p.Value.RetryAt <= DateTime.UtcNow).Take(1000)) Cache.TryRemove(pair.Key, out _);
        Cache[id] = entry;
        Interlocked.Increment(ref _revision);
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
    public static string? ReadDanger(JsonElement obj)
    {
        var score = Score(obj);
        if (score is null && obj.TryGetProperty("stats", out var stats)) score = Score(stats);
        if (score is null && obj.TryGetProperty("alltime", out var all)) score = Score(all);
        // A losses-only record is fully snuggly even if the API omits the zero danger field.
        if (score is null)
        {
            var kills = Number(obj, "shipsDestroyed");
            var losses = Number(obj, "shipsLost");
            if (kills == 0 && losses > 0) score = 0;
            else if (kills is null && losses > 0) score = 0;
        }
        return score is >= 0 and <= 100 ? score.Value.ToString("0", CultureInfo.InvariantCulture) + "%" : null;
    }
}
