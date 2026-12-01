// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using AUTZ.IronWorks.Preview.Core;
using ShapePath = Avalonia.Controls.Shapes.Path;

namespace AUTZ.IronWorks.Preview.Views;

/// <summary>How the label on a thumbnail looks.</summary>
public sealed record LabelSpec(
    string Text,
    IBrush Foreground,
    bool Show,
    string FontName,
    double FontSize,
    bool Bold,
    IBrush Background,
    string Position,
    double OffsetX,
    double OffsetY);

/// <summary>A border drawn around a thumbnail. Style: Solid, Dashed, Dotted, DashDot, Double, CornerBrackets.</summary>
public sealed record BorderSpec(string Hex, int Width, string Style);

/// <summary>
/// Click-through overlay on a thumbnail: label, border, red X and resize corner.
/// It's a separate window because the live thumbnail always paints over its own window.
/// </summary>
public sealed class LabelWindow : Window
{
    private const int WM_NCHITTEST = 0x0084;
    private const int HTTRANSPARENT = -1;

    private readonly Grid _root = new();
    private readonly Grid _borderHost = new();
    private readonly Border _labelBox = new();
    private readonly TextBlock _text = new();
    private readonly Polygon _grip = new();
    private readonly ShapePath _excluded = new();
    private ShapePath? _brackets;
    private BorderSpec? _border;

    /// <summary>The thumbnail this overlay sits on (Avalonia only sets Owner for dialogs).</summary>
    public Window? Host { get; set; }

    public LabelWindow()
    {
        SystemDecorations = SystemDecorations.None;
        CanResize = false;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        IsHitTestVisible = false;
        WindowStartupLocation = WindowStartupLocation.Manual;

        _text.TextTrimming = TextTrimming.CharacterEllipsis;

        _labelBox.Padding = new Thickness(6, 2, 6, 2);
        _labelBox.Margin = new Thickness(4);
        _labelBox.HorizontalAlignment = HorizontalAlignment.Left;
        _labelBox.VerticalAlignment = VerticalAlignment.Top;
        _labelBox.Child = _text;

        // red X across a thumbnail whose client the next / previous hotkeys skip
        _excluded.Data = Geometry.Parse("M0,0 L1,1 M0,1 L1,0");
        _excluded.Stretch = Stretch.Fill;
        _excluded.Stroke = new SolidColorBrush(Color.FromArgb(150, 239, 68, 68));
        _excluded.StrokeThickness = 4;
        _excluded.IsVisible = false;
        _excluded.IsHitTestVisible = false;

        // little triangle in the bottom-right corner, only shown while hovering
        _grip.Points = new List<Point> { new(0, 14), new(14, 0), new(14, 14) };
        _grip.Fill = new SolidColorBrush(Color.FromArgb(230, 249, 115, 22));
        _grip.Stroke = new SolidColorBrush(Color.FromArgb(170, 12, 12, 14));
        _grip.StrokeThickness = 1;
        _grip.HorizontalAlignment = HorizontalAlignment.Right;
        _grip.VerticalAlignment = VerticalAlignment.Bottom;
        _grip.Margin = new Thickness(0, 0, 3, 3);
        _grip.IsVisible = false;

        _root.Children.Add(_excluded);
        _root.Children.Add(_borderHost);
        _root.Children.Add(_labelBox);
        _root.Children.Add(_grip);
        Content = _root;

        Opened += (_, _) => MakeClickThrough();
        SizeChanged += (_, _) => UpdateBrackets();
    }

    /// <summary>
    /// Mouse input goes to the thumbnail underneath: the overlay answers "transparent" to hit tests (both windows belong
    /// to this thread, so Windows passes the click on), and it is a non-activating tool window.
    /// </summary>
    private void MakeClickThrough()
    {
        Win32Host.AddExStyle(this, NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE);
        WindowSubclass.Add(this.Handle(), (nint h, int msg, nint w, nint l, ref bool handled) =>
        {
            if (msg == WM_NCHITTEST) { handled = true; return HTTRANSPARENT; }
            if (msg == NativeMethods.WM_MOUSEACTIVATE) { handled = true; return NativeMethods.MA_NOACTIVATE; }
            return 0;
        });
    }

    public void SyncToOwner()
    {
        if (Host is null) return;
        Position = Host.Position;
        Width = Host.Bounds.Width;
        Height = Host.Bounds.Height;
    }

