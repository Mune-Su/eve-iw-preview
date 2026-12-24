// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using Avalonia.Threading;
using AUTZ.IronWorks.Preview.Core;
using AUTZ.IronWorks.Preview.Views;

namespace AUTZ.IronWorks.Preview.Services;

/// <summary>The system tray icon. This is the app's only menu: right-click the icon. Everything else is in Configuration.</summary>
public sealed class NotifyIconService : IDisposable
{
    private readonly NativeTray _icon;
    private readonly PreviewManager _manager;
    private readonly DispatcherTimer _pinTimer = new() { Interval = TimeSpan.FromSeconds(1.5) };
    private int _pinTries;
    private bool _trimBusy;
    private bool _cacheBusy;

    public NotifyIconService(PreviewManager manager)
    {
        _manager = manager;
        _icon = new NativeTray(AppInfo.ShortName)          // the tray tooltip uses the short name
        {
            MenuBuilder = BuildMenu
        };
        _icon.DoubleClick += () => manager.OpenSettings();

        // alerts and confirmations appear as Windows notifications from the tray icon
        manager.Toast += (title, text) => Balloon(title, text, 4000);

        JabberHub.Instance.Received += ping =>
        {
            if (!JabberHub.Instance.Config.Notify) { Log.Debug("JABBER", "notification skipped: disabled"); return; }
            // The tray's Disable Intel silences ping notifications too; the pings still land in the Pings window's history.
            if (!_manager.IntelEnabled) { Log.Debug("JABBER", "notification skipped: intel disabled"); return; }
            Log.Debug("JABBER", "notification queued");
            Dispatcher.UIThread.Post(() =>
                Balloon("Jabber Ping", ping.Body.Length > 160 ? ping.Body[..160] : ping.Body, 6000));
        };
        _icon.BalloonShown += () => Log.Debug("TRAY", "balloon shown by Windows");
        _icon.BalloonClosed += () => Log.Debug("TRAY", "balloon closed");
        _icon.BalloonClicked += () => { Log.Debug("TRAY", "balloon clicked"); if (_manager.IntelEnabled) JabberHub.OpenWindow(); };
        // Windows only lists the icon (so it can be pinned to the taskbar) a moment after it first appears: keep trying for a few seconds
        if (manager.State.PinTrayIcon)
        {
            _pinTimer.Tick += (_, _) =>
            {
                _pinTries++;
                if (TrayPinService.Promote() || _pinTries >= 6) _pinTimer.Stop();
            };
            _pinTimer.Start();
        }
    }

    /// <summary>The right-click menu, built fresh each time it opens.</summary>
    private List<TrayItem> BuildMenu()
    {
        var manager = _manager;
        bool switcher = manager.SwitcherEnabled;
        bool memory = manager.MemoryCleanerEnabled;
        bool intel = manager.IntelEnabled;

        var settingsItem = new TrayItem { Text = "Configuration", Bold = true, Click = () => { Log.Debug("TRAY", "clicked Configuration"); manager.OpenSettings(); } };

        // the profiles: pick one to switch to it (the one in use is ticked)
        var profilesItem = new TrayItem { Text = "Profiles", Enabled = switcher };
        FillProfiles(profilesItem, manager);

        // Disable Switcher: all clients at once, or one at a time (the list is built from the clients that are open)
        var toggleItem = new TrayItem { Text = switcher ? "Disable Switcher" : "Enable Switcher" };
        FillSwitcher(toggleItem, manager);

        // Disable Intel: everything intel at once - feed, alerts, rings, scanner and map (they close and come back on enable)
        var intelItem = new TrayItem
        {
            Text = intel ? "Disable Intel" : "Enable Intel",
            Click = () => { Log.Debug("TRAY", "clicked Intel on / off"); manager.ToggleIntel(); }
        };

        var pauseItem = new TrayItem
        {
            Text = manager.HotkeysSuspended ? "Resume Hotkeys" : "Pause Hotkeys",
            Enabled = switcher,
            Click = () => { Log.Debug("TRAY", "clicked Pause / Resume Hotkeys"); manager.ToggleHotkeysSuspended(); }
        };
        // Performance gathers everything that used to sit on its own two lines: the two on/off switches,
        // the memory popout and the three actions.
        var perfItem = new TrayItem { Text = "Performance" };
        perfItem.Children.Add(new TrayItem
        {
            Text = manager.State.Performance.Enabled ? "Disable Performance" : "Enable Performance",
            Click = () => { Log.Debug("TRAY", "clicked Performance on / off"); manager.TogglePerformance(); }
        });
        perfItem.Children.Add(new TrayItem
        {
            Text = memory ? "Disable Memory Cleaner" : "Enable Memory Cleaner",
            Click = () => { Log.Debug("TRAY", "clicked Memory Cleaner on / off"); manager.ToggleMemoryCleaner(); }
        });
        perfItem.Children.Add(new TrayItem
        {
            Text = "Memory in Use",
            Click = () => { Log.Debug("TRAY", "clicked Memory in Use"); PreviewWindows.OpenMemory(manager); }
        });
        var trimItem = new TrayItem
        {
            Text = "Trim Programs",
            Enabled = memory && !_trimBusy,
            Click = async () =>
            {
                Log.Debug("TRAY", "clicked Trim Programs");
                _trimBusy = true;
                try
                {
                    var result = await manager.TrimNowAsync(manager.State.Memory);
                    manager.ShowToast("Memory", result.Message);
                }
                finally { _trimBusy = false; }
            }
        };
        var cacheItem = new TrayItem
        {
            Text = "Clear System Cache",
            Enabled = memory && PreviewManager.IsAdministrator && !_cacheBusy,
            Click = async () =>
            {
                Log.Debug("TRAY", "clicked Clear System Cache");
                _cacheBusy = true;
                try
                {
                    var result = await manager.ClearCacheNowAsync();
                    manager.ShowToast("Memory", result.Message);
                }
                finally { _cacheBusy = false; }
            }
        };
        var explorerItem = new TrayItem
        {
            Text = "Restart Windows Explorer",
            Click = async () =>
            {
                Log.Debug("TRAY", "clicked Restart Windows Explorer");
                if (await Dialogs.AskAsync(null, "Restart Windows Explorer",
                        "Close and restart Windows Explorer?\n\nThe taskbar and desktop disappear for a moment, and any open File Explorer windows close.",
                        "Restart", "Cancel") != 0) return;
                await manager.RestartExplorerAsync();
            }
        };
        perfItem.Children.Add(TrayItem.Line());
        perfItem.Children.Add(trimItem);
        perfItem.Children.Add(cacheItem);
        perfItem.Children.Add(explorerItem);
        var debugItem = new TrayItem
        {
            Text = "Detailed Logging",
            Checked = Log.Verbose,
            Click = () => { manager.SetDebugLogging(!Log.Verbose); Log.Debug("TRAY", "clicked Detailed Logging (now on)"); }
        };
        var openDebugItem = new TrayItem
        {
            Text = "Open Debug Log",
            Click = () =>
            {
                try
                {
                    string? latest = Log.LatestDebugPath();
                    if (latest is null) { Dialogs.Info(null, "There's no debug log yet. Turn on Detailed Logging first, then use the app."); return; }
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(latest) { UseShellExecute = true });
                }
                catch (Exception ex) { Dialogs.Info(null, "Couldn't open the debug log: " + ex.Message); }
            }
        };
        var exitItem = new TrayItem { Text = "Exit", Click = () => { Log.Debug("TRAY", "clicked Exit"); App.Shutdown(); } };

