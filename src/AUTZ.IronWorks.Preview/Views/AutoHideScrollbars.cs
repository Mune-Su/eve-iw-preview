// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace AUTZ.IronWorks.Preview.Views;

/// <summary>
/// Scroll bars that only show while you scroll. Avalonia's Fluent theme already does this: its scroll bars stay as a thin
/// line and only expand while the pointer is over them or the content is scrolling. This keeps the old call sites working
/// and makes sure every scroll viewer in the window uses that behaviour.
/// </summary>
internal static class AutoHideScrollbars
{
    public static void Attach(Control element)
    {
        element.AttachedToVisualTree += (_, _) => Apply(element);
        Apply(element);
    }

    private static void Apply(Control element)
    {
        foreach (var scroll in Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(element).OfType<ScrollViewer>())
            scroll.AllowAutoHide = true;
        if (element is ScrollViewer self) self.AllowAutoHide = true;
    }
}
