// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using System.IO;
using System.Reflection;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace AUTZ.IronWorks.Preview.Core;

/// <summary>The AUTZ IronWorks website palette. The same values live in App.axaml (Brush* resources).</summary>
internal static class IronTheme
{
    public static readonly Color AccentColor = Color.FromRgb(0xF9, 0x73, 0x16);

    /// <summary>A brush from App.axaml, or the fallback when it isn't there.</summary>
    public static IBrush Get(string key, IBrush fallback)
    {
        try
        {
            var app = Application.Current;
            if (app is not null && app.TryGetResource(key, app.ActualThemeVariant, out object? value) && value is IBrush brush) return brush;
        }
        catch { }
        return fallback;
    }

    private static IBrush Solid(byte r, byte g, byte b) => new ImmutableSolidColorBrush(Color.FromRgb(r, g, b));

    public static IBrush Bg => Get("BrushBg", Solid(0x0C, 0x0C, 0x0E));
    public static IBrush Panel => Get("BrushPanel", Solid(0x14, 0x14, 0x17));
    public static IBrush Input => Get("BrushInput", Solid(0x10, 0x10, 0x13));
    public static IBrush Accent => Get("BrushAccent", new ImmutableSolidColorBrush(AccentColor));
    public static IBrush AccentHi => Get("BrushAccentHover", Solid(0xFB, 0x92, 0x3C));
    public static IBrush AccentLine => Get("BrushAccentLine", Solid(0x9A, 0x45, 0x12));
    public static IBrush Card => Get("BrushCard", Brushes.Transparent);
    public static IBrush Text => Get("BrushText", Brushes.White);
    public static IBrush Muted => Get("BrushMuted", Brushes.Gray);
    public static IBrush Dim => Get("BrushDim", Brushes.Gray);
    public static IBrush Line => Get("BrushLine", Brushes.DimGray);
    public static IBrush Hover => Get("BrushHover", Brushes.Transparent);
    public static IBrush Selected => Get("BrushSelected", Brushes.Transparent);
    public static IBrush Success => Get("BrushSuccess", Brushes.LimeGreen);
    public static IBrush Danger => Get("BrushDanger", Brushes.IndianRed);
    public static IBrush Warn => Get("BrushWarn", Brushes.Orange);
    public static IBrush Info => Get("BrushInfo", Brushes.DeepSkyBlue);
    public static IBrush Yellow => Get("BrushYellow", Brushes.Gold);
}

internal static class AppInfo
{
    /// <summary>The name shown inside the app: window titles, the tray, messages and the About page.</summary>
    public const string Name = "EVE-IronWorks-Preview";

    /// <summary>The short public / technical name: the exe file name, the GitHub repository, Discord and Reddit.</summary>
    public const string ShortName = "EVE-IW-Preview";

    public const string Credit = "by AUTZ IronWorks \u00B7 From planets to profit";
    /// <summary>Where the credit line links to.</summary>
    public const string Website = "https://autz-ironworks.vercel.app/#/home";

    /// <summary>The project page on GitHub.</summary>
    public const string GitHub = "https://github.com/Mune-Su/eve-iw-preview";

    /// <summary>Where the credit for the adapted switching code links to.</summary>
    public const string SwitchingCredit = "https://github.com/mrmjstc/eve-maj-preview";

    /// <summary>The licence text (GPL-3.0) on GitHub.</summary>
    public const string License = "https://github.com/Mune-Su/eve-iw-preview/blob/HEAD/LICENSE";

    /// <summary>The Discord invite for suggestions and bug reports (AUTZ IronWorks and EVE-IW-Preview).</summary>
    public const string Discord = "https://discord.com/invite/TseFqVu6GF";

    private static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>Profiles, app.json and the log live here.</summary>
    public static readonly string DataFolder = System.IO.Path.Combine(LocalAppData, Name);

    /// <summary>The folder earlier versions used. Its contents are copied across once on the first start.</summary>
    public static readonly string OldDataFolder = System.IO.Path.Combine(LocalAppData, "AUTZ IronWorks Preview");

    public static string Version
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v is null ? "0.0.0" : $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }
}