        return new List<TrayItem>
        {
            settingsItem, profilesItem, TrayItem.Line(),
            toggleItem, intelItem, perfItem, pauseItem, TrayItem.Line(),
            debugItem, openDebugItem, TrayItem.Line(),
            exitItem
        };
    }

    /// <summary>
    /// Shows a tray balloon and, while Detailed logging is on, records where it was shown and watches
    /// for any window that appears at the same moment (a brief white flash, for example).
    /// </summary>
    private void Balloon(string title, string text, int milliseconds)
    {
        try
        {
            NativeMethods.GetCursorPos(out var cursor);
            Log.Debug("TRAY", $"balloon '{title}' ({text.Length} chars) on {FlashWatch.ScreenName(cursor.X, cursor.Y)}; " +
                              $"cursor {cursor.X},{cursor.Y}; foreground={Log.Win(NativeMethods.GetForegroundWindow())}");
        }
        catch (Exception ex) { Log.Debug("TRAY", "balloon description failed: " + ex.GetType().Name); }
        // Snapshot the screen before Windows shows anything, then log whatever new window appears.
        FlashWatch.Start("a tray balloon");
        _icon.ShowBalloon(title, text, milliseconds);
    }

    /// <summary>The Disable Switcher submenu: all clients at once, then one line per client (ticked = the switcher leaves it alone).</summary>
    private static void FillSwitcher(TrayItem parent, PreviewManager manager)
    {
        parent.Children.Add(new TrayItem
        {
            Text = manager.SwitcherEnabled ? "Disable All" : "Enable All",
            Click = () => { Log.Debug("TRAY", "clicked Disable / Enable All (switcher)"); manager.ToggleSwitcher(); }
        });
        parent.Children.Add(TrayItem.Line());

        var clients = manager.SwitcherClientList();
        if (clients.Count == 0)
        {
            parent.Children.Add(new TrayItem { Text = "(no clients open)", Enabled = false });
            return;
        }
        foreach (var client in clients)
        {
            string key = client.Key;
            bool disabled = client.Disabled;
            parent.Children.Add(new TrayItem
            {
                Text = client.Text.Replace("&", "&&"),
                Checked = disabled,
                Enabled = manager.SwitcherEnabled && key.Length > 0,
                Click = () =>
                {
                    Log.Debug("TRAY", "clicked a client under Disable Switcher");
                    manager.SetClientDisabled(key, !disabled);
                }
            });
        }
    }

    /// <summary>Lists the profiles under "Profiles"; clicking one switches to it.</summary>
    private static void FillProfiles(TrayItem parent, PreviewManager manager)
    {
        var names = ProfileStore.List();
        if (names.Count == 0)
        {
            parent.Children.Add(new TrayItem { Text = "(no profiles)", Enabled = false });
            return;
        }

        foreach (string name in names)
        {
            string chosen = name;
            parent.Children.Add(new TrayItem
            {
                Text = name.Replace("&", "&&"),
                Checked = name.Equals(manager.State.ActiveProfile, StringComparison.OrdinalIgnoreCase),
                Click = () => { Log.Debug("TRAY", "clicked a profile"); manager.SwitchProfile(chosen); }    // works with the Configuration window open too: it follows
            });
        }
    }

    public void Dispose()
    {
        _pinTimer.Stop();
        _icon.Dispose();
    }
}
