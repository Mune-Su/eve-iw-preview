// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using System.Reflection;
using System.Text.Json;

namespace AUTZ.IronWorks.Preview.Services;

/// <summary>Offline ship names: every hull in English plus a name index in the seven other ESI
/// languages, so an intel line written in any of them shows its English hull name.
/// Regenerated with <c>dotnet run --project tools/shipnames</c> when CCP adds ships.</summary>
internal static class ShipNames
{
    private static readonly object Gate = new();
    private static Dictionary<string, int>? _names;                                  // any-language name -> type id
    private static Dictionary<int, (string English, string Group)>? _hulls;          // type id -> English name + group
    private static bool _tried;

    private static void Load()
    {
        if (_tried) return;
        lock (Gate)
        {
            if (_tried) return;
            _tried = true;
            try
            {
                using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("IWShipNames.json");
                if (stream is null) return;
                using var doc = JsonDocument.Parse(stream);
                var groups = new List<string>();
                if (doc.RootElement.TryGetProperty("groups", out var groupRows))
                    foreach (var group in groupRows.EnumerateArray()) groups.Add(group.GetString() ?? "");
                var hulls = new Dictionary<int, (string English, string Group)>();
                if (doc.RootElement.TryGetProperty("types", out var typeRows))
                    foreach (var row in typeRows.EnumerateObject())
                    {
                        if (row.Value.ValueKind != JsonValueKind.Array || row.Value.GetArrayLength() < 2) continue;
                        if (!int.TryParse(row.Name, out int id)) continue;
                        string english = row.Value[0].GetString() ?? "";
                        int groupIndex = row.Value[1].GetInt32();
                        if (english.Length > 0)
                            hulls[id] = (english, groupIndex >= 0 && groupIndex < groups.Count ? groups[groupIndex] : "");
                    }
                var names = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                if (doc.RootElement.TryGetProperty("names", out var nameRows))
                    foreach (var row in nameRows.EnumerateObject())
                        if (row.Value.ValueKind == JsonValueKind.Number && hulls.ContainsKey(row.Value.GetInt32()) &&
                            !names.ContainsKey(row.Name))
                            names[row.Name] = row.Value.GetInt32();
                _names = names;
                _hulls = hulls;
            }
            catch (Exception ex) { Log.Debug("SHIPS", "ship name table load failed: " + ex.GetType().Name); }
        }
    }

    /// <summary>Maps one token from an intel line (any of the eight ESI languages) to its hull,
    /// returning the English display name and the group the bracket icon is chosen from.</summary>
    internal static bool TryGet(string token, out int typeId, out string englishName, out string groupName)
    {
        typeId = 0;
        englishName = "";
        groupName = "";
        if (string.IsNullOrWhiteSpace(token)) return false;
        Load();
        if (_names is null || _hulls is null || !_names.TryGetValue(token.Trim(), out typeId)) return false;
        if (!_hulls.TryGetValue(typeId, out var hull) || hull.English.Length == 0) return false;
        englishName = hull.English;
        groupName = hull.Group;
        return true;
    }

    /// <summary>The English name for a hull id, or null when the table has no entry.</summary>
    internal static string? EnglishName(int typeId)
    {
        Load();
        return _hulls is not null && _hulls.TryGetValue(typeId, out var hull) ? hull.English : null;
    }
}
