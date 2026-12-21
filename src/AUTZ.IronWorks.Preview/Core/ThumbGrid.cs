// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using Avalonia;
using AUTZ.IronWorks.Preview.Models;

namespace AUTZ.IronWorks.Preview.Core;

/// <summary>The uniform grid a saved thumbnail region lays the thumbnails out in. Everything is in
/// physical pixels, and both the arrange and the prompt's ghost preview use it, so what the preview
/// shows is exactly what Apply puts on screen.</summary>
internal static class ThumbGrid
{
    /// <summary>Margin kept inside the region on every side.</summary>
    public const int Pad = 8;
    /// <summary>Space between two thumbnails.</summary>
    public const int Gap = 8;
    /// <summary>The smallest cell a thumbnail can be and still be usable, in DIPs (the window's own floor).</summary>
    public const double MinCellDipWidth = 80;
    public const double MinCellDipHeight = 45;

    public readonly record struct Grid(int Cols, int Rows, int CellWidth, int CellHeight);

    /// <summary>The grid for a region, a thumbnail count and a chosen column count. The rows follow from
    /// the count; the cells always fill the region exactly (padding and gaps included).</summary>
    public static Grid Compute(ScreenRegion region, int count, int columns)
    {
        int cols = Math.Clamp(columns, 1, Math.Max(1, count));
        int rows = Math.Max(1, (count + cols - 1) / cols);
        int cellW = (region.Width - 2 * Pad - (cols - 1) * Gap) / cols;
        int cellH = (region.Height - 2 * Pad - (rows - 1) * Gap) / rows;
        return new Grid(cols, rows, Math.Max(1, cellW), Math.Max(1, cellH));
    }

    /// <summary>The rectangle of the index-th thumbnail in the grid (0 = top-left, row by row).</summary>
    public static PixelRect Cell(ScreenRegion region, Grid grid, int index) =>
        new(
            region.Left + Pad + (index % grid.Cols) * (grid.CellWidth + Gap),
            region.Top + Pad + (index / grid.Cols) * (grid.CellHeight + Gap),
            grid.CellWidth,
            grid.CellHeight);

    /// <summary>A starting column count that keeps the cells close to 16:9 for this region and count.</summary>
    public static int SuggestColumns(ScreenRegion region, int count)
    {
        if (count <= 1) return 1;
        double aspect = (double)region.Width / Math.Max(1, region.Height);
        double cols = Math.Sqrt(count * aspect * 9.0 / 16.0);
        return Math.Clamp((int)Math.Round(cols), 1, count);
    }

    /// <summary>True when a cell of this grid is too small to be a usable thumbnail (at this scale).</summary>
    public static bool IsTooSmall(Grid grid, double scale) =>
        scale <= 0 || grid.CellWidth / scale < MinCellDipWidth || grid.CellHeight / scale < MinCellDipHeight;
}
