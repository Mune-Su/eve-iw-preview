// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using AUTZ.IronWorks.Preview.Core;
using Hisa.Core.Models;

namespace AUTZ.IronWorks.Preview.Services;

/// <summary>Who holds sovereignty in each system, from the public ESI sovereignty map. The holding
/// alliance (or corporation, for the rare corp-held system) is resolved to its name and ticker and
/// shown as the hover card's heading chip. The last answer is kept on disk with the org names and
/// tickers, so the chip is there immediately on the next start and ESI is asked again only when
/// the saved answer is stale.</summary>
internal sealed class SovOwnerFeed
{
    private const string EsiBase = "https://esi.evetech.net/latest/";
    private static readonly TimeSpan Ttl = TimeSpan.FromHours(6);
    /// <summary>After a failed fetch, wait this long before the map window's timer asks again.</summary>
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(5);
    private static readonly string CacheFile = Path.Combine(AppInfo.DataFolder, "sov-owners.json");
    private static readonly HttpClient Http = new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
    { Timeout = TimeSpan.FromSeconds(10) };
    static SovOwnerFeed() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("EVE-IW-Preview/" + AppInfo.Version);

    private sealed class Org
    {
        public string Category { get; set; } = "";
        public string Name { get; set; } = "";
        public string Ticker { get; set; } = "";
    }

    private sealed class Cache
    {
        public DateTimeOffset FetchedUtc { get; set; }
        public Dictionary<long, Org> Orgs { get; set; } = new();
        /// <summary>Solar system id -> owning alliance/corporation id.</summary>
        public Dictionary<long, long> Systems { get; set; } = new();
    }

    private readonly object _gate = new();
    private Cache? _cache;
    private bool _loading;
    private DateTimeOffset _nextAttempt;

    /// <summary>The owners from the last successful fetch (read from disk on first call), or null
    /// when there are none yet. Never waits for the network.</summary>
    public IReadOnlyDictionary<long, SovOwnerInfo>? Cached()
    {
        lock (_gate)
        {
            _cache ??= ReadCache();
            return _cache is null ? null : ToOwners(_cache);
        }
    }

    /// <summary>True while nothing is saved yet or the saved answer is older than the ttl, and not
    /// while waiting out the retry delay after a failed fetch.</summary>
    public bool RefreshDue()
    {
        lock (_gate)
        {
            _cache ??= ReadCache();
            if (DateTimeOffset.UtcNow < _nextAttempt) return false;
            return _cache is null || DateTimeOffset.UtcNow - _cache.FetchedUtc > Ttl;
        }
    }

