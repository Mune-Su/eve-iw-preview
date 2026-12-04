// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using System.Reflection;
using System.Text.Json;
using Hisa.Core.Models;

namespace AUTZ.IronWorks.Preview.Services;

/// <summary>The app's original offline ESI snapshot, placed by HISA's layout data — the one map.</summary>
internal sealed record UniverseSystem(int Id, string Name, double X, double Z, double Security, int[] Gates, int? ConstellationId = null);
internal sealed record UniverseConstellation(int Id, string Name, double X, double Z, int[] Systems);
internal sealed record UniverseRegion(int Id, string Name, int[] Systems, double X, double Z);

/// <summary>One bundled map dataset, parsed from an embedded JSON snapshot.</summary>
internal sealed class UniverseSnapshot
{
    public Dictionary<int, UniverseSystem> SystemsById { get; } = new();
    public Dictionary<string, UniverseSystem> SystemsByName { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<int, UniverseConstellation> ConstellationsById { get; } = new();
    public List<UniverseRegion> Regions { get; } = new();
    public Dictionary<int, int> Gates { get; } = new();
}

/// <summary>The bundled New Eden snapshot shipped inside the app, so opening the map never pulls fresh data.</summary>
internal static class UniverseData
{
    private const string IronWorksResource = "IWUniverse.json";

    private static readonly Lazy<UniverseSnapshot> SnapshotLazy = new(() => Load(IronWorksResource));

    public static UniverseSnapshot Snapshot => SnapshotLazy.Value;

    // The Intel scanner and the map window share the same snapshot.
    public static IReadOnlyDictionary<int, UniverseSystem> SystemsById => Snapshot.SystemsById;
    public static IReadOnlyDictionary<string, UniverseSystem> SystemsByName => Snapshot.SystemsByName;
    public static IReadOnlyList<UniverseRegion> Regions => Snapshot.Regions;
    public static IReadOnlyDictionary<int, int> Gates => Snapshot.Gates;
    public static bool Available => Snapshot.Regions.Count > 0;

    private static UniverseSnapshot Load(string resourceName)
    {
        var data = new UniverseSnapshot();
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName);
            if (stream is null)
            {
                Log.Debug("MAP", "bundled universe resource missing: " + resourceName);
                return data;
            }
            using var document = JsonDocument.Parse(stream);
            var root = document.RootElement;

            var constellations = new Dictionary<int, (string Name, double X, double Z, int[] Systems)>();
            var systemConstellations = new Dictionary<int, int>();
            if (root.TryGetProperty("constellations", out var constellationRows))
                foreach (var row in constellationRows.EnumerateArray())
                {
                    int id = row.TryGetProperty("id", out var idElement) ? idElement.GetInt32() : 0;
                    string name = row.TryGetProperty("name", out var nameElement) ? nameElement.GetString() ?? "" : "";
                    double x = 0, z = 0;
                    if (row.TryGetProperty("x", out var xElement)) x = xElement.GetDouble();
                    if (row.TryGetProperty("z", out var zElement)) z = zElement.GetDouble();
                    int[] systems = row.TryGetProperty("systems", out var systemsElement)
                        ? systemsElement.EnumerateArray().Select(x => x.GetInt32()).ToArray()
                        : Array.Empty<int>();
                    if (id == 0) continue;
                    constellations[id] = (name, x, z, systems);
                    data.ConstellationsById[id] = new UniverseConstellation(id, name, x, z, systems);
                    foreach (int systemId in systems) systemConstellations[systemId] = id;
                }

            if (root.TryGetProperty("regions", out var regionRows))
                foreach (var row in regionRows.EnumerateArray())
                {
                    int id = row.TryGetProperty("id", out var idElement) ? idElement.GetInt32() : 0;
                    string name = row.TryGetProperty("name", out var nameElement) ? nameElement.GetString() ?? "" : "";
                    int[] links = row.TryGetProperty("constellations", out var linksElement)
                        ? linksElement.EnumerateArray().Select(x => x.GetInt32()).ToArray()
                        : Array.Empty<int>();
                    var parts = links.Where(constellations.ContainsKey).Select(x => constellations[x]).ToArray();
                    if (id == 0 || parts.Length == 0) continue;
                    data.Regions.Add(new UniverseRegion(id, name,
                        parts.SelectMany(x => x.Systems).Distinct().ToArray(),
                        parts.Average(x => x.X), parts.Average(x => x.Z)));
                }

            if (root.TryGetProperty("systems", out var systemRows))
                foreach (var row in systemRows.EnumerateArray())
                {
                    int id = row.TryGetProperty("id", out var idElement) ? idElement.GetInt32() : 0;
                    string name = row.TryGetProperty("name", out var nameElement) ? nameElement.GetString() ?? "" : "";
                    if (id == 0 || name.Length == 0) continue;
                    double x = 0, z = 0, security = 0;
                    if (row.TryGetProperty("x", out var xElement)) x = xElement.GetDouble();
                    if (row.TryGetProperty("z", out var zElement)) z = zElement.GetDouble();
                    if (row.TryGetProperty("security", out var securityElement)) security = securityElement.GetDouble();
                    int[] gates = row.TryGetProperty("gates", out var gatesElement)
                        ? gatesElement.EnumerateArray().Select(x => x.GetInt32()).ToArray()
                        : Array.Empty<int>();
                    var system = new UniverseSystem(id, name, x, z, security, gates,
                        systemConstellations.TryGetValue(id, out int constellationId) ? constellationId : null);
                    data.SystemsById[id] = system;
                    data.SystemsByName[name] = system;
                }

            if (root.TryGetProperty("stargates", out var gateRows))
                foreach (var pair in gateRows.EnumerateObject())
                    if (int.TryParse(pair.Name, out int gateId) && pair.Value.ValueKind == JsonValueKind.Number)
                        data.Gates[gateId] = pair.Value.GetInt32();
        }
        catch (Exception ex)
        {
            Log.Debug("MAP", "bundled universe snapshot unavailable (" + resourceName + "): " + ex.GetType().Name);
        }
        return data;
    }
}
