using Hisa.Rendering;
using System.Collections.Concurrent;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace AUTZ.IronWorks.Preview.Services;

internal static class IntelPilotLookup
{
    private const int CacheLimit = 12000;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private static readonly SemaphoreSlim Gate = new(1);
    // No category from the legacy ID cache is trusted. Only exact pilot matches are stored here.
    private static readonly ConcurrentDictionary<string, int> Ids = new(StringComparer.Ordinal);
    private static readonly Queue<string> CacheOrder = new();

    static IntelPilotLookup() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("EVE-IW-Preview (https://github.com/Mune-Su)");

    internal static IReadOnlyList<IntelSpan> Resolve(IntelSyntax syntax) =>
        IntelParser.Resolve(syntax, candidate => Ids.TryGetValue(candidate, out int id) && PilotZkillStats.Status(id) == 200 ? id : 0);

    internal static async Task<bool> PrepareAsync(IEnumerable<IntelSyntax> reports, CancellationToken ct = default)
    {
        var names = reports.SelectMany(r => r.PilotCandidates).Select(s => s.Name!)
            .Distinct(StringComparer.Ordinal).ToArray();
        if (names.Length == 0) return true;
        await Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            foreach (var chunk in names.Where(n => !Ids.ContainsKey(n)).ToArray().Chunk(100))
            {
                using var request = new StringContent(JsonSerializer.Serialize(chunk), Encoding.UTF8, "application/json");
                using var response = await Http.PostAsync("https://esi.evetech.net/latest/universe/ids/?datasource=tranquility", request, ct)
                    .ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
                var matches = new Dictionary<string, int>(StringComparer.Ordinal);
                if (doc.RootElement.TryGetProperty("characters", out var chars) && chars.ValueKind == JsonValueKind.Array)
                    foreach (var character in chars.EnumerateArray())
                        if (character.TryGetProperty("name", out var name) && name.GetString() is { Length: > 0 } exact &&
                            character.TryGetProperty("id", out var value) && value.TryGetInt32(out int id) && id > 0)
                            matches[exact] = id;
                foreach (string name in chunk)
                {
                    Ids[name] = matches.GetValueOrDefault(name);
                    CacheOrder.Enqueue(name);
                }
                while (CacheOrder.Count > CacheLimit) Ids.TryRemove(CacheOrder.Dequeue(), out _);
            }
            var ids = names.Select(n => Ids.GetValueOrDefault(n)).Where(id => id > 0).Distinct().ToArray();
            foreach (var id in ids) PilotZkillStats.Request(id);
            return ids.All(id => PilotZkillStats.Status(id) != 0);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException)
        {
            ct.ThrowIfCancellationRequested();
            Log.Debug("INTEL", "Pilot lookup failed: " + ex.GetType().Name);
            return false;
        }
        finally { Gate.Release(); }
    }
}

