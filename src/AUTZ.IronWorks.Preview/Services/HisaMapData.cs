// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using Hisa.Core.Abstractions;
using Hisa.Core.Models;
using Hisa.Data.Database;
using Hisa.Services;
using Microsoft.Data.Sqlite;

namespace AUTZ.IronWorks.Preview.Services;

/// <summary>
/// HISA's own map data service, reading the SDE and layout databases that ship under Data\.
/// V5.0 and V5.1 use this so the map is HISA's map, not a rebuilt copy of it.
/// </summary>
internal sealed class HisaMapData
{
    public static HisaMapData Instance { get; } = new();

    private HisaMapData()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "Data");
        Service = new MapDataService(
            new SdeSqliteDatabase(ReadOnly(Path.Combine(folder, "eve-hk-sde.db"))),
            new SqliteMapLayoutDataService(ReadOnly(Path.Combine(folder, "solarSystemsStaticData.db"))));
    }

    public IMapDataService Service { get; }

    public static bool DatabasesPresent =>
        File.Exists(Path.Combine(AppContext.BaseDirectory, "Data", "eve-hk-sde.db")) &&
        File.Exists(Path.Combine(AppContext.BaseDirectory, "Data", "solarSystemsStaticData.db"));

    private static string ReadOnly(string path) => new SqliteConnectionStringBuilder
    {
        DataSource = path,
        Mode = SqliteOpenMode.ReadOnly
    }.ToString();

    /// <summary>Copies HISA's graph with the ESI activity counts the Activity toggle asks for, and any imported sov upgrades.</summary>
    public static MapGraph WithActivity(MapGraph graph, IReadOnlyDictionary<int, (int Jumps, int Kills)>? activity,
        IReadOnlyDictionary<long, IReadOnlyList<SovUpgradeEntry>>? sov = null)
    {
        bool hasActivity = activity is not null && activity.Count > 0;
        bool hasSov = sov is not null && sov.Count > 0;
        if (!hasActivity && !hasSov) return graph;

        var nodes = new List<MapNode>(graph.Nodes.Count);
        foreach (var node in graph.Nodes)
        {
            (int Jumps, int Kills) counts = (node.SystemJumps, node.ShipKills);
            bool activityHit = hasActivity && activity!.TryGetValue((int)node.Id, out counts) && (counts.Jumps != 0 || counts.Kills != 0);
            if (!activityHit) counts = (node.SystemJumps, node.ShipKills);
            IReadOnlyList<SovUpgradeEntry>? upgrades = null;
            bool sovHit = hasSov && sov!.TryGetValue(node.Id, out upgrades);
            if (!activityHit && !sovHit)
            {
                nodes.Add(node);
                continue;
            }

            nodes.Add(new MapNode
            {
                Id = node.Id,
                Name = node.Name,
                X = node.X,
                Y = node.Y,
                PositionX = node.PositionX,
                PositionY = node.PositionY,
                PositionZ = node.PositionZ,
                Security = node.Security,
                SunTypeId = node.SunTypeId,
                StarTypeName = node.StarTypeName,
                SpectralClass = node.SpectralClass,
                HasJoveObservatory = node.HasJoveObservatory,
                HasNpcStation = node.HasNpcStation,
                IceFieldCount = node.IceFieldCount,
                PlanetTypeIds = node.PlanetTypeIds,
                RegionId = node.RegionId,
                RegionName = node.RegionName,
                ConstellationId = node.ConstellationId,
                ConstellationName = node.ConstellationName,
                StormEffects = node.StormEffects,
                HubWormholeConnections = node.HubWormholeConnections,
                SovUpgrades = sovHit ? upgrades! : node.SovUpgrades,
                HasActiveIncursion = node.HasActiveIncursion,
                HasPharoluxCynoBeacon = node.HasPharoluxCynoBeacon,
                SystemJumps = counts.Jumps,
                ShipKills = counts.Kills,
                PodKills = node.PodKills,
                NpcKills = node.NpcKills
            });
        }

        return new MapGraph { Nodes = nodes, Links = graph.Links };
    }
}
