// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AUTZ.IronWorks.Preview.Core;
using AUTZ.IronWorks.Preview.Models;
using AUTZ.IronWorks.Preview.Views;
using Hisa.Core.Models;

namespace AUTZ.IronWorks.Preview.Services;

/// <summary>Online thumbnail characters and their current systems, for the New Eden map.</summary>
public sealed record MapSnapshot(IReadOnlyDictionary<string, string> Characters, string ActiveCharacter, IReadOnlyDictionary<string, int> CharacterIds);

/// <summary>
/// Runs the app: thumbnails, hotkeys, profiles, alerts, memory cleaner and the Configuration window.
/// Apply changes the running settings. Save writes them to the profile file.
/// </summary>
public sealed class PreviewManager : IDisposable
{
    /// <summary>Where a thumbnail's position/size is stored, and which client slot (opening order) it is.</summary>
    private sealed class Meta
    {
        public string LayoutKey = "";
        public int Slot;
    }

    private sealed record SavedBox(double Left, double Top, double Width, double Height);

    private AppSettings _settings;
    private AppState _state;
    private bool _sessionOnly;             // true while the running settings differ from the saved ones (after APPLY)

    private readonly EveWindowService _eve = new();
    private readonly HotkeyService _hotkeys = new();
    private readonly WindowWatcher _watcher = new();
    private readonly LogMonitorService _logs = new();
    private readonly NotificationService _notify = new();
    private readonly PerformanceService _perf = new();
    private readonly RestoreWatch _restore = new();            // times clients coming back from minimised, and holds the cycle keys until they are back
    private readonly HotkeyService _toggleKeys = new();      // only the pause / resume hotkeys hotkey, so it still works while the others are paused
    private StatusBadgeWindow? _pausedBadge;
    private MessageWindow? _displayWatch;
    private IReadOnlyList<EveClientWindow> _allClients = Array.Empty<EveClientWindow>();   // every client found, including ones the switcher leaves alone
    private readonly Dictionary<nint, ThumbnailWindow> _windows = new();
    private readonly Dictionary<ThumbnailWindow, Meta> _meta = new();
    private readonly Dictionary<nint, SavedBox> _inherit = new();
    private readonly HashSet<nint> _clientHandles = new();
    private volatile nint[] _clientSnap = Array.Empty<nint>();   // v0.19.32: a copy the hotkey thread can read safely
    private readonly HashSet<nint> _everFocused = new();
    private readonly Dictionary<string, string> _systems = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _lastNotified = new();
    private IntelLogFeed? _intelFeed;                 // the same chat channels the scanner reads
    private long _intelSerial;                         // rows already looked at by the alert
    private string _lastIntelSystem = "";             // the system of the last report: a system-less "clr" clears this one
    private MapReportFeed? _killFeed;                 // zKillboard kills for the killmail alert (only while it is on)
    private bool _killPolling;                        // one kill poll at a time
    private bool _killBaseline;                       // false until the kills already on the board have been recorded as history
    private readonly HashSet<string> _knownKills = new();  // kill ReportIds already looked at
    private readonly Dictionary<nint, DateTime> _alertUntil = new();
    private readonly DispatcherTimer _scanTimer = new();
    private readonly DispatcherTimer _hideTimer = new();
    private readonly DispatcherTimer _minimiseTimer = new();
    private readonly DispatcherTimer _alertTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private readonly DispatcherTimer _intelTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer _displayTimer = new() { Interval = TimeSpan.FromMilliseconds(1500) };
    private readonly DispatcherTimer _refreshSoonTimer = new() { Interval = TimeSpan.FromMilliseconds(60) };
    private readonly DispatcherTimer _trimTimer = new();
    private readonly DispatcherTimer _memoryTimer = new();
    // v0.19.30: the client you left is slowed down (Client Speed options) only once switching has stopped for this long,
    // so rapid cycling never waits on priority changes and a client you just clicked in finishes what you asked of it.
    private readonly DispatcherTimer _perfTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(1500) };
    private readonly MemoryUsageStats _memoryStats = new();
    private readonly Dictionary<nint, DateTime> _lastActiveAt = new();            // memory cleaner: when each EVE client last had focus (for trimming idle background clients)
    private readonly Dictionary<string, List<(DateTime At, long Bytes)>> _programHistory = new(StringComparer.OrdinalIgnoreCase);   // Top Programs: recent readings per program
    private double _trimRatio;                             // memory cleaner: what Trim Programs really gave back per byte trimmed (0 = not known yet)
    private long _sessionFreed;                            // memory cleaner: total returned to available memory by every clean this run
    private int _sessionCleans;
    private DateTime _lastTrimAt = DateTime.UtcNow;       // memory cleaner: when the "trim every X minutes" option last ran (nothing else moves it)
    private DateTime _lastCacheAt = DateTime.UtcNow;
    private bool _cacheNoAdminLogged;
    private static readonly TimeSpan ThresholdCooldown = TimeSpan.FromMinutes(3);   // a program trimmed for high memory use is left alone this long
    private static readonly TimeSpan CacheGap = TimeSpan.FromSeconds(60);           // shortest gap between two "memory use is high" cache clears
    private readonly Dictionary<int, DateTime> _pidTrimmedAt = new();                // memory cleaner: when each process was last trimmed for high memory use
    private IReadOnlyList<EveClientWindow> _lastScan = Array.Empty<EveClientWindow>();   // what the latest scan found, before ordering
    private bool _scanDirty = true;                    // true = the next scan must redo the whole layout even if no client changed
    private static readonly TimeSpan IdleScan = TimeSpan.FromSeconds(3);                // scan interval while no EVE client is open
    private IReadOnlyList<EveClientWindow> _clients = Array.Empty<EveClientWindow>();
    private Dictionary<nint, string> _loginAssign = new();   //  login screen -> the saved character whose place it holds
    private Dictionary<nint, int> _slots = new();            //  client -> its numbered place (Saved / Manual order keep a closed client's place free)
    private SettingsWindow? _settingsWindow;

    private bool _visible = true;          // false while client switching is paused
    private bool _hiddenByFocus;           // hidden because EVE doesn't have focus
    private nint _activeClient;            // the EVE client that has focus right now (0 = none)
    private nint _lastActive;              // the EVE client that had focus most recently
    private nint _lastActivated;           // last client we switched to (used by the next / previous hotkeys)
    private nint _pendingTarget;           //  a switch Windows has accepted but not finished yet (0 = none)
    private long _pendingUntil;            // Log.Ms after which the pending switch is forgotten
    private long _staleUntil;              //  after a switch, late focus reports from earlier clients are ignored until then
    private const int StaleMs = 250;
    private const int PendingMs = 400;     // how long a switch is allowed to take before Windows' word is trusted again
    private string _alertHex = "#EF4444";
    private string _lastClientList = "";    // detailed log: only log the client list when it changes
    private bool _blink;

    public bool SwitcherEnabled => _state.SwitcherEnabled;
    public bool MemoryCleanerEnabled => _state.MemoryCleanerEnabled;
    public bool SwitchingPaused => !_state.SwitcherEnabled;
    public bool ThumbnailsVisible => _visible;
    public bool SettingsOpen => _settingsWindow is not null;

    private bool _recordingHotkey;                         // a hotkey box in the Configuration window has the keyboard

    /// <summary>Hotkeys are off while paused, and while Configuration is open (unless set to keep working). They always pause while a hotkey box is recording.</summary>
    private void UpdateHotkeySuspension()
    {
        bool configBlocks = _settingsWindow is not null && (!_settings.HotkeysInConfig || _recordingHotkey);
        _hotkeys.Suspended = SwitchingPaused || HotkeysSuspended || configBlocks;
        _toggleKeys.Suspended = configBlocks;
    }

    /// <summary>Called by the Configuration window when a hotkey box starts or stops recording.</summary>
    public void SetRecordingHotkey(bool recording)
    {
        if (_recordingHotkey == recording) return;
        _recordingHotkey = recording;
        UpdateHotkeySuspension();
    }
    public bool HotkeysSuspended { get; private set; }
    public AppSettings Settings => _settings;
    public AppState State => _state;
    public string LogStatus => _logs.Status;

    /// <summary>Saves the map window's security filter (Filter dropdown in the header) on the active profile.</summary>
    public void SaveMapSecurityColoring(bool on) => Persist(s => s.MapSecurityColoring = on);

    /// <summary>Saves the map window's sov-upgrade filter (Filter dropdown) on the active profile. Same flag the
    /// Settings > Intel "Show icons on map" checkbox writes, so the two stay one source of truth.</summary>
    public void SaveShowSovIconsOnMap(bool on) => Persist(s => s.ShowSovIconsOnMap = on);
    public void SaveSectionedIntelRings(bool on) => Persist(s => s.SectionedIntelRings = on);

    /// <summary>Saves the user's ansiblex bridge list on the active profile (one "A - B" pair per entry).</summary>
    public void SaveAnsiblexBridges(IEnumerable<string> bridges) =>
        Persist(s => s.AnsiblexBridges = bridges.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).ToList());

    /// <summary>
    /// Only characters with a live thumbnail are returned. Offline/saved characters never get a map ring,
    /// even when an old Local log still remembers where they were.
    /// </summary>
    public MapSnapshot MapCharacters()
    {
        var characters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var ids = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var window in _windows.Values)
        {
            if (window.Client.IsLoginScreen) continue;
            string character = window.Client.CharacterName;
            if (string.IsNullOrWhiteSpace(character)) continue;
            if (_settings.TryGetCharacter(character)?.Hidden == true) continue;
            if (_systems.TryGetValue(character, out string? system) && !string.IsNullOrWhiteSpace(system))
            {
                characters[character] = system.Trim();
                int id = MapReportFeed.SelfCharacterId(character);      // for the portrait on the map's presence ring
                if (id > 0) ids[character] = id;
            }
        }

        nint handle = _activeClient != 0 ? _activeClient : _lastActive;
        string active = _windows.Values
            .Where(w => !w.Client.IsLoginScreen && w.Client.Handle == handle)
            .Select(w => w.Client.CharacterName)
            .FirstOrDefault(name => !string.IsNullOrWhiteSpace(name)) ?? "";
        return new MapSnapshot(characters, active, ids);
    }

    /// <summary>Raised when something should be shown as a Windows notification (title, text).</summary>
    public event Action<string, string>? Toast;
      public void ShowToast(string title, string text) => Toast?.Invoke(title, text);

    public PreviewManager(AppSettings settings, AppState state)
    {
        _settings = settings;
        _state = state;
        // the never-trim list, the EVE skip and idle options, the smallest-program size and per-program limits
        // were removed from Settings: an older app.json must not keep applying them where they can't be seen
        var memory = _state.Memory;
        memory.MinTrimMb = 30;
        memory.UseProgramLimits = false;
        memory.ProgramLimits = "";
        memory.ExcludedPrograms = "";
    }

    public void Start()
    {
        FocusGrant.Install();                                // v0.19.32: lets hook hotkeys switch clients without fallbacks
        _scanTimer.Tick += (_, _) => Scan();
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            _hiddenByFocus = true;
            Log.Debug("THUMB", "EVE not in front for the hide delay -> hiding all thumbnails");
            ApplyVisibility();
        };
        _minimiseTimer.Tick += (_, _) =>
        {
            _minimiseTimer.Stop();
            MinimiseInactive();
        };
        _alertTimer.Tick += (_, _) => OnAlertTick();
        _intelTimer.Tick += (_, _) => IntelTick();
        _intelTimer.Tick += (_, _) => KillmailTick();
        _intelTimer.Start();
        _displayTimer.Tick += (_, _) =>
        {
            _displayTimer.Stop();
            RecoverOffscreen(false);
        };
        _refreshSoonTimer.Tick += (_, _) =>
        {
            _refreshSoonTimer.Stop();
            Scan();
        };
        _trimTimer.Tick += (_, _) =>
        {
            _trimTimer.Stop();
            MemoryTrim.Trim();
        };
        _memoryTimer.Tick += (_, _) => MemoryTick();
        _perfTimer.Tick += (_, _) =>
        {
            _perfTimer.Stop();
            UpdatePerformance();
        };

        _watcher.ForegroundChanged += hwnd =>
        {
            Log.Debug("WINEVENT", $"foreground -> {Log.Win(hwnd)}");
            if (hwnd == 0) return;                                  // mid-switch gap: nothing to learn from it
            _restore.NoteForeground(hwnd);
            if (IsPending())
            {
                if (hwnd == _pendingTarget)
                {
                    Log.Debug("SWITCH", $"  switch confirmed by Windows: {Log.Win(hwnd)}");
                    ClearPending();
                }
                else if (_clientHandles.Contains(hwnd) || IsOwnWindow(hwnd))
                {
                    // the client we are leaving reported in late: it must not undo the switch
                    Log.Debug("SWITCH", $"  ignored stale foreground {Log.Win(hwnd)} (switching to {Log.Win(_pendingTarget)})");
                    return;
                }
                else
                {
                    ClearPending();                                 // something else really came to the front
                }
            }
            else if (Log.Ms <= _staleUntil && hwnd != _lastActivated && (_clientHandles.Contains(hwnd) || IsOwnWindow(hwnd)))
            {
                // held-key cycling: Windows reports earlier switches after the latest one has been confirmed. Without
                // this the highlight jumped back to a client you had already passed.
                Log.Debug("SWITCH", $"  ignored late foreground {Log.Win(hwnd)} (last switch was to {Log.Win(_lastActivated)})");
                return;
            }
            SyncForeground(hwnd);
        };
        _watcher.TitleChanged += hwnd =>
        {
            // a known client changed its title (login screen -> character): refresh right away
            if (_clientHandles.Contains(hwnd) && !_refreshSoonTimer.IsEnabled)
            {
                Log.Debug("WINEVENT", $"client title changed {Log.Win(hwnd)} -> refresh");
                _refreshSoonTimer.Start();
            }
        };

        _logs.EventRaised += OnLogEvent;
        _logs.SystemChanged += OnSystemChanged;
        // monitors added, removed or rearranged (Windows broadcasts WM_DISPLAYCHANGE to top-level windows)
        _displayWatch = new MessageWindow("EVE-IW-Preview display", receivesBroadcasts: true);
        _displayWatch.AddHook((nint h, int msg, nint w, nint l, ref bool handled) =>
        {
            if (msg == 0x007E) OnDisplaySettingsChanged(null, EventArgs.Empty);      // WM_DISPLAYCHANGE
            return 0;
        });

        StartupService.Refresh(_state.RunOnStartup);
        ApplySettings();
        _visible = _state.SwitcherEnabled;
        UpdateHotkeySuspension();
        if (_state.SwitcherEnabled) Refresh();
        _perf.RestoreInfoChanged += () => ProfileStore.SaveState(_state);
        if (_perf.CleanUpAfterCrash(_state.Performance, _eve.ClientProcessIds)) ProfileStore.SaveState(_state);
        UpdatePerformance();
        _scanTimer.Start();
        ConfigureMemoryTimer();
        SyncAdminTask();
        ScheduleTrim(10000);                           // once start-up has settled, hand back the memory start-up needed
    }

    /// <summary>Compacts the heap and empties the working set after the given delay (see MemoryTrim).</summary>
    private void ScheduleTrim(int milliseconds)
    {
        _trimTimer.Stop();
        _trimTimer.Interval = TimeSpan.FromMilliseconds(milliseconds);
        _trimTimer.Start();
    }

    // ---------- client scanning ----------

    /// <summary>Looks at the clients and redoes the whole layout (tray "Refresh Clients", and after every settings change).</summary>
    public void Refresh()
    {
        _scanDirty = true;
        Scan();
    }

    /// <summary>The regular client scan. With the switcher off it only discovers clients and remembers which
    /// character each account showed (pure observation: window titles only, nothing is ever sent to EVE) - the
    /// EVE UI page's account-sort pre-fill needs those labels, and it must not depend on the switcher being on.
    /// If nothing changed, it only keeps the focus state up to date.</summary>
    private void Scan()
    {
        Log.Trace("SCAN", $"begin: dirty={_scanDirty}; previous={_lastScan.Count}; interval={_scanTimer.Interval.TotalMilliseconds:0}ms");
        var found = _eve.FindClients();
        Log.Trace("SCAN", $"windows enumerated: {found.Count} EVE client(s)");
        _watcher.WatchProcesses(_eve.ClientProcessIds);       // title changes are only watched inside the EVE processes
        _allClients = found;
        RememberClientLabels(found);
        PruneRememberedSlots(found);
        if (!_state.SwitcherEnabled)
        {
            // everything the switcher actually does stays off: no layout, no popups, no hotkeys. Keep the pace up
            // while a client is open (a login has to be noticed within seconds) and slow down when none is.
            Log.Trace("SCAN", "switcher disabled: clients remembered only");
            var wanted = TimeSpan.FromMilliseconds(Math.Clamp(_settings.RefreshMilliseconds, 500, 10000));
            if (found.Count == 0 && wanted < IdleScan) wanted = IdleScan;
            if (_scanTimer.Interval != wanted) _scanTimer.Interval = wanted;
            return;
        }
        var raw = EnabledOnly(found);                         // clients switched off under Disable Switcher are left alone

        if (!_scanDirty && SameClients(raw, _lastScan))
        {
            Log.Trace("SCAN", "unchanged: layout retained");
            FollowForeground();
            UpdateScanInterval();
            return;
        }
        _scanDirty = false;
        _lastScan = raw;

        _clients = OrderClients(raw);                   // the client order: opening order, or the saved / manual order
        if (Log.Verbose || Log.DebugToMain)
        {
            string list = $"(order: {_settings.ClientOrderMode}) " +
                string.Join(", ", _clients.Select((c, i) => $"#{i + 1} {(c.IsLoginScreen ? "[login]" : c.CharacterName)} 0x{c.Handle:X}"));
            if (list != _lastClientList)
            {
                _lastClientList = list;
                Log.Debug("CLIENTS", $"{_clients.Count} client(s): {(list.Length == 0 ? "none" : list)}");
            }
        }
        _clientHandles.Clear();
        foreach (var c in _clients)
        {
            _clientHandles.Add(c.Handle);
            _lastActiveAt.TryAdd(c.Handle, DateTime.UtcNow);
        }
        _clientSnap = _clientHandles.ToArray();
        var live = _clients.ToDictionary(c => c.Handle);

        foreach (nint stale in _inherit.Keys.Where(h => !live.ContainsKey(h)).ToList()) _inherit.Remove(stale);
        foreach (nint gone in _everFocused.Where(h => !live.ContainsKey(h)).ToList()) _everFocused.Remove(gone);
        foreach (nint gone in _lastActiveAt.Keys.Where(h => !live.ContainsKey(h)).ToList()) _lastActiveAt.Remove(gone);

        foreach (nint handle in _windows.Keys.ToList())
        {
            var window = _windows[handle];
            if (!live.TryGetValue(handle, out var client))
            {
                CloseWindow(handle, false);                  // client closed
            }
            else if (client.CharacterName != window.Client.CharacterName)
            {
                CloseWindow(handle, true);                   // login screen -> character: remember where it was
            }
            else if (!ShouldShow(client))
            {
                CloseWindow(handle, false);                  // unticked in settings
            }
        }

        for (int i = 0; i < _clients.Count; i++)
        {
            var client = _clients[i];
            int slot = SlotOf(client, i);

            if (_windows.TryGetValue(client.Handle, out var existing))
            {
                var meta = _meta[existing];
                bool slotChanged = meta.Slot != slot;
                meta.Slot = slot;

                string key = LayoutKeyFor(client, slot);
                if (key != meta.LayoutKey) Relayout(existing, meta, key);
                if (slotChanged && client.IsLoginScreen) ApplyStyle(existing);
            }
            else if (ShouldShow(client))
            {
                _windows[client.Handle] = CreateWindow(client, slot);
            }
        }

        FollowForeground();
        UpdateScanInterval();
    }

    /// <summary>The remembered slot → character map is trimmed back to characters still worth remembering, so
    /// stale guesses (a window titled "EVE - Excel", a "Test Client", a duplicate of another slot) never pile up
    /// in the profile or in the client order card. Saved only when something was actually removed.</summary>
    private void PruneRememberedSlots(IReadOnlyList<EveClientWindow> open)
    {
        try
        {
            var running = open.Where(c => !c.IsLoginScreen).Select(c => c.CharacterName)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (!_settings.PruneSlotCharacters(running)) return;
            Persist(s => s.PruneSlotCharacters(running));
            Log.Debug("ORDER", "stale remembered slot entries removed");
        }
        catch (Exception ex) { Log.Debug("ORDER", "slot prune failed: " + ex.GetType().Name); }
    }

    private static bool SameClients(IReadOnlyList<EveClientWindow> a, IReadOnlyList<EveClientWindow> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (!a[i].Equals(b[i])) return false;
        }
        return true;
    }

    /// <summary>While a switch is still landing, Windows' answer is out of date, so the scan doesn't use it.</summary>
    private void FollowForeground()
    {
        if (IsPending()) SyncForeground(_pendingTarget, true);
        else SyncForeground(NativeMethods.GetForegroundWindow(), true);
    }

    /// <summary>With no EVE client open there is nothing to keep up with, so look less often (a client that starts is found within a few seconds).</summary>
    private void UpdateScanInterval()
    {
        var wanted = TimeSpan.FromMilliseconds(Math.Clamp(_settings.RefreshMilliseconds, 500, 10000));
        if (_lastScan.Count == 0 && wanted < IdleScan) wanted = IdleScan;
        if (_scanTimer.Interval != wanted) _scanTimer.Interval = wanted;
    }

    // ---------- client order ----------

    /// <summary>Puts the clients (given oldest first) in the order the profile asks for. "Saved" also remembers new characters and handles "Reset order".</summary>
    private IReadOnlyList<EveClientWindow> OrderClients(IReadOnlyList<EveClientWindow> openOrder)
    {
        if (_settings.ClientOrderResetPending)
        {
            // a "Reset order" that an older version left waiting (it used to wait until no client was open): do it now
            bool saved = _settings.ClientOrderMode == AppSettings.OrderSaved;
            Log.Debug("ORDER", saved ? "saved order cleared (a reset was waiting)" : "a waiting reset was dropped (not in Saved mode)");
            Persist(s =>
            {
                if (saved) s.ClientOrder.Clear();
                s.ClientOrderResetPending = false;
            });
        }

        // The saved order is the user's list: it changes only through Save current order, Reset order
        // or an edit in settings — a client logging in no longer adds itself behind their back.
        var ordered = ClientOrdering.Apply(openOrder, _settings, out var assign, out var slots);
        _loginAssign = assign;
        // Automatic order has no explicit slot map. Use the same fallback as the client hotkeys.
        for (int i = 0; i < ordered.Count; i++) slots.TryAdd(ordered[i].Handle, i + 1);
        _slots = slots;
        return ordered;
    }

    /// <summary>The numbered place of a client: the same number the thumbnail position and the client hotkey use.</summary>
    private int SlotOf(EveClientWindow client, int indexInList) =>
        _slots.TryGetValue(client.Handle, out int slot) ? slot : indexInList + 1;

    /// <summary>Reset order: clears the saved order now. Open clients go back to opening order. Returns how many names were cleared.</summary>
    public int ClearClientOrder()
    {
        int cleared = _settings.ClientOrder.Count;
        Persist(s =>
        {
            s.ClientOrder.Clear();
            s.SavedAccountSlots.Clear();
            s.ClientOrderResetPending = false;
        });
        Log.Debug("ORDER", $"saved order cleared now ({cleared} names)");
        Refresh();                  // rebuilds the order from the clients that are open right now
        return cleared;
    }

    /// <summary>Save current order: saves the logged-in clients in their current order, straight away. Empty = nothing was open, nothing changed.</summary>
    public IReadOnlyList<string> SaveCurrentClientOrder()
    {
        var names = new List<string>();
        var accountSlots = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < _clients.Count; i++)
        {
            var client = _clients[i];
            if (client.IsLoginScreen) continue;
            if (!names.Contains(client.CharacterName, StringComparer.OrdinalIgnoreCase)) names.Add(client.CharacterName);
            if (client.AccountSignature.Length > 0) accountSlots[client.AccountSignature] = SlotOf(client, i);
        }
        if (names.Count == 0) return names;
        Persist(s =>
        {
            s.ClientOrder = new List<string>(names);
            s.SavedAccountSlots = new Dictionary<string, int>(accountSlots, StringComparer.OrdinalIgnoreCase);
            s.ClientOrderResetPending = false;
        });
        Log.Debug("ORDER", $"saved the current client order ({names.Count} clients, {accountSlots.Count} account signatures)");
        return names;
    }

    /// <summary>The saved order was edited by hand in Configuration (a character taken out): store it straight
    /// away. Waiting for Apply or Save would not work - while the window is open the live list wins over the
    /// window's copy on every Apply/Save, so a deferred edit would be thrown back to the old list.</summary>
    public void ReplaceClientOrder(IReadOnlyList<string> order)
    {
        Persist(s =>
        {
            s.ClientOrder = new List<string>(order);
            s.ClientOrderResetPending = false;
        });
        Log.Debug("ORDER", $"saved order edited in settings ({order.Count} names), stored straight away");
    }

    // ---------- switch in progress ----------
    private bool IsPending()
    {
        if (_pendingTarget == 0) return false;
        if (Log.Ms <= _pendingUntil && NativeMethods.IsWindow(_pendingTarget)) return true;
        Log.Debug("SWITCH", $"  pending switch to {Log.Win(_pendingTarget)} expired; foreground is {Log.Win(NativeMethods.GetForegroundWindow())}");
        ClearPending();
        return false;
    }

    private void SetPending(nint target)
    {
        _pendingTarget = target;
        _pendingUntil = Log.Ms + PendingMs;
    }

    private void ClearPending()
    {
        _pendingTarget = 0;
        _pendingUntil = 0;
    }

    /// <summary>The client you're really on: the one being switched to, else the window in front, else the last client used.</summary>
    private nint CurrentClientHandle(out string from)
    {
        if (IsPending()) { from = "switch in progress"; return _pendingTarget; }
        nint fg = NativeMethods.GetForegroundWindow();
        if (fg != 0 && _clientHandles.Contains(fg)) { from = "focus"; return fg; }
        if (_activeClient != 0) { from = "active"; return _activeClient; }
        from = "last switched";
        return _lastActivated;
    }

    private void CloseWindow(nint handle, bool rememberGeometry)
    {
        if (!_windows.TryGetValue(handle, out var window)) return;
        Log.Debug("THUMB", $"close thumbnail of '{window.Client.CharacterName}' 0x{handle:X}{(rememberGeometry ? " (login -> character, position kept)" : "")}");
        if (rememberGeometry)
            _inherit[handle] = new SavedBox(window.Left, window.Top, window.ActualWidth, window.ActualHeight);
        window.Close();
        _meta.Remove(window);
        _windows.Remove(handle);
    }

    private bool ShouldShow(EveClientWindow client)
    {
        if (client.IsLoginScreen) return _settings.ShowLoginScreens;
        // the thumbnail group in use: only its characters get a thumbnail (unless the group also shows others)
        var group = _settings.ActiveThumbGroup();
        if (group is not null && !group.ShowOthers &&
            !group.Characters.Any(n => n.Equals(client.CharacterName, StringComparison.OrdinalIgnoreCase)))
            return false;
        var c = _settings.TryGetCharacter(client.CharacterName);
        return c is null || !c.Hidden;
    }

    /// <summary>
    /// Where a thumbnail's position and size are saved.
    /// By client: the Nth slot uses the Nth entry. By character: the character's own entry (a login screen uses the character that usually logs in there).
    /// </summary>
    private string LayoutKeyFor(EveClientWindow client, int slot)
    {
        if (_settings.PositionMode == AppSettings.ModeClient) return $"[client {slot}]";
        if (!client.IsLoginScreen) return client.CharacterName;

        // saved / manual order: a login screen sits where the saved character whose place it holds will be
        if (_settings.ClientOrderMode != AppSettings.OrderAutomatic && _loginAssign.TryGetValue(client.Handle, out var held))
            return held;

        if (_settings.SlotCharacters.TryGetValue(slot.ToString(), out var mapped) &&
            !string.IsNullOrWhiteSpace(mapped) &&
            !_clients.Any(c => !c.IsLoginScreen && c.CharacterName.Equals(mapped, StringComparison.OrdinalIgnoreCase)))
            return mapped;
        return $"[login {slot}]";
    }

    private void RememberSlot(int slot, string character)
    {
        string key = slot.ToString();
        if (_settings.SlotCharacters.TryGetValue(key, out var old) && old == character) return;
        Persist(s => s.SlotCharacters[key] = character);
    }

    private ThumbnailWindow CreateWindow(EveClientWindow client, int slot)
    {
        string key = LayoutKeyFor(client, slot);
        if (!client.IsLoginScreen) RememberSlot(slot, client.CharacterName);

        SavedBox? inherited = null;
        if (_inherit.TryGetValue(client.Handle, out var previous))
        {
            inherited = previous;
            _inherit.Remove(client.Handle);
        }

        var saved = _settings.TryGetCharacter(key);
        bool hasPosition = saved is not null && saved.Left.HasValue && saved.Top.HasValue &&
                           IsOnScreen(saved.Left.Value, saved.Top.Value);

        // a character with no saved spot takes over the spot (and size) of the login screen it replaces
        if (!hasPosition && inherited is not null && _settings.NewCharactersInheritPosition)
        {
            var box = inherited;
            bool keepSize = !_settings.SameSizeForAll;
            Persist(s =>
            {
                var c = s.GetOrAddCharacter(key);
                c.Left = box.Left;
                c.Top = box.Top;
                if (keepSize && c.Width <= 0 && c.Height <= 0)
                {
                    c.Width = (int)Math.Round(box.Width);
                    c.Height = (int)Math.Round(box.Height);
                }
            });
        }

        var (width, height) = SizeFor(key);
        var (left, top) = PositionFor(key);
        var window = new ThumbnailWindow(client, _settings, width, height, left, top);
        Log.Debug("THUMB", $"create thumbnail for slot {slot} '{client.CharacterName}' 0x{client.Handle:X} key '{key}' at {left:0},{top:0} size {width:0}x{height:0}");
        _meta[window] = new Meta { LayoutKey = key, Slot = slot };
        window.Clicked += w => ActivateClient(w.Client.Handle);
        window.Moved += OnMoved;
        window.Resized += OnResized;
        window.Resizing += OnResizing;
        window.SnapTargets = SnapTargetsFor;
        ApplyStyle(window);
        window.SetBorder(BorderFor(window));
        if (ShouldBeVisible(window)) window.Show();
        return window;
    }

    /// <summary>Moves an existing thumbnail to where another layout entry says it should be.</summary>
    private void Relayout(ThumbnailWindow window, Meta meta, string key)
    {
        meta.LayoutKey = key;
        var saved = _settings.TryGetCharacter(key);
        if (saved is not null && saved.Left.HasValue && saved.Top.HasValue && IsOnScreen(saved.Left.Value, saved.Top.Value))
        {
            window.Left = saved.Left.Value;
            window.Top = saved.Top.Value;
        }
        var (width, height) = SizeFor(key);
        window.Width = width;
        window.Height = height;
    }

    private IReadOnlyList<NativeMethods.RECT> SnapTargetsFor(ThumbnailWindow self) =>
        _windows.Values.Where(w => w != self && w.IsVisible).Select(w => w.GetBounds()).ToList();

    // ---------- sizing, position, appearance ----------

    private (double Width, double Height) SizeFor(string key)
    {
        double defaultWidth = _settings.PreviewWidth;
        double defaultHeight = _settings.PreviewHeight > 0 ? _settings.PreviewHeight : Math.Round(defaultWidth * 9d / 16d);
        if (_settings.SameSizeForAll) return (defaultWidth, defaultHeight);

        var c = _settings.TryGetCharacter(key);
        double width = c is not null && c.Width > 0 ? c.Width : defaultWidth;
        double height = c is not null && c.Height > 0
            ? c.Height
            : (c is not null && c.Width > 0 ? Math.Round(c.Width * 9d / 16d) : defaultHeight);
        return (width, height);
    }

    private (double Left, double Top) PositionFor(string key)
    {
        var c = _settings.TryGetCharacter(key);
        if (c is not null && c.Left.HasValue && c.Top.HasValue && IsOnScreen(c.Left.Value, c.Top.Value))
            return (c.Left.Value, c.Top.Value);

        // no saved position: stack down the left edge, or along the top (windows are created in client order)
        if (_settings.StackDirection == "Across")
        {
            double left = 24;
            foreach (var w in _windows.Values)
            {
                if (Math.Abs(w.Top - 24) < 1) left = Math.Max(left, w.Left + w.Width);
            }
            return (left, 24);
        }
        double top = 24;
        foreach (var w in _windows.Values)
        {
            if (Math.Abs(w.Left - 24) < 1) top = Math.Max(top, w.Top + w.Height);
        }
        return (24, top);
    }

    private static bool IsOnScreen(double left, double top) =>
        VirtualDip.Left - 50 <= left &&
        left <= VirtualDip.Left + VirtualDip.Width - 50 &&
        top >= VirtualDip.Top - 10 &&
        top <= VirtualDip.Top + VirtualDip.Height - 50;

    /// <summary>The whole desktop in DIPs of the main monitor (saved positions are DIPs, as in earlier versions).</summary>
    private static (double Left, double Top, double Width, double Height) VirtualDip
    {
        get
        {
            var v = Win32Host.VirtualScreen();
            double scale = PrimaryScale;
            return (v.X / scale, v.Y / scale, v.Width / scale, v.Height / scale);
        }
    }

    private static double PrimaryScale
    {
        get
        {
            try
            {
                var lifetime = Avalonia.Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime;
                var any = lifetime?.Windows.FirstOrDefault();
                double s = any?.Screens.Primary?.Scaling ?? 0;
                if (s > 0) return s;
            }
            catch { }
            return 1;
        }
    }

    private void ApplyStyle(ThumbnailWindow window)
    {
        if (!_meta.TryGetValue(window, out var meta)) return;
        bool login = window.Client.IsLoginScreen;
        var c = login ? null : _settings.TryGetCharacter(window.Client.CharacterName);

        string text = login ? $"Client {meta.Slot}" : window.Client.CharacterName;
        if (c is not null && !string.IsNullOrWhiteSpace(c.Label)) text = c.Label.Trim();
        if (!login && _settings.ShowSystemName && _systems.TryGetValue(window.Client.CharacterName, out var system))
            text += "  ·  " + system;

        // colour, size and opacity: this character's own value if it has one, otherwise the default from Settings > Appearance
        string colourHex = !string.IsNullOrWhiteSpace(c?.LabelColourHex) && Ui.TryColour(c!.LabelColourHex, out _) ? c.LabelColourHex : _settings.DefaultLabelColourHex;
        int textOpacity = c is not null && c.LabelOpacityPercent > 0 ? c.LabelOpacityPercent : _settings.LabelOpacityPercent;
        int textSize = c is not null && c.LabelSize > 0 ? c.LabelSize : _settings.LabelFontSize;
        IBrush foreground = Ui.BrushWithOpacity(colourHex, Math.Clamp(textOpacity, 10, 100), Brushes.White);
        IBrush background = Ui.BrushWithOpacity(_settings.LabelBackgroundHex, _settings.LabelBackgroundOpacityPercent, Brushes.Transparent);

        window.SetLabel(new LabelSpec(
            text, foreground, _settings.ShowLabels,
            _settings.LabelFontName, Math.Clamp(textSize, 6, 72), _settings.LabelBold,
            background, _settings.LabelPosition, _settings.LabelOffsetX, _settings.LabelOffsetY));

        window.SetExcluded(!login && c is not null && c.ExcludeFromCycling);     // the red X is always shown for skipped clients
    }

    private BorderSpec? BorderFor(ThumbnailWindow window)
    {
        if (_blink && _alertUntil.TryGetValue(window.Client.Handle, out var until) && until > DateTime.UtcNow)
            return new BorderSpec(_alertHex, 4, "Solid");

        bool active = window.Client.Handle == _activeClient;
        if (active && _settings.HighlightActive)
            return new BorderSpec(_settings.ActiveBorderHex, _settings.ActiveBorderWidth, _settings.ActiveBorderStyle);
        if (!active && _settings.ShowInactiveBorder)
            return new BorderSpec(_settings.InactiveBorderHex, _settings.InactiveBorderWidth, _settings.InactiveBorderStyle);
        return null;
    }

    private void UpdateBorders()
    {
        foreach (var w in _windows.Values) w.SetBorder(BorderFor(w));
    }

    // ---------- saving ----------

    /// <summary>Changes a setting and saves it. If unsaved (applied) settings are running, only this one change is saved.</summary>
    private void Persist(Action<AppSettings> change)
    {
        change(_settings);
        if (!_sessionOnly)
        {
            ProfileStore.Save(_state.ActiveProfile, _settings);
            return;
        }

        var saved = ProfileStore.Load(_state.ActiveProfile);
        change(saved);
        ProfileStore.Save(_state.ActiveProfile, saved);
    }

    private void OnMoved(ThumbnailWindow window)
    {
        if (!_meta.TryGetValue(window, out var meta)) return;
        string key = meta.LayoutKey;
        double left = window.Left, top = window.Top;
        Log.Debug("THUMB", $"thumbnail '{window.Client.CharacterName}' moved to {left:0},{top:0}");
        Persist(s =>
        {
            var c = s.GetOrAddCharacter(key);
            c.Left = left;
            c.Top = top;
        });
    }

    private void OnResizing(ThumbnailWindow window, double width, double height)
    {
        if (!_settings.SameSizeForAll) return;
        foreach (var other in _windows.Values)
        {
            if (other == window) continue;
            other.Width = width;
            other.Height = height;
        }
    }

    private void OnResized(ThumbnailWindow window)
    {
        int width = (int)Math.Round(window.ActualWidth);
        int height = (int)Math.Round(window.ActualHeight);
        Log.Debug("THUMB", $"thumbnail '{window.Client.CharacterName}' resized to {width}x{height}");

        if (_settings.SameSizeForAll)
        {
            Persist(s =>
            {
                s.PreviewWidth = width;
                s.PreviewHeight = height;
            });
            return;
        }

        if (!_meta.TryGetValue(window, out var meta)) return;
        string key = meta.LayoutKey;
        Persist(s =>
        {
            var c = s.GetOrAddCharacter(key);
            c.Width = width;
            c.Height = height;
        });
    }

    public void ResetPositions()
    {
        Persist(s =>
        {
            foreach (var c in s.Characters.Values)
            {
                c.Left = null;
                c.Top = null;
            }
        });

        double next = 24;
        bool across = _settings.StackDirection == "Across";
        // stack in client order: down the left edge, or along the top
        foreach (var client in _clients)
        {
            if (!_windows.TryGetValue(client.Handle, out var w)) continue;
            w.Left = across ? next : 24;
            w.Top = across ? 24 : next;
            next += across ? w.Width : w.Height;
        }
        Log.Debug("THUMB", $"positions reset ({(across ? "along the top" : "down the left edge")})");
        Toast?.Invoke(AppInfo.Name, "Thumbnail positions were reset.");
    }

    public void SetLocked(bool locked) => Persist(s => s.LockPositions = locked);

    /// <summary>Moves every thumbnail that isn't visibly on a monitor back onto the main one. Returns how many were moved.</summary>
    public int RecoverOffscreen(bool announce = true)
    {
        var areas = Win32Host.Monitors().Select(m => m.WorkArea).ToList();
        if (areas.Count == 0) return 0;
        var primary = Win32Host.PrimaryMonitor().WorkArea;

        int moved = 0;
        int y = primary.Y + 24;
        foreach (var client in _clients)
        {
            if (!_windows.TryGetValue(client.Handle, out var window)) continue;

            var b = window.GetBounds();
            int width = b.Right - b.Left;
            int height = b.Bottom - b.Top;
            bool visible = areas.Any(a =>
                Math.Min(b.Right, a.Right) - Math.Max(b.Left, a.X) >= Math.Min(60, width) &&
                Math.Min(b.Bottom, a.Bottom) - Math.Max(b.Top, a.Y) >= Math.Min(40, height));
            if (visible) continue;

            window.Position = new PixelPoint(primary.X + 24, y);
            y += height + 8;
            OnMoved(window);
            moved++;
        }

        if (announce || moved > 0)
            Toast?.Invoke(AppInfo.Name, moved == 0 ? "No thumbnails were off-screen." : $"Moved {moved} thumbnail(s) back on screen.");
        return moved;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        // raised on another thread: hop to the UI thread and wait a moment for Windows to settle
        Dispatcher.UIThread.Post(new Action(() =>
        {
            _displayTimer.Stop();
            _displayTimer.Start();
        }));
    }

    // ---------- arranging inside a saved region ----------

    /// <summary>What a region operation did: the message to show, whether it worked, and the layout keys
    /// whose saved boxes changed (the settings editor mirrors those so a later Save can't undo them).</summary>
    public sealed record RegionOutcome(string Message, bool Ok, IReadOnlyList<string> ChangedKeys)
    {
        public static readonly IReadOnlyList<string> NoKeys = Array.Empty<string>();
    }

    /// <summary>The screen area thumbnails are arranged inside, in physical pixels. Null clears it -
    /// and the grid's column count and the pre-region snapshot with it. Saved straight away.</summary>
    public void SetRegion(ScreenRegion? region)
    {
        Persist(s =>
        {
            s.ThumbRegion = region;
            if (region is null)
            {
                s.ThumbRegionColumns = 0;
                s.ThumbRegionSnapshot = null;
            }
        });
        Log.Debug("THUMB", region is null
            ? "region cleared"
            : $"region set to {region.Left},{region.Top} {region.Width}x{region.Height}");
    }

    /// <summary>The thumbnails a region arrange works on, in client order.</summary>
    private List<ThumbnailWindow> RegionWindows()
    {
        var windows = new List<ThumbnailWindow>();
        foreach (var client in _clients)
            if (_windows.TryGetValue(client.Handle, out var w)) windows.Add(w);
        return windows;
    }

    /// <summary>How many thumbnails an arrange would move - what the region prompt builds its grid from.</summary>
    public int ThumbnailCount => RegionWindows().Count;

    /// <summary>Sizes and moves every thumbnail into a uniform grid that fills the region, in client order.
    /// The first time (or when asked to) it remembers where they were, so turning the region off can put
    /// them back. Saved straight away.</summary>
    public RegionOutcome ApplyRegion(ScreenRegion region, int columns, bool captureSnapshot)
    {
        var windows = RegionWindows();
        if (windows.Count == 0)
            return new RegionOutcome("There are no thumbnails to arrange.", false, RegionOutcome.NoKeys);

        // the region has to sit on a monitor now (after a resolution change it may not)
        var area = new PixelRect(region.Left, region.Top, region.Width, region.Height);
        bool onScreen = Win32Host.Monitors().Any(m =>
            Math.Min(m.Bounds.Right, area.Right) - Math.Max(m.Bounds.X, area.X) > 0 &&
            Math.Min(m.Bounds.Bottom, area.Bottom) - Math.Max(m.Bounds.Y, area.Y) > 0);
        if (!onScreen)
            return new RegionOutcome("That region isn't on any monitor any more. Press Set thumbnail region and drag it out again.", false, RegionOutcome.NoKeys);

        var grid = ThumbGrid.Compute(region, windows.Count, columns);

        // remember the pre-region layout: a plain re-run of an arrange must not overwrite it with grid
        // positions (the snapshot only goes when the region itself is cleared)
        if (captureSnapshot || _settings.ThumbRegionSnapshot is null) CaptureRegionSnapshot(windows);

        for (int i = 0; i < windows.Count; i++)
        {
            var w = windows[i];
            var cell = ThumbGrid.Cell(region, grid, i);
            double scale = w.DesktopScaling > 0 ? w.DesktopScaling : 1;
            w.Position = new PixelPoint(cell.X, cell.Y);   // physical pixels, like dragging does
            w.Width = cell.Width / scale;                  // DIPs: the window converts to its own monitor's scale
            w.Height = cell.Height / scale;
        }

        var keys = new List<string>(windows.Count);
        foreach (var w in windows)
            if (_meta.TryGetValue(w, out var meta)) keys.Add(meta.LayoutKey);
        PersistRegionBoxes(windows, region, grid.Cols, enabled: true);

        double firstScale = windows[0].DesktopScaling > 0 ? windows[0].DesktopScaling : 1;
        bool tooSmall = ThumbGrid.IsTooSmall(grid, firstScale);
        string gridText = $"{windows.Count} thumbnails in a {grid.Cols}x{grid.Rows} grid";
        Log.Debug("THUMB", $"arranged {gridText} inside the region, each {grid.CellWidth}x{grid.CellHeight} px");
        string message = tooSmall
            ? $"Arranged {gridText}, but each thumbnail is only {grid.CellWidth}x{grid.CellHeight} px - too small to be useful. Use more columns or a bigger region."
            : $"Arranged {gridText}, each {grid.CellWidth}x{grid.CellHeight} px.";
        return new RegionOutcome(message, !tooSmall, keys);
    }

    /// <summary>Packs every thumbnail into the saved region's grid again (a manual re-run of the last
    /// arrange). Returns what to show the user.</summary>
    public RegionOutcome ArrangeInRegion()
    {
        var region = _settings.ThumbRegion;
        if (region is null)
            return new RegionOutcome("No region is set yet. Press Set thumbnail region and drag one out.", false, RegionOutcome.NoKeys);
        int columns = _settings.ThumbRegionColumns > 0
            ? _settings.ThumbRegionColumns
            : ThumbGrid.SuggestColumns(region, Math.Max(1, ThumbnailCount));
        return ApplyRegion(region, columns, captureSnapshot: false);
    }

    /// <summary>Turns the saved-region arrangement on or off. Off puts every thumbnail back where it sat
    /// before the grid took over; on remembers the region (it was never forgotten) and lays them out in it
    /// again. Saved straight away.</summary>
    public RegionOutcome SetRegionEnabled(bool enabled)
    {
        if (!enabled)
        {
            Persist(s => s.ThumbRegionEnabled = false);
            Log.Debug("THUMB", "region arrangement turned off");
            return RestoreRegionSnapshot();
        }

        var region = _settings.ThumbRegion;
        if (region is null)
        {
            Persist(s => s.ThumbRegionEnabled = true);
            return new RegionOutcome("The region is on, but no region is set yet - press Set thumbnail region.", true, RegionOutcome.NoKeys);
        }

        Log.Debug("THUMB", "region arrangement turned on");
        int columns = _settings.ThumbRegionColumns > 0
            ? _settings.ThumbRegionColumns
            : ThumbGrid.SuggestColumns(region, Math.Max(1, ThumbnailCount));
        // snapshot the positions they are in right now: turning it off again must come back to these
        return ApplyRegion(region, columns, captureSnapshot: true);
    }

    /// <summary>Remembers where every thumbnail was (and how big) before the region's grid moved it.</summary>
    private void CaptureRegionSnapshot(IReadOnlyList<ThumbnailWindow> windows)
    {
        var snap = new RegionSnapshot
        {
            PreviewWidth = _settings.PreviewWidth,
            PreviewHeight = _settings.PreviewHeight
        };
        foreach (var w in windows)
        {
            if (!_meta.TryGetValue(w, out var meta)) continue;
            snap.Boxes[meta.LayoutKey] = new LayoutBox
            {
                Left = w.Left,
                Top = w.Top,
                Width = (int)Math.Round(w.ActualWidth),
                Height = (int)Math.Round(w.ActualHeight)
            };
        }
        Persist(s => s.ThumbRegionSnapshot = snap);
        Log.Debug("THUMB", $"remembered {snap.Boxes.Count} thumbnail spots to come back to");
    }

    /// <summary>Puts every thumbnail back where it sat before the region's grid moved it. Saved straight away.</summary>
    private RegionOutcome RestoreRegionSnapshot()
    {
        var snap = _settings.ThumbRegionSnapshot;
        var windows = RegionWindows();
        if (snap is null || snap.Boxes.Count == 0 || windows.Count == 0)
            return new RegionOutcome("The region is off. There is no earlier thumbnail position to go back to.", true, RegionOutcome.NoKeys);

        var touched = new List<ThumbnailWindow>();
        foreach (var w in windows)
        {
            if (!_meta.TryGetValue(w, out var meta)) continue;
            if (!snap.Boxes.TryGetValue(meta.LayoutKey, out var box)) continue;
            double scale = w.DesktopScaling > 0 ? w.DesktopScaling : 1;
            if (box.Left.HasValue && box.Top.HasValue)
                w.Position = new PixelPoint((int)Math.Round(box.Left.Value * scale), (int)Math.Round(box.Top.Value * scale));
            if (box.Width > 0 && box.Height > 0)
            {
                w.Width = box.Width;
                w.Height = box.Height;
            }
            touched.Add(w);
        }

        Persist(s =>
        {
            if (s.SameSizeForAll)
            {
                s.PreviewWidth = snap.PreviewWidth;
                s.PreviewHeight = snap.PreviewHeight;
            }
            foreach (var w in touched)
            {
                if (!_meta.TryGetValue(w, out var meta)) continue;
                if (!snap.Boxes.TryGetValue(meta.LayoutKey, out var box)) continue;
                var c = s.GetOrAddCharacter(meta.LayoutKey);
                c.Left = box.Left;
                c.Top = box.Top;
                c.Width = box.Width;
                c.Height = box.Height;
            }
        });

        var keys = touched.Select(w => _meta[w].LayoutKey).ToList();
        Log.Debug("THUMB", $"put {touched.Count} thumbnails back to their pre-region spots");
        return new RegionOutcome($"Thumbnails put back where they were before the region ({touched.Count} moved).", true, keys);
    }

    /// <summary>Saves the region, its column count, the on/off flag and every thumbnail's new box in one write.</summary>
    private void PersistRegionBoxes(List<ThumbnailWindow> windows, ScreenRegion region, int columns, bool enabled)
    {
        Persist(s =>
        {
            s.ThumbRegion = region;
            s.ThumbRegionColumns = columns;
            s.ThumbRegionEnabled = enabled;
            if (s.SameSizeForAll && windows.Count > 0)
            {
                s.PreviewWidth = (int)Math.Round(windows[0].Width);
                s.PreviewHeight = (int)Math.Round(windows[0].Height);
            }
            foreach (var w in windows)
            {
                if (!_meta.TryGetValue(w, out var meta)) continue;
                var c = s.GetOrAddCharacter(meta.LayoutKey);
                c.Left = w.Left;
                c.Top = w.Top;
                if (!s.SameSizeForAll)
                {
                    c.Width = (int)Math.Round(w.Width);
                    c.Height = (int)Math.Round(w.Height);
                }
            }
        });
    }

    // ---------- focus tracking: highlight, hide-active, hide-when-EVE-not-focused, auto-minimise ----------

    private static bool IsOwnWindow(nint hwnd)
    {
        NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
        return pid == (uint)Environment.ProcessId;
    }

    /// <summary>Called the instant focus moves (and after each scan) so everything reacts without polling.</summary>
    private void SyncForeground(nint hwnd, bool force = false)
    {
        if (hwnd == 0) return;
        if (IsOwnWindow(hwnd)) return;   // our own windows: leave things as they are

        nint previous = _activeClient;
        nint active = _clientHandles.Contains(hwnd) ? hwnd : 0;
        bool changed = active != _activeClient;
        _activeClient = active;
        if (active != 0 || previous != 0)
        {
            var stamp = DateTime.UtcNow;                  // memory cleaner: the client you were in, and the one you are in, count as just used
            if (previous != 0 && changed) _lastActiveAt[previous] = stamp;
            if (active != 0) _lastActiveAt[active] = stamp;
        }

        if (changed) Log.Debug("FOCUS", $"active EVE client: {(previous == 0 ? "none" : Log.Win(previous))} -> {(active == 0 ? "none (" + Log.Win(hwnd) + " is in front)" : Log.Win(active))}");
        if (active != 0)
        {
            _lastActive = active;
            _everFocused.Add(active);
        }
        if (changed && previous != 0 && active != 0) HandleLeave(previous);

        UpdateFocusState(active != 0);
        UpdateBorders();
        ApplyVisibility();
        if (changed || force) ScheduleMinimise(changed);
        if (changed || force) SchedulePerformance(changed);
    }

    private ClientSwitchSettings? ClientSwitchOverride(EveClientWindow client) =>
        _slots.TryGetValue(client.Handle, out int slot) ? _settings.TryGetClientSwitchSettings(slot) : null;

    /// <summary>Minimise a client as soon as you switch away from it, if that is set for it.</summary>
    private void HandleLeave(nint previous)
    {
        var client = _clients.FirstOrDefault(c => c.Handle == previous);
        if (client is null) return;
        var c = client.IsLoginScreen ? null : _settings.TryGetCharacter(client.CharacterName);
        bool minimise = ClientSwitchOverride(client)?.MinimiseOnLeave ?? c?.MinimiseOnLeave ?? false;
        if (minimise && NativeMethods.IsWindow(previous) && !NativeMethods.IsIconic(previous))
        {
            if (NativeMethods.GetForegroundWindow() == previous && !IsPending())
            {
                Log.Debug("WINDOW", $"minimise on leave skipped: {Log.Win(previous)} is still in front");
                return;
            }
            Log.Debug("WINDOW", $"minimise on leave (switching setting) {Log.Win(previous)}");
            NativeMethods.ShowWindowAsync(previous, NativeMethods.SW_SHOWMINNOACTIVE);
        }
    }

    private void UpdateFocusState(bool eveFocused)
    {
        if (!_settings.HideWhenEveNotFocused)
        {
            _hideTimer.Stop();
            _hiddenByFocus = false;
            return;
        }

        if (eveFocused)
        {
            _hideTimer.Stop();
            _hiddenByFocus = false;
        }
        else if (!_hiddenByFocus && !_hideTimer.IsEnabled)
        {
            _hideTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, _settings.HideDelayMs));
            Log.Debug("THUMB", $"EVE lost focus -> thumbnails hide in {_settings.HideDelayMs} ms unless an EVE client comes back");
            _hideTimer.Start();
        }
    }

    private bool ShouldBeVisible(ThumbnailWindow w) =>
        _visible && !_hiddenByFocus &&
        !(_settings.HideActiveThumbnail && w.Client.Handle == _activeClient);

    private void ApplyVisibility()
    {
        foreach (var w in _windows.Values)
        {
            bool show = ShouldBeVisible(w);
            if (show && !w.IsVisible)
            {
                Log.Debug("THUMB", $"show thumbnail '{w.Client.CharacterName}'");
                w.Show();
            }
            else if (!show && w.IsVisible)
            {
                string why = !_visible ? "hidden from the tray" : _hiddenByFocus ? "EVE not in front" : "it is the active client (hide active)";
                Log.Debug("THUMB", $"hide thumbnail '{w.Client.CharacterName}' ({why})");
                w.Hide();
            }
        }
    }

    private void ScheduleMinimise(bool restartTimer)
    {
        if (!_settings.AutoMinimiseInactive)
        {
            _minimiseTimer.Stop();
            return;
        }

        int seconds = Math.Clamp(_settings.AutoMinimiseDelaySeconds, 0, 600);
        if (seconds == 0)
        {
            _minimiseTimer.Stop();
            MinimiseInactive();
        }
        else if (restartTimer || !_minimiseTimer.IsEnabled)
        {
            _minimiseTimer.Stop();
            _minimiseTimer.Interval = TimeSpan.FromSeconds(seconds);
            Log.Debug("WINDOW", $"auto-minimise scheduled in {seconds} s");
            _minimiseTimer.Start();
        }
    }

    /// <summary>Minimises every client except the one in front (or the last one used).</summary>
    private void MinimiseInactive()
    {
        if (!_settings.AutoMinimiseInactive || _clients.Count == 0) return;

        nint keep = IsPending() ? _pendingTarget : _activeClient;   // never minimise the client a switch is heading to
        if (keep == 0 && _settings.AutoMinimiseKeepLastActive)
        {
            keep = _clientHandles.Contains(_lastActive) ? _lastActive : _clients[_clients.Count - 1].Handle;
        }

        foreach (var client in _clients)
        {
            if (client.Handle == keep) continue;
            if (!_settings.AutoMinimiseOnStart && (client.IsLoginScreen || !_everFocused.Contains(client.Handle))) continue;

            var c = client.IsLoginScreen ? null : _settings.TryGetCharacter(client.CharacterName);
            if (c is not null && c.NeverMinimise) continue;
            if (!NativeMethods.IsWindow(client.Handle) || NativeMethods.IsIconic(client.Handle)) continue;
            if (client.Handle == NativeMethods.GetForegroundWindow() && !IsPending()) continue;   // still in front: a failed switch must not minimise it
            Log.Debug("WINDOW", $"auto-minimise {Log.Win(client.Handle)} (keeping {Log.Win(keep)})");
            NativeMethods.ShowWindowAsync(client.Handle, NativeMethods.SW_SHOWMINNOACTIVE);
        }
    }

    // ---------- which characters are known ----------

    public IReadOnlyList<string> RunningCharacters() =>
        _clients.Where(c => !c.IsLoginScreen).Select(c => c.CharacterName).ToList();

    /// <summary>Logged-in clients right now, found with a fresh look at the windows (used by the Thumbnails page scan).</summary>
    public IReadOnlyList<string> ScanCharacters() =>
        _eve.FindClients().Where(c => !c.IsLoginScreen).Select(c => c.CharacterName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Logged-in characters (in the order their clients opened), then every other known character A-Z.</summary>
    public IReadOnlyList<string> KnownCharacters()
    {
        var running = RunningCharacters();
        var others = _settings.Characters.Keys.Where(AppSettings.IsCharacterKey)
            .Concat(_settings.SlotCharacters.Values.Where(v => !string.IsNullOrWhiteSpace(v)))
            .Except(running, StringComparer.OrdinalIgnoreCase)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase);
        return running.Concat(others).ToList();
    }

    // ---------- memory cleaner ----------

    /// <summary>The last automatic clean (or why it is waiting), for the Memory page. "" until the first automatic check that matters.</summary>
    public string AutoCleanNote { get; private set; } = "";

    /// <summary>The text of the last cleaning run ("14:32:10  Trimmed 87 programs; ..."), for the Memory page.</summary>
    public string LastMemoryResult { get; private set; } = "";

    public MemoryUsageStats MemoryStats => _memoryStats;

    public static bool IsAdministrator => MemoryCleaner.IsAdministrator;

    /// <summary>A fresh reading of memory use (also counted in the average / lowest / highest).</summary>
    public MemoryStatus SampleMemory()
    {
        var status = MemoryCleaner.Read();
        _memoryStats.Add(status);
        return status;
    }

    /// <summary>The automatic cleaning timer only runs while an automatic option is on. Every 30 s with a memory limit, otherwise every 60 s.</summary>
    private void ConfigureMemoryTimer()
    {
        _memoryTimer.Stop();
        var m = _state.Memory;
        if (!_state.MemoryCleanerEnabled || !m.AnyAutomatic) return;
        _lastTrimAt = DateTime.UtcNow;                // times count from now
        _lastCacheAt = DateTime.UtcNow;
        _cacheNoAdminLogged = false;
        bool quick = m.TrimAboveUsage || m.ClearCacheAboveUsage || (m.UseProgramLimits && !string.IsNullOrWhiteSpace(m.ProgramLimits));
        // the check itself is one cheap Windows call; the running programs are only listed when something is due
        _memoryTimer.Interval = TimeSpan.FromSeconds(quick ? 5 : 30);
        _memoryTimer.Start();
        Log.Debug("MEMORY", $"automatic cleaning on (checks every {(int)_memoryTimer.Interval.TotalSeconds} s)");
    }

    private async void MemoryTick()
    {
        if (!_state.MemoryCleanerEnabled) return;
        try
        {
            var m = _state.Memory;
            if (!m.AnyAutomatic)
            {
                _memoryTimer.Stop();
                return;
            }
            var now = DateTime.UtcNow;
            var status = SampleMemory();
            bool trim = m.TrimEveryMinutes && now - _lastTrimAt >= TimeSpan.FromMinutes(Math.Max(1, m.TrimMinutes));
            bool cache = m.ClearCacheEvery && now - _lastCacheAt >= TimeSpan.FromMinutes(Math.Max(1, m.CacheMinutes));
            bool thresholdTrim = false;
            if (!trim && m.TrimAboveUsage && status.IsValid && status.LoadPercent >= m.TrimUsagePercent)
            {
                trim = true;
                thresholdTrim = true;
            }
            bool thresholdCache = !cache && m.ClearCacheAboveUsage && status.IsValid && status.LoadPercent >= m.CacheUsagePercent && now - _lastCacheAt >= CacheGap;
            Dictionary<string, int> limits = new();
            bool useLimits = m.UseProgramLimits && MemoryCleaner.TryParseLimits(m.ProgramLimits, out limits, out _) && limits.Count > 0;
            if (!trim && !cache && !thresholdCache && !useLimits) return;
            var messages = new List<string>();
            if (trim)
            {
                var result = thresholdTrim ? await TrimForUsageAsync(m) : await TrimNowAsync(m);
                if (!thresholdTrim) _lastTrimAt = DateTime.UtcNow;
                messages.Add(result.Message);
                var after = SampleMemory();
                AutoCleanNote = $"{DateTime.Now:HH:mm:ss}  Auto trim at {status.LoadPercent}%: {result.Message}" +
                                (after.IsValid ? $" Now {after.LoadPercent}%." : "");
                Log.Debug("MEMORY", $"automatic trim at {status.LoadPercent}% -> {(after.IsValid ? after.LoadPercent + "%" : "?")}");
            }
            if (useLimits)
            {
                var overLimit = await TrimOverLimitsAsync(m, limits);
                if (overLimit is not null) messages.Add(overLimit.Message);
            }
            if (thresholdCache && !cache)
            {
                // like ISLC: only when memory is still high after trimming and the standby cache is big enough to be worth it
                var nowStatus = SampleMemory();
                var lists = MemoryCleaner.IsAdministrator ? MemoryCleaner.ReadCacheLists() : default;
                long minStandby = 1024L * 1048576L;                  // fixed: only clear when the standby cache is over 1 GB
                cache = nowStatus.IsValid && nowStatus.LoadPercent >= m.CacheUsagePercent &&
                        (!lists.Ok || lists.StandbyBytes >= minStandby);
            }
            if (cache)
            {
                if (MemoryCleaner.IsAdministrator) messages.Add((await ClearCacheNowAsync()).Message);
                else
                {
                    _lastCacheAt = DateTime.UtcNow;                  // not an error: it just needs administrator, and only says so once
                    if (!_cacheNoAdminLogged)
                    {
                        _cacheNoAdminLogged = true;
                        Log.Write("Memory cleaner: clearing the system cache needs the app to run as administrator, so it is skipped.");
                    }
                }
            }
            if (m.ShowNotification && messages.Count > 0) Toast?.Invoke("Memory cleaned", string.Join("  ", messages));
        }
        catch (Exception ex)
        {
            Log.Write("Memory cleaner: " + ex.Message);
        }
    }

    /// <summary>
    /// Cleaning runs on its own thread at below-normal priority, so it never competes with the game or the desktop.
    /// </summary>
    private static Task<T> RunLow<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>();
        var thread = new Thread(() =>
        {
            try { done.SetResult(work()); }
            catch (Exception ex) { done.SetException(ex); }
        })
        { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "memory-clean" };
        thread.Start();
        return done.Task;
    }

    /// <summary>What a trim may touch right now. Call on the UI thread.</summary>
    private static TrimScope NewScope(IReadOnlySet<string>? only = null, bool explicitNames = false, bool honourNeverList = true)
    {
        return new TrimScope
        {
            OnlyNames = only,
            Explicit = explicitNames,
            HonourNeverList = honourNeverList
        };
    }

    /// <summary>Memory use is over the limit: trim the biggest programs first, one at a time, until it is back under.</summary>
    private async Task<CleanResult> TrimForUsageAsync(MemoryCleanerSettings settings)
    {
        var now = DateTime.UtcNow;
        foreach (var key in _pidTrimmedAt.Where(x => now - x.Value > ThresholdCooldown).Select(x => x.Key).ToList()) _pidTrimmedAt.Remove(key);

        var scope = NewScope();
        scope.CoolingPids = new HashSet<int>(_pidTrimmedAt.Keys);
        scope.StopBelowPercent = settings.TrimUsagePercent;
        var result = await RunLow(() => MemoryCleaner.TrimWorkingSets(settings, scope));
        var trimmedAt = DateTime.UtcNow;
        foreach (int pid in scope.TrimmedPids) _pidTrimmedAt[pid] = trimmedAt;
        LearnTrimRatio(result);
        RememberMemoryResult(result);
        return result;
    }

    /// <summary>Trims the working set of the running programs (see MemoryCleaner). Used by the button and by the automatic options.</summary>
    public async Task<CleanResult> TrimNowAsync(MemoryCleanerSettings settings)
    {
        var scope = NewScope();
        var result = await RunLow(() => MemoryCleaner.TrimWorkingSets(settings, scope));
        LearnTrimRatio(result);
        RememberMemoryResult(result);
        return result;
    }

    /// <summary>After a real trim, remember how much of what was trimmed really came back, so the estimate gets closer each time.</summary>
    private void LearnTrimRatio(CleanResult result)
    {
        if (!result.Ok || result.TrimmedBytes < 100L * 1048576) return;
        double sample = Math.Clamp(result.FreedBytes / (double)result.TrimmedBytes, 0.02, 1.0);
        _trimRatio = _trimRatio <= 0 ? sample : (_trimRatio + sample) / 2;
    }

    /// <summary>What Trim Programs would reach right now: the memory held by the programs it would trim (nothing is trimmed).</summary>
    public async Task<TrimEstimate> EstimateTrimAsync(MemoryCleanerSettings settings)
    {
        var scope = NewScope();
        var result = await RunLow(() => MemoryCleaner.TrimWorkingSets(settings, scope, dryRun: true));
        return new TrimEstimate(result.TrimmedBytes, result.Count, _trimRatio);
    }

    /// <summary>The size of what is on the clipboard, read on a background thread.</summary>
    public Task<ClipboardInfo> ReadClipboardAsync() => RunLow(MemoryCleaner.ReadClipboard);

    /// <summary>Trims one program (the Trim button next to it in Top Programs): its size and the never-trim list don't matter.</summary>
    public async Task<CleanResult> TrimProgramAsync(string name, MemoryCleanerSettings settings)
    {
        var scope = NewScope(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { name }, explicitNames: true, honourNeverList: false);
        var result = await RunLow(() => MemoryCleaner.TrimWorkingSets(settings, scope));
        RememberMemoryResult(result);
        return result;
    }

    /// <summary>Trims programs over their own limit. Null if none were over.</summary>
    private async Task<CleanResult?> TrimOverLimitsAsync(MemoryCleanerSettings settings, Dictionary<string, int> limits)
    {
        var usage = await RunLow(MemoryCleaner.Usage);
        var over = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in limits)
        {
            if (!usage.TryGetValue(pair.Key, out var u) || u.Bytes <= pair.Value * 1048576L) continue;
            over.Add(pair.Key);
        }
        if (over.Count == 0) return null;
        var scope = NewScope(over, explicitNames: true);       // the never-trim list still wins
        var result = await RunLow(() => MemoryCleaner.TrimWorkingSets(settings, scope));
        RememberMemoryResult(result);
        return result;
    }

    /// <summary>Top programs by memory, with a trend and a "growing" flag. Only runs while the Memory page is open.</summary>
    public async Task<IReadOnlyList<ProgramUsage>> SampleProgramsAsync(int top)
    {
        var usage = await RunLow(MemoryCleaner.Usage);
        var now = DateTime.UtcNow;
        foreach (string gone in _programHistory.Keys.Where(k => !usage.ContainsKey(k)).ToList()) _programHistory.Remove(gone);
        var rows = new List<ProgramUsage>();
        foreach (var pair in usage.OrderByDescending(p => p.Value.Bytes))
        {
            if (!_programHistory.TryGetValue(pair.Key, out var history))
            {
                history = new List<(DateTime At, long Bytes)>();
                _programHistory[pair.Key] = history;
            }
            history.Add((now, pair.Value.Bytes));
            if (history.Count > 40) history.RemoveAt(0);                      // about 6 minutes at one reading every 10 s
            if (rows.Count < top)
            {
                var (trend, growing) = TrendOf(history);
                rows.Add(new ProgramUsage(pair.Key, pair.Value.Bytes, pair.Value.Count, trend, growing));
            }
        }
        return rows;
    }

    private static (string Trend, bool Growing) TrendOf(List<(DateTime At, long Bytes)> history)
    {
        if (history.Count < 3) return ("", false);
        var latest = history[^1];
        var reference = history[0];
        for (int i = history.Count - 2; i >= 0; i--)
        {
            if ((latest.At - history[i].At).TotalSeconds >= 60) { reference = history[i]; break; }   // the newest reading that is at least a minute old
        }
        long change = latest.Bytes - reference.Bytes;
        long small = Math.Max(10L * 1048576, reference.Bytes / 33);                                   // under 10 MB or about 3%: no change worth showing
        string trend = Math.Abs(change) < small ? "–" : change > 0 ? "▲" : "▼";
        // a possible leak: at least 10 readings over 2.5 minutes or more, mostly rising, never dropping much, and up by 50 MB and 8%
        bool growing = false;
        var first = history[0];
        if (history.Count >= 10 && (latest.At - first.At).TotalSeconds >= 150)
        {
            int rises = 0;
            bool bigDrop = false;
            for (int i = 1; i < history.Count; i++)
            {
                long step = history[i].Bytes - history[i - 1].Bytes;
                if (step >= 0) rises++;
                if (step < -(history[i - 1].Bytes / 20)) bigDrop = true;
            }
            long grown = latest.Bytes - first.Bytes;
            growing = !bigDrop && rises >= (history.Count - 1) * 3 / 4 && grown >= 50L * 1048576 && grown >= first.Bytes / 12;
        }
        return (trend, growing);
    }

    /// <summary>Flushes Windows' file cache and standby lists (needs administrator rights).</summary>
    public async Task<CleanResult> ClearCacheNowAsync()
    {
        bool aggressive = _state.Memory.CacheAggressive;
        var result = await RunLow(() => MemoryCleaner.ClearSystemCache(aggressive));
        _lastCacheAt = DateTime.UtcNow;
        RememberMemoryResult(result);
        return result;
    }

    /// <summary>Closes and restarts Windows Explorer (the taskbar, the desktop and File Explorer windows).</summary>
    public async Task<CleanResult> RestartExplorerAsync()
    {
        Log.Debug("MEMORY", "restarting Windows Explorer");
        var result = await RunLow(MemoryCleaner.RestartExplorer);
        LastMemoryResult = $"{DateTime.Now:HH:mm:ss}  {result.Message}";
        Log.Debug("MEMORY", $"{(result.Ok ? "ok" : "failed")}: {result.Message}");
        return result;
    }

    /// <summary>What every clean since the app started has given back, for the Memory page ("" until something has been cleaned).</summary>
    public string SessionSummary =>
        _sessionCleans == 0 ? "" :
        $"Since the app started: {_sessionCleans} clean{(_sessionCleans == 1 ? "" : "s")}, about {MemoryCleaner.FormatMb(_sessionFreed)} returned to available memory in total.";

    private void RememberMemoryResult(CleanResult result)
    {
        LastMemoryResult = $"{DateTime.Now:HH:mm:ss}  {result.Message}";
        if (result.Ok)
        {
            _sessionCleans++;
            _sessionFreed += result.FreedBytes;
        }
        Log.Debug("MEMORY", $"{(result.Ok ? "ok" : "failed")}: {result.Message}");     // counts and sizes only: no program names are ever logged
    }

    /// <summary>Starts a second copy of the app with administrator rights (Windows asks first). The caller then closes this one.</summary>
    /// <summary>Keeps the "start as administrator" task in line with the setting. Only works while running as admin. Runs in the background.</summary>
    private void SyncAdminTask()
    {
        if (!MemoryCleaner.IsAdministrator) return;
        bool want = _state.AlwaysAdmin;
        string? exe = Environment.ProcessPath;
        Task.Run(() =>
        {
            try
            {
                if (want)
                {
                    if (string.IsNullOrEmpty(exe)) return;
                    if (AdminTaskService.Create(exe, out string error)) return;
                    Log.Write("Always start as administrator: couldn't set up the scheduled task (" + error + ").");
                    Dispatcher.UIThread.Post(new Action(() =>
                    {
                        _state.AlwaysAdmin = false;
                        ProfileStore.SaveState(_state);
                        _settingsWindow?.ShowAdminTaskFailed(error);
                        Toast?.Invoke(AppInfo.Name, "Couldn't set up starting as administrator: " + error);
                    }));
                }
                else if (AdminTaskService.Exists())
                {
                    if (!AdminTaskService.Remove(out string error)) Log.Write("Couldn't remove the scheduled task (" + error + ").");
                }
            }
            catch (Exception ex)
            {
                Log.Write("Always start as administrator: " + ex.Message);
            }
        });
    }

    public bool RestartAsAdministrator(out string error, bool always = false)
    {
        error = "";
        try
        {
            string? exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe))
            {
                error = "Couldn't find the program file.";
                return false;
            }
            var start = new System.Diagnostics.ProcessStartInfo(exe, $"--after-pid {Environment.ProcessId}" + (always ? " --always-admin" : ""))
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = System.IO.Path.GetDirectoryName(exe) ?? ""
            };
            System.Diagnostics.Process.Start(start)?.Dispose();
            return true;
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            error = "The administrator prompt was cancelled.";
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    // ---------- settings ----------

    private string _loggedSettings = "";
    private string _loggedState = "";

    /// <summary>Detailed log: every setting that changed since the last time (name: old -> new).</summary>
    private void LogChanges(string area, ref string before, object now)
    {
        string json = System.Text.Json.JsonSerializer.Serialize(now);
        if (!Log.Verbose && !Log.DebugToMain) { before = json; return; }
        if (before.Length > 0 && before != json)
        {
            try
            {
                using var oldDoc = System.Text.Json.JsonDocument.Parse(before);
                using var newDoc = System.Text.Json.JsonDocument.Parse(json);
                foreach (var property in newDoc.RootElement.EnumerateObject())
                {
                    if (property.NameEquals("LogSalt")) continue;
                    string newText = property.Value.GetRawText();
                    string oldText = oldDoc.RootElement.TryGetProperty(property.Name, out var old) ? old.GetRawText() : "(none)";
                    if (newText == oldText) continue;
                    Log.Debug(area, newText.Length + oldText.Length > 240
                        ? $"'{property.Name}' changed"
                        : $"'{property.Name}': {oldText} -> {newText}");
                }
            }
            catch (Exception ex)
            {
                Log.Debug(area, "couldn't compare settings: " + ex.Message);
            }
        }
        before = json;
    }

    public void ApplySettings()
    {
        _scanDirty = true;
        RegisterLogNames();
        LogChanges("SETTINGS", ref _loggedSettings, _settings);
        LogChanges("APPSTATE", ref _loggedState, _state);
        _scanTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(_settings.RefreshMilliseconds, 500, 10000));
        LogSettings("settings applied");

        foreach (var w in _windows.Values)
        {
            if (!_meta.TryGetValue(w, out var meta)) continue;
            var (width, height) = SizeFor(meta.LayoutKey);
            w.Width = width;
            w.Height = height;
            w.SetAlwaysOnTop(_settings.AlwaysOnTop);
            w.RefreshThumbnail();   // picks up the opacity setting
            ApplyStyle(w);
        }

        if (!_settings.HideWhenEveNotFocused)
        {
            _hideTimer.Stop();
            _hiddenByFocus = false;
        }

        ConfigureLogs();
        UpdateBorders();
        ApplyVisibility();
        RegisterHotkeys();
    }

    /// <summary>The logs never show a character or profile name, only a code: tell the log which names to replace.</summary>
    private void RegisterLogNames()
    {
        foreach (string name in _settings.Characters.Keys.Where(AppSettings.IsCharacterKey)) Log.RegisterPilot(name);
        foreach (string name in _settings.AllGroupCharacters()) Log.RegisterPilot(name);
        foreach (string name in _settings.ClientOrder) Log.RegisterPilot(name);
        foreach (string name in _settings.SlotCharacters.Values) Log.RegisterPilot(name);
        Log.RegisterProfile(_state.ActiveProfile);
        foreach (string name in ProfileStore.List()) Log.RegisterProfile(name);
    }

    /// <summary>Detailed log: the settings that change what happens when you switch clients.</summary>
    private void LogSettings(string why)
    {
        if (!Log.Verbose && !Log.DebugToMain) return;
        RegisterLogNames();            // so no name can reach the log before it has been registered
        var s = _settings;
        Log.Debug("SETTINGS", $"{why}: profile '{_state.ActiveProfile}'" +
            $" | auto-minimise {(s.AutoMinimiseInactive ? $"ON delay {s.AutoMinimiseDelaySeconds}s keepLast {s.AutoMinimiseKeepLastActive} onStart {s.AutoMinimiseOnStart}" : "off")}" +
            $" | hide active {s.HideActiveThumbnail} | hide when EVE not in front {s.HideWhenEveNotFocused} ({s.HideDelayMs} ms)" +
            $" | highlight {s.HighlightActive} | always on top {s.AlwaysOnTop} | clickable characters {s.ThumbnailsClickable} logins {s.LoginScreensClickable}" +
            $" | hotkeys only in EVE {s.HotkeysOnlyInEve} pass-through {s.HotkeyPassThrough} | scan {s.RefreshMilliseconds} ms");
        foreach (var pair in s.Characters.Where(p => AppSettings.IsCharacterKey(p.Key) &&
                     (p.Value.ActivateAction != "None" || p.Value.MinimiseOnLeave || p.Value.NeverMinimise || p.Value.ExcludeFromCycling)))
        {
            var c = pair.Value;
            Log.Debug("SETTINGS", $"  '{pair.Key}': on switch-to {c.ActivateAction}, minimise on leave {c.MinimiseOnLeave}, never minimise {c.NeverMinimise}, skipped by cycling {c.ExcludeFromCycling}");
        }
    }

    /// <summary>Turns detailed (admin) logging on or off and remembers it (tray menu / settings).</summary>
    public void SetDebugLogging(bool on)
    {
        _state.DebugLogging = on;
        Log.PerSessionFiles = _state.DebugLogMode == "PerSession";
        Log.Verbose = on;
        ProfileStore.SaveState(_state);
        if (on)
        {
            _lastClientList = "";
            Log.Trace("APP", $"full operational trace enabled; profile='{_state.ActiveProfile}'; switcher={_state.SwitcherEnabled}; memoryCleaner={_state.MemoryCleanerEnabled}; windows={_windows.Count}; clients={_clients.Count}");
            LogSettings("current settings");
            Refresh();
        }
    }

    private void ConfigureLogs()
    {
        _logs.Configure(new LogConfig(
            _settings.NotificationsEnabled || _settings.ShowSystemName,       // alerts on = log monitoring on
            (_settings.GameLogFolder ?? "").Trim(),
            (_settings.ChatLogFolder ?? "").Trim(),
            250,                                                              // check for new lines four times a second
            _settings.LogWatchAttack,
            _settings.LogWatchMiningIdle,
            _settings.LogWatchCrystalBroke,
            _settings.LogWatchFleetFollow,
            _settings.LogWatchMiningCompression,
            _settings.LogWatchConversationInvite,
            _settings.LogWatchDecloak,
            _settings.LogWatchFleetRegroup,
            _settings.LogWatchWarpScram,
            _settings.LogWatchWarpBubble,
            _settings.LogWatchCloakFailed,
            _settings.LogWatchFleetInvite,
            _settings.ShowSystemName,
            true                                                                // always read Local chat logs for map character tracking
        ));

        // the alert reads the same intel chat channels as the scanner window
        var feed = IntelLogFeed.For(_settings);
        if (!ReferenceEquals(feed, _intelFeed))
        {
            _intelFeed = feed;
            _intelSerial = 0;
        }
    }

    public void OpenSettings(bool activate = true)
    {
        if (_settingsWindow is not null)
        {
            // the window is no longer always on top: bring it back to the front (and out of the taskbar if minimised)
            if (_settingsWindow.WindowState == WindowState.Minimized) _settingsWindow.WindowState = WindowState.Normal;
            if (activate) _settingsWindow.Activate();
              return;
        }

        _recordingHotkey = false;
        Log.Debug("CONFIG", "Configuration window opened");
        var dialog = new SettingsWindow(this);
        _settingsWindow = dialog;
        UpdateHotkeySuspension();        // paused (so the hotkey boxes can record any key) unless the hotkeys are set to keep working here

        //  a normal window, not a modal dialog. A modal dialog makes WPF disable every other window of the app, and that
        // includes the thumbnails, so they could not be clicked (or moved) while Configuration was open.
        dialog.Closed += (_, _) =>
        {
            Log.Debug("CONFIG", "Configuration window closed");
            _settingsWindow = null;
            _recordingHotkey = false;
            UpdateHotkeySuspension();
            RegisterHotkeys();
            ScheduleTrim(3000);                        // the Configuration window is the biggest thing the app ever builds: give it back
        };
        dialog.Show();
          if (activate) dialog.Activate();
    }

    // ----- called by the settings window -----

    /// <summary>APPLY: put these settings into the running session. Nothing is written to the config file.</summary>
    public void ApplyFromDialog(string profile, AppSettings settings, AppState global)
    {
        ApplyGlobal(global);

        if (profile.Equals(_state.ActiveProfile, StringComparison.OrdinalIgnoreCase))
        {
            MergeLiveGeometry(settings);
            _settings.CopyFrom(settings);
        }
        else
        {
            foreach (nint handle in _windows.Keys.ToList()) CloseWindow(handle, false);
            _inherit.Clear();
            _settings = settings;
            _state.ActiveProfile = profile;
        }

        _sessionOnly = true;
        ApplySettings();
        _visible = _state.SwitcherEnabled;
        UpdateHotkeySuspension();
        if (_state.SwitcherEnabled) Refresh();
    }

    /// <summary>SAVE: write every edited profile to its file, make the shown profile the active one, and run it.</summary>
    public void SaveFromDialog(IReadOnlyDictionary<string, AppSettings> edited, string shown, AppState global)
    {
        ApplyGlobal(global);
        bool same = shown.Equals(_state.ActiveProfile, StringComparison.OrdinalIgnoreCase);

        AppSettings? running = null;
        foreach (var pair in edited)
        {
            bool isShown = pair.Key.Equals(shown, StringComparison.OrdinalIgnoreCase);
            if (!isShown && !ProfileStore.Exists(pair.Key)) continue;

            var copy = pair.Value.Clone();
            if (isShown)
            {
                if (same) MergeLiveGeometry(copy);
                running = copy;
            }
            ProfileStore.Save(pair.Key, copy);
        }

        if (running is not null)
        {
            if (same)
            {
                _settings.CopyFrom(running);
            }
            else
            {
                foreach (nint handle in _windows.Keys.ToList()) CloseWindow(handle, false);
                _inherit.Clear();
                _settings = running;
                _state.ActiveProfile = shown;
            }
        }

        _sessionOnly = false;
        ProfileStore.SaveState(_state);
        ApplySettings();
        _visible = _state.SwitcherEnabled;
        UpdateHotkeySuspension();
        if (_state.SwitcherEnabled) Refresh();
    }

    /// <summary>Throw away anything that was only applied: go back to what is in the config files.</summary>
    public void RevertToSaved()
    {
        var disk = ProfileStore.LoadState();
        bool sameProfile = disk.ActiveProfile.Equals(_state.ActiveProfile, StringComparison.OrdinalIgnoreCase);

        _state.NextProfileHotkey = disk.NextProfileHotkey;
        _state.PreviousProfileHotkey = disk.PreviousProfileHotkey;
        _state.ProfileHotkeys = new Dictionary<string, string>(disk.ProfileHotkeys);
        _state.RunOnStartup = disk.RunOnStartup;
        StartupService.Set(_state.RunOnStartup);
        _state.DebugLogging = disk.DebugLogging;
        _state.DebugLogs = disk.DebugLogs;
        _state.DebugLogMode = disk.DebugLogMode;
        _state.PinTrayIcon = disk.PinTrayIcon;
        _state.AutoUpdate = disk.AutoUpdate;
        _state.AlwaysAdmin = disk.AlwaysAdmin;
        SyncAdminTask();
        _state.Memory = disk.Memory.Clone();
        ConfigureMemoryTimer();
        _state.SuspendHotkey = disk.SuspendHotkey;
        _state.NextDesktopHotkey = disk.NextDesktopHotkey;
        _state.PreviousDesktopHotkey = disk.PreviousDesktopHotkey;
        _state.DisabledClients = new List<string>(disk.DisabledClients);
        CopyPerformanceChoices(disk.Performance);
        Log.PerSessionFiles = disk.DebugLogMode == "PerSession";
        Log.DebugToMain = disk.DebugLogs;
        Log.Verbose = disk.DebugLogging;

        var saved = ProfileStore.Exists(disk.ActiveProfile) ? ProfileStore.Load(disk.ActiveProfile) : new AppSettings();
        if (sameProfile)
        {
            _settings.CopyFrom(saved);
        }
        else
        {
            foreach (nint handle in _windows.Keys.ToList()) CloseWindow(handle, false);
            _inherit.Clear();
            _settings = saved;
            _state.ActiveProfile = disk.ActiveProfile;
        }

        _sessionOnly = false;
        ApplySettings();
        _visible = _state.SwitcherEnabled;
        UpdateHotkeySuspension();
        if (_state.SwitcherEnabled) Refresh();
    }

    public void NotifyProfileRenamed(string oldName, string newName)
    {
        if (_state.ActiveProfile.Equals(oldName, StringComparison.OrdinalIgnoreCase)) _state.ActiveProfile = newName;
    }

    private void ApplyGlobal(AppState global)
    {
        _state.NextProfileHotkey = global.NextProfileHotkey;
        _state.PreviousProfileHotkey = global.PreviousProfileHotkey;
        _state.ProfileHotkeys = new Dictionary<string, string>(global.ProfileHotkeys);
        _state.RunOnStartup = global.RunOnStartup;
        StartupService.Set(_state.RunOnStartup);
        _state.DebugLogging = global.DebugLogging;
        _state.DebugLogs = global.DebugLogs;
        _state.DebugLogMode = global.DebugLogMode;
        _state.PinTrayIcon = global.PinTrayIcon;
        _state.AutoUpdate = global.AutoUpdate;
        if (_state.AlwaysAdmin != global.AlwaysAdmin)
        {
            _state.AlwaysAdmin = global.AlwaysAdmin;
            SyncAdminTask();
        }
        _state.Memory = global.Memory.Clone();
        ConfigureMemoryTimer();
        _state.SuspendHotkey = global.SuspendHotkey;
        _state.NextDesktopHotkey = global.NextDesktopHotkey;
        _state.PreviousDesktopHotkey = global.PreviousDesktopHotkey;
        _state.DisabledClients = new List<string>(global.DisabledClients);
        CopyPerformanceChoices(global.Performance);
        Log.PerSessionFiles = global.DebugLogMode == "PerSession";
        Log.DebugToMain = global.DebugLogs;
        Log.Verbose = global.DebugLogging;
        if (_state.PinTrayIcon) TrayPinService.Promote();
    }

    /// <summary>Keeps positions the app saved while Configuration was open, so the window's older copy doesn't overwrite them.</summary>
    private void MergeLiveGeometry(AppSettings incoming)
    {
        foreach (var pair in _settings.Characters)
        {
            var live = pair.Value;
            if (!incoming.Characters.TryGetValue(pair.Key, out var c))
            {
                if (AppSettings.IsCharacterKey(pair.Key)) continue;      // removed in the window: stays removed
                c = incoming.GetOrAddCharacter(pair.Key);
            }
            c.Left = live.Left;
            c.Top = live.Top;
            if (c.Width <= 0 && c.Height <= 0)
            {
                c.Width = live.Width;
                c.Height = live.Height;
            }
        }
        foreach (var slot in _settings.SlotCharacters) incoming.SlotCharacters[slot.Key] = slot.Value;
        incoming.SavedAccountSlots = new Dictionary<string, int>(_settings.SavedAccountSlots, StringComparer.OrdinalIgnoreCase);

        // "Reset order" and saved-order edits act at once while the window is open: the live values win
        incoming.ClientOrderResetPending = _settings.ClientOrderResetPending;
        if (_settings.ClientOrderMode == AppSettings.OrderSaved && incoming.ClientOrderMode == AppSettings.OrderSaved)
            incoming.ClientOrder = new List<string>(_settings.ClientOrder);
    }

    // ---------- profiles ----------

    public void SwitchProfile(string name)
    {
        if (name.Equals(_state.ActiveProfile, StringComparison.OrdinalIgnoreCase) || !ProfileStore.Exists(name)) return;
        Log.RegisterProfile(name);
        Log.Debug("PROFILE", $"switching profile '{_state.ActiveProfile}' -> '{name}'");

        foreach (nint handle in _windows.Keys.ToList()) CloseWindow(handle, false);
        _inherit.Clear();

        _settings = ProfileStore.Load(name);
        _state.ActiveProfile = name;
        _sessionOnly = false;
        ProfileStore.SaveState(_state);

        ApplySettings();
        _visible = _state.SwitcherEnabled;
        UpdateHotkeySuspension();
        if (_state.SwitcherEnabled) Refresh();

        // the Configuration window shows the same profile list: it follows the switch
        _settingsWindow?.FollowActiveProfile(name);
    }

    private void CycleProfile(int direction)
    {
        var names = ProfileStore.List();
        if (names.Count < 2) return;
        int index = 0;
        for (int i = 0; i < names.Count; i++)
        {
            if (names[i].Equals(_state.ActiveProfile, StringComparison.OrdinalIgnoreCase)) index = i;
        }
        SwitchProfile(names[((index + direction) % names.Count + names.Count) % names.Count]);
    }

    // ---------- hotkeys ----------

    private void RegisterHotkeys()
    {
        _hotkeys.UnregisterAll();
        _hotkeys.PassThrough = _settings.HotkeyPassThrough;
        _hotkeys.Gate = _settings.HotkeysOnlyInEve
            ? () => (_pendingTarget != 0 && Log.Ms <= _pendingUntil) || Array.IndexOf(_clientSnap, NativeMethods.GetForegroundWindow()) >= 0   // read-only: runs on the hotkey thread
            : null;
        UpdateHotkeySuspension();

        var invalid = new List<string>();

        void Register(string? text, string what, Action action)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            if (!_hotkeys.Register(text, action, what)) invalid.Add(what + ": " + text);
            else Log.Debug("HOTKEY", $"registered '{text}' = {what}");
        }

        Register(_settings.CycleForwardHotkey, "Next client", () => Cycle(1));
        Register(_settings.CycleBackHotkey, "Previous client", () => Cycle(-1));
        Register(_settings.CycleLoginForwardHotkey, "Next login screen", () => Cycle(1, true));
        Register(_settings.CycleLoginBackHotkey, "Previous login screen", () => Cycle(-1, true));

        // only the chosen mode's jump-to keys are registered; the other mode's keys stay saved in the profile
        if (_settings.SwitchingMode == AppSettings.ModeClient)
        {
            foreach (var pair in _settings.ActiveSlotHotkeys())        // the client-hotkey group in use
            {
                if (!int.TryParse(pair.Key, out int slot) || slot < 1) continue;
                Register(pair.Value, "Client " + slot, () => ActivateSlot(slot));
            }
        }
        else
        {
            // Character mode: the same key may be given to several characters. Windows only accepts one
            // registration per key, so a shared key is registered once and works out which character it means
            // when it is pressed (and says so when two of them are logged in at once).
            var shared = new List<(string Key, List<string> Names)>();
            foreach (var pair in _settings.Characters)
            {
                string name = pair.Key;
                if (!AppSettings.IsCharacterKey(name)) continue;
                string key = pair.Value.Hotkey;
                if (string.IsNullOrWhiteSpace(key)) continue;
                int at = -1;
                for (int g = 0; g < shared.Count; g++)
                    if (HotkeyParser.SameKeys(key, shared[g].Key)) { at = g; break; }
                if (at < 0) shared.Add((key, new List<string> { name }));
                else shared[at].Names.Add(name);
            }
            foreach (var group in shared)
            {
                if (group.Names.Count == 1)
                {
                    string only = group.Names[0];
                    Register(group.Key, only, () => ActivateCharacter(only));
                }
                else
                {
                    string owner = string.Join(", ", group.Names);
                    var names = group.Names;
                    Register(group.Key, owner, () => ActivateCharacterShared(group.Key, names));
                }
            }
        }

        Register(_state.NextDesktopHotkey, "Next desktop", () => SwitchDesktop(1));
        Register(_state.PreviousDesktopHotkey, "Previous desktop", () => SwitchDesktop(-1));
        Register(_state.NextProfileHotkey, "Next profile", () => CycleProfile(1));
        Register(_state.PreviousProfileHotkey, "Previous profile", () => CycleProfile(-1));
        foreach (var pair in _state.ProfileHotkeys)
        {
            string profile = pair.Key;
            Register(pair.Value, "Profile " + profile, () => SwitchProfile(profile));
        }

        // the pause / resume hotkey lives on its own, so it keeps working while every other hotkey is paused
        _toggleKeys.UnregisterAll();
        if (!string.IsNullOrWhiteSpace(_state.SuspendHotkey))
        {
            if (_toggleKeys.Register(_state.SuspendHotkey, ToggleHotkeysSuspended, "Pause / resume hotkeys")) Log.Debug("HOTKEY", $"registered '{_state.SuspendHotkey}' = Pause / resume hotkeys");
            else invalid.Add("Pause / resume hotkeys: " + _state.SuspendHotkey);
        }

        // the text couldn't be turned into a key (unlike a hot key Windows refused, which is reported per binding by the hotkey service)
        if (invalid.Count > 0) Log.Write("Hotkeys with text that isn't a supported key (these won't work): " + string.Join("; ", invalid));
    }

    /// <summary>Pauses every hotkey (so the keys type normally) or turns them back on. A badge shows while they are paused.</summary>
    public void ToggleHotkeysSuspended()
    {
        HotkeysSuspended = !HotkeysSuspended;
        UpdateHotkeySuspension();
        Log.Debug("HOTKEY", HotkeysSuspended ? "hotkeys paused" : "hotkeys resumed");
        if (HotkeysSuspended)
        {
            if (_pausedBadge is null)
            {
                _pausedBadge = new StatusBadgeWindow("HOTKEYS PAUSED");
                _pausedBadge.Show();
            }
        }
        else
        {
            _pausedBadge?.Close();
            _pausedBadge = null;
        }
    }

    /// <summary>Next / previous Windows virtual desktop: sends Ctrl+Win+Right / Left.</summary>
    private void SwitchDesktop(int direction)
    {
        const byte LCtrl = 0xA2, LWin = 0x5B, LShift = 0xA0, RShift = 0xA1, LAlt = 0xA4, RAlt = 0xA5;
        const uint ExtendedKey = 0x1;
        byte arrow = direction > 0 ? (byte)0x27 : (byte)0x25;
        Log.Debug("DESKTOP", direction > 0 ? "next virtual desktop" : "previous virtual desktop");
        NativeMethods.keybd_event(LCtrl, 0, 0, UIntPtr.Zero);
        NativeMethods.keybd_event(LWin, 0, 0, UIntPtr.Zero);
        // a held Alt or Shift (part of your own hotkey) would stop Windows recognising Ctrl+Win+arrow
        foreach (byte held in new[] { LAlt, RAlt, LShift, RShift })
        {
            if (NativeMethods.GetAsyncKeyState(held) < 0) NativeMethods.keybd_event(held, 0, NativeMethods.KEYEVENTF_KEYUP, UIntPtr.Zero);
        }
        NativeMethods.keybd_event(arrow, 0, ExtendedKey, UIntPtr.Zero);
        NativeMethods.keybd_event(arrow, 0, ExtendedKey | NativeMethods.KEYEVENTF_KEYUP, UIntPtr.Zero);
        NativeMethods.keybd_event(LWin, 0, NativeMethods.KEYEVENTF_KEYUP, UIntPtr.Zero);
        NativeMethods.keybd_event(LCtrl, 0, NativeMethods.KEYEVENTF_KEYUP, UIntPtr.Zero);
    }

    private bool IsCyclable(EveClientWindow client, bool loginsOnly = false)
    {
        if (loginsOnly) return client.IsLoginScreen;
        if (client.IsLoginScreen) return _settings.CycleIncludeLoginScreens;
        var c = _settings.TryGetCharacter(client.CharacterName);
        return c is null || !c.ExcludeFromCycling;
    }

    /// <summary>The client list for hotkeys: the last scan, unless a client has closed since (then rescan).</summary>
    private List<EveClientWindow> CurrentClients()
    {
        var list = _clients.Where(c => NativeMethods.IsWindow(c.Handle)).ToList();
        if (list.Count == 0 || list.Count != _clients.Count) list = OrderClients(EnabledOnly(_eve.FindClients())).ToList();
        return list;
    }

    private static int IndexOf(List<EveClientWindow> list, nint handle)
    {
        if (handle == 0) return -1;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].Handle == handle) return i;
        }
        return -1;
    }

    /// <summary>
    /// Next / previous client in client order. Skips excluded and frozen clients. One press = one switch.
    /// loginsOnly = the login screen hotkeys: only clients that aren't logged in yet.
    /// </summary>
    private void Cycle(int direction, bool loginsOnly = false)
    {
        // v0.19.31: right after a switch to a minimised client, the cycle keys wait until it is back (hard minimum, capped)
        long wait = _restore.CycleWaitMs();
        if (wait > 0)
        {
            Log.Debug("SWITCH", $"cycle press ignored: client still coming back from minimised ({wait} ms left)");
            return;
        }
        var all = CurrentClients();
        int count = all.Count;
        if (count == 0)
        {
            LogNoSwitch("no EVE client is open");
            return;
        }
        if (loginsOnly && !all.Any(c => c.IsLoginScreen))
        {
            LogNoSwitch("no login screen is open");
            return;
        }

        //  work out where you are from the switch in progress (if any), not from a foreground window that
        // Windows hasn't updated yet. Reading the stale window made a press pick the same client again.
        nint current = CurrentClientHandle(out string from);
        int start = IndexOf(all, current);
        //  "current" is only really in front when it comes from the focus or a switch in progress. When you are in
        // another program it is just the last client you used, and that client must not be skipped: with one client (or one
        // client left that can be cycled to) the press used to do nothing at all while EVE wasn't in front.
        bool currentInFront = from == "focus" || from == "switch in progress";
        if (Log.Verbose || Log.DebugToMain)
        {
            // everything needed to see why a press went where it did (or nowhere)
            string order = string.Join(", ", all.Select((c, i) =>
                $"#{i + 1} {(c.IsLoginScreen ? "[login]" : c.CharacterName)}{(IsCyclable(c, loginsOnly) ? "" : " (skipped)")}{(NativeMethods.IsHungAppWindow(c.Handle) ? " (not responding)" : "")}"));
            Log.Debug("SWITCH", $"cycle {(direction > 0 ? "next" : "previous")}{(loginsOnly ? " login screen" : "")} pressed: window in front {Log.Win(NativeMethods.GetForegroundWindow())}; " +
                                $"current {(start >= 0 ? "#" + (start + 1) : "none")} (from {from}, in front {currentInFront}); hotkeys only in EVE {_settings.HotkeysOnlyInEve}; order: {order}");
        }

        int step = direction > 0 ? 1 : -1;
        int position = start >= 0 ? start : (direction > 0 ? -1 : 0);
        string way = (direction > 0 ? "next" : "previous") + (loginsOnly ? " login screen" : "");
        bool failed = false;
        bool switched = false;
        int refused = 0;

        for (int tried = 0; tried < count; tried++)
        {
            position = ((position + step) % count + count) % count;
            var client = all[position];
            if (!IsCyclable(client, loginsOnly))
            {
                Log.Debug("SWITCH", $"  skip #{position + 1} '{client.CharacterName}' (excluded from cycling)");
                continue;
            }
            if (client.Handle == current && currentInFront) continue;
            Log.Debug("SWITCH", $"  try #{position + 1} '{client.CharacterName}'");

            bool ok = SwitchTo(client, out string how);
            if (ok)
            {
                // a successful press is only recorded in the detailed log: writing a file on every press (and holding the key
                // makes 30 a second) is exactly the kind of work a tray app shouldn't do
                Log.Debug("INFO", $"Cycle {way}: from {(start >= 0 ? $"#{start + 1} ({from})" : "nothing")} -> #{position + 1} '{client.CharacterName}' ok ({how})");
                switched = true;
                return;
            }

            failed = true;
            Log.Write($"Cycle {way}: switch to #{position + 1} '{client.CharacterName}' FAILED ({how})");   // failures always reach preview.log

            // one press = one switch. A client that has closed or frozen is stepped over. If Windows refuses a client,
            // the press steps over it once (so one stubborn client can't block the cycle), then stops.
            if (how != "window gone" && how != "not responding")
            {
                if (++refused >= 2)
                {
                    Log.Debug("SWITCH", $"  Windows refused the switch ({how}) twice: this press stops here on purpose");
                    break;
                }
                Log.Debug("SWITCH", $"  Windows refused the switch ({how}): stepping over it");
            }
        }

        if (failed) Log.Debug("INFO", $"Cycle {way}: no switch");
        else if (!switched) LogNoSwitch(loginsOnly
            ? "the only login screen open is already in front"
            : "every client is excluded from cycling, or the only one open is already in front");
    }

    private long _lastNoSwitchLog = -10000;

    /// <summary>A press that switched nothing says why in preview.log (at most once every 3 seconds, so holding the key can't flood it).</summary>
    private void LogNoSwitch(string reason)
    {
        if (Log.Ms - _lastNoSwitchLog < 3000) return;
        _lastNoSwitchLog = Log.Ms;
        Log.Write("Cycle hotkey pressed but nothing was switched: " + reason + ".");
    }

    /// <summary>Brings a client to the front and applies its "when I switch to it" action.</summary>
    private bool SwitchTo(EveClientWindow client, out string how)
    {
        // v0.19.30: a slowed-down client gets its full speed back before it comes to the front, not after
        if (_state.Performance.Enabled)
        {
            NativeMethods.GetWindowThreadProcessId(client.Handle, out uint pid);
            _perf.Boost(_state.Performance, pid);
        }
        bool ok = _eve.Activate(client.Handle, out how);
        _lastActivated = client.Handle;
        if (!ok) return false;
        if (_eve.LastTargetWasMinimised) _restore.Begin(client.Handle);
        _staleUntil = Log.Ms + StaleMs;

        // Windows has accepted the switch. Until it confirms (or 400 ms pass) this client counts as the active one.
        if (NativeMethods.GetForegroundWindow() == client.Handle) ClearPending();
        else SetPending(client.Handle);

        var c = client.IsLoginScreen ? null : _settings.TryGetCharacter(client.CharacterName);
        string? action = ClientSwitchOverride(client)?.ActivateAction ?? c?.ActivateAction;
        if (action == "Maximise")
        {
            Log.Debug("WINDOW", $"switch-to action: ShowWindowAsync(MAXIMIZE) {Log.Win(client.Handle)}");
            NativeMethods.ShowWindowAsync(client.Handle, NativeMethods.SW_MAXIMIZE);
        }
        else if (action == "Restore" && NativeMethods.IsZoomed(client.Handle))
        {
            Log.Debug("WINDOW", $"switch-to action: ShowWindowAsync(RESTORE) {Log.Win(client.Handle)}");
            NativeMethods.ShowWindowAsync(client.Handle, NativeMethods.SW_RESTORE);
        }

        SyncForeground(client.Handle);
        return true;
    }

    private void ActivateClient(nint handle)
    {
        var client = _clients.FirstOrDefault(c => c.Handle == handle);
        if (client is null) return;
        Log.Debug("SWITCH", $"thumbnail clicked: '{client.CharacterName}'");
        if (!SwitchTo(client, out string how)) Log.Write($"Click switch to '{client.CharacterName}' failed ({how})");
    }

    private void ActivateCharacter(string name)
    {
        var client = CurrentClients()
            .FirstOrDefault(c => c.CharacterName.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (client is null)
        {
            Log.Debug("SWITCH", $"character hotkey '{name}': that character isn't logged in");
            return;
        }
        Log.Debug("SWITCH", $"character hotkey -> '{name}'");
        if (!SwitchTo(client, out string how)) Log.Write($"Hotkey switch to '{name}' failed ({how})");
    }

    /// <summary>true while the "two characters share this key" warning is on screen, so key repeat can't stack dialogs.</summary>
    private bool _ambiguousKeyWarningOpen;
    /// <summary>A jump-to key given to several characters. It works only while exactly one of them is logged in;
    /// two logged-in characters with the same key is ambiguous, so it switches nothing and warns - on every press,
    /// so the dead key can't be mistaken for a working one.</summary>
    private async void ActivateCharacterShared(string key, IReadOnlyList<string> names)
    {
        var logged = CurrentClients()
            .Where(c => names.Any(n => n.Equals(c.CharacterName, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        if (logged.Count == 1)
        {
            Log.Debug("SWITCH", $"character hotkey '{key}' -> '{logged[0].CharacterName}'");
            if (!SwitchTo(logged[0], out string how)) Log.Write($"Hotkey switch to '{logged[0].CharacterName}' failed ({how})");
            return;
        }
        if (logged.Count == 0)
        {
            Log.Debug("SWITCH", $"character hotkey '{key}': none of {string.Join(", ", names)} is logged in");
            return;
        }

        string who = string.Join(" and ", logged.Select(c => c.CharacterName));
        Log.Write($"Hotkey '{key}' did nothing: {who} are both logged in and both use it - change one of them in Configuration.");
        if (_ambiguousKeyWarningOpen) return;           // the warning from the previous press is still up
        _ambiguousKeyWarningOpen = true;
        try { await Dialogs.InfoAsync(null, $"This key won't work until it's fixed: {who} are both logged in and both use '{key}'.", "Ambiguous hotkey"); }
        finally { _ambiguousKeyWarningOpen = false; }
    }

    /// <summary>Hotkey for "client N": the client in place N of the client order (login screens count too).</summary>
    private void ActivateSlot(int slot)
    {
        var list = CurrentClients();
        EveClientWindow? client = null;
        for (int i = 0; i < list.Count; i++)
        {
            if (SlotOf(list[i], i) == slot) { client = list[i]; break; }
        }
        if (client is null)
        {
            Log.Write(slot >= 1 && slot <= list.Count
                ? $"Client {slot} hotkey: place {slot} is empty (that client is closed)"
                : $"Client {slot} hotkey: only {list.Count} client(s) open");
            return;
        }
        Log.Debug("SWITCH", $"client {slot} hotkey -> '{client.CharacterName}'");
        if (!SwitchTo(client, out string how)) Log.Write($"Client {slot} hotkey: '{client.CharacterName}' failed ({how})");
    }

    // ---------- log monitoring and notifications ----------

    private void OnSystemChanged(string character, string system)
    {
        var previousSystem = _systems.TryGetValue(character, out var previousLocation) ? previousLocation : "(unknown)";
        Log.Debug("MAP-FOCUS", $"location update: character='{character}' old='{previousSystem}' new='{system}' source=system-monitor");
        _systems[character] = system;
        foreach (var w in _windows.Values)
        {
            if (!w.Client.IsLoginScreen && w.Client.CharacterName.Equals(character, StringComparison.OrdinalIgnoreCase))
                ApplyStyle(w);
        }
    }

    /// <summary>Reads the intel chat channels every two seconds and raises an alert when a report is close
    /// enough to one of the characters that are logged in.</summary>
    private void IntelTick()
    {
        try
        {
            var feed = _intelFeed;
            if (feed is null || !_state.IntelEnabled || !_settings.NotificationsEnabled || !_settings.LogWatchIntel) return;
            var rows = feed.Read();
            if (rows.Count == 0) return;
            if (_intelSerial == 0) { _intelSerial = rows[^1].Serial; return; }   // first run: the files' history is not news
            if (rows[^1].Serial == _intelSerial) return;
            var fresh = rows.Where(r => r.Serial > _intelSerial && r.Time >= DateTime.UtcNow.AddMinutes(-2)).ToList();
            _intelSerial = rows[^1].Serial;
            foreach (var row in fresh) HandleIntel(row);
        }
        catch (Exception ex) { Log.Debug("INTEL", "alert poll failed: " + ex.GetType().Name); }
    }

    private void HandleIntel(IntelLogRow row)
    {
        string body = IntelWindow.Body(row.Line);
        string? system = IntelWindow.FindSystem(body);

        // "clr" (with or without its system) makes the system quiet again: it never alerts, and the next
        // report for it is allowed straight away instead of sitting out the cooldown.
        string tail = body.TrimEnd('*', ' ').Trim();
        if (tail.EndsWith("clr", StringComparison.OrdinalIgnoreCase))
        {
            string clear = system ?? _lastIntelSystem;
            if (clear.Length > 0 && _lastNotified.Remove("intel|" + clear.ToLowerInvariant()))
                Log.Debug("INTEL", $"'{clear}' cleared: its intel cooldown restarts");
            return;
        }
        if (string.IsNullOrWhiteSpace(system)) return;      // a follow-up without a system says nothing about distance
        _lastIntelSystem = system;

        int max = Math.Clamp(_settings.IntelAlertMaxJumps, 0, 25);
        var (best, near) = NearestTo(system, max);
        if (best < 0 || near is null) return;               // no known position, out of range, or a system the map doesn't know

        var now = DateTime.UtcNow;
        string cooldownKey = "intel|" + system.ToLowerInvariant();
        int cooldown = _settings.CooldownFor("intel");
        if (_lastNotified.TryGetValue(cooldownKey, out var last) && (now - last).TotalSeconds < cooldown)
        {
            Log.Debug("INTEL", $"'{system}' report not shown: cooldown ({cooldown} s)");
            return;
        }
        _lastNotified[cooldownKey] = now;

        string distance = best == 0 ? "in your system" : $"{best} jump{(best == 1 ? "" : "s")} away";
        Log.Debug("INTEL", $"'{row.Channel}' report for '{system}' shown ({distance})");
        _alertHex = _settings.NotifyBorderHex;
        Deliver(_settings, $"{near.CharacterName}: intel {system} ({distance})", near.Handle, "intel");
    }

    /// <summary>The logged-in character nearest to the given system and how many gates away it is, using the
    /// intel jump range (and the Ansiblex bridges when they count). (-1, null) = no known position, out of
    /// range, or a system the map doesn't know.</summary>
    private (int Jumps, EveClientWindow? Client) NearestTo(string system, int max)
    {
        var homes = new List<(EveClientWindow Client, string System)>();
        foreach (var client in _clients)
        {
            if (client.IsLoginScreen) continue;
            if (_systems.TryGetValue(client.CharacterName, out string? at) && at is not null) homes.Add((client, at));
        }
        if (homes.Count == 0) return (-1, null);            // no position is known: never guess where you are

        int best = -1;
        EveClientWindow? near = null;
        foreach (var home in homes)
        {
            int jumps = JumpsFrom(system, home.System, max);
            if (jumps >= 0 && (best < 0 || jumps < best)) { best = jumps; near = home.Client; }
        }
        return (best, near);
    }

    /// <summary>zKillboard kills within the intel jump range raise an alert: every kill in range, blue and NPC
    /// losses included. Polls only while the alert is on (the feed answers at most every 6 s); the first run
    /// records the kills already on the board as history, so switching it on never fires a burst of old kills.</summary>
    private async void KillmailTick()
    {
        if (_killPolling) return;
        if (!_settings.NotificationsEnabled || !_settings.LogWatchKillmail)
        {
            if (_killFeed is not null || _killBaseline)
            {
                _killFeed = null;                           // next switch-on starts from a fresh feed and baseline
                _killBaseline = false;
                _knownKills.Clear();
                Log.Debug("KILLMAIL", "alert off: kills are no longer watched");
            }
            return;
        }
        _killPolling = true;
        try
        {
            _killFeed ??= new MapReportFeed();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            var kills = await _killFeed.KillsAsync(cts.Token);

            var fresh = new List<(long SystemId, IntelMapHoverKillmail Kill)>();
            foreach (var (systemId, list) in kills)
                foreach (var kill in list)
                    if (_killBaseline && !_knownKills.Contains(kill.ReportId)) fresh.Add((systemId, kill));
            _knownKills.Clear();                            // kills older than the feed's 15 minutes age out here too
            foreach (var list in kills.Values)
                foreach (var kill in list) _knownKills.Add(kill.ReportId);
            _killBaseline = true;

            foreach (var (systemId, kill) in fresh) HandleKillmail(systemId, kill);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Debug("KILLMAIL", "poll failed: " + ex.GetType().Name); }
        finally { _killPolling = false; }
    }

    /// <summary>One new kill from zKillboard: in range of a logged-in character, it is shown like an intel report.</summary>
    private void HandleKillmail(long systemId, IntelMapHoverKillmail kill)
    {
        if (systemId > int.MaxValue || !UniverseData.SystemsById.TryGetValue((int)systemId, out var node)) return;
        string system = node.Name;

        int max = Math.Clamp(_settings.IntelAlertMaxJumps, 0, 25);
        var (best, near) = NearestTo(system, max);
        if (best < 0 || near is null) return;               // no known position, out of range, or a system the map doesn't know

        var now = DateTime.UtcNow;
        string cooldownKey = "killmail|" + system.ToLowerInvariant();
        int cooldown = _settings.CooldownFor("killmail");
        if (_lastNotified.TryGetValue(cooldownKey, out var last) && (now - last).TotalSeconds < cooldown)
        {
            Log.Debug("KILLMAIL", $"'{system}' kill not shown: cooldown ({cooldown} s)");
            return;
        }
        _lastNotified[cooldownKey] = now;

        string distance = best == 0 ? "in your system" : $"{best} jump{(best == 1 ? "" : "s")} away";
        Log.Debug("KILLMAIL", $"'{system}' kill shown ({distance}): {kill.VictimName} lost {kill.VictimShipDisplayName}");
        _alertHex = _settings.NotifyBorderHex;
        Deliver(_settings, $"{near.CharacterName}: kill in {system} ({distance}) - {kill.VictimName}, {kill.VictimShipDisplayName}", near.Handle, "killmail");
    }

    /// <summary>Stargate jumps (and, when they are counted, Ansiblex hops) from the reported system to the one
    /// given. -1 = too far away, or a system the map data doesn't know.</summary>
    private int JumpsFrom(string reported, string home, int max)
    {
        if (!UniverseData.SystemsByName.TryGetValue(reported, out var start)) return -1;
        if (!UniverseData.SystemsByName.TryGetValue(home, out var mine)) return -1;
        if (start.Id == mine.Id) return 0;
        if (max <= 0) return -1;

        Dictionary<int, List<int>>? bridge = null;
        if (_settings.IntelAlertAnsiblexJumps)
        {
            foreach (var link in IntelImport.ToLinks(_settings.AnsiblexBridges))
            {
                bridge ??= new Dictionary<int, List<int>>();
                int a = (int)link.FromId, b = (int)link.ToId;
                if (!bridge.TryGetValue(a, out var fromA)) bridge[a] = fromA = new List<int>();
                fromA.Add(b);
                if (!bridge.TryGetValue(b, out var fromB)) bridge[b] = fromB = new List<int>();
                fromB.Add(a);
            }
        }

        var seen = new HashSet<int> { start.Id };
        var front = new List<int> { start.Id };
        for (int jumps = 1; jumps <= max && front.Count > 0; jumps++)
        {
            var next = new List<int>();
            foreach (int id in front)
            {
                var neighbors = new List<int>();
                if (UniverseData.SystemsById.TryGetValue(id, out var node)) neighbors.AddRange(node.Gates);
                if (bridge is not null && bridge.TryGetValue(id, out var hops)) neighbors.AddRange(hops);
                foreach (int neighbor in neighbors)
                {
                    if (!seen.Add(neighbor)) continue;
                    if (neighbor == mine.Id) return jumps;
                    next.Add(neighbor);
                }
            }
            front = next;
        }
        return -1;
    }

    /// <summary>The short name of each alert (used in the message and the log).</summary>
    public static string AlertName(string kind) => kind switch
    {
        "attack" => "taking damage",
        "mining" => "mining stopped",
        "crystal" => "mining crystal broke",
        "fleet-follow" => "warp follow",
        "compression" => "compression done",
        "conversation" => "conversation request",
        "decloak" => "decloaked",
        "regroup" => "fleet regroup",
        "warp-scram" => "warp scrambled / disrupted",
        "warp-bubble" => "in a warp bubble",
        "cloak-failed" => "cloak failed",
        "fleet-invite" => "fleet invite",
        "intel" => "intel report nearby",
        "killmail" => "kill nearby",
        _ => "alert"
    };

    private readonly Dictionary<string, long> _blockedNoted = new();
    private readonly Dictionary<string, long> _lastSoundAt = new();

    /// <summary>An alert that wasn't shown says why in the normal log (once every 30 s for the same reason).</summary>
    private void NoteBlocked(string kind, string character, string reason)
    {
        Log.Debug("ALERT", $"'{kind}' for '{character}' not shown: {reason}");
        string key = kind + "|" + character + "|" + reason;
        if (_blockedNoted.TryGetValue(key, out long at) && Log.Ms - at < 30000) return;
        _blockedNoted[key] = Log.Ms;
        Log.Write($"Alert '{kind}' for '{character}' not shown: {reason}.");
    }

    /// <summary>True when a sound for this alert has just played, so a burst gives one sound, not one per client.</summary>
    private bool SoundInBurst(string kind)
    {
        long gap = (long)(Math.Clamp(_settings.AlertSoundGapSeconds, 0, 30) * 1000);
        if (gap <= 0) return false;
        long now = Log.Ms;
        if (_lastSoundAt.TryGetValue(kind, out long at) && now - at < gap) return true;
        _lastSoundAt[kind] = now;
        return false;
    }

    private void OnLogEvent(LogEvent e)
    {
        if (!_settings.NotificationsEnabled)
        {
            Log.Debug("ALERT", $"'{e.Kind}' for '{e.Character}' not shown: notifications are off");
            return;
        }

        var client = _clients.FirstOrDefault(c => !c.IsLoginScreen &&
            c.CharacterName.Equals(e.Character, StringComparison.OrdinalIgnoreCase));
        if (client is null)
        {
            NoteBlocked(e.Kind, e.Character, "that character has no client the switcher is using");
            return;
        }
        if (_settings.NotifySkipActiveClient && client.Handle == _activeClient)
        {
            NoteBlocked(e.Kind, e.Character, "it is the client in front");
            return;
        }

        string key = client.CharacterName + "|" + e.Kind;
        var now = DateTime.UtcNow;
        int cooldown = _settings.CooldownFor(e.Kind);
        if (_lastNotified.TryGetValue(key, out var last) && (now - last).TotalSeconds < cooldown)
        {
            NoteBlocked(e.Kind, e.Character, $"cooldown ({cooldown} s)");
            return;
        }
        _lastNotified[key] = now;

        string message = $"{client.CharacterName}: {AlertName(e.Kind)}";

        _alertHex = _settings.NotifyBorderHex;
        Deliver(_settings, message, client.Handle, e.Kind);
    }

    /// <summary>Sends a test alert using the given settings (so unsaved changes can be tried out). Returns false when alerts are off.</summary>
    public bool TestNotification(AppSettings s)
    {
        if (!s.NotificationsEnabled)
        {
            Log.Debug("ALERT", "test skipped: alerts disabled");
            return false;
        }
        var client = _clients.FirstOrDefault(c => !c.IsLoginScreen) ?? _clients.FirstOrDefault();
        string name = client?.CharacterName ?? "Test";
        _alertHex = s.NotifyBorderHex;
        Deliver(s, $"{name}: this is a test notification", client?.Handle ?? 0, "");
        return true;
    }

    /// <summary>The Test button next to a sound.</summary>
    public void TestSound(string id, int volume) => _notify.Play(id, volume);

    private void Deliver(AppSettings s, string message, nint handle, string kind)
    {
        if (s.NotifyFlashBorder && handle != 0 && _windows.ContainsKey(handle))
        {
            _alertUntil[handle] = DateTime.UtcNow.AddSeconds(Math.Clamp(s.NotifyBorderSeconds, 1, 120));
            _blink = true;
            if (!_alertTimer.IsEnabled) _alertTimer.Start();
            UpdateBorders();
        }
        if (s.NotifyToast) Toast?.Invoke(AppInfo.Name, message);
        if (s.NotifySound && kind.Length > 0 && SoundInBurst(kind))
        {
            Log.Debug("ALERT", $"sound for '{kind}' skipped: one played less than {s.AlertSoundGapSeconds:0.#} s ago");
        }
        else if (s.NotifySound)
        {
            string sound = kind.Length > 0 && s.AlertSounds.TryGetValue(kind, out var own) && !string.IsNullOrEmpty(own) ? own : s.NotifySoundName;
            int volume = kind.Length > 0 && s.AlertVolumes.TryGetValue(kind, out int v) ? v : s.NotifyVolume;
            _notify.Play(sound, volume, s.NotifySoundFile);
        }
        if (s.NotifySpeak) _notify.Speak(message);
        Log.Debug("ALERT", $"shown: {message} (flash {s.NotifyFlashBorder}, toast {s.NotifyToast}, sound {s.NotifySound}, speak {s.NotifySpeak})");
    }

    private void OnAlertTick()
    {
        var now = DateTime.UtcNow;
        foreach (nint expired in _alertUntil.Where(p => p.Value <= now).Select(p => p.Key).ToList())
            _alertUntil.Remove(expired);

        if (_alertUntil.Count == 0)
        {
            _alertTimer.Stop();
            _blink = false;
        }
        else
        {
            _blink = !_blink;
        }
        UpdateBorders();
    }

    // ---------- intel master switch ----------

    /// <summary>Everything intel (tray menu): the feed behind the alerts, map rings, the scanner and the map popout.</summary>
    public bool IntelEnabled => _state.IntelEnabled;

    /// <summary>Turns everything intel off at once. The scanner, map, Pings and Jabber popouts close while it
    /// is off and come back the way they were when it is turned on again.</summary>
    public void ToggleIntel()
    {
        _state.IntelEnabled = !_state.IntelEnabled;
        ProfileStore.SaveState(_state);
        if (_state.IntelEnabled)
        {
            if (PopoutLayout.WasOpen("Intel")) PreviewWindows.OpenIntel(activate: false);
            if (PopoutLayout.WasOpen("Map")) PreviewWindows.OpenMap(this, activate: false);
            if (PopoutLayout.WasOpen("Pings")) JabberHub.OpenWindow(activate: false);
            if (PopoutLayout.WasOpen("Chat")) JabberHub.OpenChat(activate: false);
            Log.Debug("INTEL", "intel enabled from the tray (feed, alerts, rings and popouts on)");
        }
        else
        {
            // Closed by the program, not by the user, so PopoutLayout still counts them as open for the reopen above.
            PreviewWindows.CloseIntel();
            PreviewWindows.CloseMap();
            JabberHub.CloseWindows();
            Log.Debug("INTEL", "intel disabled from the tray (feed, alerts, rings, popouts and ping notifications off)");
        }
        _settingsWindow?.FollowIntel(_state.IntelEnabled);
    }

    // ---------- visibility ----------

    public void ToggleMemoryCleaner()
    {
        _state.MemoryCleanerEnabled = !_state.MemoryCleanerEnabled;
        ProfileStore.SaveState(_state);
        if (_state.MemoryCleanerEnabled)
        {
            ConfigureMemoryTimer();
        }
        else
        {
            _memoryTimer.Stop();
        }
        Log.Debug("MEMORY", _state.MemoryCleanerEnabled ? "memory cleaner enabled from the tray" : "memory cleaner disabled from the tray");
    }

    public void ToggleSwitcher()
    {
        _state.SwitcherEnabled = !_state.SwitcherEnabled;
        _visible = _state.SwitcherEnabled;
        ProfileStore.SaveState(_state);
        UpdateHotkeySuspension();
        ClearPending();

        if (!_state.SwitcherEnabled)
        {
            _refreshSoonTimer.Stop();
            _hideTimer.Stop();
            _minimiseTimer.Stop();
            foreach (nint handle in _windows.Keys.ToList()) CloseWindow(handle, false);
            // _clients is IReadOnlyList; closing thumbnail windows and disabling Scan is sufficient.
            _clients = Array.Empty<EveClientWindow>();
            _clientHandles.Clear();
            _clientSnap = Array.Empty<nint>();
            UpdatePerformance();
        }
        else
        {
            _scanDirty = true;
            Refresh();
        }

        Log.Debug("SWITCH", _state.SwitcherEnabled ? "switcher enabled from the tray" : "switcher disabled from the tray");
    }

    // ---------- switcher per client ----------

    /// <summary>The key a client is remembered by: its account (works on the login screen too), otherwise its character.</summary>
    public static string ClientKey(EveClientWindow c) =>
        c.AccountSignature.Length > 0 ? "acct:" + c.AccountSignature : c.IsLoginScreen ? "" : "char:" + c.CharacterName;

    /// <summary>The owner's account sort (EVE UI page): account id -> character ids. Saved straight away - EVE
    /// stores no character-to-account link on disk, so this is the app's own record of it.</summary>
    public void SaveEveAccountMap(Dictionary<long, List<long>> map)
    {
        _state.EveAccountMap = map;
        ProfileStore.SaveState(_state);
    }

    /// <summary>Character id -> name the EVE UI page learned from ESI. Saved as soon as a name is learned, so the
    /// next open (and any offline open) shows names with no lookup at all.</summary>
    public void SaveEveCharacterNames(Dictionary<long, string> names)
    {
        _state.EveCharacterNames = names;
        ProfileStore.SaveState(_state);
    }

    private bool IsDisabled(EveClientWindow c)
    {
        if (_state.DisabledClients.Count == 0) return false;
        string key = ClientKey(c);
        if (key.Length > 0 && _state.DisabledClients.Contains(key, StringComparer.OrdinalIgnoreCase)) return true;
        return !c.IsLoginScreen && _state.DisabledClients.Contains("char:" + c.CharacterName, StringComparer.OrdinalIgnoreCase);
    }

    private IReadOnlyList<EveClientWindow> EnabledOnly(IReadOnlyList<EveClientWindow> clients) =>
        _state.DisabledClients.Count == 0 ? clients : clients.Where(c => !IsDisabled(c)).ToList();

    /// <summary>Remembers which character each account last showed, so the menu can name it (even on the login screen).</summary>
    private void RememberClientLabels(IReadOnlyList<EveClientWindow> clients)
    {
        bool changed = false;
        foreach (var c in clients)
        {
            if (c.IsLoginScreen) continue;
            string key = ClientKey(c);
            if (key.Length == 0) continue;
            if (_state.ClientLabels.TryGetValue(key, out var known) && known == c.CharacterName) continue;
            _state.ClientLabels[key] = c.CharacterName;
            changed = true;
        }
        if (changed) ProfileStore.SaveState(_state);
    }

    /// <summary>The list under Disable Switcher: every open client, then any switched-off client that is closed.</summary>
    public IReadOnlyList<(string Key, string Text, bool Disabled)> SwitcherClientList()
    {
        var list = new List<(string Key, string Text, bool Disabled)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int login = 0;
        foreach (var c in _allClients)
        {
            string key = ClientKey(c);
            string text;
            if (c.IsLoginScreen)
            {
                login++;
                text = _state.ClientLabels.TryGetValue(key, out var name) ? name + " (login screen)" : $"Client {login}";
            }
            else text = c.CharacterName;
            if (key.Length == 0)
            {
                list.Add(("", text + " (can't be told apart yet)", false));
                continue;
            }
            if (!seen.Add(key)) continue;
            list.Add((key, text, IsDisabled(c)));
        }
        foreach (string key in _state.DisabledClients)
        {
            if (!seen.Add(key)) continue;
            string text = _state.ClientLabels.TryGetValue(key, out var name) ? name : key.StartsWith("char:") ? key[5..] : "Closed client";
            list.Add((key, text + " (closed)", true));
        }
        return list;
    }

    /// <summary>Switches the switcher off (or back on) for one client.</summary>
    public void SetClientDisabled(string key, bool disabled)
    {
        if (key.Length == 0) return;
        _state.DisabledClients.RemoveAll(k => k.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (disabled) _state.DisabledClients.Add(key);
        ProfileStore.SaveState(_state);
        string name = _state.ClientLabels.TryGetValue(key, out var n) ? n : "a login screen";
        Log.Debug("SWITCH", $"switcher {(disabled ? "off" : "on")} for '{name}'");
        _settingsWindow?.FollowDisabledClients(_state.DisabledClients);
        Refresh();
    }

    // ---------- performance ----------

    /// <summary>
    /// After a focus change: the client in front gets full speed now; everything else waits until switching stops.
    /// A rescan without a focus change only makes sure an update is coming (it never pushes it back, or it could never run).
    /// </summary>
    private void SchedulePerformance(bool focusChanged)
    {
        if (!_state.Performance.Enabled) { if (_state.Performance.PrioritiesChanged) UpdatePerformance(); return; }
        if (focusChanged)
        {
            if (_activeClient != 0)
            {
                NativeMethods.GetWindowThreadProcessId(_activeClient, out uint front);
                _perf.Boost(_state.Performance, front);
            }
            _perfTimer.Stop();
            _perfTimer.Start();
        }
        else if (!_perfTimer.IsEnabled) _perfTimer.Start();
    }

    private void UpdatePerformance()
    {
        var pids = new HashSet<uint>();
        foreach (var c in _clients)
        {
            NativeMethods.GetWindowThreadProcessId(c.Handle, out uint pid);
            if (pid != 0) pids.Add(pid);
        }
        uint front = 0;
        if (_activeClient != 0) NativeMethods.GetWindowThreadProcessId(_activeClient, out front);
        if (_perf.Update(_state.Performance, pids, front)) ProfileStore.SaveState(_state);
    }

    /// <summary>Takes the user's choices from Configuration, keeping what the app needs to put things back.</summary>
    private void CopyPerformanceChoices(PerformanceSettings from)
    {
        var p = _state.Performance;
        p.Enabled = from.Enabled;
        p.HighPerformancePlan = from.HighPerformancePlan;
        p.RaiseFrontClient = from.RaiseFrontClient;
        p.LowerBackgroundClients = from.LowerBackgroundClients;
        p.EfficiencyBackground = from.EfficiencyBackground;
        p.FrontPriority = from.FrontPriority;
        p.BackgroundPriority = from.BackgroundPriority;
        p.PauseGameBar = from.PauseGameBar;
        p.NoAdapterSleep = from.NoAdapterSleep;
        UpdatePerformance();
    }

    /// <summary>The tray switch: turns every performance option off (putting things back) or on again.</summary>
    public void TogglePerformance()
    {
        _state.Performance.Enabled = !_state.Performance.Enabled;
        Log.Debug("PERF", _state.Performance.Enabled ? "performance options on (tray)" : "performance options off (tray)");
        if (!_state.Performance.Enabled) _perf.RestoreAll(_state.Performance, wait: false);
        UpdatePerformance();
        ProfileStore.SaveState(_state);
        _settingsWindow?.FollowPerformance(_state.Performance.Enabled);
    }

    // ---------- saved layouts ----------

    /// <summary>The client order and every thumbnail's spot right now, as a layout with the given name.</summary>
    public SavedLayout CaptureLayout(string name)
    {
        var layout = new SavedLayout
        {
            Name = name,
            ClientOrderMode = _settings.ClientOrderMode,
            ClientOrder = new List<string>(_settings.ClientOrder),
            SavedAccountSlots = new Dictionary<string, int>(_settings.SavedAccountSlots, StringComparer.OrdinalIgnoreCase),
            PositionMode = _settings.PositionMode
        };
        foreach (var pair in _settings.Characters)
        {
            var c = pair.Value;
            if (!c.Left.HasValue && c.Width <= 0) continue;
            layout.Boxes[pair.Key] = new LayoutBox { Left = c.Left, Top = c.Top, Width = c.Width, Height = c.Height };
        }
        Log.Debug("LAYOUT", $"captured layout '{name}' ({layout.Boxes.Count} thumbnails)");
        return layout;
    }

    /// <summary>Saves the list of layouts straight away (Configuration > Client Order And Positions).</summary>
    public void StoreLayouts(List<SavedLayout> layouts)
    {
        var copy = System.Text.Json.JsonSerializer.Deserialize<List<SavedLayout>>(System.Text.Json.JsonSerializer.Serialize(layouts)) ?? new List<SavedLayout>();
        Persist(s => s.Layouts = copy);
    }

    /// <summary>Puts a saved layout in place: the client order and every thumbnail's spot. Saved straight away.</summary>
    public void ApplyLayout(SavedLayout layout)
    {
        Log.Debug("LAYOUT", $"loading layout '{layout.Name}' ({layout.Boxes.Count} thumbnails)");
        Persist(s =>
        {
            s.ClientOrderMode = layout.ClientOrderMode;
            s.ClientOrder = new List<string>(layout.ClientOrder);
            s.SavedAccountSlots = new Dictionary<string, int>(layout.SavedAccountSlots, StringComparer.OrdinalIgnoreCase);
            s.PositionMode = layout.PositionMode;
            s.ClientOrderResetPending = false;
            foreach (var pair in layout.Boxes)
            {
                var c = s.GetOrAddCharacter(pair.Key);
                c.Left = pair.Value.Left;
                c.Top = pair.Value.Top;
                c.Width = pair.Value.Width;
                c.Height = pair.Value.Height;
            }
        });
        foreach (var pair in _meta) Relayout(pair.Key, pair.Value, pair.Value.LayoutKey);
        Refresh();
    }

    public void Dispose()
    {
        if (_perf.RestoreAll(_state.Performance)) ProfileStore.SaveState(_state);
        _pausedBadge?.Close();
        _toggleKeys.Dispose();
        _displayWatch?.Dispose();
        _displayWatch = null;
        _scanTimer.Stop();
        _hideTimer.Stop();
        _minimiseTimer.Stop();
        _alertTimer.Stop();
        _displayTimer.Stop();
        _refreshSoonTimer.Stop();
        _trimTimer.Stop();
        _perfTimer.Stop();
        _memoryTimer.Stop();
        _watcher.Dispose();
        _logs.Dispose();
        _hotkeys.Dispose();
        FocusGrant.Uninstall();
        foreach (var w in _windows.Values.ToList()) w.Close();
        _windows.Clear();
        _meta.Clear();
    }
}





