// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using AUTZ.IronWorks.Preview.Core;
using AUTZ.IronWorks.Preview.Models;

namespace AUTZ.IronWorks.Preview.Views;

/// <summary>Asks how many thumbnails should go across a freshly dragged region. While it is open a
/// ghost overlay draws the resulting grid over the region, so what you see is what Apply does.
/// Returns the column count, or null when cancelled (Esc, Cancel or the window's close).</summary>
public sealed class RegionPromptWindow : Window
{
    private readonly ScreenRegion _region;
    private readonly int _count;
    private readonly RegionGhostWindow _ghost;
    private readonly TextBox _box;
    private readonly TextBlock _detail;
    private readonly Button _apply;
    private bool _ok;

    /// <summary>The column count that was accepted.</summary>
    public int Columns { get; private set; }

    private RegionPromptWindow(ScreenRegion region, int count, int initialColumns, RegionGhostWindow ghost)
    {
        _region = region;
        _count = count;
        _ghost = ghost;
        Columns = Math.Clamp(initialColumns, 1, Math.Max(1, count));

        Title = "Thumbnail region";
        Width = 470;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        Topmost = true;                     // above the thumbnails, like the drag overlay
        Background = IronTheme.Bg;
        Foreground = IronTheme.Text;
        FontSize = 13;

        var root = new StackPanel();
        root.Children.Add(new Border { Height = 3, Background = IronTheme.Accent });

        var panel = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
        panel.Children.Add(new TextBlock
        {
            Text = "THUMBNAIL REGION",
            FontWeight = FontWeight.Bold,
            FontSize = 12,
            Foreground = IronTheme.Accent,
            Margin = new Thickness(0, 0, 0, 10)
        });
        panel.Children.Add(new SelectableTextBlock
        {
            Text = $"The region is {region.Width}x{region.Height} px and {_count} thumbnail(s) will fill it. " +
                   "How many should go across? The number of rows follows from that.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        });

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        var minus = MakeStepButton("-");
        var plus = MakeStepButton("+");
        _box = new TextBox
        {
            Width = 58,
            Text = Columns.ToString(),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(6, 0)
        };
        _box.TextChanged += (_, _) => Update();
        minus.Click += (_, _) => Step(-1);
        plus.Click += (_, _) => Step(1);
        row.Children.Add(minus);
        row.Children.Add(_box);
        row.Children.Add(plus);
        row.Children.Add(new SelectableTextBlock
        {
            Text = "across",
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0)
        });
        panel.Children.Add(row);

        _detail = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = IronTheme.Muted };
        panel.Children.Add(_detail);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 18, 0, 0)
        };
        _apply = new Button
        {
            Content = "Apply",
            MinWidth = 92,
            IsDefault = true,
            Margin = new Thickness(0, 0, 8, 0),
            HorizontalContentAlignment = HorizontalAlignment.Center
        };
        _apply.Classes.Add("primary");
        _apply.Click += (_, _) => Accept();
        var cancel = new Button
        {
            Content = "Cancel",
            MinWidth = 92,
            IsCancel = true,
            HorizontalContentAlignment = HorizontalAlignment.Center
        };
        cancel.Click += (_, _) => Close();
        buttons.Children.Add(_apply);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);

        root.Children.Add(panel);
        Content = root;

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; Close(); }
        };
        Opened += (_, _) =>
        {
            Update();
            _box.Focus();
            _box.SelectAll();
        };
        Closed += (_, _) => _ghost.Close();
    }

    private static Button MakeStepButton(string content) => new()
    {
        Content = content,
        Width = 34,
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalContentAlignment = HorizontalAlignment.Center
    };

    private void Step(int delta)
    {
        int current = int.TryParse((_box.Text ?? "").Trim(), out int n) ? n : Columns;
        _box.Text = Math.Clamp(current + delta, 1, _count).ToString();
    }

    private void Accept()
    {
        if (!_apply.IsEnabled) return;
        _ok = true;
        Close();
    }

    /// <summary>Recomputes the grid, redraws the ghost cells and decides whether Apply is allowed.</summary>
    private void Update()
    {
        string text = (_box.Text ?? "").Trim();
        if (!int.TryParse(text, out int columns) || columns < 1 || columns > _count)
        {
            _detail.Text = $"Type how many thumbnails go across: 1 to {_count}.";
            _detail.Foreground = IronTheme.Warn;
            _apply.IsEnabled = false;
            _ghost.IsVisible = false;
            return;
        }

        var grid = ThumbGrid.Compute(_region, _count, columns);
        double scale = Screens.Primary?.Scaling ?? 1;
        bool tooSmall = ThumbGrid.IsTooSmall(grid, scale);
        _ghost.IsVisible = true;
        _ghost.ShowGrid(grid, _count);
        _detail.Text = $"{_count} thumbnails → {grid.Cols} across × {grid.Rows} down, each {grid.CellWidth}×{grid.CellHeight} px" +
                       (tooSmall ? " - too small to be useful. Pick fewer columns." : ".");
        _detail.Foreground = tooSmall ? IronTheme.Danger : IronTheme.Muted;
        _apply.IsEnabled = !tooSmall;
        Columns = columns;
    }

    /// <summary>Shows the drag result as a grid question. Returns the column count, or null when cancelled.</summary>
    public static async Task<int?> AskAsync(Window? owner, ScreenRegion region, int count, int initialColumns)
    {
        if (count <= 0) return null;

        // the ghost goes up first so the prompt (shown a moment later) sits above it, and both sit
        // above the thumbnails
        var ghost = new RegionGhostWindow(region);
        ghost.Show();
        var window = new RegionPromptWindow(region, count, initialColumns, ghost);
        try
        {
            if (owner is not null && owner.IsVisible) await window.ShowDialog(owner);
            else
            {
                var closed = new TaskCompletionSource();
                window.Closed += (_, _) => closed.TrySetResult();
                window.Show();
                window.Activate();
                await closed.Task;
            }
            return window._ok ? window.Columns : null;
        }
        finally
        {
            if (ghost.IsVisible) ghost.Close();
        }
    }
}

