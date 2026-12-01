// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace AUTZ.IronWorks.Preview.Core;

/// <summary>Small colour helpers shared by the manager and the overlay windows.</summary>
internal static class Ui
{
    /// <summary>Check box text you can select and copy. Only the box itself ticks.</summary>
    public static SelectableTextBlock SelectableLabel(string text)
    {
        var label = new SelectableTextBlock { Text = text, HorizontalAlignment = HorizontalAlignment.Left };
        label.Classes.Add("selectableText");
        return label;
    }

    public static bool TryColour(string? text, out Color colour)
    {
        colour = Colors.White;
        if (string.IsNullOrWhiteSpace(text)) return false;
        try
        {
            if (Color.TryParse(text.Trim(), out var parsed))
            {
                colour = parsed;
                return true;
            }
        }
        catch { }
        return false;
    }

    /// <summary>First valid colour out of hex / fallbackHex, otherwise the ultimate fallback.</summary>
    public static IBrush BrushFrom(string? hex, string? fallbackHex, IBrush ultimate)
    {
        foreach (string? candidate in new[] { hex, fallbackHex })
        {
            if (TryColour(candidate, out var colour)) return new ImmutableSolidColorBrush(colour);
        }
        return ultimate;
    }

    /// <summary>A colour with its transparency set from a 0-100 percent (100 = solid).</summary>
    public static IBrush BrushWithOpacity(string? hex, int percent, IBrush ultimate)
    {
        if (!TryColour(hex, out var colour)) return ultimate;
        byte alpha = (byte)Math.Clamp((int)Math.Round(percent * 255 / 100.0), 0, 255);
        return new ImmutableSolidColorBrush(Color.FromArgb(alpha, colour.R, colour.G, colour.B));
    }

    /// <summary>The inline runs of a text block, created on first use.</summary>
    public static InlineCollection Lines(this TextBlock block) => block.Inlines ??= new InlineCollection();

    /// <summary>Adds a style class (App.axaml) to a control and returns it, for one-line construction.</summary>
    public static T Cls<T>(this T control, params string[] classes) where T : Avalonia.StyledElement
    {
        foreach (string c in classes) control.Classes.Add(c);
        return control;
    }
}
