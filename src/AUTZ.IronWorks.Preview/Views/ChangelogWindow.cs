// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using AUTZ.IronWorks.Preview.Core;
using AUTZ.IronWorks.Preview.Services;

namespace AUTZ.IronWorks.Preview.Views;

/// <summary>The what's-new pop-up: the newest version up top, then the last few earlier versions underneath (capped at
/// 5 — release notes are for current users, not an archive). When an update is available, the new version's own
/// changelog entry is added above them all (see ShowUpdate).</summary>
public sealed class ChangelogWindow : Window
{
    private readonly StackPanel _cards = new();
    private readonly ScrollViewer _scroll = new();
    private readonly TextBlock _versionLabel;
    private readonly StackPanel _updatePanel = new();
    private readonly TextBlock _releaseNotes = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly Button _updateButton = new() { Content = "Update Now", MinWidth = 100, Margin = new Thickness(0, 0, 8, 0), IsVisible = false };
    private TextBlock? _installedBadge;                 // the "LATEST" tag on the version you are running
    private bool _updateShown;

    /// <summary>An update is available: adds the new version's own entry at the top of the list (marked NEW), marks the
    /// version you are running as CURRENT instead of LATEST, and says in the header which version you would move to.</summary>
    public void ShowUpdate(string version, string title, string[] items)
    {
        if (_updateShown) return;
        _updateShown = true;
        _versionLabel.Text = "VERSION " + AppInfo.Version + "   →   " + version;
        var (card, _) = BuildCard(version, title, items, "NEW", true);
        _cards.Children.Insert(0, card);
        if (_installedBadge is not null)
        {
            _installedBadge.Text = "  CURRENT";
            _installedBadge.Foreground = Res("BrushMuted");
        }
        _releaseNotes.Text = "v" + version + " is available — you have v" + AppInfo.Version + ".";
        _updatePanel.IsVisible = true;
        _updateButton.IsVisible = true;
        _scroll.Offset = default;               // back to the top, where the new version now sits
    }
    private static IBrush Res(string key) => IronTheme.Get(key, Brushes.Gray);

    public ChangelogWindow(string version)
    {
        Title = "What's new - " + AppInfo.Name;
        Width = 640;
        Height = 620;
        MinWidth = 480;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Res("BrushBg");
        Foreground = Res("BrushText");
        FontSize = 13;
        try { Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://EVE-IW-Preview/Assets/app.ico"))); }
        catch { }

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // header: logo, name and version
        var header = new Border
        {
            Background = Res("BrushPanel"),
            BorderBrush = Res("BrushLine"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(20, 16, 20, 16)
        };
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        try
        {
            head.Children.Add(new Image
            {
                Source = new Bitmap(AssetLoader.Open(new Uri("avares://EVE-IW-Preview/Assets/logo.png"))),
                Width = 44,
                Height = 44
            });
        }
        catch { }
        var titles = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = AppInfo.Name, FontSize = 18, FontWeight = FontWeight.Bold, Foreground = Brushes.White });
        _versionLabel = new TextBlock { Text = "VERSION " + version, FontSize = 11, Foreground = Res("BrushAccent"), FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 2, 0, 0) };
        titles.Children.Add(_versionLabel);
        head.Children.Add(titles);
        header.Child = head;
        Grid.SetRow(header, 0);
        grid.Children.Add(header);

        // body: one card per version, the installed version's entry first — only the last few versions, not the whole history
        _cards.Margin = new Thickness(20, 16, 20, 8);
        var entries = Changelog.Entries;
        const int shownVersions = 5;
        if (entries.Length > 0)
        {
            var (firstCard, badge) = BuildCard(entries[0].Version, entries[0].Title, entries[0].Items, "LATEST", true);
            _installedBadge = badge;
            _cards.Children.Add(firstCard);
            for (int i = 1; i < entries.Length && i < shownVersions; i++)
            {
                var (card, _) = BuildCard(entries[i].Version, entries[i].Title, entries[i].Items, "", false);
                _cards.Children.Add(card);
            }
        }
        _scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _scroll.Content = _cards;
        Grid.SetRow(_scroll, 1);
        grid.Children.Add(_scroll);

        // footer
        var footer = new Border
        {
            Background = Res("BrushPanel"),
            BorderBrush = Res("BrushLine"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(20, 12, 20, 12)
        };
        var close = new Button { Content = "Close", MinWidth = 100, HorizontalAlignment = HorizontalAlignment.Right, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = true, IsCancel = true };
        close.Classes.Add("primary");
        close.Click += (_, _) => Close();
        _updatePanel.IsVisible = false;
        _updatePanel.Children.Add(_releaseNotes);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        _updateButton.Classes.Add("primary");
        _updateButton.Click += async (_, _) =>
        {
            _updateButton.IsEnabled = false;
              try
              {
                  var result = await UpdateService.InstallOnDemandAsync();
                  if (result.Started) { App.Shutdown(); return; }
                  await Dialogs.InfoAsync(this, result.Message);
              }
              catch (Exception ex) { await Dialogs.InfoAsync(this, "Update failed: " + ex.Message); }
              finally { _updateButton.IsEnabled = true; }
        };
        actions.Children.Add(_updateButton);
        actions.Children.Add(close);
        var footStack = new StackPanel();
        footStack.Children.Add(_updatePanel);
        footStack.Children.Add(actions);
        footer.Child = footStack;
        Grid.SetRow(footer, 2);
        grid.Children.Add(footer);

        Content = grid;
        AutoHideScrollbars.Attach(this);
    }

    /// <summary>One version's card: version, its title, an optional badge (NEW / LATEST / CURRENT) and its bullet points.
    /// The badge TextBlock is returned so ShowUpdate can relabel it later.</summary>
    private (Border Card, TextBlock? Badge) BuildCard(string version, string title, string[] items, string badge, bool emphasise)
    {
        var card = new Border
        {
            Background = Res("BrushCard"),
            BorderBrush = emphasise ? Res("BrushAccent") : Res("BrushLine"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(16, 12, 16, 8),
            Margin = new Thickness(0, 0, 0, 12)
        };
        var inner = new StackPanel();
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        head.Children.Add(new TextBlock
        {
            Text = "v" + version,
            FontWeight = FontWeight.Bold,
            Foreground = Res("BrushAccent"),
            Margin = new Thickness(0, 0, 10, 0)
        });
        if (title.Length > 0) head.Children.Add(new TextBlock { Text = title, FontWeight = FontWeight.SemiBold });
        TextBlock? badgeText = null;
        if (badge.Length > 0)
        {
            badgeText = new TextBlock
            {
                Text = "  " + badge,
                FontSize = 10,
                FontWeight = FontWeight.Bold,
                Foreground = Res(badge == "NEW" ? "BrushSuccess" : "BrushMuted"),
                VerticalAlignment = VerticalAlignment.Center
            };
            head.Children.Add(badgeText);
        }
        inner.Children.Add(head);

        foreach (string item in items)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(new TextBlock { Text = "•", Foreground = Res("BrushAccent") });
            var text = new TextBlock { Text = item, TextWrapping = TextWrapping.Wrap, Foreground = emphasise ? Res("BrushText") : Res("BrushMuted") };
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            inner.Children.Add(row);
        }
        if (items.Length == 0)
            inner.Children.Add(new TextBlock { Text = "No details were published for this version.", Foreground = Res("BrushMuted") });
        card.Child = inner;
        return (card, badgeText);
    }
}




