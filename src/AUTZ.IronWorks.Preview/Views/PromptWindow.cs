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

/// <summary>A tiny "type a name" dialog in the app's dark style.</summary>
public sealed class PromptWindow : Window
{
    private readonly TextBox _box = new();
    private bool _ok;

    public string Value { get; private set; } = "";

    private PromptWindow(string title, string label, string initial)
    {
        Title = title;
        Width = 420;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        Topmost = true;
        Background = IronTheme.Bg;
        Foreground = IronTheme.Text;
        FontSize = 13;

        var root = new StackPanel();
        root.Children.Add(new Border { Height = 3, Background = IronTheme.Accent });

        var panel = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
        panel.Children.Add(new TextBlock
        {
            Text = title.ToUpperInvariant(),
            FontWeight = FontWeight.Bold,
            FontSize = 12,
            Foreground = IronTheme.Accent,
            Margin = new Thickness(0, 0, 0, 10)
        });
        panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap });

        _box.Text = initial;
        _box.Margin = new Thickness(0);
        panel.Children.Add(_box);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 20, 0, 0)
        };
        var ok = new Button { Content = "OK", MinWidth = 92, IsDefault = true, Margin = new Thickness(0, 0, 8, 0), HorizontalContentAlignment = HorizontalAlignment.Center };
        ok.Classes.Add("primary");
        ok.Click += (_, _) =>
        {
            Value = (_box.Text ?? "").Trim();
            _ok = true;
            Close();
        };
        var cancel = new Button { Content = "Cancel", MinWidth = 92, IsCancel = true, HorizontalContentAlignment = HorizontalAlignment.Center };
        cancel.Click += (_, _) => Close();
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);

        root.Children.Add(panel);
        Content = root;
        Opened += (_, _) =>
        {
            _box.Focus();
            _box.SelectAll();
        };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    /// <summary>Returns the typed text, or null if cancelled.</summary>
    public static async Task<string?> AskAsync(Window? owner, string title, string label, string initial = "")
    {
        var window = new PromptWindow(title, label, initial);
        await Dialogs.ShowModalAsync(window, owner);
        return window._ok ? window.Value : null;
    }
}
