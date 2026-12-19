// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using AUTZ.IronWorks.Preview.Core;
using AUTZ.IronWorks.Preview.Services;

namespace AUTZ.IronWorks.Preview.Views;

/// <summary>The memory popout: a small window that always shows how much memory the PC is using right now
/// (the same reading the Performance page shows), refreshed every two seconds.</summary>
internal sealed class MemoryWindow : Window
{
    private readonly PreviewManager? _manager;
    // the % sits inside the bar now, so it stays small: the bar carries the number rather than a headline above it
    private readonly TextBlock _percent = new()
    {
        FontSize = 11,
        FontWeight = FontWeight.Bold,
        Foreground = new SolidColorBrush(Colors.White),
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        Margin = new Thickness(7, 0, 0, 0)
    };
    private readonly TextBlock _detail = new() { FontSize = 11.5, Foreground = IronTheme.Muted };
    private readonly TextBlock _note = new() { FontSize = 10.5, Foreground = IronTheme.Muted, TextWrapping = TextWrapping.Wrap };
    private readonly Border _track = new() { Height = 14, CornerRadius = new CornerRadius(5), Background = new SolidColorBrush(Color.FromRgb(30, 41, 57)) };
    private readonly Border _fill = new() { Height = 14, CornerRadius = new CornerRadius(5), Background = IronTheme.Accent, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, Width = 0 };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private int _lastPercent;

    public MemoryWindow(PreviewManager? manager = null)
    {
        _manager = manager;
        Title = "Memory";
        Width = 300;
        Height = 132;
        MinWidth = 240;
        MinHeight = 120;

        var bar = new Panel { Height = 14, Children = { _track, _fill, _percent } };   // the % is the top layer of the bar
        var root = new StackPanel { Margin = new Thickness(14, 10, 14, 12), Spacing = 6 };
        root.Children.Add(_detail);
        root.Children.Add(bar);
        root.Children.Add(_note);
        Content = root;

        IronWindowChrome.Attach(this, "Memory");
        PopoutLayout.Track("Memory", this);
        _track.SizeChanged += (_, _) => DrawBar();
        _timer.Tick += (_, _) => Refresh();
        Opened += (_, _) => { Refresh(); _timer.Start(); };
        Closed += (_, _) => _timer.Stop();
    }

    private static string Mb(ulong bytes) => (bytes / 1048576UL).ToString("N0") + " MB";

    /// <summary>One fresh reading. Deliberately not PreviewManager.SampleMemory(): that would count into the
    /// Performance page's average / high / low just because this window is open.</summary>
    private void Refresh()
    {
        var s = MemoryCleaner.Read();
        if (!s.IsValid)
        {
            _detail.Text = "Couldn't read the memory use.";
            return;
        }
        _percent.Text = s.LoadPercent + "%";
        _detail.Text = $"{Mb(s.UsedPhys)} of {Mb(s.TotalPhys)} in use   ·   {Mb(s.UsedCommit)} committed";
        _note.Text = _manager?.AutoCleanNote ?? "";
        _lastPercent = Math.Clamp(s.LoadPercent, 0, 100);
        DrawBar();
    }

    private void DrawBar() => _fill.Width = Math.Round(_track.Bounds.Width * _lastPercent / 100);
}
