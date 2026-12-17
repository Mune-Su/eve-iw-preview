// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using System.IO;
using System.Text.Json;
using AUTZ.IronWorks.Preview.Core;

namespace AUTZ.IronWorks.Preview.Services;

/// <summary>Remembers whether each settings card (the expanders on every Configuration page) was left open or
/// closed, across window and app restarts. App-wide, not per profile: it is a viewing preference, so it lives
/// in its own file and is written the moment a header is clicked - it never goes through the profile save
/// flow and can't trigger the unsaved-changes prompt. Keys are the card's x:Name, so a renamed header or a
/// reworded description doesn't lose the state.</summary>
internal static class SettingsCardState
{
    private static readonly string FilePath = Path.Combine(AppInfo.DataFolder, "settings-cards.json");
    private static readonly Dictionary<string, bool> Cards = Load();

    /// <summary>The remembered state, or null when this card has never been changed (keep the XAML default).</summary>
    public static bool? Get(string key) => Cards.TryGetValue(key, out bool expanded) ? expanded : null;

    public static void Set(string key, bool expanded)
    {
        if (Cards.TryGetValue(key, out bool was) && was == expanded) return;
        Cards[key] = expanded;
        try
        {
            Directory.CreateDirectory(AppInfo.DataFolder);
            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(Cards));
            File.Move(temp, FilePath, true);            // never leave a half-written file behind
        }
        catch { }                                       // a forgotten header is not worth a message
    }

    private static Dictionary<string, bool> Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Dictionary<string, bool>>(File.ReadAllText(FilePath)) ?? new();
        }
        catch { }
        return new();
    }
}
