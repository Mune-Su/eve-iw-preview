using System.Text.RegularExpressions;

namespace AUTZ.IronWorks.Preview.Services;

internal enum IntelKind { System, Gate, Ship, Pilot, Url, Clear, Bubble, Status, Speed, Count }

internal sealed record IntelSpan(int Start, int Length, IntelKind Kind,
    int Id = 0, string? Name = null, string? Group = null, int Count = 0)
{
    public int End => Start + Length;
}

internal sealed record IntelSyntax(string Body, string Sender, UniverseSystem? System,
    IReadOnlyList<IntelSpan> Spans, IReadOnlyList<IntelSpan> PilotCandidates,
    bool IsClear, bool IsQuestion, int ExtraCount, string StatusText)
{
    public bool HasMapCondition => Spans.Any(s => s.Kind == IntelKind.Bubble);

    public bool HasSighting => PilotCandidates.Count > 0 || ExtraCount > 0 || HasMapCondition ||
        Spans.Any(s => s.Kind == IntelKind.Ship);

    // A system or gate reference locates a report but isn't evidence of a sighting by itself.
    public bool HasMapContent(int pilotCount, int shipCount) => IsClear || pilotCount > 0 ||
        shipCount > 0 || ExtraCount > 0 || HasMapCondition;
}

