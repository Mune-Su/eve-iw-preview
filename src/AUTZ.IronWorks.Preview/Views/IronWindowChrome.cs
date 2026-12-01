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
        // no Windows title bar, but keep the resize edges and the shadow
        window.ExtendClientAreaToDecorationsHint = true;
        window.ExtendClientAreaChromeHints = ExtendClientAreaChromeHints.NoChrome;
        window.ExtendClientAreaTitleBarHeightHint = -1;
        window.SystemDecorations = SystemDecorations.Full;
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
            // Clicks on the dropdown or tabs belong to those controls, not to window dragging.
            headerSlot.PointerPressed += (_, e) => e.Handled = true;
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
                IntelWindow => "Intel", NewEdenMapWindow => "Map", _ => null
            };
            if (key is not null) AUTZ.IronWorks.Preview.Services.PopoutLayout.MarkUserClosed(key);
            window.Close();
        });
        DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);
        root.Children.Add(original);
        window.Content = new Border
        {
            BorderBrush = IronTheme.AccentLine,
            BorderThickness = new Thickness(1),
            Child = root
        };
        void Update()
        {
            bool active = window.IsActive;
            line.Background = active ? IronTheme.Accent : Brushes.Transparent;
            name.Foreground = active ? IronTheme.Text : IronTheme.Muted;
        }
        window.Activated += (_, _) => Update();
        window.Deactivated += (_, _) => Update();
        Update();
        AutoHideScrollbars.Attach(window);
    }
}
