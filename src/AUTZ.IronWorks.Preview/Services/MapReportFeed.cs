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
    private readonly Dictionary<string, (int Id, bool Pilot)> _entities = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _lookedUp = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, (string Name, string Icon, bool Ship)> _types = new();
    private readonly Dictionary<int, (string Name, int Category)> _groups = new();
    private readonly Dictionary<int, string> _names = new();
    private readonly Dictionary<long, (long System, IntelMapHoverKillmail Report)> _kills = new();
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
        var cutoff = DateTime.UtcNow.AddMinutes(-15);
        var active = new Dictionary<long, List<(IntelLogRow Row, string Body)>>();
        foreach (var row in rows.Where(r => r.Time.ToUniversalTime() >= cutoff).OrderBy(r => r.Time).ThenBy(r => r.Serial))
        {
            var body = Regex.Replace(IntelWindow.Body(row.Line), @"https?://\S+", " ", RegexOptions.IgnoreCase);
            var tokens = Token.Matches(body).Cast<Match>().ToArray();
            var system = tokens.FirstOrDefault(t => UniverseData.SystemsByName.ContainsKey(t.Value));
            if (system is null || !UniverseData.SystemsByName.TryGetValue(system.Value, out var node)) continue;
            var rest = body.Remove(system.Index, system.Length).Trim(' ', '*', ':', ',', '-');
            if (Clear.IsMatch(rest)) { active.Remove(node.Id); continue; }
            if (rest.Length == 0 || rest.EndsWith('?')) continue;
            if (!active.TryGetValue(node.Id, out var reports)) active[node.Id] = reports = new();
            reports.Add((row, rest));
            if (reports.Count > 8) reports.RemoveAt(0);
        }
        var candidates = active.Values.SelectMany(x => x).OrderByDescending(x => x.Row.Time)
            .SelectMany(x => IntelWindow.Candidates(x.Body).Concat(Token.Matches(x.Body).Cast<Match>().Select(t => t.Value)))
            .Distinct(StringComparer.OrdinalIgnoreCase).Where(x => !_lookedUp.Contains(x)).Take(100).ToArray();
        if (candidates.Length > 0)
        {
            try
            {
                using var doc = await Post("universe/ids/", candidates, ct);
                foreach (var (key, pilot) in new[] { ("inventory_types", false), ("characters", true) })
                    if (Get(doc.RootElement, key) is { ValueKind: JsonValueKind.Array } values)
                        foreach (var v in values.EnumerateArray())
                            if (Int(v, "id") > 0 && Text(v, "name") is { Length: > 0 } name) _entities[name] = (Int(v, "id"), pilot);
                foreach (var name in candidates) _lookedUp.Add(name);
            }
            catch (HttpRequestException) { }
        }
        var result = new Dictionary<long, IReadOnlyList<IntelMapHoverReport>>();
        foreach (var (system, reports) in active)
        {
            var items = new List<IntelMapHoverReport>();
            foreach (var (row, body) in reports.AsEnumerable().Reverse())
            {
                var ships = new List<IntelMapHoverShip>();
                var pilots = new List<IntelMapHoverHostile>();
                var remaining = body;
                var names = IntelWindow.Candidates(body).Concat(Token.Matches(body).Cast<Match>().Select(t => t.Value))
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
                    if (_entities.TryGetValue(name, out var entity))
                    {
                        if (entity.Pilot)
                        {
                            if (name.Equals(IntelWindow.Sender(row.Line), StringComparison.OrdinalIgnoreCase)) continue;
                            pilots.Add(new() { Name = match.Value, CharacterId = entity.Id });
                        }
                        else
                        {
                            var type = await Type(entity.Id, ct);
                            if (!type.Ship) continue;
                            ships.Add(new() { ShipDisplayName = type.Name, ShipIconKey = type.Icon, ShipTypeId = entity.Id, Count = Multiplier(remaining, match.Index) });
                        }
                    }
                    else
                    {
                        var singular = Brackets.Any(b => b.Match.Equals(name, StringComparison.OrdinalIgnoreCase)) ? name : name.EndsWith("s", StringComparison.OrdinalIgnoreCase) ? name[..^1] : name;
                        if (!Brackets.Any(b => b.Match.Equals(singular, StringComparison.OrdinalIgnoreCase))) continue;
                        ships.Add(new() { ShipDisplayName = match.Value, ShipIconKey = Bracket(singular), Count = Multiplier(remaining, match.Index) });
                    }
                    remaining = remaining.Remove(match.Index, match.Length).Insert(match.Index, new string(' ', match.Length));
                }
                items.Add(new() { ReportId = $"intel:{row.Serial}", TimestampUtc = row.Time.ToUniversalTime(),
                    ReporterName = IntelWindow.Sender(row.Line), MessageText = IntelWindow.Body(row.Line),
                    Ships = ships, Hostiles = pilots, HostileCount = pilots.Count });
            }
            result[system] = items;
        }
        return result;
    }
    public async Task<IReadOnlyDictionary<long, IReadOnlyList<IntelMapHoverKillmail>>> KillsAsync(CancellationToken ct)
    {
        var cutoff = DateTime.UtcNow.AddMinutes(-15);
        foreach (var id in _kills.Where(x => x.Value.Report.TimestampUtc < cutoff).Select(x => x.Key).ToArray()) _kills.Remove(id);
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
        return _kills.Values.GroupBy(x => x.System).ToDictionary(g => g.Key,
            g => (IReadOnlyList<IntelMapHoverKillmail>)g.Select(x => x.Report).OrderByDescending(x => x.TimestampUtc).Take(8).ToArray());
    }
    private async Task AddKill(JsonElement root, DateTime cutoff, CancellationToken ct)
    {
        var mail = Get(root, "killmail");
        if (mail.ValueKind != JsonValueKind.Object) mail = root;
        var id = Long(mail, "killmail_id");
        if (id <= 0) id = Long(root, "killmail_id");
        var system = Int(mail, "solar_system_id");
        if (id <= 0 || system <= 0 || _kills.ContainsKey(id) ||
            !DateTimeOffset.TryParse(Text(mail, "killmail_time"), out var time) || time.UtcDateTime < cutoff) return;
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
            Attackers = identities, AttackerCount = attackers.Length, HiddenAttackerCount = attackers.Length - identities.Count, IskLostLabel = "" });
    }
}