    /// <summary>Fetches the sovereignty map, resolves the holding orgs' names and tickers, saves the
    /// answer and returns the per-system owners. Only one fetch runs at a time; a second caller
    /// gets the current cache instead of starting another one.</summary>
    public async Task<IReadOnlyDictionary<long, SovOwnerInfo>?> RefreshAsync(CancellationToken ct)
    {
        lock (_gate)
        {
            if (_loading) return _cache is null ? null : ToOwners(_cache);
            _loading = true;
        }
        try
        {
            var (systems, categories) = await FetchSovereigntyAsync(ct).ConfigureAwait(false);

            Dictionary<long, Org> known;
            lock (_gate)
            {
                _cache ??= ReadCache();
                known = _cache?.Orgs ?? new();
            }

            // Names and tickers already known for an org are kept: only new orgs cost ESI calls.
            var orgs = new Dictionary<long, Org>();
            foreach (var (orgId, category) in categories)
                orgs[orgId] = known.TryGetValue(orgId, out var old)
                    ? new Org { Category = category, Name = old.Name, Ticker = old.Ticker }
                    : new Org { Category = category };

            var unnamed = orgs.Where(o => string.IsNullOrWhiteSpace(o.Value.Name)).Select(o => o.Key).ToArray();
            if (unnamed.Length > 0)
            {
                var names = await EveSettingsService.ResolveNamesAsync(unnamed, ct).ConfigureAwait(false);
                foreach (var (id, name) in names)
                    if (orgs.TryGetValue(id, out var org)) org.Name = name;
            }

            var tickerless = orgs.Where(o => string.IsNullOrWhiteSpace(o.Value.Ticker)).Select(o => o.Key).ToArray();
            if (tickerless.Length > 0) await ResolveTickersAsync(orgs, tickerless, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();

            var cache = new Cache { FetchedUtc = DateTimeOffset.UtcNow, Orgs = orgs, Systems = systems };
            lock (_gate) { _cache = cache; }
            Save(cache);
            Log.Debug("MAP", $"Sov owners: {systems.Count} systems, {orgs.Count} orgs");
            return ToOwners(cache);
        }
        catch
        {
            lock (_gate) { _nextAttempt = DateTimeOffset.UtcNow + RetryDelay; }
            throw;
        }
        finally
        {
            lock (_gate) { _loading = false; }
        }
    }

    /// <summary>The sovereignty map: every system with the alliance (or, without one, the corporation)
    /// that holds it. Faction/NPC space and unclaimed space have neither, so they are left out.</summary>
    private static async Task<(Dictionary<long, long> Systems, Dictionary<long, string> Categories)> FetchSovereigntyAsync(
        CancellationToken ct)
    {
        using var response = await Http.GetAsync(EsiBase + "sovereignty/map/", ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        var systems = new Dictionary<long, long>();
        var categories = new Dictionary<long, string>();
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return (systems, categories);
        foreach (var row in doc.RootElement.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object) continue;
            long system = Long(row, "system_id");
            long alliance = Long(row, "alliance_id");
            long corporation = Long(row, "corporation_id");
            // Alliance-held systems also name the corporation owning the hub; the alliance is the
            // holder the chip names. Corp-only sovereignty uses the corporation instead.
            long org = alliance > 0 ? alliance : corporation;
            if (system <= 0 || org <= 0) continue;
            systems[system] = org;
            categories[org] = alliance > 0 ? "alliance" : "corporation";
        }
        return (systems, categories);
    }

    /// <summary>One ESI call per org whose ticker isn't known yet, a few at a time. A failed org
    /// simply stays tickerless (retried on the next refresh) instead of failing the whole map.</summary>
    private static async Task ResolveTickersAsync(Dictionary<long, Org> orgs, long[] ids, CancellationToken ct)
    {
        using var gate = new SemaphoreSlim(4);
        var tasks = ids.Select(async id =>
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var path = orgs[id].Category == "corporation" ? "corporations/" : "alliances/";
                using var response = await Http.GetAsync($"{EsiBase}{path}{id}/", ct).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode) return;
                using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                if (doc.RootElement.ValueKind != JsonValueKind.Object) return;
                if (doc.RootElement.TryGetProperty("ticker", out var ticker) && ticker.ValueKind == JsonValueKind.String)
                    orgs[id].Ticker = ticker.GetString() ?? "";
                if (string.IsNullOrWhiteSpace(orgs[id].Name) &&
                    doc.RootElement.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String)
                    orgs[id].Name = name.GetString() ?? "";
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { Log.Debug("MAP", $"Sov owner {id}: {ex.GetType().Name}"); }
            finally { gate.Release(); }
        }).ToArray();
        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    private static IReadOnlyDictionary<long, SovOwnerInfo> ToOwners(Cache cache)
    {
        var owners = new Dictionary<long, SovOwnerInfo>();
        foreach (var (systemId, orgId) in cache.Systems)
        {
            if (!cache.Orgs.TryGetValue(orgId, out var org)) continue;
            if (string.IsNullOrWhiteSpace(org.Name) && string.IsNullOrWhiteSpace(org.Ticker)) continue;
            owners[systemId] = new SovOwnerInfo(orgId, org.Category, org.Name, org.Ticker);
        }
        return owners;
    }

    private static long Long(JsonElement row, string key) =>
        row.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long n)
            ? n : 0;

    private static Cache? ReadCache()
    {
        try
        {
            if (!File.Exists(CacheFile)) return null;
            var cache = JsonSerializer.Deserialize<Cache>(File.ReadAllText(CacheFile));
            return cache is null || cache.Systems.Count == 0 ? null : cache;
        }
        catch (Exception ex)
        {
            Log.Debug("MAP", "Sov owner cache read: " + ex.GetType().Name);
            return null;
        }
    }

    private static void Save(Cache cache)
    {
        try
        {
            Directory.CreateDirectory(AppInfo.DataFolder);
            var tmp = CacheFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(cache));
            File.Move(tmp, CacheFile, overwrite: true);
        }
        catch (Exception ex) { Log.Debug("MAP", "Sov owner cache write: " + ex.GetType().Name); }
    }
}