/// <summary>The preview: a transparent, topmost window covering the dragged region that draws a ghost
/// cell where every thumbnail would land. Nothing here moves until the prompt's Apply is pressed.</summary>
internal sealed class RegionGhostWindow : Window
{
    private static readonly IBrush CellFill = new ImmutableSolidColorBrush(Color.FromArgb(0x33, 0xF9, 0x73, 0x16));
    private static readonly Pen CellPen = new(new ImmutableSolidColorBrush(Color.FromArgb(0xE6, 0xF9, 0x73, 0x16)), 2);
    private static readonly Pen RegionPen = new(new ImmutableSolidColorBrush(Color.FromArgb(0x99, 0xF9, 0x73, 0x16)), 1);

    private readonly ScreenRegion _region;
    private ThumbGrid.Grid _grid;
    private int _count;
    private bool _hasGrid;

    public RegionGhostWindow(ScreenRegion region)
    {
        _region = region;
        SystemDecorations = SystemDecorations.None;
        ShowInTaskbar = false;
        CanResize = false;
        Topmost = true;
        Background = Brushes.Transparent;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = new PixelPoint(region.Left, region.Top);
        double scale = Screens.Primary?.Scaling ?? 1;
        Width = region.Width / scale;
        Height = region.Height / scale;
        Content = new GhostCanvas(this);
    }

    public void ShowGrid(ThumbGrid.Grid grid, int count)
    {
        _grid = grid;
        _count = count;
        _hasGrid = true;
        if (!IsVisible) Show();
        (Content as GhostCanvas)?.InvalidateVisual();
    }

    /// <summary>Draws the region's outline and a ghost cell for every thumbnail, in the window's own DIP space.</summary>
    internal void Draw(DrawingContext context)
    {
        double scale = RenderScaling > 0 ? RenderScaling : 1;
        var regionRect = new Rect(0, 0, _region.Width / scale, _region.Height / scale);
        context.DrawRectangle(null, RegionPen, regionRect);
        if (!_hasGrid) return;
        int cells = Math.Min(_count, _grid.Cols * _grid.Rows);   // a partial last row has no ghost
        for (int i = 0; i < cells; i++)
        {
            var cell = ThumbGrid.Cell(_region, _grid, i);
            var rect = new Rect(
                (cell.X - _region.Left) / scale,
                (cell.Y - _region.Top) / scale,
                cell.Width / scale,
                cell.Height / scale);
            context.FillRectangle(CellFill, rect);
            context.DrawRectangle(null, CellPen, rect);
        }
    }

    private sealed class GhostCanvas : Control
    {
        private readonly RegionGhostWindow _owner;
        public GhostCanvas(RegionGhostWindow owner) => _owner = owner;
        public override void Render(DrawingContext context) => _owner.Draw(context);
    }
}
