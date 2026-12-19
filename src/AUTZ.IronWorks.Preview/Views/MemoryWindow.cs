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

/// <summary>The memory popout: just one bar. It fills to how much memory the PC is using right now (the same
/// reading the Performance page shows), with the % written inside it, refreshed every two seconds.
/// There is nothing else in the window.</summary>
internal sealed class MemoryWindow : Window
{
    private const double BarHeight = 22;
    private readonly TextBlock _percent = new()
    {
        FontSize = 12,
        FontWeight = FontWeight.Bold,
        Foreground = new SolidColorBrush(Colors.White),
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        Margin = new Thickness(8, 0, 0, 0)
    };
    private readonly Border _track = new() { Height = BarHeight, CornerRadius = new CornerRadius(5), Background = new SolidColorBrush(Color.FromRgb(30, 41, 57)) };
    private readonly Border _fill = new() { Height = BarHeight, CornerRadius = new CornerRadius(5), Background = IronTheme.Accent, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, Width = 0 };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private int _lastPercent;

    public MemoryWindow(PreviewManager? manager = null)
    {
        Title = "Memory";
        Width = 300;
        MinWidth = 160;
        Height = MinHeight = MaxHeight = 72;   // title bar + the bar, nothing else; only the width resizes

        var bar = new Panel { Height = BarHeight, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Children = { _track, _fill, _percent } };
        Content = new Grid { Margin = new Thickness(14, 8), Children = { bar } };

        IronWindowChrome.Attach(this, "Memory");
        PopoutLayout.Track("Memory", this);
        _track.SizeChanged += (_, _) => DrawBar();
        _timer.Tick += (_, _) => Refresh();
        Opened += (_, _) => { Refresh(); _timer.Start(); };
        Closed += (_, _) => _timer.Stop();
    }

    /// <summary>One fresh reading. Deliberately not PreviewManager.SampleMemory(): that would count into the
    /// Performance page's average / high / low just because this window is open.</summary>
    private void Refresh()
    {
        var s = MemoryCleaner.Read();
        if (!s.IsValid)
        {
            _percent.Text = "Unavailable";
            _lastPercent = 0;
            DrawBar();
            return;
        }
        _percent.Text = s.LoadPercent + "%";
        _lastPercent = Math.Clamp(s.LoadPercent, 0, 100);
        DrawBar();
    }

    private void DrawBar() => _fill.Width = Math.Round(_track.Bounds.Width * _lastPercent / 100);
}
