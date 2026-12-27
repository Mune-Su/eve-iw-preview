using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AUTZ.IronWorks.Preview.Views;
using Hisa.Core.Models;

namespace AUTZ.IronWorks.Preview.Services;

internal sealed class MapReportFeed
{
    private const string R2z2 = "https://r2z2.zkillboard.com/ephemeral/";
    private const string Esi = "https://esi.evetech.net/";
    private static readonly HttpClient Http = new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
    { Timeout = TimeSpan.FromSeconds(10) };
    static MapReportFeed() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("EVE-IW-Preview (https://github.com/Mune-Su)");
    // Kept apart so a name that is both a hull and a character can show the hull: the badge is the ship.
    private readonly Dictionary<string, int> _shipEntities = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _charEntities = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _lookedUp = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, (string Name, string Icon, bool Ship)> _types = new();
    private readonly Dictionary<int, (string Name, int Category)> _groups = new();
    private readonly Dictionary<int, string> _names = new();
    private readonly Dictionary<long, (long System, IntelMapHoverKillmail Report)> _kills = new();
    /// <summary>Kills seen in the last hour, kept apart from the fifteen-minute ring window so the hover
    /// card's heading can show a "1hr zkill" count. Keyed by killmail id so a mail counts once.</summary>
    private readonly Dictionary<long, (long System, DateTimeOffset Time)> _hourKills = new();
    private long _killsRevision;
    private long _hourKillsRevision;
    private IReadOnlyDictionary<long, IReadOnlyList<IntelMapHoverKillmail>>? _cachedKills;
    private long _cachedKillsRevision = -1;
    private IReadOnlyDictionary<long, int>? _cachedHourKills;
    private long _cachedHourKillsRevision = -1;
    private IReadOnlyDictionary<long, IReadOnlyList<IntelMapHoverReport>>? _intelCache;
    private int _intelCacheRowCount;
    private long _intelCacheFirstSerial;
    private long _intelCacheLastSerial;
    private DateTime _intelCacheValidUntil;
    private long _sequence;
    private DateTimeOffset _nextKillRequest;
    private static readonly Regex Token = new(@"[\p{L}\p{N}][\p{L}\p{N}'._-]*", RegexOptions.Compiled);
    private static readonly Regex Clear = new(@"^(?:clr|clear|all clear)[\s.!]*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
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
        var cutoff = utcNow.AddMinutes(-10);
        int rowCount = rows.Length;
        long firstSerial = rowCount > 0 ? rows[0].Serial : 0;
        long lastSerial = rowCount > 0 ? rows[rowCount - 1].Serial : 0;
        if (_intelCache is not null &&
            _intelCacheRowCount == rowCount &&
            _intelCacheFirstSerial == firstSerial &&
            _intelCacheLastSerial == lastSerial &&
            utcNow < _intelCacheValidUntil)
        {
            return _intelCache;
        }

        var active = new Dictionary<long, List<(IntelLogRow Row, string Body, bool Clear)>>();
        long? lastSystem = null;
        DateTime nextExpiry = DateTime.MaxValue;
        foreach (var row in rows.Where(r => r.Time.ToUniversalTime() >= cutoff).OrderBy(r => r.Time).ThenBy(r => r.Serial))
        {
            var rowExpiry = row.Time.ToUniversalTime().AddMinutes(10);
            if (rowExpiry < nextExpiry) nextExpiry = rowExpiry;
            var body = Regex.Replace(IntelWindow.Body(row.Line), @"https?://\S+", " ", RegexOptions.IgnoreCase);
            var tokens = Token.Matches(body).Cast<Match>().ToArray();
            var system = tokens.FirstOrDefault(t => UniverseData.SystemsByName.ContainsKey(t.Value));
            long nodeId;
            string rest;
            if (system is not null && UniverseData.SystemsByName.TryGetValue(system.Value, out var node))
            {
                nodeId = node.Id;
                lastSystem = node.Id;
                rest = body.Remove(system.Index, system.Length).Trim(' ', '*', ':', ',', '-');
            }
            else if (lastSystem is not null)
            {
                // A follow-up with no system name ("2x caracal") belongs to the system just reported.
                nodeId = lastSystem.Value;
                rest = body.Trim(' ', '*', ':', ',', '-');
            }
            else continue;
            if (Clear.IsMatch(rest))
            {
                // "clr" clears the system completely: everything reported for it so far is dropped. The clear
                // stays behind as a marker report instead of vanishing, so the sectioned ring style can grey
                // the system out for the rest of the window; the classic halos ignore markers and draw
                // nothing at all, exactly as before. The next real report starts a fresh list (see below).
                if (active.Remove(nodeId)) active[nodeId] = [(row, "", true)];
                continue;
            }
            if (rest.Length == 0 || rest.EndsWith('?')) continue;
            if (!active.TryGetValue(nodeId, out var reports) || reports.All(x => x.Clear)) active[nodeId] = reports = new();
            reports.Add((row, rest, false));
            if (reports.Count > 8) reports.RemoveAt(0);
        }
        var candidates = active.Values.SelectMany(x => x).OrderByDescending(x => x.Row.Time)
            .SelectMany(x => IntelWindow.Candidates(x.Body).Concat(Token.Matches(x.Body).Cast<Match>().Select(t => t.Value)))
            .Distinct(StringComparer.OrdinalIgnoreCase).Where(x => !_lookedUp.Contains(x)).Take(100).ToArray();
        bool lookupFailed = false;
        if (candidates.Length > 0)
        {
            try
            {
                using var doc = await Post("universe/ids/", candidates, ct);
                // ESI also returns fuzzy matches; only names we actually asked about may become entries.
                var wanted = new HashSet<string>(candidates, StringComparer.OrdinalIgnoreCase);
                foreach (var (key, map) in new[] { ("inventory_types", _shipEntities), ("characters", _charEntities) })
                    if (Get(doc.RootElement, key) is { ValueKind: JsonValueKind.Array } values)
                        foreach (var v in values.EnumerateArray())
                            if (Int(v, "id") > 0 && Text(v, "name") is { Length: > 0 } name && wanted.Contains(name))
                                map[name] = Int(v, "id");
                foreach (var name in candidates) _lookedUp.Add(name);
            }
            catch (HttpRequestException) { lookupFailed = true; }
        }
        var result = new Dictionary<long, IReadOnlyList<IntelMapHoverReport>>();
        foreach (var (system, reports) in active)
        {
            var items = new List<IntelMapHoverReport>();
            foreach (var (row, body, clear) in reports.AsEnumerable().Reverse())
            {
                var ships = new List<IntelMapHoverShip>();
                var pilots = new List<IntelMapHoverHostile>();
                var remaining = body;
                IEnumerable<string> names = clear ? [] : IntelWindow.Candidates(body)
                    .Concat(Token.Matches(body).Cast<Match>().Select(t => t.Value))
                    .Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(x => x.Length);
                // "2x frigates" is two hulls. The match runs against a copy where earlier names were
                // blanked out in place, so digits ahead of the match are still where they were written.
                static int Multiplier(string text, int index)
                {
                    var lead = Regex.Match(text[..index], @"(\d+)\s*[x×]\s*$");
                    return lead.Success && int.TryParse(lead.Groups[1].Value, out int n) && n > 0 ? n : 1;
                }
                foreach (var name in names)
                {
                    var match = Regex.Match(remaining, $@"(?<![\w'-]){Regex.Escape(name)}(?![\w'-])", RegexOptions.IgnoreCase);
                    if (!match.Success) continue;
                    bool used = false;
                    // A hull beats a character of the same name ("2x caracal" is the ship): show the real ship.
                    if (_shipEntities.TryGetValue(name, out var shipId))
                    {
                        var type = await Type(shipId, ct);
                        if (type.Ship)
                        {
                            ships.Add(new() { ShipDisplayName = type.Name, ShipIconKey = type.Icon, ShipTypeId = shipId, Count = Multiplier(remaining, match.Index) });
                            used = true;
                        }
                    }
                    if (!used && _charEntities.TryGetValue(name, out var charId) &&
                        !name.Equals(IntelWindow.Sender(row.Line), StringComparison.OrdinalIgnoreCase))
                    {
                        pilots.Add(new() { Name = match.Value, CharacterId = charId });
                        used = true;
                    }
                    // A name ESI does not know in English (a report in another language) still shows its hull.
                    if (!used && ShipNames.TryGet(name, out var localId, out var english, out var group))
                    {
                        ships.Add(new() { ShipDisplayName = english, ShipIconKey = Bracket(group), ShipTypeId = localId, Count = Multiplier(remaining, match.Index) });
                        used = true;
                    }
                    if (!used)
                    {
                        var singular = Brackets.Any(b => b.Match.Equals(name, StringComparison.OrdinalIgnoreCase)) ? name : name.EndsWith("s", StringComparison.OrdinalIgnoreCase) ? name[..^1] : name;
                        if (!Brackets.Any(b => b.Match.Equals(singular, StringComparison.OrdinalIgnoreCase))) continue;
                        ships.Add(new() { ShipDisplayName = match.Value, ShipIconKey = Bracket(singular), Count = Multiplier(remaining, match.Index) });
                    }
                    remaining = remaining.Remove(match.Index, match.Length).Insert(match.Index, new string(' ', match.Length));
                }
                // "Eden Smith- Gottem +6" means the reporter plus six more the line did not name: they count
                // toward the sectioned ring's weight even though they never become pilot rows.
                var extra = Regex.Match(body, @"\+(\d+)");
                items.Add(new() { ReportId = $"intel:{row.Serial}", TimestampUtc = row.Time.ToUniversalTime(),
                    ReporterName = IntelWindow.Sender(row.Line), MessageText = clear ? "clear" : IntelWindow.Body(row.Line),
                    IsClear = clear, HiddenHostileCount = extra.Success && int.TryParse(extra.Groups[1].Value, out int hidden)
                        && hidden > 0 ? hidden : 0,
                    Ships = ships, Hostiles = pilots, HostileCount = pilots.Count });
            }
            result[system] = items;
        }

        // Only the newest mention of a reported pilot survives: pilot X seen in system A and then in system B
        // leaves B's report alone and drops X from A - and when every pilot of a report has been seen elsewhere,
        // the whole line goes with them, ships included, so the old system reads as completely clear, exactly
        // like a "clr". A report a newer one for the same system already fully shows is dropped as well: the
        // same sighting reported twenty times reads once, aged from the most recent report.
        var newest = new Dictionary<string, IntelMapHoverReport>(StringComparer.OrdinalIgnoreCase);
        foreach (var report in result.Values.SelectMany(x => x).OrderByDescending(r => r.TimestampUtc))
            foreach (var hostile in report.Hostiles)
                if (!newest.ContainsKey(hostile.Name)) newest[hostile.Name] = report;
        foreach (var system in result.Keys.ToArray())
        {
            var kept = new List<IntelMapHoverReport>();
            var shownShips = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var report in result[system].OrderByDescending(r => r.TimestampUtc))
            {
                var hostiles = report.Hostiles.Where(h => ReferenceEquals(newest[h.Name], report)).ToList();
                // A line with no names in it at all ("ess ^", "rolling the hole it looks like") has nothing
                // to put on a card, so it never becomes one: the card would read "Intel report" over nothing.
                if (hostiles.Count == 0 && report.Ships.Count == 0 && report.HiddenHostileCount == 0
                    && report.HiddenShipCount == 0 && !report.IsClear) continue;
                if (report.Hostiles.Count > 0 && hostiles.Count == 0) continue;   // every pilot moved on: the sighting is stale
                if (hostiles.Count == 0 && report.Ships.Count > 0 &&
                    report.Ships.All(s => shownShips.Contains(s.ShipDisplayName ?? string.Empty))) continue;   // a newer report already shows it
                if (hostiles.Count == report.Hostiles.Count) kept.Add(report);
                else kept.Add(new()
                {
                    ReportId = report.ReportId, TimestampUtc = report.TimestampUtc, ReporterName = report.ReporterName,
                    MessageText = report.MessageText, IsClear = report.IsClear, Ships = report.Ships,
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
                        && r.HiddenHostileCount == 0 && r.HiddenShipCount == 0))
                {
                    result.Remove(system);
                    continue;
                }
                // Every pilot of this system has been reported elsewhere, so it is exactly as clear as a
                // "clr". A clear marker takes the system's place (the sectioned style greys it out, the
                // classic halos ignore it), aged from the newest sighting that just moved on.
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
            _intelCache = result;
            _intelCacheRowCount = rowCount;
            _intelCacheFirstSerial = firstSerial;
            _intelCacheLastSerial = lastSerial;
            _intelCacheValidUntil = nextExpiry;
        }
        return result;
    }
    public async Task<IReadOnlyDictionary<long, IReadOnlyList<IntelMapHoverKillmail>>> KillsAsync(CancellationToken ct)
    {
        await RefreshStandingsAsync(ct);
        var cutoff = DateTime.UtcNow.AddMinutes(-15);
        var expiredKills = _kills.Where(x => x.Value.Report.TimestampUtc < cutoff).Select(x => x.Key).ToArray();
        if (expiredKills.Length > 0)
        {
            foreach (var id in expiredKills) _kills.Remove(id);
            _killsRevision++;
        }
        var hourCutoff = DateTime.UtcNow.AddMinutes(-60);
        var expiredHourKills = _hourKills.Where(x => x.Value.Time.UtcDateTime < hourCutoff).Select(x => x.Key).ToArray();
        if (expiredHourKills.Length > 0)
        {
            foreach (var id in expiredHourKills) _hourKills.Remove(id);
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
                }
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
                        break;
                    }
                    response.EnsureSuccessStatusCode();
                    using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
                    await AddKill(doc.RootElement, cutoff, ct);
                    _sequence++;
                    await Task.Delay(150, ct);
                }
            }
            catch (HttpRequestException) { _nextKillRequest = DateTimeOffset.UtcNow.AddSeconds(30); }
        }
        if (_cachedKills is not null && _cachedKillsRevision == _killsRevision)
        {
            return _cachedKills;
        }
        _cachedKills = _kills.Values.GroupBy(x => x.System).ToDictionary(g => g.Key,
            g => (IReadOnlyList<IntelMapHoverKillmail>)g.Select(x => x.Report).OrderByDescending(x => x.TimestampUtc).Take(8).ToArray());
        _cachedKillsRevision = _killsRevision;
        return _cachedKills;
    }

    /// <summary>Killmails per system over the last hour, for the hover card's "1hr zkill" heading. Counts
    /// accumulate from feed start, so the first hour after opening the map can read lower than a full one.</summary>
    internal IReadOnlyDictionary<long, int> HourKillCounts()
    {
        if (_cachedHourKills is not null && _cachedHourKillsRevision == _hourKillsRevision)
        {
            return _cachedHourKills;
        }
        _cachedHourKills = _hourKills.Values.GroupBy(x => x.System).ToDictionary(g => g.Key, g => g.Count());
        _cachedHourKillsRevision = _hourKillsRevision;
        return _cachedHourKills;
    }
    private async Task AddKill(JsonElement root, DateTime cutoff, CancellationToken ct)
    {
        var mail = Get(root, "killmail");
        if (mail.ValueKind != JsonValueKind.Object) mail = root;
        var id = Long(mail, "killmail_id");
        if (id <= 0) id = Long(root, "killmail_id");
        var system = Int(mail, "solar_system_id");
        if (id <= 0 || system <= 0 || !DateTimeOffset.TryParse(Text(mail, "killmail_time"), out var time)) return;
        // The hour window feeds the heading's "1hr zkill" count, so it is recorded before the fifteen-minute
        // ring cutoff below rejects the mail; anything older than an hour belongs to neither window.
        if (time.UtcDateTime >= DateTime.UtcNow.AddMinutes(-60) && !_hourKills.ContainsKey(id))
        {
            _hourKills[id] = (system, time);
            _hourKillsRevision++;
        }
        if (_kills.ContainsKey(id) || time.UtcDateTime < cutoff) return;
        var victim = Get(mail, "victim");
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
                CharacterId = Optional(character), ShipTypeId = Optional(typeId), ShipDisplayName = type.Name, ShipIconKey = type.Icon });
        }
        _kills[id] = (system, new() { ReportId = $"kill:{id}", TimestampUtc = time.UtcDateTime,
            MessageText = "", KillmailUrl = $"https://zkillboard.com/kill/{id}/", VictimName = Pilot(Int(victim, "character_id"), "Unknown victim"),
            VictimCharacterId = Optional(Int(victim, "character_id")), VictimMembership = "", VictimShipTypeId = Optional(victimTypeId),
            VictimShipDisplayName = victimType.Name, VictimShipIconKey = victimType.Icon, IsNpcLoss = npc,
            IsPlayerFinalBlow = attackers.Any(x => Flag(x, "final_blow") && Int(x, "character_id") > 0),
            IsBlueKill = blue,
            Attackers = identities, AttackerCount = attackers.Length, HiddenAttackerCount = attackers.Length - identities.Count, IskLostLabel = "" });
        _killsRevision++;
    }
}
