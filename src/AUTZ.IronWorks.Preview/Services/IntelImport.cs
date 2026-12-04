// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using System.Text.RegularExpressions;
using Hisa.Core.Models;

namespace AUTZ.IronWorks.Preview.Services;

/// <summary>
/// Reads pasted alliance lists for the Intel map: Ansiblex bridges and sov upgrades.
/// Saved form: bridges "A - B", upgrades "SYSTEM &lt;- Name 3, Name 2".
/// </summary>
internal static class IntelImport
{
    public sealed record BridgeResult(List<string> Bridges, int Skipped);
    public sealed record SovResult(List<string> Lines, int Skipped);

    private static readonly Regex MoonSuffix = new(@"@\s*\d+\s*-\s*\d+", RegexOptions.Compiled);
    private static readonly Regex Splitter = new(@"[\s,;|»«→←↔⟷<>]+|-{2,}>?", RegexOptions.Compiled);
    private static readonly Regex OfflineWord = new(@"\boffline\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex UpgradeTier = new(@"^(.*?)\s+(?:T(?:ier\s*)?)?([1-3])$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex SovArrow = new(@"<-|\u2190|&lt;-", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static Dictionary<int, string>? _regionBySystem;

    private static bool TryCanonical(string token, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out UniverseSystem? system) =>
        UniverseData.SystemsByName.TryGetValue(token.Trim(), out system);

    /// <summary>Region name for a system, or "" when unknown.</summary>
    public static string RegionOf(int systemId)
    {
        _regionBySystem ??= UniverseData.Regions
            .SelectMany(r => r.Systems.Select(s => (s, r.Name)))
            .GroupBy(x => x.s).ToDictionary(g => g.Key, g => g.First().Name);
        return _regionBySystem.TryGetValue(systemId, out var name) ? name : "";
    }

    /// <summary>Bridge list from a copied page or in-game names. Offline rows are skipped. A→B and B→A count once.</summary>
    public static BridgeResult ParseBridges(string text)
    {
        var seen = new HashSet<(int, int)>();
        var bridges = new List<string>();
        int skipped = 0;
        foreach (string raw in (text ?? "").Split('\n'))
        {
            string line = MoonSuffix.Replace(raw, " ");
            if (line.Trim().Length == 0) continue;
            var found = new List<UniverseSystem>();
            foreach (string token in Splitter.Split(line))
            {
                if (token.Length < 3 || !TryCanonical(token, out var system)) continue;
                int id = system.Id;
                if (found.All(f => f.Id != id)) found.Add(system);
                if (found.Count == 2) break;
            }
            if (found.Count == 0) continue;                 // headers and other text
            if (found.Count < 2 || OfflineWord.IsMatch(line)) { skipped++; continue; }
            var key = found[0].Id < found[1].Id ? (found[0].Id, found[1].Id) : (found[1].Id, found[0].Id);
            if (seen.Add(key)) bridges.Add(found[0].Name + " - " + found[1].Name);
        }
        return new BridgeResult(bridges, skipped);
    }

    /// <summary>Upgrade list lines like "WU-FHQ &lt;- Major Threat Detection Array 3, Minor Threat Detection Array 3".</summary>
    public static SovResult ParseSov(string text)
    {
        var bySystem = new Dictionary<int, (string Name, List<string> Ups)>();
        int skipped = 0;
        foreach (string raw in (text ?? "").Split('\n'))
        {
            var arrow = SovArrow.Match(raw);
            if (!arrow.Success) continue;
            string left = raw[..arrow.Index].Trim();
            left = left.Length == 0 ? left : left.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Last();
            if (!TryCanonical(left, out var system)) { skipped++; continue; }
            var ups = raw[(arrow.Index + arrow.Length)..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(u => u.Length > 0).ToList();
            if (ups.Count == 0) { skipped++; continue; }
            if (!bySystem.TryGetValue(system.Id, out var entry)) bySystem[system.Id] = entry = (system.Name, new List<string>());
            foreach (string u in ups)
            {
                string normalized = UpgradeTier.Replace(Regex.Replace(u, @"\s+", " "), "$1 $2");
                if (!entry.Ups.Contains(normalized, StringComparer.OrdinalIgnoreCase)) entry.Ups.Add(normalized);
            }
        }
        var lines = bySystem.Values.Select(v => v.Name + " <- " + string.Join(", ", v.Ups)).ToList();
        return new SovResult(lines, skipped);
    }

    /// <summary>Saved bridges as map links (system ids).</summary>
    public static List<MapLink> ToLinks(IEnumerable<string>? bridges)
    {
        var links = new List<MapLink>();
        foreach (string b in bridges ?? Enumerable.Empty<string>())
        {
            int cut = b.IndexOf(" - ", StringComparison.Ordinal);
            if (cut < 0) continue;
            if (TryCanonical(b[..cut], out var a) && TryCanonical(b[(cut + 3)..], out var z))
                links.Add(new MapLink { FromId = a.Id, ToId = z.Id });
        }
        return links;
    }

    /// <summary>Saved upgrade lines as map entries, keyed by system id.</summary>
    public static Dictionary<long, IReadOnlyList<SovUpgradeEntry>> ToSov(IEnumerable<string>? lines)
    {
        var map = new Dictionary<long, IReadOnlyList<SovUpgradeEntry>>();
        foreach (string line in lines ?? Enumerable.Empty<string>())
        {
            int arrow = line.IndexOf("<-", StringComparison.Ordinal);
            if (arrow < 0 || !TryCanonical(line[..arrow], out var system)) continue;
            var entries = new List<SovUpgradeEntry>();
            foreach (string u in line[(arrow + 2)..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var m = UpgradeTier.Match(u);
                entries.Add(m.Success
                    ? new SovUpgradeEntry { UpgradeName = m.Groups[1].Value, Tier = int.Parse(m.Groups[2].Value) }
                    : new SovUpgradeEntry { UpgradeName = u, Tier = 0 });
            }
            if (entries.Count > 0) map[system.Id] = entries;
        }
        return map;
    }
}