internal static class IntelParser
{
    private const RegexOptions IgnoreCase = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly Regex Urls = new(@"https?://[^\s<>""']+", IgnoreCase);
    private static readonly Regex Words = new(@"[\p{L}\p{N}](?:[\p{L}\p{N}'\u2019._-]*[\p{L}\p{N}])?");
    private static readonly Regex Speed = new(@"(?<![\w.])\d[\d,]*(?:\.\d+)?\s*(?:km|m)\s*/\s*s\b", IgnoreCase);
    private static readonly Regex Extra = new(@"(?<![\w+])\+\s*(?<count>\d+)\b");
    private static readonly Regex HullCount = new(@"(?<!\w)(?<count>\d+)\s*[x\u00d7]\s*$", IgnoreCase);
    private static readonly Regex Status = new(@"\b(?:all\s+clear|clr|clear|bubbles?|bubbled|ess|spike|camp(?:ed)?)\b", IgnoreCase);
    private static readonly Regex GateAfter = new(@"^\s*\*?\s+gates?\b", IgnoreCase);
    private static readonly Regex KillLine = new(@"^\s*kill\s*:\s*(?<pilot>[^()]+?)\s*\([^()]+\)\s*", IgnoreCase);
    private static readonly Regex CodePrefix = new(@"^(?=[a-z0-9]*\d)[a-z0-9]{3,5}$", IgnoreCase);
    private static readonly Regex FullCode = new(@"^[a-z0-9]+-[a-z0-9-]+$", IgnoreCase);
    private static readonly Lazy<ILookup<string, UniverseSystem>> CodePrefixes = new(() =>
        UniverseData.SystemsByName.Values.Where(s => FullCode.IsMatch(s.Name))
            .SelectMany(s => Enumerable.Range(3, Math.Max(0, s.Name.Length - 3))
                .Select(length => (Prefix: s.Name[..length], System: s)))
            .ToLookup(pair => pair.Prefix, pair => pair.System, StringComparer.OrdinalIgnoreCase));
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "i", "the", "and", "or", "is", "in", "at", "it", "on", "to", "of", "off", "as", "per", "up",
        "for", "with", "from", "this", "that", "has", "have", "was", "were", "are", "not", "new", "no", "yes",
        "green", "blue", "yellow", "red", "neutral", "hostile", "hostiles", "intel", "local", "beacons", "beacon",
        "threats", "incoming", "system", "systems", "jump", "jumps", "jumped", "gate", "gates", "fleet", "ping",
        "pings", "fc", "pap", "status", "doctrine", "formup", "location", "current", "comm", "comms", "message",
        "broadcast", "report", "following", "follow", "gf", "ty", "thanks", "tackle", "camping", "warping", "warp",
        "dscan", "d-scan", "scan", "combat", "probes", "still", "here", "there", "where", "what", "how", "now",
        "m", "s", "km", "etc", "going", "towards", "headed", "looks", "like", "seen", "any", "one", "two"
    };

    internal static IntelSyntax Parse(string line)
    {
        int separator = line.IndexOf('>');
        if (separator < 0) return ParseBody(line, "?");
        var sender = line[..separator];
        sender = sender[(sender.LastIndexOf(']') + 1)..].Trim();
        int start = separator + 1;
        if (start < line.Length && line[start] == ' ') start++; // the log's separator, not a dragged-link space
        return ParseBody(line[start..], sender.Length == 0 ? "?" : sender);
    }

    internal static IntelSyntax ParseBody(string body, string sender)
    {
        var spans = new List<IntelSpan>();
        bool Free(int start, int end) => spans.All(s => s.Start >= end || s.End <= start);
        void Add(Match m, IntelKind kind, int count = 0, string? name = null)
        {
            if (Free(m.Index, m.Index + m.Length)) spans.Add(new(m.Index, m.Length, kind, Name: name, Count: count));
        }
        foreach (Match match in Urls.Matches(body))
        {
            int length = match.Length;
            while (length > 0)
            {
                char last = body[match.Index + length - 1];
                if (last is '.' or ',' or '!' or ';' ||
                    (last == ')' && match.Value[..length].Count(c => c == ')') > match.Value[..length].Count(c => c == '(')))
                    length--;
                else break;
            }
            if (length > 0 && Uri.TryCreate(body.Substring(match.Index, length), UriKind.Absolute, out _))
                spans.Add(new(match.Index, length, IntelKind.Url));
        }
        // An unstructured kill line cannot identify a specific loss. Match the complete pilot only.
        var kill = KillLine.Match(body);
        if (kill.Success)
        {
            var pilot = kill.Groups["pilot"];
            IReadOnlyList<IntelSpan> candidates = Free(pilot.Index, pilot.Index + pilot.Length)
                ? [new(pilot.Index, pilot.Length, IntelKind.Pilot, Name: NormalizeName(pilot.Value))] : [];
            return new(body, sender, null, spans, candidates, false, false, 0, "");
        }

        foreach (Match m in Speed.Matches(body)) Add(m, IntelKind.Speed);
        foreach (Match m in Extra.Matches(body))
            if (int.TryParse(m.Groups["count"].Value, out int count)) Add(m, IntelKind.Count, count);
        var words = Words.Matches(body).Cast<Match>().ToArray();
        var mentions = new List<(Match Word, UniverseSystem System, Match Gate)>();
        var shortNames = new List<(Match Word, UniverseSystem[] Matches, Match Gate)>();
        foreach (var word in words)
        {
            if (!Free(word.Index, word.Index + word.Length)) continue;
            var gate = GateAfter.Match(body[(word.Index + word.Length)..]);
            if (UniverseData.SystemsByName.TryGetValue(word.Value, out var exact))
                mentions.Add((word, exact, gate));
            else if (CodePrefix.IsMatch(word.Value) || (gate.Success && word.Length >= 3 && word.Value.All(char.IsLetterOrDigit)))
            {
                var matches = CodePrefixes.Value[word.Value].ToArray();
                if (matches.Length > 0 || gate.Success) shortNames.Add((word, matches, gate));
            }
        }
        var primary = mentions.FirstOrDefault(m => !m.Gate.Success).System;
        if (primary is null)
        {
            var shortPrimary = shortNames.FirstOrDefault(m => !m.Gate.Success && m.Matches.Length == 1);
            if (shortPrimary.Word is not null) primary = shortPrimary.Matches[0];
        }
        foreach (var (word, matches, gate) in shortNames)
        {
            var viable = gate.Success && primary is not null
                ? matches.Where(s => primary.Gates.Any(g => UniverseData.Gates.TryGetValue(g, out int to) && to == s.Id)).ToArray()
                : matches;
            // A unique named destination can be a reference to a remote gate. Do not infer
            // adjacency or a second reported location from the fact it was mentioned.
            if (gate.Success && viable.Length == 0 && matches.Length == 1) viable = matches;
            if (viable.Length == 1) mentions.Add((word, viable[0], gate));
            else spans.Add(new(word.Index, word.Length, IntelKind.Status)); // unresolved gate shorthand is never a pilot
        }
        foreach (var (word, system, gate) in mentions)
        {
            // The following "gate" belongs to the destination; only the system text is clickable.
            spans.Add(new(word.Index, word.Length, gate.Success ? IntelKind.Gate : IntelKind.System,
                system.Id, system.Name));
            if (gate.Success)
                spans.Add(new(word.Index + word.Length, gate.Length, IntelKind.Status));
        }
        foreach (Match m in Status.Matches(body))
        {
            var text = m.Value.ToLowerInvariant();
            var kind = text is "clr" or "clear" || text.StartsWith("all", StringComparison.Ordinal) ? IntelKind.Clear
                : text.StartsWith("bubble", StringComparison.Ordinal) ? IntelKind.Bubble : IntelKind.Status;
            Add(m, kind, name: kind == IntelKind.Status ? m.Value : null);
        }

        var candidatesForLookup = new List<IntelSpan>();
        for (int i = 0; i < words.Length; i++)
        {
            Match first = words[i];
            if (!Free(first.Index, first.Index + first.Length)) continue;
            var group = Groups(body, words, i).TakeWhile(s => Free(s.Start, s.End)).ToArray();
            foreach (var name in group.Reverse())
            {
                if (!ShipNames.TryGet(name.Name!, out int id, out string english, out string shipGroup)) continue;
                Match multiplier = HullCount.Match(body[..name.Start]);
                int count = multiplier.Success && int.TryParse(multiplier.Groups["count"].Value, out int n) ? Math.Max(n, 1) : 1;
                if (multiplier.Success) Add(multiplier, IntelKind.Count);
                spans.Add(name with { Kind = IntelKind.Ship, Id = id, Name = english, Group = shipGroup, Count = count });
                break;
            }
        }
        // A system plus a single name field (optionally with a parenthesised hull) is
        // a structured sighting. In that field, ESI's exact case is the authority.
        var nameField = body.ToCharArray();
        bool hasSingleSystem = primary is not null && spans.Count(s => s.Kind == IntelKind.System) == 1;
        if (hasSingleSystem)
        {
            foreach (var entity in spans)
            {
                if (entity.Kind == IntelKind.System)
                {
                    Array.Fill(nameField, ' ', entity.Start, entity.Length);
                    if (entity.End < nameField.Length && nameField[entity.End] == '*') nameField[entity.End] = ' ';
                }
                else if (entity.Kind == IntelKind.Ship && entity.Start > 0 && entity.End < body.Length &&
                    body[entity.Start - 1] == '(' && body[entity.End] == ')')
                    Array.Fill(nameField, ' ', entity.Start - 1, entity.Length + 2);
            }
        }
        int fieldStart = 0, fieldEnd = nameField.Length;
        while (fieldStart < fieldEnd && char.IsWhiteSpace(nameField[fieldStart])) fieldStart++;
        while (fieldEnd > fieldStart && char.IsWhiteSpace(nameField[fieldEnd - 1])) fieldEnd--;
        for (int i = 0; i < words.Length; i++)
        {
            foreach (var span in Groups(body, words, i))
            {
                var overlaps = spans.Where(s => s.Start < span.End && s.End > span.Start).ToArray();
                if (overlaps.Any(s => s.Kind != IntelKind.Ship || s.Start < span.Start || s.End > span.End || s.Count > 1 ||
                                      (s.Start == span.Start && s.End == span.End))) continue;
                var parts = span.Name!.Split(' ');
                if (span.Name.Length is < 3 or > 37 || parts.Any(w => StopWords.Contains(w) || w.Contains('.')) ||
                    !span.Name.Any(char.IsLetter)) continue;
                bool structuredName = hasSingleSystem && span.Start == fieldStart && span.End == fieldEnd;
                // A structured sighting accepts exact-case ESI names; unstructured text still needs
                // name-like casing so ordinary lowercase words are not looked up as pilots.
                if (!structuredName && parts.Any(word => word.FirstOrDefault(char.IsLetter) is var letter &&
                    letter != '\0' && char.IsLower(letter))) continue;
                // "2x" is report syntax even if that exact character name exists.
                if (parts.Any(w => Regex.IsMatch(w, @"^\d+[xX]$"))) continue;
                candidatesForLookup.Add(span);
            }
        }

        var ordered = spans.OrderBy(s => s.Start).ToArray();
        var statusText = string.Join(" \u00b7 ", ordered.Select(s => s.Kind switch
        {
            IntelKind.Gate => s.Name + " Gate",
            IntelKind.Bubble => "bubble",
            _ => null
        }).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase));
        var withoutSystems = body.ToCharArray();
        foreach (var span in ordered.Where(s => s.Kind == IntelKind.System))
            Array.Fill(withoutSystems, ' ', span.Start, span.Length);
        bool clear = Regex.IsMatch(new string(withoutSystems).Trim(' ', '\t', '*', ':', ','),
            @"^(?:clr|clear|all\s+clear)[\s.!]*$", IgnoreCase);
        return new(body, sender, primary, ordered, candidatesForLookup, clear, body.TrimEnd().EndsWith('?'),
            ordered.Where(s => s.Kind == IntelKind.Count).Select(s => s.Count).FirstOrDefault(n => n > 0), statusText);
    }

    private static string NormalizeName(string value) => Regex.Replace(value.Trim(), @"\s+", " ");

    private static IEnumerable<IntelSpan> Groups(string body, Match[] words, int start)
    {
        for (int end = start; end < words.Length && end < start + 4; end++)
        {
            if (end > start)
            {
                int gapStart = words[end - 1].Index + words[end - 1].Length;
                // Extra spaces around dragged entities are a boundary, not proof of identity.
                if (words[end].Index - gapStart != 1 || body[gapStart] != ' ') yield break;
            }
            int first = words[start].Index;
            int length = words[end].Index + words[end].Length - first;
            yield return new(first, length, IntelKind.Pilot, Name: NormalizeName(body.Substring(first, length)));
        }
    }

    internal static IReadOnlyList<IntelSpan> Resolve(IntelSyntax syntax, Func<string, int> getPilot)
    {
        var spans = syntax.Spans.ToList();
        foreach (var candidate in syntax.PilotCandidates.OrderByDescending(s => s.Length).ThenBy(s => s.Start))
        {
            var overlaps = spans.Where(s => s.Start < candidate.End && s.End > candidate.Start).ToArray();
            if (overlaps.Any(s => s.Kind != IntelKind.Ship)) continue;
            int id = getPilot(candidate.Name!);
            if (id <= 0) continue;
            foreach (var overlap in overlaps) spans.Remove(overlap);
            spans.Add(candidate with { Id = id });
        }
        return spans.OrderBy(s => s.Start).ToArray();
    }
}

