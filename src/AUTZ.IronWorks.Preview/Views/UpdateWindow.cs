// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using AUTZ.IronWorks.Preview.Core;

namespace AUTZ.IronWorks.Preview.Views;

/// <summary>
/// Shown only while an update downloads. The crucible (the app's icon) pours lava, and the lava flows along the bar as the
/// download goes. It has no buttons, so it can't be closed half-way.
/// </summary>
internal sealed class UpdateWindow : Window
{
    private const double BarWidth = 436;       // the trough the lava flows along
    private const double BarHeight = 18;
    private const double BarTop = 70;
    private const double PoolWidth = 26;       // the lava is already this long when the download starts (it is pouring out of the crucible)

    private readonly Rectangle _lava = new() { RadiusX = 9, RadiusY = 9, Height = BarHeight, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Rectangle _shine = new() { RadiusX = 9, RadiusY = 9, Height = BarHeight, HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false };
    private readonly LinearGradientBrush _shineBrush = new();
    private readonly Ellipse _head = new() { Width = 30, Height = 30, IsHitTestVisible = false };
    private readonly Ellipse _drip = new() { Width = 7, Height = 10, IsHitTestVisible = false };
    private readonly Image _crucible = new() { Width = 60, Height = 60 };
    private readonly DropShadowEffect _glow = new() { Color = Color.FromRgb(0xF9, 0x73, 0x16), OffsetX = 0, OffsetY = 0, BlurRadius = 12, Opacity = 0.7 };
    private readonly TextBlock _status = new() { FontSize = 12, Margin = new Thickness(22, 8, 22, 16) };

    // every animation runs off one timer (about 60 a second) while the window is open
    private readonly DispatcherTimer _frame = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Stopwatch _clock = new();
    private bool _installing;

    private double _target;                    // what the download has reached, 0 to 1
    private double _shown;                     // what the lava shows now: it eases toward the target
    private bool _allowClose;
    private readonly Button _continue = new() { Content = "Continue", IsVisible = false, Margin = new Thickness(22, 0, 22, 14), HorizontalAlignment = HorizontalAlignment.Right };

    public UpdateWindow(string version)
    {
        Title = "Updating " + AppInfo.ShortName;
        Width = 480;
        SizeToContent = SizeToContent.Height;
        SystemDecorations = SystemDecorations.None;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        Topmost = true;
        Background = IronTheme.Bg;
        Foreground = IronTheme.Text;
        FontSize = 13;
        try { Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://EVE-IW-Preview/Assets/app.ico"))); }
        catch { }

        var root = new StackPanel();
        root.Children.Add(new Border { Height = 3, Background = IronTheme.Accent });
        root.Children.Add(new TextBlock
        {
            Text = "Updating to v" + version,
            FontSize = 17,
            FontWeight = FontWeight.Bold,
            Foreground = Brushes.White,
            Margin = new Thickness(22, 16, 22, 8)
        });
        root.Children.Add(BuildScene());
        _status.Foreground = IronTheme.Muted;
        _status.Text = "Downloading... 0%";
        root.Children.Add(_status);
        _continue.Classes.Add("primary");
        _continue.Click += (_, _) => Finish();
        root.Children.Add(_continue);

        Content = new Border
        {
            BorderBrush = IronTheme.AccentLine,
            BorderThickness = new Thickness(1),
            Child = root
        };

        _frame.Tick += (_, _) => OnFrame();
        Opened += (_, _) => { _clock.Start(); _frame.Start(); };
        Closing += (_, e) =>
        {
            if (!_allowClose) e.Cancel = true;      // no buttons, and Alt+F4 doesn't close it half-way
        };
        Closed += (_, _) => _frame.Stop();
    }

    /// <summary>The crucible, its drip, and the trough with the lava in it.</summary>
    private Canvas BuildScene()
    {
        var scene = new Canvas { Width = BarWidth, Height = 96, Margin = new Thickness(22, 0, 22, 0), HorizontalAlignment = HorizontalAlignment.Left, ClipToBounds = false };

        // the trough
        var trough = new Border
        {
            Width = BarWidth,
            Height = BarHeight + 2,
            CornerRadius = new CornerRadius(10),
            Background = IronTheme.Panel,
            BorderBrush = IronTheme.Line,
            BorderThickness = new Thickness(1)
        };
        Canvas.SetLeft(trough, 0);
        Canvas.SetTop(trough, BarTop - 1);
        scene.Children.Add(trough);

        // the lava: deep red at the back, bright at the front
        _lava.Fill = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Color.FromRgb(0x6B, 0x14, 0x08), 0.0),
                new GradientStop(Color.FromRgb(0xB9, 0x30, 0x0C), 0.35),
                new GradientStop(Color.FromRgb(0xF9, 0x73, 0x16), 0.8),
                new GradientStop(Color.FromRgb(0xFD, 0xD6, 0x7A), 1.0)
            }
        };
        _lava.Effect = new DropShadowEffect { Color = Color.FromRgb(0xF9, 0x73, 0x16), OffsetX = 0, OffsetY = 0, BlurRadius = 14, Opacity = 0.65 };
        Canvas.SetLeft(_lava, 1);
        Canvas.SetTop(_lava, BarTop);
        scene.Children.Add(_lava);

