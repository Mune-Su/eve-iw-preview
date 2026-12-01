// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using AUTZ.IronWorks.Preview.Core;

namespace AUTZ.IronWorks.Preview.Views;

/// <summary>A small badge at the top of the screen ("HOTKEYS PAUSED"). Clicks go straight through it and it never takes focus.</summary>
public sealed class StatusBadgeWindow : Window
{
    private readonly TextBlock _text = new()
    {
        FontSize = 12,
        FontWeight = FontWeight.Bold,
        Foreground = Brushes.White
    };

    public StatusBadgeWindow(string text)
    {
        SystemDecorations = SystemDecorations.None;
        CanResize = false;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        _text.Text = text;
        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(225, 12, 12, 14)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(249, 115, 22)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(12, 5, 12, 5),
            Child = _text
        };
        Opened += (_, _) =>
        {
            Win32Host.AddExStyle(this, NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE);
            PlaceTopCentre();
        };
        SizeChanged += (_, _) => PlaceTopCentre();
    }

    private void PlaceTopCentre()
    {
        // physical pixels: the work area from Windows, the badge's size scaled by this monitor's DPI
        var area = Win32Host.PrimaryMonitor().WorkArea;
        double scale = RenderScaling;
        int width = (int)Math.Round(Bounds.Width * scale);
        Position = new PixelPoint(area.X + (area.Width - width) / 2, area.Y + (int)Math.Round(6 * scale));
    }
}
