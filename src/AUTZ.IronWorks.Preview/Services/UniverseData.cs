// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using System.Reflection;
using System.Text.Json;
using Hisa.Core.Models;

namespace AUTZ.IronWorks.Preview.Services;

internal enum MapVersion
{
    V1 = 1,  // the app's original offline ESI snapshot
    V2 = 2,  // DOTLAN-like rendering over the bundled snapshot
    V3 = 3,  // bundled EVE Nexus base-map snapshot
    V4 = 4,  // circuit-neon rendering over the bundled snapshot
    V5_0 = 5,  // HISA default rendering over the bundled snapshot
    V5_1 = 6   // HISA rendering opened in region detail setup
}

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

/// <summary>Universe snapshots shipped inside the app, so opening the map never pulls fresh data.</summary>
internal static class UniverseData
{
    private const string IronWorksResource = "IWUniverse.json";
    private const string NexusResource = "IWNexusUniverse.json";

    private static readonly Dictionary<MapVersion, Lazy<UniverseSnapshot>> Snapshots = new()
    {
        [MapVersion.V1] = new(() => Load(IronWorksResource)),
        [MapVersion.V2] = new(() => Load(IronWorksResource)),
        [MapVersion.V3] = new(() => Load(NexusResource)),
        [MapVersion.V4] = new(() => Load(IronWorksResource)),
        [MapVersion.V5_0] = new(() => Load(IronWorksResource)),
        [MapVersion.V5_1] = new(() => Load(IronWorksResource))
    };

    public static UniverseSnapshot For(MapVersion version) =>
        Snapshots.TryGetValue(version, out var snapshot) ? snapshot.Value : Snapshots[MapVersion.V1].Value;

    // The Intel scanner and older callers use the original IronWorks snapshot.
    public static IReadOnlyDictionary<int, UniverseSystem> SystemsById => For(MapVersion.V1).SystemsById;
    public static IReadOnlyDictionary<string, UniverseSystem> SystemsByName => For(MapVersion.V1).SystemsByName;
    public static IReadOnlyList<UniverseRegion> Regions => For(MapVersion.V1).Regions;
    public static IReadOnlyDictionary<int, int> Gates => For(MapVersion.V1).Gates;
    public static bool Available => For(MapVersion.V1).Regions.Count > 0;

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
