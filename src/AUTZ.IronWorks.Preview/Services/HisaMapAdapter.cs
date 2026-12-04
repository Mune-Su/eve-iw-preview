// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using System.Reflection;
using System.Text.Json;
using Hisa.Core.Models;

namespace AUTZ.IronWorks.Preview.Services;

/// <summary>
/// Builds the galaxy graph the HISA map control draws, placed the way HISA places it (see HISA's MapDataService):
/// CCP's flat 2D map positions (x2D / y2D), HISA's default "SDE planar" mode. One continuous map — region detail
/// comes from zooming in, so the hand-made per-region layouts are not used.
/// The positions come from HISA's own data (Assets/Universe/hisa-map.json, MIT licence); names, security, gates and
/// constellations come from the app's universe snapshot. Systems with no 2D position (wormholes) are left out, as in HISA.
/// </summary>
internal static class HisaMapAdapter
{
    private const int UuaF4 = 10000004;          // HISA leaves this region off the universe and the overview

    private sealed class HisaData
    {
        public Dictionary<int, (double X, double Y)> Planar { get; } = new();
    }

    private static readonly Lazy<HisaData> Data = new(Load);

    private static HisaData Load()
    {
        var data = new HisaData();
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("IWHisaMap.json");
            if (stream is null) { Log.Debug("MAP", "HISA map data missing from the app"); return data; }
            using var doc = JsonDocument.Parse(stream);
            foreach (var p in doc.RootElement.GetProperty("planar").EnumerateObject())
                if (int.TryParse(p.Name, out int id)) data.Planar[id] = (p.Value[0].GetDouble(), p.Value[1].GetDouble());
        }
        catch (Exception ex) { Log.Debug("MAP", "HISA map data couldn't be read: " + ex.GetType().Name); }
        return data;
    }

    /// <summary>Every system with a 2D position (k-space), and every gate between them. Same shape on both axes.
    /// <paramref name="sovBySystemId"/> (from IntelImport.ToSov) attaches the pasted sov upgrades to their systems.</summary>
    public static MapGraph BuildUniverseGraph(
        UniverseSnapshot universe,
        IReadOnlyDictionary<long, IReadOnlyList<SovUpgradeEntry>>? sovBySystemId = null)
    {
        var regionOf = RegionLookup(universe);
        var planar = Data.Value.Planar;
        var systems = universe.SystemsById.Values
            .Where(s => planar.ContainsKey(s.Id) && !(regionOf.TryGetValue(s.Id, out var r) && r.Id == UuaF4))
            .ToList();
        var points = systems.Select(s => planar[s.Id]).ToList();
        var placed = Normalize(points, preserveAspect: true, flipY: true);
        var nodes = systems.Select((s, i) => Node(universe, s, regionOf, placed[i], sovBySystemId)).ToList();
        return new MapGraph { Nodes = nodes, Links = Links(universe, systems.Select(s => s.Id).ToHashSet()) };
    }

    /// <summary>HISA's BuildNormalizedGraph: into 0..1, optionally one scale for both axes (centred), north at the top.</summary>
    private static List<(double X, double Y)> Normalize(IReadOnlyList<(double X, double Y)> points, bool preserveAspect, bool flipY)
    {
        var result = new List<(double X, double Y)>(points.Count);
        if (points.Count == 0) return result;
        double minX = points.Min(p => p.X), maxX = points.Max(p => p.X);
        double minY = points.Min(p => p.Y), maxY = points.Max(p => p.Y);
        double width = Math.Max(1e-9, maxX - minX), height = Math.Max(1e-9, maxY - minY);
        double scaleX = preserveAspect ? Math.Max(width, height) : width;
        double scaleY = preserveAspect ? Math.Max(width, height) : height;
        double insetX = preserveAspect ? (scaleX - width) * 0.5 : 0, insetY = preserveAspect ? (scaleY - height) * 0.5 : 0;
        foreach (var (x, y) in points)
        {
            double ny = (y - minY + insetY) / scaleY;
            result.Add(((x - minX + insetX) / scaleX, flipY ? 1.0 - ny : ny));
        }
        return result;
    }

    private static Dictionary<int, UniverseRegion> RegionLookup(UniverseSnapshot universe)
    {
        var map = new Dictionary<int, UniverseRegion>();
        foreach (var region in universe.Regions)
            foreach (int id in region.Systems) map.TryAdd(id, region);
        return map;
    }

    // a system's gates name stargates; the snapshot maps each stargate to the system it leads to
    private static IEnumerable<int> Neighbours(UniverseSnapshot universe, UniverseSystem system)
    {
        foreach (int gate in system.Gates)
            if (universe.Gates.TryGetValue(gate, out int target)) yield return target;
    }

    private static List<MapLink> Links(UniverseSnapshot universe, HashSet<int> include)
    {
        var seen = new HashSet<(int, int)>();
        var links = new List<MapLink>();
        foreach (int id in include)
        {
            foreach (int target in Neighbours(universe, universe.SystemsById[id]))
            {
                if (!include.Contains(target)) continue;
                var key = id < target ? (id, target) : (target, id);
                if (seen.Add(key)) links.Add(new MapLink { FromId = key.Item1, ToId = key.Item2 });
            }
        }
        return links;
    }

    private static MapNode Node(UniverseSnapshot universe, UniverseSystem s, Dictionary<int, UniverseRegion> regionOf,
        (double X, double Y) at, IReadOnlyDictionary<long, IReadOnlyList<SovUpgradeEntry>>? sovBySystemId)
    {
        regionOf.TryGetValue(s.Id, out var region);
        UniverseConstellation? constellation = null;
        if (s.ConstellationId is int cid) universe.ConstellationsById.TryGetValue(cid, out constellation);
        return new MapNode
        {
            Id = s.Id,
            Name = s.Name,
            X = at.X,
            Y = at.Y,
            PositionX = s.X,
            PositionZ = s.Z,
            Security = s.Security,
            RegionId = region?.Id,
            RegionName = region?.Name,
            ConstellationId = s.ConstellationId,
            ConstellationName = constellation?.Name,
            SovUpgrades = sovBySystemId is not null && sovBySystemId.TryGetValue(s.Id, out var upgrades)
                ? upgrades
                : []
        };
    }
}
