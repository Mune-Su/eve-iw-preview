// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using Hisa.Core.Models;

namespace AUTZ.IronWorks.Preview.Services;

/// <summary>
/// Turns the bundled universe snapshot into the graphs the HISA map control draws.
/// EVE's map plane is X / Z with north at +Z; screen Y grows downwards, so Y = -Z.
/// </summary>
internal static class HisaMapAdapter
{
    /// <summary>Every system and every stargate link.</summary>
    public static MapGraph BuildUniverseGraph(UniverseSnapshot universe, IReadOnlyDictionary<int, (int Jumps, int Kills)>? activity)
    {
        var regionOf = RegionLookup(universe);
        var nodes = universe.SystemsById.Values.Select(s => Node(universe, s, regionOf, activity)).ToList();
        return new MapGraph { Nodes = nodes, Links = Links(universe, universe.SystemsById.Keys.ToHashSet()) };
    }

    /// <summary>One region: its systems and the gates between them.</summary>
    public static MapGraph BuildRegionGraph(UniverseSnapshot universe, int regionId, IReadOnlyDictionary<int, (int Jumps, int Kills)>? activity)
    {
        var region = universe.Regions.FirstOrDefault(r => r.Id == regionId);
        if (region is null) return new MapGraph { Nodes = Array.Empty<MapNode>(), Links = Array.Empty<MapLink>() };
        var regionOf = RegionLookup(universe);
        var ids = region.Systems.Where(universe.SystemsById.ContainsKey).ToHashSet();
        var nodes = ids.Select(id => Node(universe, universe.SystemsById[id], regionOf, activity)).ToList();
        return new MapGraph { Nodes = nodes, Links = Links(universe, ids) };
    }

    /// <summary>One node per region at its centre, linked where any gate crosses between two regions.</summary>
    public static MapGraph BuildRegionOverviewGraph(UniverseSnapshot universe)
    {
        var regionOf = RegionLookup(universe);
        var nodes = universe.Regions.Where(r => r.Systems.Length > 0).Select(r => new MapNode
        {
            Id = r.Id,
            Name = r.Name,
            X = r.X,
            Y = -r.Z,
            RegionId = r.Id,
            RegionName = r.Name
        }).ToList();

        var seen = new HashSet<(int, int)>();
        var links = new List<MapLink>();
        foreach (var system in universe.SystemsById.Values)
        {
            if (!regionOf.TryGetValue(system.Id, out var from)) continue;
            foreach (int target in Neighbours(universe, system))
            {
                if (!regionOf.TryGetValue(target, out var to) || to.Id == from.Id) continue;
                var key = from.Id < to.Id ? (from.Id, to.Id) : (to.Id, from.Id);
                if (seen.Add(key)) links.Add(new MapLink { FromId = key.Item1, ToId = key.Item2 });
            }
        }
        return new MapGraph { Nodes = nodes, Links = links };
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
        IReadOnlyDictionary<int, (int Jumps, int Kills)>? activity)
    {
        regionOf.TryGetValue(s.Id, out var region);
        UniverseConstellation? constellation = null;
        if (s.ConstellationId is int cid) universe.ConstellationsById.TryGetValue(cid, out constellation);
        (int jumps, int kills) = activity is not null && activity.TryGetValue(s.Id, out var a) ? a : (0, 0);
        return new MapNode
        {
            Id = s.Id,
            Name = s.Name,
            X = s.X,
            Y = -s.Z,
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