        // a shine that slides along the lava, so it looks like it is moving
        _shineBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0xFF, 0xE0, 0x9A), 0.0));
        _shineBrush.GradientStops.Add(new GradientStop(Color.FromArgb(120, 0xFF, 0xE0, 0x9A), 0.5));
        _shineBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0xFF, 0xE0, 0x9A), 1.0));
        _shine.Fill = _shineBrush;
        Canvas.SetLeft(_shine, 1);
        Canvas.SetTop(_shine, BarTop);
        scene.Children.Add(_shine);

        // the molten front
        _head.Fill = new RadialGradientBrush
        {
            GradientStops =
            {
                new GradientStop(Color.FromArgb(255, 0xFF, 0xF1, 0xB8), 0.0),
                new GradientStop(Color.FromArgb(235, 0xFB, 0x92, 0x3C), 0.45),
                new GradientStop(Color.FromArgb(0, 0xF9, 0x73, 0x16), 1.0)
            }
        };
        scene.Children.Add(_head);
        Canvas.SetTop(_head, BarTop + BarHeight / 2 - 15);

        // the crucible
        try { _crucible.Source = new Bitmap(AssetLoader.Open(new Uri("avares://EVE-IW-Preview/Assets/logo.png"))); }
        catch { }
        RenderOptions.SetBitmapInterpolationMode(_crucible, Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);
        _crucible.Effect = _glow;
        Canvas.SetLeft(_crucible, 0);
        Canvas.SetTop(_crucible, 2);
        scene.Children.Add(_crucible);

        // the drip that falls from the crucible into the trough
        _drip.Fill = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0.5, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Color.FromRgb(0xFD, 0xD6, 0x7A), 0),
                new GradientStop(Color.FromRgb(0xF9, 0x73, 0x16), 1)
            }
        };
        Canvas.SetLeft(_drip, 27);
        Canvas.SetTop(_drip, 52);
        scene.Children.Add(_drip);

        Place();
        return scene;
    }

    /// <summary>One frame: the shine slides, the crucible glows, the drip falls, and the lava flows toward the download.</summary>
    private void OnFrame()
    {
        double t = _clock.Elapsed.TotalSeconds;

        // shine: across the lava every 1.7 s
        double slide = -1 + 2 * (t % 1.7 / 1.7);
        _shineBrush.StartPoint = new RelativePoint(slide, 0.5, RelativeUnit.Relative);
        _shineBrush.EndPoint = new RelativePoint(slide + 1, 0.5, RelativeUnit.Relative);

        if (!_installing)
        {
            // glow: 1.1 s up, 1.1 s down
            double phase = t % 2.2 / 1.1;
            double k = phase <= 1 ? phase : 2 - phase;
            _glow.BlurRadius = 10 + 16 * k;
            _glow.Opacity = 0.55 + 0.45 * k;

            // drip: falls (speeding up) and fades every 0.8 s
            double d = t % 0.8 / 0.8;
            Canvas.SetTop(_drip, 50 + (BarTop - 4 - 50) * d * d);
            _drip.Opacity = 1 - 0.8 * d;
        }

        if (Math.Abs(_target - _shown) >= 0.0005)
        {
            _shown += (_target - _shown) * 0.12;
            Place();
        }
    }

    /// <summary>Sets the lava's length and puts the molten front at its end.</summary>
    private void Place()
    {
        double length = Math.Min(BarWidth - 2, PoolWidth + _shown * (BarWidth - 2 - PoolWidth));
        _lava.Width = length;
        _shine.Width = length;
        Canvas.SetLeft(_head, 1 + length - 15 - 4);
    }

    /// <summary>The download has reached this much (0 to 1).</summary>
    public void SetProgress(double fraction)
    {
        _target = Math.Clamp(fraction, 0, 1);
        _status.Text = "Downloading... " + (int)Math.Round(_target * 100) + "%";
    }

    /// <summary>The download is done: the lava fills the bar, and the crucible burns bright.</summary>
    public void SetInstalling()
    {
        _target = 1;
        _installing = true;
        _status.Text = "Installing...";
        _status.Foreground = IronTheme.AccentHi;
        _drip.Opacity = 0;
        _glow.BlurRadius = 30;
        _glow.Opacity = 1;
    }

    /// <summary>Closes the window (the only way it closes).</summary>
    public void Finish()
    {
        _allowClose = true;
        Close();
    }

    public void ReadyToContinue()
    {
        _target = _shown = 1;
        Place();
        _status.Text = "Download verified. Continue to install.";
        _continue.IsVisible = true;
        _allowClose = true;
    }
}
