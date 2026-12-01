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

/// <summary>Small themed message boxes (the first button is the highlighted one).</summary>
public static class Dialogs
{
    /// <summary>Shows a message with the given buttons and returns the index of the one that was clicked (-1 if closed).</summary>
    public static async Task<int> AskAsync(Window? owner, string title, string message, params string[] buttons)
    {
        var window = new DialogWindow(title, message, buttons.Length == 0 ? new[] { "OK" } : buttons);
        await ShowModalAsync(window, owner);
        return window.Choice;
    }

    /// <summary>A message with an OK button. Await it when the next step must wait for the user.</summary>
    public static Task InfoAsync(Window? owner, string message, string title = AppInfo.Name) =>
        AskAsync(owner, title, message, "OK");

    /// <summary>A message with an OK button that nothing waits for.</summary>
    public static void Info(Window? owner, string message, string title = AppInfo.Name) =>
        _ = InfoAsync(owner, message, title);

    /// <summary>
    /// Modal over the owner when there is a visible one; otherwise a centred top-most window.
    /// Either way the task completes when the window closes.
    /// </summary>
    internal static async Task ShowModalAsync(Window window, Window? owner)
    {
        if (owner is not null && owner.IsVisible)
        {
            window.Topmost = false;                  // above its owner, but other windows can still come in front
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            await window.ShowDialog(owner);
            return;
        }
        var closed = new TaskCompletionSource();
        window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        window.Closed += (_, _) => closed.TrySetResult();
        window.Show();
        window.Activate();
        await closed.Task;
    }
}

internal sealed class DialogWindow : Window
{
    public int Choice { get; private set; } = -1;

    public DialogWindow(string title, string message, string[] buttons)
    {
        Title = title;
        Width = 460;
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
            Text = title.ToUpperInvariant(),
            FontWeight = FontWeight.Bold,
            FontSize = 12,
            Foreground = IronTheme.Accent,
            Margin = new Thickness(0, 0, 0, 10)
        });
        body.Children.Add(new SelectableTextBlock { Text = message, TextWrapping = TextWrapping.Wrap, LineHeight = 20 });

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 22, 0, 0)
        };
        for (int i = 0; i < buttons.Length; i++)
        {
            int index = i;
            var button = new Button
            {
                Content = buttons[i],
                MinWidth = 92,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(i == 0 ? 0 : 8, 0, 0, 0),
                IsDefault = i == 0,
                IsCancel = i == buttons.Length - 1 && buttons.Length > 1
            };
            if (i == 0) button.Classes.Add("primary");
            button.Click += (_, _) =>
            {
                Choice = index;
                Close();
            };
            row.Children.Add(button);
        }
        body.Children.Add(row);
        root.Children.Add(body);
        Content = root;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }
}
