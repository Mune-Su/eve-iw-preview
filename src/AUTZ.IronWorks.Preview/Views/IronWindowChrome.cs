// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.VisualTree;
using AUTZ.IronWorks.Preview.Core;
namespace AUTZ.IronWorks.Preview.Views;
/// <summary>The thin IronWorks title bar: name on the left, an optional slot (dropdown / tabs), then − □ ×. Native resize borders stay.</summary>
internal static class IronWindowChrome
{
    public static void Attach(Window window, string title, Control? headerSlot = null)
    {
        // No Windows frame at all, so nothing covers the orange outline and the active top line (with an extended
        // client area Windows kept drawing its own frame over them). The edges below do the resizing instead.
        window.SystemDecorations = SystemDecorations.None;
        window.Background = IronTheme.Bg;
        var original = window.Content as Control;
        if (original is null) return;
        window.Content = null;
        var root = new DockPanel();
        var line = new Border { Height = 2, Background = Brushes.Transparent };
        DockPanel.SetDock(line, Dock.Top); root.Children.Add(line);
        var header = new Grid { Height = 27, Background = IronTheme.Bg };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        foreach (var _ in new int[3]) header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        var titleArea = new DockPanel { Margin = new Thickness(9, 0, 6, 0) };
        var name = new TextBlock { Text = title, FontSize = 11.5, FontWeight = FontWeight.SemiBold,
            Foreground = IronTheme.Text, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 9, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        DockPanel.SetDock(name, Dock.Left); titleArea.Children.Add(name);
        if (headerSlot is not null)
        {
            // Clicks on the dropdown, the text box or a button belong to those controls; empty space still drags the window.
            headerSlot.PointerPressed += (_, e) =>
            {
                var source = e.Source as Visual;
                if (source?.FindAncestorOfType<Button>(true) is not null || source?.FindAncestorOfType<ComboBox>(true) is not null
                    || source?.FindAncestorOfType<TextBox>(true) is not null) e.Handled = true;
            };
            titleArea.Children.Add(headerSlot);
        }
        header.Children.Add(titleArea);
        header.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(header).Properties.IsLeftButtonPressed) return;
            var source = e.Source as Visual;
            if (source?.FindAncestorOfType<Button>(true) is not null || source?.FindAncestorOfType<ComboBox>(true) is not null) return;
            if (e.ClickCount == 2 && window.CanResize)
                window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            else window.BeginMoveDrag(e);
        };
        Button Add(string text, int col, Action action)
        {
            var button = new Button { Content = text, FontSize = 12, Padding = new Thickness(0),
                BorderThickness = new Thickness(0), Background = Brushes.Transparent,
                Foreground = IronTheme.Muted, Focusable = false,
                HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
            button.Click += (_, _) => action(); Grid.SetColumn(button, col); header.Children.Add(button);
            return button;
        }
        Add("−", 1, () => window.WindowState = WindowState.Minimized);
        var maximize = Add("□", 2, () => window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized);
        if (!window.CanResize) maximize.IsVisible = false;
        Add("×", 3, () =>
        {
            string? key = window switch
            {
                PingsWindow => "Pings", JabberChatWindow => "Chat", SettingsWindow => "Settings",
                IntelWindow => "Intel", NewEdenMapWindow => "Map", MemoryWindow => "Memory", _ => null
            };
            if (key is not null) AUTZ.IronWorks.Preview.Services.PopoutLayout.MarkUserClosed(key);
            window.Close();
        });
        DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);
        root.Children.Add(original);
        var frame = new Border
        {
            BorderBrush = IronTheme.AccentLine,
            BorderThickness = new Thickness(1),
            Child = root
        };
        var host = new Panel();
        host.Children.Add(frame);
        if (window.CanResize) AddResizeEdges(window, host);
        window.Content = host;
        void Update()
        {
            bool active = window.IsActive;
            line.Background = active ? IronTheme.Accent : Brushes.Transparent;
            name.Foreground = active ? IronTheme.Text : IronTheme.Muted;
        }
        // Avalonia raises Activated BEFORE it sets IsActive = true, so reading IsActive inside Activated gave false and the
        // top line never lit up. Follow the IsActive property itself instead (it changes after the event), and look once more when shown.
        window.PropertyChanged += (_, e) => { if (e.Property.Name == nameof(Window.IsActive)) Update(); };
        window.Activated += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(Update);
        window.Opened += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(Update);
        Update();
        AutoHideScrollbars.Attach(window);
    }

    /// <summary>
    /// Thin invisible strips on every edge and corner that resize the window (only while it isn't maximised).
    /// A window with no Windows frame can't use the system resize (BeginResizeDrag does nothing without a sizing frame),
    /// so the resize is done here: the cursor is read from Windows and the window's size and position are set directly.
    /// </summary>
    private static void AddResizeEdges(Window window, Panel host)
    {
        const double edge = 5, corner = 10;
        void Grip(WindowEdge which, StandardCursorType cursor, HorizontalAlignment h, VerticalAlignment v, double width, double height)
        {
            var grip = new Border
            {
                Background = Brushes.Transparent,                  // transparent, not null, so it takes the mouse
                Cursor = new Cursor(cursor),
                HorizontalAlignment = h,
                VerticalAlignment = v,
                Width = width,
                Height = height,
                ZIndex = 100
            };
            bool dragging = false;
            NativeMethods.POINT startCursor = default;
            PixelPoint startPos = default;
            double startW = 0, startH = 0, scale = 1;               // size in screen pixels
            grip.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed || window.WindowState != WindowState.Normal) return;
                NativeMethods.GetCursorPos(out startCursor);
                scale = window.RenderScaling > 0 ? window.RenderScaling : 1;
                startPos = window.Position;
                startW = window.ClientSize.Width * scale;
                startH = window.ClientSize.Height * scale;
                dragging = true;
                e.Pointer.Capture(grip);
                e.Handled = true;
            };
            grip.PointerMoved += (_, e) =>
            {
                if (!dragging) return;
                if (!e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed) { dragging = false; e.Pointer.Capture(null); return; }
                NativeMethods.GetCursorPos(out var now);
                double dx = now.X - startCursor.X, dy = now.Y - startCursor.Y;
                double minW = Math.Max(window.MinWidth, 200) * scale, minH = Math.Max(window.MinHeight, 120) * scale;
                double maxW = double.IsInfinity(window.MaxWidth) ? double.MaxValue : window.MaxWidth * scale;
                double maxH = double.IsInfinity(window.MaxHeight) ? double.MaxValue : window.MaxHeight * scale;
                bool west = which is WindowEdge.West or WindowEdge.NorthWest or WindowEdge.SouthWest;
                bool east = which is WindowEdge.East or WindowEdge.NorthEast or WindowEdge.SouthEast;
                bool north = which is WindowEdge.North or WindowEdge.NorthWest or WindowEdge.NorthEast;
                bool south = which is WindowEdge.South or WindowEdge.SouthWest or WindowEdge.SouthEast;
                double w = startW, hgt = startH;
                if (east) w = Math.Clamp(startW + dx, minW, maxW);
                if (west) w = Math.Clamp(startW - dx, minW, maxW);
                if (south) hgt = Math.Clamp(startH + dy, minH, maxH);
                if (north) hgt = Math.Clamp(startH - dy, minH, maxH);
                // the left / top edge stays where the right / bottom edge was, so the opposite side doesn't move
                int x = west ? startPos.X + (int)Math.Round(startW - w) : startPos.X;
                int y = north ? startPos.Y + (int)Math.Round(startH - hgt) : startPos.Y;
                window.Width = w / scale;
                window.Height = hgt / scale;
                if (west || north) window.Position = new PixelPoint(x, y);
                e.Handled = true;
            };
            void End() { dragging = false; }
            grip.PointerReleased += (_, e) => { End(); e.Pointer.Capture(null); };
            grip.PointerCaptureLost += (_, _) => End();
            host.Children.Add(grip);
        }
        double fill = double.NaN;
        Grip(WindowEdge.North, StandardCursorType.TopSide, HorizontalAlignment.Stretch, VerticalAlignment.Top, fill, edge);
        Grip(WindowEdge.South, StandardCursorType.BottomSide, HorizontalAlignment.Stretch, VerticalAlignment.Bottom, fill, edge);
        Grip(WindowEdge.West, StandardCursorType.LeftSide, HorizontalAlignment.Left, VerticalAlignment.Stretch, edge, fill);
        Grip(WindowEdge.East, StandardCursorType.RightSide, HorizontalAlignment.Right, VerticalAlignment.Stretch, edge, fill);
        Grip(WindowEdge.NorthWest, StandardCursorType.TopLeftCorner, HorizontalAlignment.Left, VerticalAlignment.Top, corner, corner);
        Grip(WindowEdge.NorthEast, StandardCursorType.TopRightCorner, HorizontalAlignment.Right, VerticalAlignment.Top, corner, corner);
        Grip(WindowEdge.SouthWest, StandardCursorType.BottomLeftCorner, HorizontalAlignment.Left, VerticalAlignment.Bottom, corner, corner);
        Grip(WindowEdge.SouthEast, StandardCursorType.BottomRightCorner, HorizontalAlignment.Right, VerticalAlignment.Bottom, corner, corner);
    }
}
