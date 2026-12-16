// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using Avalonia.Controls;
using AUTZ.IronWorks.Preview.Core;
using AUTZ.IronWorks.Preview.Models;
using AUTZ.IronWorks.Preview.Views;

namespace AUTZ.IronWorks.Preview.Services;

/// <summary>The map and the scanner are single windows: a second request (tray, settings, start-up
/// restore) focuses the one already open instead of stacking another copy.</summary>
internal static class PreviewWindows
{
    private static NewEdenMapWindow? _map;
    private static IntelWindow? _intel;

    public static void OpenMap(PreviewManager? manager, bool activate = true)
    {
        Win32Host.InvokeOnUi(() =>
        {
            if (_map is null || !_map.IsLoaded)
            {
                _map = new NewEdenMapWindow(manager);
                _map.Show();
            }
            else
            {
                if (_map.WindowState == WindowState.Minimized) _map.WindowState = WindowState.Normal;
            }
            if (activate) _map.Activate();
        });
    }

    public static void OpenIntel(AppSettings? settings = null, bool activate = true)
    {
        Win32Host.InvokeOnUi(() =>
        {
            if (_intel is null || !_intel.IsLoaded)
            {
                _intel = new IntelWindow(settings);
                _intel.Show();
            }
            else
            {
                if (_intel.WindowState == WindowState.Minimized) _intel.WindowState = WindowState.Normal;
            }
            if (activate) _intel.Activate();
        });
    }

    /// <summary>Closes the scanner popout without marking it user-closed, so "Disable Intel" can bring it back.</summary>
    public static void CloseIntel() => Win32Host.InvokeOnUi(() =>
    {
        if (_intel is { IsLoaded: true }) _intel.Close();
        _intel = null;
    });

    /// <summary>Closes the map popout without marking it user-closed, so "Disable Intel" can bring it back.</summary>
    public static void CloseMap() => Win32Host.InvokeOnUi(() =>
    {
        if (_map is { IsLoaded: true }) _map.Close();
        _map = null;
    });

    private static MemoryWindow? _memory;

    /// <summary>The memory-in-use popout: one small window that always shows how much memory the PC is using.</summary>
    public static void OpenMemory(PreviewManager? manager, bool activate = true)
    {
        Win32Host.InvokeOnUi(() =>
        {
            if (_memory is null || !_memory.IsLoaded)
            {
                _memory = new MemoryWindow(manager);
                _memory.Show();
            }
            else
            {
                if (_memory.WindowState == WindowState.Minimized) _memory.WindowState = WindowState.Normal;
            }
            if (activate) _memory.Activate();
        });
    }
}
