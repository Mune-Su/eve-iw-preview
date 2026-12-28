using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hisa.Core.Models;

namespace AUTZ.IronWorks.Preview.Services;

internal sealed class MapReportFeed
{
    private const string R2z2 = "https://r2z2.zkillboard.com/ephemeral/";
    private const string Esi = "https://esi.evetech.net/";
    private static readonly HttpClient Http = new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
    { Timeout = TimeSpan.FromSeconds(10) };
    static MapReportFeed() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("EVE-IW-Preview (https://github.com/Mune-Su)");
    private readonly Dictionary<int, (string Name, string Icon, bool Ship)> _types = new();
    private readonly Dictionary<int, (string Name, int Category)> _groups = new();
    private readonly Dictionary<int, string> _names = new();
    private readonly Dictionary<long, (long System, IntelMapHoverKillmail Report)> _kills = new();
    /// <summary>Kills seen in the last hour, kept apart from the recent detail window so the hover
    /// card's heading can show a "1hr zkill" count. Keyed by killmail id so a mail counts once.</summary>
    private readonly Dictionary<long, (long System, DateTimeOffset Time, int Victim, int Type)> _hourKills = new();
    private static readonly HashSet<int> PodTypes = [670, 33328];
    private static readonly HashSet<int> ShuttleTypes = [672, 11129, 11132, 11134, 21097, 21628, 27299, 27301, 27303, 27305, 29266, 29328, 29330, 29332, 29334, 30842, 33513, 34496, 64034];
    private readonly Dictionary<long, long> _pairedPods = new();
    private void RefreshPodPairs()
    {
        _pairedPods.Clear();
        foreach (var group in _hourKills.Where(p => p.Value.Victim > 0).GroupBy(p => (p.Value.System, p.Value.Victim)))
        {
            long ship = 0;
            DateTimeOffset shipTime = default;
            foreach (var entry in group.OrderBy(p => p.Value.Time).ThenBy(p => p.Key))
            {
                if (!PodTypes.Contains(entry.Value.Type))
                {
                    ship = entry.Value.Type > 0 ? entry.Key : 0;
                    shipTime = entry.Value.Time;
                }
                else if (ship != 0 && entry.Value.Time - shipTime < TimeSpan.FromMinutes(5))
                {
                    _pairedPods[entry.Key] = ship;
                    ship = 0;
                }
            }
        }
    }
    private long _killsRevision;
    private long _hourKillsRevision;
    private readonly Dictionary<long, DateTimeOffset> _systemKillHistoryUntil = new();
    private DateTimeOffset _nextHistoryRequest;
    private IReadOnlyDictionary<long, IReadOnlyList<IntelMapHoverKillmail>>? _cachedKills;
    private long _cachedKillsRevision = -1;
    private IReadOnlyDictionary<long, int>? _cachedHourKills;
    private long _cachedHourKillsRevision = -1;
    private IReadOnlyDictionary<long, IReadOnlyList<IntelMapHoverReport>>? _intelCache;
    private int _intelCacheRowCount;
    private long _intelCacheFirstSerial;
    private long _intelCacheLastSerial;
    private DateTime _intelCacheValidUntil;
    private const int MapIntelLifetimeMinutes = 5;
    private const int HullMemoryMinutes = 30;
    private static readonly Regex NoVisualText = new(@"(?<![\p{L}\p{N}])(?:nv|no\s+visual)(?![\p{L}\p{N}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private long _intelStatsRevision = -1;
    private const int StartupKillLookbackMinutes = 15;
    private const int StartupKillSequenceLimit = 500;
    private const int StartupKillBatchSize = 16;
    private long _sequence;
    private long _startupKillSequence;
    private int _startupKillsRemaining;
    private DateTime _startupKillCutoff;
    private DateTimeOffset _nextKillRequest;
    private static readonly (string Match, string Icon)[] Brackets =
    [
        ("supercarrier", "superCarrier"), ("force auxiliary", "forceAuxiliary"), ("dreadnought", "dreadnought"),
        ("carrier", "carrier"), ("titan", "titan"), ("battlecruiser", "battleCruiser"), ("battleship", "battleship"),
        ("destroyer", "destroyer"), ("interdictor", "destroyer"), ("cruiser", "cruiser"),
        ("mining frigate", "miningFrigate"), ("frigate", "frigate"), ("interceptor", "frigate"),
        ("assault ship", "frigate"), ("stealth bomber", "frigate"), ("covert ops", "frigate"),
        ("exhumer", "miningBarge"), ("mining barge", "miningBarge"), ("industrial command", "industrialCommand"),
        ("freighter", "freighter"), ("blockade runner", "industrial"), ("deep space transport", "industrial"),
        ("industrial", "industrial"), ("capsule", "capsule"), ("shuttle", "shuttle"), ("corvette", "rookie")
    ];
    private static string Bracket(string group, bool npc = false)
    {
        foreach (var (match, icon) in Brackets)
            if (group.Contains(match, StringComparison.OrdinalIgnoreCase))
                return "bracket:" + (npc ? "npc" + icon : icon == "superCarrier" ? "supercarrier" : icon) + "_16";
        return "question-mark";
    }
    private static JsonElement Get(JsonElement j, string key) => j.ValueKind == JsonValueKind.Object && j.TryGetProperty(key, out var value) ? value : default;
    private static int Int(JsonElement j, string key) => Get(j, key) is { ValueKind: JsonValueKind.Number } v && v.TryGetInt32(out int n) ? n : 0;
    private static long Long(JsonElement j, string key) => Get(j, key) is { ValueKind: JsonValueKind.Number } v && v.TryGetInt64(out long n) ? n : 0;
    private static string Text(JsonElement j, string key) => Get(j, key) is { ValueKind: JsonValueKind.String } v ? v.GetString() ?? "" : "";
    private static bool Flag(JsonElement j, string key) => Get(j, key).ValueKind == JsonValueKind.True;
    private static int? Optional(int id) => id > 0 ? id : null;
    private static async Task<JsonDocument> Json(string url, CancellationToken ct)
    {
        using var response = await Http.GetAsync(url, ct);
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
    }
    private static async Task<JsonDocument> Post(string path, object payload, CancellationToken ct)
    {
        using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        using var response = await Http.PostAsync(Esi + path, content, ct);
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
    }

    // ---------- who is blue to you ----------

    private static readonly HashSet<int> BlueCorps = new();
    private static readonly HashSet<int> BlueAlliances = new();
    private static readonly HashSet<string> CoalitionNames = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<int, string> AllianceNames = new();
    private static readonly Dictionary<string, (int Corp, int Alliance)> SelfOrgs = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The character ids of the logged-in characters, filled in with the corp/alliance lookup above.</summary>
    private static readonly Dictionary<string, int> SelfCharacterIds = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object StandingsGate = new();
    private static string[] _wantedSelf = [];
    private static DateTime _nextSelfTry = DateTime.MinValue;

    /// <summary>The characters that are logged in: their corp and alliance are blue to you. Resolved once with
    /// public ESI (no login) and kept for the session, so a killer in your own corp draws a blue ring.</summary>
    internal static void SetSelfCharacters(IEnumerable<string> names)
    {
        lock (StandingsGate)
        {
            var list = names.Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (list.SequenceEqual(_wantedSelf, StringComparer.OrdinalIgnoreCase)) return;
            _wantedSelf = list;
            _nextSelfTry = DateTime.MinValue;               // a new character is worth resolving right away
        }
    }

    /// <summary>The character id of a logged-in character (resolved once with public ESI), or 0 when it isn't known yet.</summary>
    internal static int SelfCharacterId(string name)
    {
        lock (StandingsGate) return name.Length == 0 ? 0 : SelfCharacterIds.GetValueOrDefault(name);
    }

    /// <summary>The coalition paste-box (Intel > Settings): kills by these alliances draw blue rings too.</summary>
    internal static void SetCoalition(IEnumerable<string>? names)
    {
        lock (StandingsGate)
        {
            CoalitionNames.Clear();
            foreach (string name in names ?? [])
                if (!string.IsNullOrWhiteSpace(name)) CoalitionNames.Add(name.Trim());
        }
    }

    private async Task RefreshStandingsAsync(CancellationToken ct)
    {
        string[] todo;
        lock (StandingsGate)
        {
            if (DateTime.UtcNow < _nextSelfTry) return;
            todo = _wantedSelf.Where(x => !SelfOrgs.ContainsKey(x)).ToArray();
            if (todo.Length == 0) return;
        }
        try
        {
            using var ids = await Post("universe/ids/", todo, ct);
            var found = new List<(string Name, int Id)>();
            if (Get(ids.RootElement, "characters") is { ValueKind: JsonValueKind.Array } rows)
                foreach (var row in rows.EnumerateArray())
                    if (Int(row, "id") > 0 && Text(row, "name") is { Length: > 0 } name)
                        found.Add((name, Int(row, "id")));
            foreach (var (name, id) in found)
            {
                using var who = await Json($"{Esi}characters/{id}/", ct);
                int corp = Int(who.RootElement, "corporation_id");
                int alliance = Int(who.RootElement, "alliance_id");
                lock (StandingsGate)
                {
                    SelfOrgs[name] = (corp, alliance);
                    if (corp > 0) BlueCorps.Add(corp);
                    if (alliance > 0) BlueAlliances.Add(alliance);
                }
            }
            lock (StandingsGate)
            {
                _nextSelfTry = DateTime.UtcNow.AddHours(6);    // a corp or alliance can change: refresh rarely
                // The ids are kept too: the map draws a portrait beside each character-presence ring.
                foreach (string want in todo)
                    foreach (var (name, id) in found)
                        if (name.Equals(want, StringComparison.OrdinalIgnoreCase)) { SelfCharacterIds[want] = id; break; }
                if (found.Count > 0)
                    Log.Debug("INTEL", $"blue standings: {BlueCorps.Count} own corp(s), {BlueAlliances.Count} own alliance(s) from {found.Count} logged-in character(s)");
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            lock (StandingsGate) _nextSelfTry = DateTime.UtcNow.AddMinutes(5);   // offline or rate-limited: try again soon
            Log.Debug("INTEL", "blue standings lookup failed: " + ex.GetType().Name);
        }
    }

    /// <summary>True when the final-blow attacker is blue to you: your own corp or alliance, or an alliance
    /// from the coalition paste-box.</summary>
    private static async Task<bool> IsBlueAsync(int corpId, int allianceId, CancellationToken ct)
    {
        if (corpId > 0)
        {
            lock (StandingsGate)
            {
                if (BlueCorps.Contains(corpId)) return true;
            }
        }
        if (allianceId <= 0) return false;
        lock (StandingsGate)
        {
            if (BlueAlliances.Contains(allianceId)) return true;
            if (CoalitionNames.Count == 0) return false;
            if (AllianceNames.TryGetValue(allianceId, out var known)) return CoalitionNames.Contains(known);
        }
        // The killer's alliance name is looked up once per id, then kept.
        string name = "";
        try
        {
            using var doc = await Post("universe/names/", new[] { allianceId }, ct);
            if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0)
                name = Text(doc.RootElement[0], "name");
        }
        catch (HttpRequestException) { return false; }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return false; }
        if (name.Length == 0) return false;
        lock (StandingsGate)
        {
            AllianceNames[allianceId] = name;
            return CoalitionNames.Contains(name);
        }
    }
    private async Task<(string Name, string Icon, bool Ship)> Type(int id, CancellationToken ct)
    {
        if (id <= 0) return ("Unknown", "question-mark", false);
        if (_types.TryGetValue(id, out var cached)) return cached;
        try
        {
            using var doc = await Json($"{Esi}universe/types/{id}/", ct);
            var groupId = Int(doc.RootElement, "group_id");
            if (!_groups.TryGetValue(groupId, out var group))
            {
                using var g = await Json($"{Esi}universe/groups/{groupId}/", ct);
                _groups[groupId] = group = (Text(g.RootElement, "name"), Int(g.RootElement, "category_id"));
            }
            var name = Text(doc.RootElement, "name");
            return _types[id] = (name, Bracket(group.Name, group.Category == 11), group.Category == 6);
        }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound)
        { return _types[id] = ($"Type {id}", "question-mark", false); }
        catch (HttpRequestException) { return ($"Type {id}", "question-mark", false); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { return ($"Type {id}", "question-mark", false); }
    }
    public async Task<IReadOnlyDictionary<long, IReadOnlyList<IntelMapHoverReport>>> IntelAsync(IntelLogRow[] rows, CancellationToken ct)
    {
        // Intel rings last ten minutes in total: red for the first five, white for the next five (see MapControl).
        var utcNow = DateTime.UtcNow;
        var cutoff = utcNow.AddMinutes(-MapIntelLifetimeMinutes);
        int rowCount = rows.Length;
        long firstSerial = rowCount > 0 ? rows[0].Serial : 0;
        long lastSerial = rowCount > 0 ? rows[rowCount - 1].Serial : 0;
        if (_intelCache is not null &&
            _intelCacheRowCount == rowCount &&
            _intelCacheFirstSerial == firstSerial &&
            _intelCacheLastSerial == lastSerial &&
            utcNow < _intelCacheValidUntil && _intelStatsRevision == Hisa.Rendering.PilotZkillStats.Revision)
        {
            return _intelCache;
        }

        var active = new Dictionary<long, List<IntelLogRow>>();
        var clearStarts = new Dictionary<long, DateTime>();
        DateTime nextExpiry = DateTime.MaxValue;
        foreach (var row in rows.Where(r => r.Time.ToUniversalTime() >= cutoff).OrderBy(r => r.Time).ThenBy(r => r.Serial))
        {
            var rowExpiry = row.Time.ToUniversalTime().AddMinutes(MapIntelLifetimeMinutes);
            if (rowExpiry < nextExpiry) nextExpiry = rowExpiry;
            var report = row.Syntax;
            if (report.System is not { } location || report.IsQuestion) continue;
            long nodeId = location.Id;
            if (report.IsClear)
            {
                if (active.TryGetValue(nodeId, out var pending) && pending.Count > 0 && !pending[^1].Syntax.IsClear)
                {
                    var started = pending[^1].Time.ToUniversalTime();
                    if (row.Time.ToUniversalTime() - started < TimeSpan.FromMinutes(5))
                    {
                        clearStarts[nodeId] = started;
                        active[nodeId] = [row];
                    }
                    else active.Remove(nodeId);
                }
                continue;
            }
            if (!report.HasSighting) continue;
            if (!active.TryGetValue(nodeId, out var reports) || reports.All(r => r.Syntax.IsClear))
                active[nodeId] = reports = new();
            reports.Add(row);
        }
        // Only the recent window is needed for live reports and pilot hull memory. Resolving every
        // candidate in the retained two-day log flooded zKill with dozens of background stats lookups.
        var historyCutoff = utcNow.AddMinutes(-HullMemoryMinutes);
        bool lookupFailed = !await IntelPilotLookup.PrepareAsync(
            rows.Where(r => r.Time.ToUniversalTime() >= historyCutoff).OrderByDescending(r => r.Time).Select(r => r.Syntax), ct);
        static bool WithinTen(int from, int to)
        {
            var seen = new HashSet<int> { from };
            var frontier = new List<int> { from };
            for (int depth = 0; depth <= 10; depth++)
            {
                if (frontier.Contains(to)) return true;
                var next = new List<int>();
                foreach (int id in frontier)
                    if (UniverseData.SystemsById.TryGetValue(id, out var system))
                        foreach (int gate in system.Gates)
                            if (UniverseData.Gates.TryGetValue(gate, out int dest) && seen.Add(dest)) next.Add(dest);
                frontier = next;
            }
            return false;
        }
        // Rebuild pilot hull associations chronologically from recent intel, never from stale history.
        var remembered = new Dictionary<int, (int System, IntelMapHoverShip Ship)>();
        var inferred = new Dictionary<long, List<IntelMapHoverShip>>();
        foreach (var row in rows.Where(r => r.Time.ToUniversalTime() >= historyCutoff).OrderBy(r => r.Time).ThenBy(r => r.Serial))
        {
            var syntax = row.Syntax;
            if (syntax.System is not { } location || syntax.IsClear || syntax.IsQuestion) continue;
            var entities = IntelPilotLookup.Resolve(syntax);
            var pilots = entities.Where(e => e.Kind == IntelKind.Pilot && e.Id > 0 && !string.Equals(e.Name, syntax.Sender, StringComparison.OrdinalIgnoreCase)).DistinctBy(e => e.Id).ToArray();
            var hulls = entities.Where(e => e.Kind == IntelKind.Ship).ToArray();
            if (pilots.Length != 1) continue;
            int pilot = pilots[0].Id;
            // NV stays ordinary text (no badge, no structured status), but it is an explicit
            // "no visual" report: do not attach the old hull to it or carry it forward.
            if (NoVisualText.IsMatch(syntax.Body)) { remembered.Remove(pilot); continue; }
            if (hulls.Length == 1 && hulls[0].Count == 1)
            {
                var h = hulls[0];
                remembered[pilot] = (location.Id, new IntelMapHoverShip { ShipDisplayName = h.Name!, ShipIconKey = Bracket(h.Group ?? ""), ShipTypeId = h.Id, Count = 1 });
            }
            else if (hulls.Length == 0 && remembered.TryGetValue(pilot, out var previous))
            {
                if (WithinTen(previous.System, location.Id))
                {
                    remembered[pilot] = (location.Id, previous.Ship);
                    inferred[row.Serial] = new() { previous.Ship };
                }
                else remembered.Remove(pilot);
            }
            else remembered.Remove(pilot);
        }
        var result = new Dictionary<long, IReadOnlyList<IntelMapHoverReport>>();
        foreach (var (system, reports) in active)
        {
            var items = new List<IntelMapHoverReport>();
            foreach (var row in reports.AsEnumerable().Reverse())
            {
                var syntax = row.Syntax;
                if (row.Time.ToUniversalTime().AddMinutes(MapIntelLifetimeMinutes) <= DateTime.UtcNow) continue;
                var entities = IntelPilotLookup.Resolve(syntax);
                var ships = entities.Where(s => s.Kind == IntelKind.Ship).Select(s => new IntelMapHoverShip
                {
                    ShipDisplayName = s.Name!, ShipIconKey = Bracket(s.Group ?? ""), ShipTypeId = s.Id, Count = s.Count
                }).ToList();
                var pilots = entities.Where(s => s.Kind == IntelKind.Pilot &&
                    !string.Equals(s.Name, syntax.Sender, StringComparison.OrdinalIgnoreCase))
                    .DistinctBy(s => s.Id).Select(s => new IntelMapHoverHostile
                    {
                        Name = syntax.Body[s.Start..s.End], CharacterId = s.Id
                    }).ToList();
                if (ships.Count == 0 && inferred.TryGetValue(row.Serial, out var linked)) ships.AddRange(linked);
                if (!syntax.HasMapContent(pilots.Count, ships.Count)) continue;
                items.Add(new()
                {
                    ReportId = $"intel:{row.Serial}", TimestampUtc = syntax.IsClear ? clearStarts[system] : row.Time.ToUniversalTime(),
                    ReporterName = syntax.Sender, MessageText = syntax.IsClear ? "clear" : syntax.Body,
                    IsClear = syntax.IsClear, HiddenHostileCount = syntax.ExtraCount, StatusText = syntax.StatusText,
                    Ships = ships, Hostiles = pilots, HostileCount = pilots.Count
                });
            }
            if (items.Count > 0) result[system] = items;
        }

        // Only the newest mention of a reported pilot survives: pilot X seen in system A and then in system B
        // leaves B's report alone and drops X from A - and when every pilot of a report has been seen elsewhere,
        // the whole line goes with them, ships included, so the old system reads as completely clear, exactly
        // like a "clr". A report a newer one for the same system already fully shows is dropped as well: the
        // same sighting reported twenty times reads once, aged from the most recent report.
        var newest = new Dictionary<int, IntelMapHoverReport>();
        foreach (var report in result.Values.SelectMany(x => x).OrderByDescending(r => r.TimestampUtc))
            foreach (var hostile in report.Hostiles)
                if (hostile.CharacterId is int id) newest.TryAdd(id, report);
        foreach (var system in result.Keys.ToArray())
        {
            var kept = new List<IntelMapHoverReport>();
            var shownShips = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var report in result[system].OrderByDescending(r => r.TimestampUtc))
            {
                var hostiles = report.Hostiles.Where(h => h.CharacterId is not int id || ReferenceEquals(newest[id], report)).ToList();
                // Keep typed status reports even without a pilot. Unresolved prose alone is not a sighting.
                if (hostiles.Count == 0 && report.Ships.Count == 0 && report.HiddenHostileCount == 0
                    && report.HiddenShipCount == 0 && report.StatusText.Length == 0 && !report.IsClear) continue;
                if (report.Hostiles.Count > 0 && hostiles.Count == 0 && report.StatusText.Length == 0) continue;   // every pilot moved on: the sighting is stale
                if (hostiles.Count == 0 && report.StatusText.Length == 0 && report.Ships.Count > 0 &&
                    report.Ships.All(s => shownShips.Contains(s.ShipDisplayName ?? string.Empty))) continue;   // a newer report already shows it
                if (hostiles.Count == report.Hostiles.Count) kept.Add(report);
                else kept.Add(new()
                {
                    ReportId = report.ReportId, TimestampUtc = report.TimestampUtc, ReporterName = report.ReporterName,
                    MessageText = report.MessageText, StatusText = report.StatusText, IsClear = report.IsClear, Ships = report.Ships,
                    HiddenShipCount = report.HiddenShipCount, Hostiles = hostiles, HiddenHostileCount = report.HiddenHostileCount,
                    HostileCount = hostiles.Count
                });
                foreach (var ship in report.Ships)
                    if (!string.IsNullOrWhiteSpace(ship.ShipDisplayName)) shownShips.Add(ship.ShipDisplayName!);
            }
            if (kept.Count == 0)
            {
                var last = result[system];
                // Nothing readable was ever reported here: the system was never actually reported, so it
                // simply has no reports, exactly as before clear markers existed - a grey "cleared" band
                // would be a claim about a system nobody named a pilot or a ship in.
                if (last.All(r => !r.IsClear && r.Hostiles.Count == 0 && r.Ships.Count == 0
                        && r.HiddenHostileCount == 0 && r.HiddenShipCount == 0 && r.StatusText.Length == 0))
                {
                    result.Remove(system);
                    continue;
                }
                // Every pilot of this system has been reported elsewhere, so it is exactly as clear as a
                // "clr". A grey clear band takes the system's place, aged from the newest sighting
                // that just moved on.
                result[system] = [new()
                {
                    ReportId = $"intel:clear:{system}", TimestampUtc = last.Count > 0 ? last[0].TimestampUtc : DateTime.UtcNow,
                    ReporterName = "", MessageText = "clear", IsClear = true, Ships = [], Hostiles = [], HostileCount = 0
                }];
            }
            else result[system] = kept;
        }
        if (!lookupFailed)
        {
            _intelStatsRevision = Hisa.Rendering.PilotZkillStats.Revision;
            _intelCache = result;
            _intelCacheRowCount = rowCount;
            _intelCacheFirstSerial = firstSerial;
            _intelCacheLastSerial = lastSerial;
            _intelCacheValidUntil = nextExpiry;
        }
        return result;
    }
    public async Task<IReadOnlyDictionary<long, IReadOnlyList<IntelMapHoverKillmail>>>KillsAsync(CancellationToken ct, bool mapBackfill = false, long? historySystemId = null)
    {
        if (_startupKillCutoff == default)
            _startupKillCutoff = DateTime.UtcNow.AddMinutes(-StartupKillLookbackMinutes);
        await RefreshStandingsAsync(ct);
        var cutoff = DateTime.UtcNow.AddMinutes(mapBackfill ? -MapIntelLifetimeMinutes : -15);
        var hourCutoff = DateTime.UtcNow.AddMinutes(-65);
        var expiredHourKills = _hourKills.Where(x => x.Value.Time.UtcDateTime < hourCutoff).Select(x => x.Key).ToArray();
        if (expiredHourKills.Length > 0)
        {
            foreach (var id in expiredHourKills) _hourKills.Remove(id);
            _killsRevision++;
            _hourKillsRevision++;
        }
        if (DateTimeOffset.UtcNow >= _nextKillRequest)
        {
            _nextKillRequest = DateTimeOffset.UtcNow.AddSeconds(6);
            try
            {
                if (_sequence == 0)
                {
                    using var pointer = await Json(R2z2 + "sequence.json", ct);
                    _sequence = Long(pointer.RootElement, "sequence");
                    if (_sequence == 0) _sequence = Long(pointer.RootElement, "sequence_id");
                    if (_sequence > 0 && mapBackfill)
                    {
                        _startupKillSequence = _sequence - 1;
                        _startupKillsRemaining = StartupKillSequenceLimit;
                    }
                }
                var liveRateLimited = false;
                for (int i = 0; i < 12 && _sequence > 0; i++)
                {
                    using var response = await Http.GetAsync($"{R2z2}{_sequence}.json", ct);
                    if (response.StatusCode == HttpStatusCode.NotFound)
                    {
                        _nextKillRequest = DateTimeOffset.UtcNow.AddSeconds(6);
                        break;
                    }
                    if ((int)response.StatusCode == 429)
                    {
                        var retry = response.Headers.RetryAfter;
                        _nextKillRequest = retry?.Date ?? DateTimeOffset.UtcNow.Add(retry?.Delta ?? TimeSpan.FromSeconds(30));
                        liveRateLimited = true;
                        break;
                    }
                    response.EnsureSuccessStatusCode();
                    using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
                    await AddKill(doc.RootElement, cutoff, ct);
                    _sequence++;
                    await Task.Delay(150, ct);
                }
                if (!liveRateLimited) await BackfillStartupKillsAsync(ct);
            }
            catch (HttpRequestException) { _nextKillRequest = DateTimeOffset.UtcNow.AddSeconds(30); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                _nextKillRequest = DateTimeOffset.UtcNow.AddSeconds(30);
            }
        }
        if (mapBackfill && historySystemId is > 0)
            await LoadSystemKillHistoryAsync(historySystemId.Value, ct);
        RefreshPodPairs();
        // Use effective losses for expiry so a suppressed pod never refreshes a report.
        var visible = _kills.Where(p => !_pairedPods.ContainsKey(p.Key)).ToArray();
        var deadline = DateTime.UtcNow.AddMinutes(mapBackfill ? -MapIntelLifetimeMinutes : -15);
        var keep = new HashSet<long>();
        foreach (var group in visible.GroupBy(p => p.Value.System))
        {
            var previous = DateTime.MaxValue;
            foreach (var pair in group.OrderByDescending(p => p.Value.Report.TimestampUtc))
            {
                var time = pair.Value.Report.TimestampUtc;
                if (previous == DateTime.MaxValue ? time <= deadline : previous - time >= TimeSpan.FromMinutes(mapBackfill ? MapIntelLifetimeMinutes : 15)) break;
                keep.Add(pair.Key);
                previous = time;
            }
        }
        foreach (var id in _kills.Keys.Where(id => !keep.Contains(id)).ToArray())
        {
            // Retain suppressed pod details briefly for out-of-order delivery; never render them.
            if (_pairedPods.ContainsKey(id) && _kills[id].Report.TimestampUtc > deadline) continue;
            _kills.Remove(id);
            _killsRevision++;
        }
        if (_cachedKills is not null && _cachedKillsRevision == _killsRevision) return _cachedKills;
        foreach (var pair in _kills) pair.Value.Report.FollowupPodUrl = null;
        foreach (var pair in _pairedPods)
            if (_kills.TryGetValue(pair.Value, out var ship) && ship.Report.VictimShipTypeId is int type && ShuttleTypes.Contains(type))
                ship.Report.FollowupPodUrl = $"https://zkillboard.com/kill/{pair.Key}/";
        _cachedKills = _kills.Where(p => keep.Contains(p.Key)).Select(p => p.Value).GroupBy(x => x.System).ToDictionary(g => g.Key,
            g => (IReadOnlyList<IntelMapHoverKillmail>)g.Select(x => x.Report).OrderByDescending(x => x.TimestampUtc).ToArray());
        _cachedKillsRevision = _killsRevision;
        return _cachedKills;
    }

    private async Task BackfillStartupKillsAsync(CancellationToken ct)
    {
        // Walk the retained sequence backwards without moving the live cursor. Killmail timestamps
        // are not in strict sequence order (late submissions), so one old mail is not a stop signal.
        for (var i = 0; i < StartupKillBatchSize && _startupKillSequence > 0 && _startupKillsRemaining > 0; i++)
        {
            using var response = await Http.GetAsync($"{R2z2}{_startupKillSequence}.json", ct);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                // Do not repeatedly ask for an unavailable historical file.
                _startupKillsRemaining = 0;
                break;
            }
            if ((int)response.StatusCode == 429)
            {
                var retry = response.Headers.RetryAfter;
                _nextKillRequest = retry?.Date ?? DateTimeOffset.UtcNow.Add(retry?.Delta ?? TimeSpan.FromSeconds(30));
                break;
            }
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var detailCutoff = DateTime.UtcNow.AddMinutes(-MapIntelLifetimeMinutes);
            await AddKill(doc.RootElement, detailCutoff, ct, _startupKillCutoff);
            _startupKillSequence--;
            _startupKillsRemaining--;
            await Task.Delay(150, ct);
        }
    }

    private async Task LoadSystemKillHistoryAsync(long systemId, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        if (now < _nextHistoryRequest ||
            (_systemKillHistoryUntil.TryGetValue(systemId, out var until) && now < until)) return;
        _nextHistoryRequest = now.AddSeconds(2);
        var cutoff = now.UtcDateTime.AddHours(-1);
        try
        {
            // Fetch only the system shown in the map hover card. Both endpoints
            // go through AddKill, so a live/backfill overlap cannot double count.
            for (var page = 1; ; page++)
            {
                var pageSuffix = page == 1 ? "" : $"page/{page}/";
                using var request = new HttpRequestMessage(HttpMethod.Get,
                    $"https://zkillboard.com/api/solarSystemID/{systemId}/pastSeconds/3600/{pageSuffix}");
                using var response = await Http.SendAsync(request, ct);
                if ((int)response.StatusCode == 429)
                {
                    var retry = response.Headers.RetryAfter;
                    _nextHistoryRequest = retry?.Date ?? DateTimeOffset.UtcNow.Add(retry?.Delta ?? TimeSpan.FromSeconds(30));
                    return;
                }
                response.EnsureSuccessStatusCode();
                using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
                if (doc.RootElement.ValueKind != JsonValueKind.Array)
                {
                    _nextHistoryRequest = DateTimeOffset.UtcNow.AddMinutes(1);
                    return;
                }
                foreach (var mail in doc.RootElement.EnumerateArray())
                {
                    if (Int(mail, "solar_system_id") == systemId)
                        await AddKill(mail, DateTime.UtcNow.AddMinutes(-MapIntelLifetimeMinutes), ct, cutoff);
                }
                if (doc.RootElement.GetArrayLength() < 200) break;
                // Limit one hover's request volume, without discarding kills already received.
                if (page >= 5) break;
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
            }
            _systemKillHistoryUntil[systemId] = DateTimeOffset.UtcNow.AddHours(1);
            _hourKillsRevision++;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException ||
            (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            _nextHistoryRequest = DateTimeOffset.UtcNow.AddMinutes(1);
        }
    }

    /// <summary>Killmails per system over the last hour, for the hover card's "1hr zkill" heading. Counts
    /// include cached system history, startup backfill, and the live feed.</summary>
    internal IReadOnlyDictionary<long, int> HourKillCounts()
    {
        var cutoff = DateTime.UtcNow.AddMinutes(-60);
        var counts = _hourKills.Where(p => p.Value.Time.UtcDateTime >= cutoff && !_pairedPods.ContainsKey(p.Key)).Select(p => p.Value).GroupBy(x => x.System).ToDictionary(g => g.Key, g => g.Count());
        if (_cachedHourKills is not null && _cachedHourKills.Count == counts.Count && counts.All(p => _cachedHourKills.TryGetValue(p.Key, out var count) && count == p.Value)) return _cachedHourKills;
        foreach (var systemId in _systemKillHistoryUntil.Keys) counts.TryAdd(systemId, 0);
        _cachedHourKills = counts;
        _cachedHourKillsRevision = _hourKillsRevision;
        return _cachedHourKills;
    }
    private async Task AddKill(JsonElement root, DateTime cutoff, CancellationToken ct, DateTime? earliestKill = null)
    {
        // R2Z2 wraps the ESI killmail in "esi"; metadata such as "zkb" stays on the root.
        var mail = Get(root, "esi");
        if (mail.ValueKind != JsonValueKind.Object) mail = Get(root, "killmail");
        if (mail.ValueKind != JsonValueKind.Object) mail = root;
        var id = Long(mail, "killmail_id");
        if (id <= 0) id = Long(root, "killmail_id");
        var system = Int(mail, "solar_system_id");
        if (id <= 0 || system <= 0 || !DateTimeOffset.TryParse(Text(mail, "killmail_time"), out var time)) return;
        if (earliestKill is DateTime earliest && time.UtcDateTime < earliest) return;
        // The hour window feeds the heading's "1hr zkill" count, so it is recorded before the recent
        // detail cutoff below rejects the mail; anything older than an hour belongs to neither window.
        var victim = Get(mail, "victim");
        if (time.UtcDateTime >= DateTime.UtcNow.AddMinutes(-65) && !_hourKills.ContainsKey(id))
        {
            _hourKills[id] = (system, time, Int(victim, "character_id"), Int(victim, "ship_type_id"));
            _killsRevision++;
            _hourKillsRevision++;
        }
        if (_kills.ContainsKey(id) || time.UtcDateTime < cutoff) return;
        var attackers = Get(mail, "attackers") is { ValueKind: JsonValueKind.Array } a ? a.EnumerateArray().ToArray() : [];
        var zkb = Get(root, "zkb");
        if (zkb.ValueKind != JsonValueKind.Object) zkb = Get(mail, "zkb");
        bool npc = Flag(zkb, "npc");
        var chosen = attackers.OrderByDescending(x => Flag(x, "final_blow")).ThenByDescending(x => Int(x, "damage_done")).Take(4).ToArray();
        var ids = chosen.Select(x => Int(x, "character_id")).Append(Int(victim, "character_id"))
            .Where(x => x > 0 && !_names.ContainsKey(x)).Distinct().ToArray();
        if (ids.Length > 0)
        {
            try
            {
                using var names = await Post("universe/names/", ids, ct);
                if (names.RootElement.ValueKind == JsonValueKind.Array)
                    foreach (var n in names.RootElement.EnumerateArray()) _names[Int(n, "id")] = Text(n, "name");
            }
            catch (HttpRequestException) { }
        }
        string Pilot(int character, string fallback) => character > 0 ? _names.GetValueOrDefault(character, $"Character {character}") : fallback;
        var victimTypeId = Int(victim, "ship_type_id");
        var victimType = await Type(victimTypeId, ct);
        // Blue = the final blow was struck by someone blue to you; NPC kills are never blue.
        var final = attackers.FirstOrDefault(x => Flag(x, "final_blow"));
        if (final.ValueKind != JsonValueKind.Object && attackers.Length > 0) final = attackers[0];
        bool blue = !npc && await IsBlueAsync(Int(final, "corporation_id"), Int(final, "alliance_id"), ct);
        var identities = new List<IntelMapHoverHostile>();
        foreach (var attacker in chosen)
        {
            var character = Int(attacker, "character_id");
            var typeId = Int(attacker, "ship_type_id");
            var type = await Type(typeId, ct);
            identities.Add(new() { Name = Pilot(character, npc || Int(attacker, "faction_id") > 0 ? "NPC" : "Unknown attacker"),
                CharacterId = Optional(character), AllianceId = Optional(Int(attacker, "alliance_id")), ShipTypeId = Optional(typeId), ShipDisplayName = type.Name, ShipIconKey = type.Icon });
        }
        _kills[id] = (system, new() { ReportId = $"kill:{id}", TimestampUtc = time.UtcDateTime,
            MessageText = "", KillmailUrl = $"https://zkillboard.com/kill/{id}/", VictimName = Pilot(Int(victim, "character_id"), "Unknown victim"),
            VictimCharacterId = Optional(Int(victim, "character_id")), VictimMembership = "", VictimAllianceId = Optional(Int(victim, "alliance_id")), VictimShipTypeId = Optional(victimTypeId),
            VictimShipDisplayName = victimType.Name, VictimShipIconKey = victimType.Icon, IsNpcLoss = npc,
            IsPlayerFinalBlow = attackers.Any(x => Flag(x, "final_blow") && Int(x, "character_id") > 0),
            IsBlueKill = blue,
            Attackers = identities, InvolvedShipTypeIds = attackers.Select(a => Int(a, "ship_type_id")).Where(t => t > 0).ToArray(), AttackerCount = attackers.Length, HiddenAttackerCount = attackers.Length - identities.Count, IskLostLabel = "" });
        _killsRevision++;
    }
}




