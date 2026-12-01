// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using System.Reflection;
using System.Text.Json;
using Hisa.Core.Models;

namespace AUTZ.IronWorks.Preview.Services;

/// <summary>
/// Builds the graphs the HISA map control draws, placed the same way HISA places them (see HISA's MapDataService):
///  - Universe and region overview: CCP's flat 2D map positions (x2D / y2D), HISA's default "SDE planar" mode;
///  - one region: HISA's hand-made region layout when there is one, otherwise the 2D positions.
/// The positions come from HISA's own data (Assets/Universe/hisa-map.json, MIT licence); names, security, gates and
/// constellations come from the app's universe snapshot. Systems with no 2D position (wormholes) are left out, as in HISA.
/// </summary>
internal static class HisaMapAdapter
{
    private const int UuaF4 = 10000004;          // HISA leaves this region off the universe and the overview

    private sealed record Layout(int RegionId, string Name, List<(long NodeId, int SystemId, double X, double Y)> Nodes, List<(long From, long To)> Links);
    private sealed class HisaData
    {
        public Dictionary<int, (double X, double Y)> Planar { get; } = new();
        public Dictionary<int, Layout> Layouts { get; } = new();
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
            foreach (var l in doc.RootElement.GetProperty("layouts").EnumerateArray())
            {
                var nodes = l.GetProperty("nodes").EnumerateArray()
                    .Select(n => (n[0].GetInt64(), n[1].GetInt32(), n[2].GetDouble(), n[3].GetDouble())).ToList();
                var links = l.GetProperty("links").EnumerateArray().Select(k => (k[0].GetInt64(), k[1].GetInt64())).ToList();
                int region = l.GetProperty("region").GetInt32();
                data.Layouts[region] = new Layout(region, l.GetProperty("name").GetString() ?? "", nodes, links);
            }
        }
        catch (Exception ex) { Log.Debug("MAP", "HISA map data couldn't be read: " + ex.GetType().Name); }
        return data;
    }

    /// <summary>Every system with a 2D position (k-space), and every gate between them. Same shape on both axes.</summary>
    public static MapGraph BuildUniverseGraph(UniverseSnapshot universe, IReadOnlyDictionary<int, (int Jumps, int Kills)>? activity)
    {
        var regionOf = RegionLookup(universe);
        var planar = Data.Value.Planar;
        var systems = universe.SystemsById.Values
            .Where(s => planar.ContainsKey(s.Id) && !(regionOf.TryGetValue(s.Id, out var r) && r.Id == UuaF4))
            .ToList();
        var points = systems.Select(s => planar[s.Id]).ToList();
        var placed = Normalize(points, preserveAspect: true, flipY: true);
        var nodes = systems.Select((s, i) => Node(universe, s, regionOf, activity, placed[i])).ToList();
        return new MapGraph { Nodes = nodes, Links = Links(universe, systems.Select(s => s.Id).ToHashSet()) };
    }

    /// <summary>One node per region at the middle of its systems' 2D positions, linked where gates cross between regions.</summary>
    public static MapGraph BuildRegionOverviewGraph(UniverseSnapshot universe)
    {
        var regionOf = RegionLookup(universe);
        var planar = Data.Value.Planar;
        var regions = new List<(UniverseRegion Region, double X, double Y)>();
        foreach (var region in universe.Regions)
        {
            if (region.Id == UuaF4) continue;
            var pts = region.Systems.Where(planar.ContainsKey).Select(id => planar[id]).ToList();
            if (pts.Count == 0) continue;
            regions.Add((region, pts.Average(p => p.X), pts.Average(p => p.Y)));
        }
        var placed = Normalize(regions.Select(r => (r.X, r.Y)).ToList(), preserveAspect: false, flipY: true);
        var nodes = regions.Select((r, i) => new MapNode
        {
            Id = r.Region.Id,
            Name = r.Region.Name,
            X = placed[i].X,
            Y = placed[i].Y,
            RegionId = r.Region.Id,
            RegionName = r.Region.Name
        }).ToList();

        var shown = regions.Select(r => r.Region.Id).ToHashSet();
        var seen = new HashSet<(int, int)>();
        var links = new List<MapLink>();
        foreach (var system in universe.SystemsById.Values)
        {
            if (!regionOf.TryGetValue(system.Id, out var from) || !shown.Contains(from.Id)) continue;
            foreach (int target in Neighbours(universe, system))
            {
                if (!regionOf.TryGetValue(target, out var to) || to.Id == from.Id || !shown.Contains(to.Id)) continue;
                var key = from.Id < to.Id ? (from.Id, to.Id) : (to.Id, from.Id);
                if (seen.Add(key)) links.Add(new MapLink { FromId = key.Item1, ToId = key.Item2 });
            }
        }
        return new MapGraph { Nodes = nodes, Links = links };
    }

    /// <summary>One region: HISA's hand-made layout when it has one, otherwise the region's 2D positions.</summary>
    public static MapGraph BuildRegionGraph(UniverseSnapshot universe, int regionId, IReadOnlyDictionary<int, (int Jumps, int Kills)>? activity)
    {
        var regionOf = RegionLookup(universe);
        if (Data.Value.Layouts.TryGetValue(regionId, out var layout) && layout.Nodes.Count > 0)
            return LayoutGraph(universe, layout, regionOf, activity);

        var region = universe.Regions.FirstOrDefault(r => r.Id == regionId);
        if (region is null) return new MapGraph { Nodes = Array.Empty<MapNode>(), Links = Array.Empty<MapLink>() };
        var planar = Data.Value.Planar;
        var systems = region.Systems.Where(id => universe.SystemsById.ContainsKey(id)).Select(id => universe.SystemsById[id]).ToList();
        // a region with no 2D positions (wormhole space): fall back to its real X / Z
        bool hasPlanar = systems.Any(s => planar.ContainsKey(s.Id));
        if (hasPlanar) systems = systems.Where(s => planar.ContainsKey(s.Id)).ToList();
        var points = systems.Select(s => hasPlanar ? planar[s.Id] : (s.X, s.Z)).ToList();
        var placed = Normalize(points, preserveAspect: false, flipY: true);
        var nodes = systems.Select((s, i) => Node(universe, s, regionOf, activity, placed[i])).ToList();
        return new MapGraph { Nodes = nodes, Links = Links(universe, systems.Select(s => s.Id).ToHashSet()) };
    }

    /// <summary>HISA's layout path: scaled uniformly and centred into 0..1, then the Y axis flipped (FlipGraphYAxis).</summary>
    private static MapGraph LayoutGraph(UniverseSnapshot universe, Layout layout, Dictionary<int, UniverseRegion> regionOf,
        IReadOnlyDictionary<int, (int Jumps, int Kills)>? activity)
    {
        double minX = layout.Nodes.Min(n => n.X), maxX = layout.Nodes.Max(n => n.X);
        double minY = layout.Nodes.Min(n => n.Y), maxY = layout.Nodes.Max(n => n.Y);
        double width = Math.Max(1e-9, maxX - minX), height = Math.Max(1e-9, maxY - minY);
        double scale = Math.Max(width, height), padX = (scale - width) * 0.5, padY = (scale - height) * 0.5;

        var idOf = new Dictionary<long, long>();
        var nodes = new List<MapNode>();
        foreach (var n in layout.Nodes)
        {
            var at = ((n.X - minX + padX) / scale, 1.0 - (n.Y - minY + padY) / scale);
            if (n.SystemId > 0 && universe.SystemsById.TryGetValue(n.SystemId, out var system))
            {
                nodes.Add(Node(universe, system, regionOf, activity, at));
                idOf[n.NodeId] = system.Id;
            }
        }
        var links = new List<MapLink>();
        var seen = new HashSet<(long, long)>();
        foreach (var (from, to) in layout.Links)
        {
            if (!idOf.TryGetValue(from, out long a) || !idOf.TryGetValue(to, out long b)) continue;
            var key = a < b ? (a, b) : (b, a);
            if (seen.Add(key)) links.Add(new MapLink { FromId = key.Item1, ToId = key.Item2 });
        }
        return new MapGraph { Nodes = nodes, Links = links };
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
        IReadOnlyDictionary<int, (int Jumps, int Kills)>? activity, (double X, double Y) at)
    {
        regionOf.TryGetValue(s.Id, out var region);
        UniverseConstellation? constellation = null;
        if (s.ConstellationId is int cid) universe.ConstellationsById.TryGetValue(cid, out constellation);
        (int jumps, int kills) = activity is not null && activity.TryGetValue(s.Id, out var a) ? a : (0, 0);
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
            SystemJumps = jumps,
            ShipKills = kills
        };
    }
}