    public void SetLabel(LabelSpec spec)
    {
        _text.Text = spec.Text;
        _text.Foreground = spec.Foreground;
        _text.FontFamily = new FontFamily(string.IsNullOrWhiteSpace(spec.FontName) ? "Segoe UI" : spec.FontName);
        _text.FontSize = spec.FontSize;
        _text.FontWeight = spec.Bold ? FontWeight.SemiBold : FontWeight.Normal;
        _labelBox.Background = spec.Background;

        (HorizontalAlignment horizontal, VerticalAlignment vertical) = spec.Position switch
        {
            "TopCenter" => (HorizontalAlignment.Center, VerticalAlignment.Top),
            "TopRight" => (HorizontalAlignment.Right, VerticalAlignment.Top),
            "LeftCenter" => (HorizontalAlignment.Left, VerticalAlignment.Center),
            "Center" => (HorizontalAlignment.Center, VerticalAlignment.Center),
            "RightCenter" => (HorizontalAlignment.Right, VerticalAlignment.Center),
            "BottomLeft" => (HorizontalAlignment.Left, VerticalAlignment.Bottom),
            "BottomCenter" => (HorizontalAlignment.Center, VerticalAlignment.Bottom),
            "BottomRight" => (HorizontalAlignment.Right, VerticalAlignment.Bottom),
            _ => (HorizontalAlignment.Left, VerticalAlignment.Top)
        };
        _labelBox.HorizontalAlignment = horizontal;
        _labelBox.VerticalAlignment = vertical;
        _labelBox.RenderTransform = new TranslateTransform(spec.OffsetX, spec.OffsetY);

        _labelBox.IsVisible = spec.Show && spec.Text.Length > 0;
    }

    public void SetExcluded(bool excluded) => _excluded.IsVisible = excluded;

    public void SetGripVisible(bool visible) => _grip.IsVisible = visible;

    // ---------- border ----------

    public void SetBorder(BorderSpec? spec)
    {
        if (Equals(spec, _border)) return;
        _border = spec;
        _borderHost.Children.Clear();
        _brackets = null;
        if (spec is null) return;

        IBrush brush = Ui.BrushFrom(spec.Hex, null, Brushes.Orange);
        double width = Math.Clamp(spec.Width, 1, 20);

        switch (spec.Style)
        {
            case "Dashed":
                AddRectangle(brush, width, 0, new AvaloniaList<double> { 4, 2 });
                break;
            case "Dotted":
                AddRectangle(brush, width, 0, new AvaloniaList<double> { 1, 2 });
                break;
            case "DashDot":
                AddRectangle(brush, width, 0, new AvaloniaList<double> { 4, 2, 1, 2 });
                break;
            case "Double":
            {
                double line = Math.Max(1, Math.Round(width / 3));
                AddRectangle(brush, line, 0, null);
                AddRectangle(brush, line, line * 2, null);
                break;
            }
            case "CornerBrackets":
                _brackets = new ShapePath
                {
                    Stroke = brush,
                    StrokeThickness = width,
                    StrokeLineCap = PenLineCap.Flat,
                    IsHitTestVisible = false
                };
                _borderHost.Children.Add(_brackets);
                UpdateBrackets();
                break;
            default:
                AddRectangle(brush, width, 0, null);
                break;
        }
    }

    private void AddRectangle(IBrush brush, double thickness, double inset, AvaloniaList<double>? dashes)
    {
        var rectangle = new Rectangle
        {
            Stroke = brush,
            StrokeThickness = thickness,
            Margin = new Thickness(thickness / 2 + inset),
            IsHitTestVisible = false
        };
        if (dashes is not null) rectangle.StrokeDashArray = dashes;
        _borderHost.Children.Add(rectangle);
    }

    private void UpdateBrackets()
    {
        if (_brackets is null || _border is null) return;
        double w = Bounds.Width;
        double h = Bounds.Height;
        if (w <= 0 || h <= 0) return;

        double half = Math.Clamp(_border.Width, 1, 20) / 2;
        double len = Math.Max(10, Math.Min(w, h) * 0.22);

        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            void Corner(Point a, Point b, Point c)
            {
                context.BeginFigure(a, false);
                context.LineTo(b);
                context.LineTo(c);
                context.EndFigure(false);
            }
            Corner(new Point(half, len), new Point(half, half), new Point(len, half));                       // top-left
            Corner(new Point(w - len, half), new Point(w - half, half), new Point(w - half, len));           // top-right
            Corner(new Point(w - half, h - len), new Point(w - half, h - half), new Point(w - len, h - half)); // bottom-right
            Corner(new Point(len, h - half), new Point(half, h - half), new Point(half, h - len));           // bottom-left
        }
        _brackets.Data = geometry;
    }
}
