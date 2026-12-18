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

/// <summary>The popup behind the EVE UI page's Copy button: what to copy (character settings and/or account
/// settings), with the file counts each choice would overwrite. Apply stays disabled until at least one box is
/// ticked; Close always works and copies nothing.</summary>
internal sealed class EveCopyWindow : Window
{
    public bool CopyCharacter { get; private set; }
    public bool CopyAccount { get; private set; }

    private EveCopyWindow(string sourceLabel, int characterFiles, int accountFiles, bool accountAvailable, string note)
    {
        Title = "Copy settings";
        Width = 470;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        Topmost = true;
        Background = IronTheme.Bg;
        Foreground = IronTheme.Text;
        FontSize = 13;

        var root = new StackPanel();
        root.Children.Add(new Border { Height = 3, Background = IronTheme.Accent });

        var body = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
        body.Children.Add(new TextBlock
        {
            Text = "COPY SETTINGS",
            FontWeight = FontWeight.Bold,
            FontSize = 12,
            Foreground = IronTheme.Accent,
            Margin = new Thickness(0, 0, 0, 10)
        });
        body.Children.Add(new SelectableTextBlock
        {
            Text = $"Copying the settings of {sourceLabel}. Tick what to copy:",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        });

        var characterBox = new CheckBox
        {
            Content = new SelectableTextBlock
            {
                Text = $"Character settings (core_char) - overwrites {characterFiles} file(s)",
                HorizontalAlignment = HorizontalAlignment.Left
            },
            Margin = new Thickness(0, 0, 0, 8)
        };
        var accountBox = new CheckBox
        {
            Content = new SelectableTextBlock
            {
                Text = accountAvailable
                    ? $"Account settings (core_user) - overwrites {accountFiles} file(s)"
                    : "Account settings (core_user) - not available (see below)",
                HorizontalAlignment = HorizontalAlignment.Left
            },
            IsEnabled = accountAvailable,
            IsChecked = false,
            Margin = new Thickness(0, 0, 0, 8)
        };
        body.Children.Add(characterBox);
        body.Children.Add(accountBox);

        if (note.Length > 0)
            body.Children.Add(new SelectableTextBlock
            {
                Text = note,
                TextWrapping = TextWrapping.Wrap,
                Foreground = IronTheme.Muted,
                Margin = new Thickness(0, 4, 0, 0)
            });

        var apply = new Button
        {
            Content = "Apply",
            MinWidth = 92,
            IsDefault = true,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };
        apply.Classes.Add("primary");
        apply.IsEnabled = false;                       // nothing ticked yet: only Close does anything
        var close = new Button
        {
            Content = "Close",
            MinWidth = 92,
            IsCancel = true,
            HorizontalContentAlignment = HorizontalAlignment.Center
        };

        void Update()
        {
            apply.IsEnabled = characterBox.IsChecked == true || accountBox.IsChecked == true;
        }
        characterBox.PropertyChanged += (_, e) => { if (e.Property == CheckBox.IsCheckedProperty) Update(); };
        accountBox.PropertyChanged += (_, e) => { if (e.Property == CheckBox.IsCheckedProperty) Update(); };

        apply.Click += (_, _) =>
        {
            CopyCharacter = characterBox.IsChecked == true;
            CopyAccount = accountBox.IsChecked == true;
            Close();
        };
        close.Click += (_, _) => Close();

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 20, 0, 0)
        };
        row.Children.Add(apply);
        row.Children.Add(close);
        body.Children.Add(row);

        root.Children.Add(body);
        Content = root;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    /// <summary>Shows the popup and returns what was ticked (Apply), or null when it was closed without copying.</summary>
    public static async Task<(bool Character, bool Account)?> AskAsync(Window? owner, string sourceLabel,
        int characterFiles, int accountFiles, bool accountAvailable, string note)
    {
        var window = new EveCopyWindow(sourceLabel, characterFiles, accountFiles, accountAvailable, note);
        await Dialogs.ShowModalAsync(window, owner);
        if (!window.CopyCharacter && !window.CopyAccount) return null;
        return (window.CopyCharacter, window.CopyAccount);
    }
}
