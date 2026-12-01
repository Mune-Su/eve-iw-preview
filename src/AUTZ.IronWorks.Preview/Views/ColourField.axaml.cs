// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using AUTZ.IronWorks.Preview.Core;

namespace AUTZ.IronWorks.Preview.Views;

/// <summary>Hex box + live colour swatch + "Pick…" button (a colour picker flyout) + quick presets.</summary>
public partial class ColourField : UserControl
{
    private static readonly string[] PresetColours =
    {
        "#FFFFFF", "#F97316", "#EF4444", "#22C55E", "#38BDF8",
        "#A78BFA", "#F472B6", "#FACC15", "#9D9DAA", "#000000"
    };

    private string _fallbackHex = "#FFFFFF";

    /// <summary>Raised whenever the text changes.</summary>
    public event Action? HexChanged;

    /// <summary>Colour shown (faded) while the box is empty, i.e. "use the default".</summary>
    public string FallbackHex
    {
        get => _fallbackHex;
        set { _fallbackHex = value; UpdateSwatch(); }
    }

    /// <summary>Shows a ✕ button that clears the box.</summary>
    public bool AllowEmpty
    {
        get => ClearBtn.IsVisible;
        set => ClearBtn.IsVisible = value;
    }

    public string Hex
    {
        get => (HexBox.Text ?? "").Trim();
        set => HexBox.Text = value ?? "";
    }

    /// <summary>Empty counts as valid (it means "use the default").</summary>
    public bool IsValid => Hex.Length == 0 || TryParse(Hex, out _);

    public ColourField()
    {
        InitializeComponent();

        foreach (string hex in PresetColours)
        {
            string chosen = hex;
            TryParse(hex, out var colour);
            var chip = new Border
            {
                Width = 20,
                Height = 20,
                Margin = new Thickness(0, 0, 5, 0),
                CornerRadius = new CornerRadius(0),
                Background = new SolidColorBrush(colour),
                BorderBrush = new SolidColorBrush(Color.FromRgb(111, 111, 125)),
                BorderThickness = new Thickness(1),
                Cursor = new Cursor(StandardCursorType.Hand)
            };
            ToolTip.SetTip(chip, hex);
            chip.PointerReleased += (_, _) => Hex = chosen;
            Presets.Children.Add(chip);
        }

        UpdateSwatch();
    }

    public static bool TryParse(string? text, out Color colour) => Ui.TryColour(text, out colour);

    private void UpdateSwatch()
    {
        if (Swatch is null || HexBox is null) return;

        string text = Hex;
        var grey = new SolidColorBrush(Color.FromRgb(111, 111, 125));

        if (text.Length == 0)
        {
            Swatch.Background = TryParse(_fallbackHex, out var fallback) ? new SolidColorBrush(fallback) : Brushes.Transparent;
            Swatch.Opacity = 0.5;
            Swatch.BorderBrush = grey;
            ToolTip.SetTip(Swatch, "Using the default colour. Click to pick one.");
        }
        else if (TryParse(text, out var colour))
        {
            Swatch.Background = new SolidColorBrush(colour);
            Swatch.Opacity = 1;
            Swatch.BorderBrush = grey;
            ToolTip.SetTip(Swatch, "Click to pick a colour");
        }
        else
        {
            Swatch.Background = Brushes.Transparent;
            Swatch.Opacity = 1;
            Swatch.BorderBrush = Brushes.IndianRed;
            ToolTip.SetTip(Swatch, "Not a valid colour. Use something like #F97316.");
        }
    }

    private void HexBox_TextChanged(object? sender, TextChangedEventArgs e)
    {
        UpdateSwatch();
        HexChanged?.Invoke();
    }

    private void Swatch_Click(object? sender, PointerReleasedEventArgs e) => PickColour(Swatch);

    private void Pick_Click(object? sender, RoutedEventArgs e) => PickColour(PickBtn);

    private void Clear_Click(object? sender, RoutedEventArgs e) => Hex = "";

    /// <summary>A colour picker under the button. The colour is written to the box as you pick.</summary>
    private void PickColour(Control anchor)
    {
        string start = Hex.Length > 0 && TryParse(Hex, out _) ? Hex : _fallbackHex;
        TryParse(start, out var current);

        var view = new ColorView
        {
            Color = Color.FromRgb(current.R, current.G, current.B),
            IsAlphaEnabled = false,
            IsAlphaVisible = false,
            Width = 340
        };
        view.ColorChanged += (_, e) => Hex = $"#{e.NewColor.R:X2}{e.NewColor.G:X2}{e.NewColor.B:X2}";
        var flyout = new Flyout { Content = view, Placement = PlacementMode.BottomEdgeAlignedLeft };
        flyout.ShowAt(anchor);
    }
}
