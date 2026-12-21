// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using AUTZ.IronWorks.Preview.Core;

namespace AUTZ.IronWorks.Preview.Views;

/// <summary>Full-screen rubber-band overlay: drag out the screen area thumbnails should be arranged inside.
/// Returns the rectangle in physical pixels, or null when cancelled (Esc or right-click).</summary>
public sealed class RegionSelectWindow : Window
{
    private const int MinSize = 16;                 // pixels: smaller than this is a misclick, not a region
    private readonly Border _band;
    private readonly TextBlock _hint;
    private PixelPoint _start;
    private bool _dragging;

    public RegionSelectWindow()
    {
        SystemDecorations = SystemDecorations.None;
        ShowInTaskbar = false;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Topmost = true;                             // over the thumbnails, so a click can't switch a client mid-drag
        Background = new SolidColorBrush(Color.FromArgb(110, 0, 0, 0));
        Cursor = new Cursor(StandardCursorType.Cross);

        // cover the whole virtual screen (sizes are DIPs, the position is physical pixels)
        var virtualScreen = Win32Host.VirtualScreen();
        Position = new PixelPoint(virtualScreen.X, virtualScreen.Y);
        double scale = Screens.Primary?.Scaling ?? 1;
        Width = virtualScreen.Width / scale;
        Height = virtualScreen.Height / scale;

        _band = new Border
        {
            IsVisible = false,
            Background = new SolidColorBrush(Color.FromArgb(40, 249, 115, 22)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(230, 249, 115, 22)),
            BorderThickness = new Thickness(2),
            // Explicit Width/Height under the default Stretch alignment gets a centre offset from
            // ArrangeCore, which made the live band drift away from the cursor while dragging.
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top
        };
        _hint = new TextBlock
        {
            Text = "Drag to choose the area thumbnails should fill  —  Esc or right-click to cancel",
            Foreground = Brushes.White,
            FontSize = 15,
            FontWeight = FontWeight.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        Content = new Grid { Children = { _hint, _band } };
    }

    /// <summary>The chosen rectangle in physical pixels, or null if cancelled.</summary>
    public PixelRect? Selected { get; private set; }

    private PixelPoint ScreenPoint(PointerEventArgs e)
    {
        var p = e.GetPosition(this);
        double scale = RenderScaling > 0 ? RenderScaling : 1;
        return new PixelPoint(
            Position.X + (int)Math.Round(p.X * scale),
            Position.Y + (int)Math.Round(p.Y * scale));
    }

    private void DrawBand(PixelPoint a, PixelPoint b)
    {
        int left = Math.Min(a.X, b.X), top = Math.Min(a.Y, b.Y);
        int width = Math.Abs(b.X - a.X), height = Math.Abs(b.Y - a.Y);
        double scale = RenderScaling > 0 ? RenderScaling : 1;
        _band.Margin = new Thickness((left - Position.X) / scale, (top - Position.Y) / scale, 0, 0);
        _band.Width = width / scale;
        _band.Height = height / scale;
        _band.IsVisible = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsRightButtonPressed) { Close(null); return; }
        if (!point.Properties.IsLeftButtonPressed) return;
        _start = ScreenPoint(e);
        _dragging = true;
        _hint.IsVisible = false;
        e.Pointer.Capture(this);
        DrawBand(_start, _start);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragging) DrawBand(_start, ScreenPoint(e));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_dragging) return;
        _dragging = false;
        e.Pointer.Capture(null);

        var end = ScreenPoint(e);
        var rect = new PixelRect(
            Math.Min(_start.X, end.X), Math.Min(_start.Y, end.Y),
            Math.Abs(end.X - _start.X), Math.Abs(end.Y - _start.Y));
        if (rect.Width < MinSize || rect.Height < MinSize)
        {
            _band.IsVisible = false;               // too small: back to the hint, let them try again
            _hint.IsVisible = true;
            return;
        }
        Selected = rect;
        Close(rect);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape) { e.Handled = true; Close(null); }
    }
}
