// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using System.Runtime.InteropServices;
using Avalonia.Threading;
using AUTZ.IronWorks.Preview.Core;

namespace AUTZ.IronWorks.Preview.Services;

/// <summary>
/// Global hotkeys. Every press is matched on the hook thread (HookThread) and handed to the UI thread from there, before the
/// rest of the hook chain runs: waiting for that chain (other programs, and a fleet of busy clients makes it measurable)
/// is what made a hotkey press slow to act on. Plain keys are still registered with Windows as a fallback for the day the
/// hook can't be installed; while the hook is there the key is swallowed, so Windows never delivers WM_HOTKEY for it.
/// The hook is the matcher: it matches on the exact combination (a modifier that isn't part of a hotkey blocks it, whether
/// or not the hook saw it go down), and the WM_HOTKEY fallback honours that decision instead of Windows' looser one.
/// </summary>
public sealed class HotkeyService : IDisposable
{
    private sealed class Binding
    {
        public HotkeySpec Spec = new();
        public string Text = "";
        public string Owner = "";                   //  what this key is for ("PILOT03", "Client 4"), for log messages
        public Action Action = () => { };
        public int Weight => Spec.Inputs.Count * 4 + Spec.Modifiers.Count;
        public volatile int SystemId;               //  non-zero while registered with Windows (RegisterHotKey)
        public int SystemError = int.MinValue;      //  the last RegisterHotKey error, so each failure is logged once and only when it changes
    }

    private static readonly int[] MouseVk = { 0, 0x01, 0x02, 0x04, 0x05, 0x06 };

    private readonly List<Binding> _bindings = new();                        // UI thread only
    private volatile Binding[] _snapshot = Array.Empty<Binding>();          // what the hook thread matches against
    private readonly NativeMethods.HookProc _keyProc;
    private readonly NativeMethods.HookProc _mouseProc;

    // hook thread only
    private readonly HashSet<int> _downKeys = new();
    private readonly HashSet<int> _downMouse = new();
    private readonly HashSet<int> _swallowedKeys = new();
    private readonly HashSet<int> _swallowedMouse = new();
    private Binding? _armed;
    private nint _keyHook;
    private nint _mouseHook;
    private int _lastSeenKey;                  // hook thread: the last non-injected key-down (WM_HOTKEY fallback checks it)
    private long _lastSeenAt = -10_000;        // hook thread writes, UI thread reads: when that press was seen
    private long _lastMismatchLog = -10_000;   // hook thread: throttles the "not fired: an extra modifier is held" line

    private volatile bool _keysHooked;         // hook thread: the keyboard hook is installed (the hook is the matcher)

    private MessageWindow? _msgWindow;
    private int _nextId = 1;
    private volatile bool _suspended;
    private volatile bool _passThrough;
    private volatile Func<bool>? _gate;
    private long _lastInputAt;                  // hook thread writes, UI thread reads: last key/button down, for the "after the key" log lines
    private long _lastChainNote = -10_000;       // hook thread: throttles the "the rest of the chain is slow" line
    private const int ChainNoteMs = 20;          // the rest of the chain is only worth a line when it is slow
    private const int ChainNoteGapMs = 5000;
    private const int SeenKeyWindowMs = 1000;    // how long a WM_HOTKEY is still counted as the press the hook just saw

    /// <summary>While true nothing fires (used while the settings window is open and when the user suspends hotkeys).</summary>
    public bool Suspended { get => _suspended; set { _suspended = value; ApplySystemHotkeys(); } }

    /// <summary>True = the matched key or button is not swallowed: the program under it receives it as well.</summary>
    public bool PassThrough { get => _passThrough; set { _passThrough = value; ApplySystemHotkeys(); } }

    /// <summary>When set, hotkeys only fire while this returns true. It runs on the hook thread, so it must only read.</summary>
    public Func<bool>? Gate { get => _gate; set { _gate = value; ApplySystemHotkeys(); } }

    public HotkeyService()
    {
        _keyProc = KeyboardProc;
        _mouseProc = MouseProc;
    }

    public bool Register(string? text, Action action, string owner = "")
    {
        if (!HotkeyParser.TryParse(text, out var spec)) return false;
        _bindings.Add(new Binding { Spec = spec, Text = text ?? "", Owner = owner, Action = action });
        ApplySystemHotkeys();                 // also decides which hooks are needed
        return true;
    }

    public void UnregisterAll()
    {
        foreach (var b in _bindings) ReleaseSystem(b);
        _bindings.Clear();
        _snapshot = Array.Empty<Binding>();
        HookThread.Run(() =>
        {
            _downKeys.Clear();
            _downMouse.Clear();
            _swallowedKeys.Clear();
            _swallowedMouse.Clear();
            _armed = null;
        });
        UpdateHooks();
    }

    /// <summary>The hooks see every key press on the PC, so they're only installed when a hotkey needs them. Nothing is hooked while hotkeys are paused.</summary>
    private void UpdateHooks()
    {
        // v0.20.29: the hook is now the fast path for every hotkey, so any binding that involves keys needs it, even one
        // that is also registered with Windows (that registration is only the fallback).
        bool needKeys = !_suspended && _bindings.Any(b => b.SystemId == 0 || b.Spec.UsesKeys);
        bool needMouse = !_suspended && _bindings.Any(b => b.Spec.UsesMouse);
        if (needKeys == (_keyHook != 0) && needMouse == (_mouseHook != 0)) return;
        HookThread.Run(() =>
        {
            if (needKeys && _keyHook == 0)
            {
                _keyHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _keyProc, NativeMethods.GetModuleHandle(null), 0);
                if (_keyHook == 0) Log.Write("Couldn't install the keyboard hook (error " + Marshal.GetLastWin32Error() + ")");
                else { _keysHooked = true; Log.Debug("HOTKEY", "keyboard hook installed (hotkey thread)"); }
            }
            else if (!needKeys && _keyHook != 0)
            {
                NativeMethods.UnhookWindowsHookEx(_keyHook);
                _keyHook = 0;
                _keysHooked = false;
                _downKeys.Clear();                 // nothing is watching the keys any more, so what was remembered is stale
                _swallowedKeys.Clear();
                _armed = null;
                Log.Debug("HOTKEY", "keyboard hook removed (not needed)");
            }
            if (needMouse && _mouseHook == 0)
            {
                _mouseHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _mouseProc, NativeMethods.GetModuleHandle(null), 0);
                if (_mouseHook == 0) Log.Write("Couldn't install the mouse hook (error " + Marshal.GetLastWin32Error() + ")");
                else Log.Debug("HOTKEY", "mouse hook installed (hotkey thread)");
            }
            else if (!needMouse && _mouseHook != 0)
            {
                NativeMethods.UnhookWindowsHookEx(_mouseHook);
                _mouseHook = 0;
                _downMouse.Clear();
                _swallowedMouse.Clear();
            }
        });
    }

    private bool Allowed()
    {
        if (_suspended) return false;
        var gate = _gate;
        try { return gate?.Invoke() ?? true; }
        catch { return true; }
    }

    private long _lastBlockedLog = -10000;

    /// <summary>A hotkey was pressed but blocked by "only while EVE is in front". Notes it in preview.log (at most every 5 s).</summary>
    private void NoteBlocked(int vk)
    {
        try
        {
            if (_suspended || Log.Ms - _lastBlockedLog < 5000) return;
            SyncModifiers();
            if (Match(new HotkeyToken(HotkeyInputKind.Key, vk)) is null) return;
            _lastBlockedLog = Log.Ms;
            Log.Write("A hotkey was pressed but ignored: \"Hotkeys only work while an EVE client is the window in front\" is on and no EVE client is in front. Untick it under Settings > Hotkeys > Hotkey Options to use the hotkeys from any window.");
        }
        catch
        {
            // diagnostics only: never let this get in the way of a key press
        }
    }

    // ---------- Windows hotkeys ----------
    // A hotkey registered with Windows arrives as this app's own input, so the switch is allowed straight away.
    // Hook-matched hotkeys get the same right through FocusGrant.
    // The hook matches these bindings first now: firing from there means the press doesn't wait for the rest of the
    // keyboard hook chain before Windows would dispatch WM_HOTKEY. The key is swallowed, so that dispatch never happens
    // and there is no second run; the registration below stays as the fallback for when the hook isn't installed.
    // When the hook is there and declines the press (a modifier that isn't part of the hotkey is held, no match, ...)
    // Windows can still dispatch WM_HOTKEY for it — its own check ignores modifiers you didn't register — so WndProc
    // checks the hook's decision and the real modifier state before running anything.

    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_WIN = 0x8;

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(nint hWnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint hWnd, int id);

    private bool SystemEligible(Binding b) =>
        !_suspended && !_passThrough && _gate is null &&
        b.Spec.Inputs.Count == 1 && b.Spec.Inputs[0].Kind == HotkeyInputKind.Key &&
        !HotkeyParser.IsDualKey(HotkeyParser.Vk(b.Spec.Inputs[0].Code)) &&      // v0.19.31: Windows can't tell numpad arrows from the main ones, the hook can
        b.Spec.Modifiers.All(m => m.Side == 0);

    private void ApplySystemHotkeys()
    {
        foreach (var b in _bindings)
        {
            if (!SystemEligible(b)) { ReleaseSystem(b); continue; }
            if (b.SystemId != 0) continue;
            if (_msgWindow is null)
            {
                _msgWindow = new MessageWindow("EVE-IW-Preview hotkeys");
                _msgWindow.AddHook(WndProc);
            }
            uint mods = 0;
            foreach (var m in b.Spec.Modifiers)
                mods |= m.Group switch { 0 => MOD_CONTROL, 1 => MOD_ALT, 2 => MOD_SHIFT, _ => MOD_WIN };
            int id = _nextId++;
            if (_nextId > 0xAFFF) _nextId = 1;            // FocusGrant uses 0xB000 and up
            if (RegisterHotKey(_msgWindow.Handle, id, mods, (uint)b.Spec.Inputs[0].Code))
            {
                b.SystemId = id;
                b.SystemError = int.MinValue;
                Log.Debug("HOTKEY", $"'{b.Text}' registered with Windows (fallback; the hook fires it first)");
            }
            else
            {
                // ApplySystemHotkeys runs on every Register(), so say each failure once: only when the error is new for this binding.
                int error = Marshal.GetLastWin32Error();
                if (b.SystemError != error)
                {
                    b.SystemError = error;
                    var taken = _bindings.FirstOrDefault(o => !ReferenceEquals(o, b) && o.SystemId != 0 && SameCombo(o, b));
                    string why = error != 1409 ? ""
                        : taken is null ? "another program is using it"
                        : taken.Owner.Length > 0 ? $"it is already registered here for '{taken.Owner}'"
                        : "it is already registered by this app";
                    Log.Debug("HOTKEY", $"'{b.Text}' couldn't be registered with Windows (error {error}{(why.Length > 0 ? ", " + why : "")}): using the hook");
                }
            }
        }
        _snapshot = _bindings.ToArray();
        UpdateHooks();
    }

    private void ReleaseSystem(Binding b)
    {
        if (b.SystemId == 0) return;
        if (_msgWindow is not null) UnregisterHotKey(_msgWindow.Handle, b.SystemId);
        b.SystemId = 0;
    }

    /// <summary>Two bindings Windows would see as the same hot key: one key and the same modifiers.</summary>
    private static bool SameCombo(Binding a, Binding b) =>
        a.Spec.Inputs.Count == 1 && b.Spec.Inputs.Count == 1 &&
        a.Spec.Inputs[0] == b.Spec.Inputs[0] &&
        a.Spec.Modifiers.Count == b.Spec.Modifiers.Count &&
        a.Spec.Modifiers.All(m => b.Spec.Modifiers.Contains(m));

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg != WM_HOTKEY) return 0;
        int id = (int)wParam;
        var binding = _bindings.FirstOrDefault(b => b.SystemId == id);
        if (binding is null || !Allowed()) return 0;
        // The keyboard hook is the matcher and this is only its fallback, so while it is installed it has already seen
        // this press and decided against it (a modifier that isn't part of the hotkey is held, no match, ...). Windows'
        // own check is looser — it ignores modifiers you didn't register — so honour the hook's decision here instead
        // of firing anyway. The press is recorded before the hook chain continues, so it is always in by the time this runs.
        long seenAt = Interlocked.Read(ref _lastSeenAt);
        if (_keysHooked && binding.Spec.Inputs.Count == 1 &&
            Log.Ms - seenAt < SeenKeyWindowMs && _lastSeenKey == binding.Spec.Inputs[0].Code)
        {
            Log.Debug("HOTKEY", $"'{binding.Text}' ignored (the keyboard hook saw this press and didn't fire it)");
            return 0;
        }
        // and the same modifier rule as the hook, from the real key state, for the day the hook isn't installed
        if (!ModifiersPhysicallyMatch(binding.Spec))
        {
            Log.Debug("HOTKEY", $"'{binding.Text}' ignored (a modifier that isn't part of it is held)");
            return 0;
        }
        handled = true;
        long pressed = Log.Ms;
        // only meaningful when the hook saw the key; without it (fallback) _lastInputAt is 0 or stale, so leave it out
        long since = Interlocked.Read(ref _lastInputAt);
        string after = since > 0 && pressed - since < 60_000 ? $", {pressed - since} ms after the key" : "";
        Log.Debug("HOTKEY", $"'{binding.Text}' matched (Windows hotkey{after})");
        // run right here, while this app still owns the last input, so Windows allows the switch
        try { binding.Action(); }
        catch (Exception ex) { Log.Write("Hotkey action failed: " + ex.Message); }
        Log.Debug("HOTKEY", $"'{binding.Text}' done in {Log.Ms - pressed} ms");
        return 0;
    }

    /// <summary>Hook thread: hands a match to the UI thread at the highest priority. Runs before CallNextHookEx, so the
    /// press never waits for the rest of the hook chain.</summary>
    private void Fire(Binding binding)
    {
        Log.Debug("HOTKEY", $"'{binding.Text}' matched (swallowed: {!_passThrough})");
        Dispatcher.UIThread.Post(() =>
        {
            Log.Debug("HOTKEY", $"'{binding.Text}' running ({Log.Ms - Interlocked.Read(ref _lastInputAt)} ms after the key)");
            try { binding.Action(); }
            catch (Exception ex) { Log.Write("Hotkey action failed: " + ex.Message); }
        }, DispatcherPriority.Send);
    }

    // ---------- keyboard (hook thread) ----------

    private nint KeyboardProc(int nCode, nint wParam, nint lParam)
    {
        if (nCode >= 0)
        {
            try
            {
                if (HandleKey((int)wParam, lParam)) return 1;
            }
            catch (Exception ex)
            {
                Log.Write("Keyboard hook: " + ex.Message);
            }
        }
        return NextHook(_keyHook, nCode, wParam, lParam, "keyboard");
    }

    private bool HandleKey(int msg, nint lParam)
    {
        // KBDLLHOOKSTRUCT: vkCode at offset 0, flags at offset 8 (read directly: this runs for every key press on the PC)
        int vk = Marshal.ReadInt32(lParam, 0);
        int flags = Marshal.ReadInt32(lParam, 8);
        bool down = msg == 0x100 || msg == 0x104;
        bool up = msg == 0x101 || msg == 0x105;
        // v0.19.32: the focus grant key. Its press must reach Windows (that is the hotkey). Its release must not reach the
        // client just switched to, or the client drops the modifiers you are holding.
        if (vk == FocusGrant.Vk) return up;
        if ((flags & 0x10) != 0) return false;                                  // injected by another program (including our own)
        if (!down && !up) return false;
        int code = HotkeyParser.KeyCode(vk, (flags & 0x01) != 0);              // v0.19.31: numpad arrows etc. get their own code
        if (down)
        {
            Interlocked.Exchange(ref _lastInputAt, Log.Ms);
            _lastSeenKey = code;                   // before the hook chain continues: the WM_HOTKEY fallback checks both
            Interlocked.Exchange(ref _lastSeenAt, Log.Ms);
        }
        Log.Trace("KEYINPUT", $"keyboard {(down ? "down" : "up")} vk=0x{vk:X2}; suspended={_suspended}; passThrough={_passThrough}");
        if (down)
        {
            bool repeat = !_downKeys.Add(code);
            if (repeat)
            {
                if (!_swallowedKeys.Contains(code)) return false;
                // A key held down used to repeat at the Windows keyboard rate while it was registered with Windows (v0.9.9);
                // the hook delivers those presses now, so it repeats them here. Only for those: other hotkeys never repeated.
                var again = Match(new HotkeyToken(HotkeyInputKind.Key, code));
                if (again is not null && again.SystemId != 0 && Allowed()) Fire(again);
                return true;
            }
            if (IsModifierVk(vk))
            {
                SyncModifiers(vk);                  // not vk itself: the OS may not have updated its state during its own key-down
                _armed = Allowed() ? FindModifierOnly() : null;
                return false;
            }
            _armed = null;
            if (!Allowed())
            {
                NoteBlocked(code);
                return false;
            }
            SyncModifiers();
            var trigger = new HotkeyToken(HotkeyInputKind.Key, code);
            var binding = Match(trigger);
            if (binding is null) { NoteModifierMismatch(trigger); return false; }
            Fire(binding);
            if (_passThrough) return false;
            _swallowedKeys.Add(code);
            return true;
        }
        _downKeys.Remove(code);
        // a swallowed press swallows its release too, so the client never sees a key-up without its key-down
        if (_swallowedKeys.Remove(code)) return true;
        if (IsModifierVk(vk) && _armed is not null)
        {
            var armed = _armed;
            _armed = null;
            Fire(armed);
        }
        return false;
    }

    // ---------- mouse (hook thread) ----------

    private nint MouseProc(int nCode, nint wParam, nint lParam)
    {
        if (nCode >= 0 && (int)wParam != 0x200)               // 0x200 = mouse move: never touch those
        {
            try
            {
                if (HandleMouse((int)wParam, lParam)) return 1;
            }
            catch (Exception ex)
            {
                Log.Write("Mouse hook: " + ex.Message);
            }
        }
        return NextHook(_mouseHook, nCode, wParam, lParam, "mouse");
    }

    /// <summary>Hands the event to the rest of the hook chain. A swallowed hotkey press never gets here; pass-through
    /// presses and every non-hotkey key and button do, so a slow chain is noted rather than acted on.</summary>
    private nint NextHook(nint hook, int nCode, nint wParam, nint lParam, string which)
    {
        long t0 = Log.Ms;
        nint result = NativeMethods.CallNextHookEx(hook, nCode, wParam, lParam);
        long took = Log.Ms - t0;
        if (took >= ChainNoteMs && Log.Ms - _lastChainNote >= ChainNoteGapMs)
        {
            _lastChainNote = Log.Ms;
            Log.Debug("HOTKEY", $"{which} hook: CallNextHookEx took {took} ms (the rest of the chain)");
        }
        return result;
    }

    private bool HandleMouse(int msg, nint lParam)
    {
        // MSLLHOOKSTRUCT: mouseData at offset 8, flags at offset 12
        int mouseData = Marshal.ReadInt32(lParam, 8);
        if ((Marshal.ReadInt32(lParam, 12) & 1) != 0) return false;             // injected
        int code = 0;
        bool down = false, up = false, wheel = false;
        int delta = 0;
        int high = (int)(((uint)mouseData >> 16) & 0xFFFF);
        switch (msg)
        {
            case 0x201: code = 1; down = true; break;
            case 0x202: code = 1; up = true; break;
            case 0x204: code = 2; down = true; break;
            case 0x205: code = 2; up = true; break;
            case 0x207: code = 3; down = true; break;
            case 0x208: code = 3; up = true; break;
            case 0x20B: code = high == 1 ? 4 : 5; down = true; break;
            case 0x20C: code = high == 1 ? 4 : 5; up = true; break;
            case 0x20A: wheel = true; delta = (short)high; break;
            default: return false;
        }
        if (down || wheel) Interlocked.Exchange(ref _lastInputAt, Log.Ms);
        Log.Trace("MOUSEINPUT", $"mouse msg=0x{msg:X}; data=0x{mouseData:X8}; suspended={_suspended}; passThrough={_passThrough}");
        if (wheel)
        {
            if (!Allowed() || delta == 0) return false;
            SyncModifiers();
            var wheelTrigger = new HotkeyToken(HotkeyInputKind.Wheel, delta > 0 ? 1 : -1);
            var hit = Match(wheelTrigger);
            if (hit is null) { NoteModifierMismatch(wheelTrigger); return false; }
            Fire(hit);
            return !_passThrough;
        }
        if (down)
        {
            _downMouse.Add(code);
            _armed = null;
            if (!Allowed()) return false;
            SyncModifiers();
            var mouseTrigger = new HotkeyToken(HotkeyInputKind.Mouse, code);
            var binding = Match(mouseTrigger);
            if (binding is null) { NoteModifierMismatch(mouseTrigger); return false; }
            Fire(binding);
            if (_passThrough) return false;
            _swallowedMouse.Add(code);
            return true;
        }
        _downMouse.Remove(code);
        // only a swallowed press's release, so the client never sees a button-up without its button-down
        return up && _swallowedMouse.Remove(code);
    }

    // ---------- matching (hook thread) ----------

    private static bool IsModifierVk(int vk) =>
        vk is 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5 or 0x5B or 0x5C or 0x10 or 0x11 or 0x12;

    private static bool PhysicallyDown(int vk) => (NativeMethods.GetAsyncKeyState(vk) & 0x8000) != 0;

    /// <summary>Brings the hook's modifier tracking back in line with the real key state: forget key-ups we never saw
    /// (for example after Win+L) and pick up key-downs we never saw (the hook was installed after the press went down —
    /// hotkeys were paused in between — or another program injected it). currentVk is the key of the event being
    /// processed: the OS may not have updated its state while its own key-down is still in the hook chain, so it is
    /// left alone (it was just added).</summary>
    private void SyncModifiers(int currentVk = 0)
    {
        for (int group = 0; group < 4; group++)
        {
            for (int side = 0; side < 2; side++)
            {
                int vk = HotkeyParser.ModifierVk[group, side];
                if (vk == currentVk) continue;
                if (PhysicallyDown(vk)) _downKeys.Add(vk);
                else _downKeys.Remove(vk);
            }
        }
    }

    private bool IsHeld(HotkeyToken token) => token.Kind switch
    {
        HotkeyInputKind.Key => _downKeys.Contains(token.Code) && PhysicallyDown(HotkeyParser.Vk(token.Code)),
        HotkeyInputKind.Mouse => _downMouse.Contains(token.Code) && token.Code < MouseVk.Length && PhysicallyDown(MouseVk[token.Code]),
        _ => false
    };

    /// <summary>True when a modifier group is held: the hook's own tracking or the real key state. Both directions
    /// count as "held" when in doubt — a group that is held blocks a hotkey that doesn't ask for it, and a group a
    /// hotkey asks for counts as held even when the hook never saw its key-down.</summary>
    private bool GroupHeld(int group) =>
        GroupHeldPhysically(group) ||
        _downKeys.Contains(HotkeyParser.ModifierVk[group, 0]) || _downKeys.Contains(HotkeyParser.ModifierVk[group, 1]);

    /// <summary>The same from the UI thread (WM_HOTKEY): the real key state only — the hook's set belongs to the hook thread.</summary>
    private static bool GroupHeldPhysically(int group)
    {
        int generic = HotkeyParser.ModifierGenericVk[group];
        if (generic != 0 && PhysicallyDown(generic)) return true;
        return PhysicallyDown(HotkeyParser.ModifierVk[group, 0]) || PhysicallyDown(HotkeyParser.ModifierVk[group, 1]);
    }

    private bool SideHeld(int group, int side) =>
        SideHeldPhysically(group, side) || _downKeys.Contains(HotkeyParser.ModifierVk[group, side]);

    private static bool SideHeldPhysically(int group, int side)
    {
        if (PhysicallyDown(HotkeyParser.ModifierVk[group, side])) return true;
        int generic = HotkeyParser.ModifierGenericVk[group];
        return generic != 0 && PhysicallyDown(generic);
    }

    /// <summary>The modifier rule: every group a hotkey asks for is held, and no other group is. physicalOnly reads
    /// only the real key state (the UI thread can't touch the hook thread's set).</summary>
    private bool ModifiersMatch(HotkeySpec spec, bool physicalOnly)
    {
        for (int group = 0; group < 4; group++)
        {
            bool held = physicalOnly ? GroupHeldPhysically(group) : GroupHeld(group);
            var required = spec.Modifiers.Where(m => m.Group == group).ToList();
            if (required.Count == 0)
            {
                if (held) return false;               // an extra modifier is held: not this hotkey
                continue;
            }
            foreach (var m in required)
            {
                bool ok = m.Side == 0 ? held
                    : physicalOnly ? SideHeldPhysically(group, m.Side) : SideHeld(group, m.Side);
                if (!ok) return false;
            }
        }
        return true;
    }

    private bool ModifiersMatch(HotkeySpec spec) => ModifiersMatch(spec, false);

    /// <summary>The same rule for the WM_HOTKEY fallback, from the real key state.</summary>
    private bool ModifiersPhysicallyMatch(HotkeySpec spec) => ModifiersMatch(spec, true);

    private static readonly string[] ModifierGroupNames = { "Ctrl", "Alt", "Shift", "Win" };

    /// <summary>Notes (at most every 5 s) a press that would have been this hotkey if a modifier that isn't part of it
    /// hadn't been held, so preview.log can say why nothing happened instead of leaving it a guess. A press that is
    /// merely missing a required modifier (the plain press of a modified hotkey) is normal typing and not logged.</summary>
    private void NoteModifierMismatch(HotkeyToken trigger)
    {
        try
        {
            if (Log.Ms - _lastMismatchLog < 5000) return;
            foreach (var binding in _snapshot)
            {
                var inputs = binding.Spec.Inputs;
                if (inputs.Count == 0 || !inputs.Contains(trigger)) continue;
                bool others = true;
                foreach (var token in inputs)
                {
                    if (token == trigger) continue;
                    if (!IsHeld(token)) { others = false; break; }
                }
                if (!others) continue;
                string? extra = null;
                for (int group = 0; group < 4; group++)
                {
                    bool held = GroupHeld(group);
                    bool required = binding.Spec.Modifiers.Any(m => m.Group == group);
                    if (required) { if (!held) break; }          // a needed modifier isn't held: normal, don't log
                    else if (held) { extra = ModifierGroupNames[group]; break; }
                }
                if (extra is null) continue;
                _lastMismatchLog = Log.Ms;
                Log.Debug("HOTKEY", $"'{binding.Text}' not fired: {extra} is held and isn't part of it");
                return;
            }
        }
        catch
        {
            // diagnostics only: never let this get in the way of a key press
        }
    }

    /// <summary>The binding whose trigger is this input, whose other inputs are all held, and whose modifiers match exactly.
    /// Bindings registered with Windows are matched here as well: the hook fires them first and swallows the key, so the
    /// press never waits for the rest of the hook chain and Windows never gets to deliver WM_HOTKEY for it.</summary>
    private Binding? Match(HotkeyToken trigger)
    {
        Binding? best = null;
        foreach (var binding in _snapshot)
        {
            var inputs = binding.Spec.Inputs;
            if (inputs.Count == 0 || !inputs.Contains(trigger)) continue;
            bool others = true;
            foreach (var token in inputs)
            {
                if (token == trigger) continue;
                if (!IsHeld(token)) { others = false; break; }
            }
            if (!others || !ModifiersMatch(binding.Spec)) continue;
            if (best is null || binding.Weight > best.Weight) best = binding;
        }
        return best;
    }

    private Binding? FindModifierOnly()
    {
        foreach (var binding in _snapshot)
        {
            if (binding.Spec.ModifierOnly && ModifiersMatch(binding.Spec)) return binding;
        }
        return null;
    }

    public void Dispose()
    {
        foreach (var b in _bindings) ReleaseSystem(b);
        _msgWindow?.Dispose();
        _msgWindow = null;
        _bindings.Clear();
        _snapshot = Array.Empty<Binding>();
        HookThread.Run(() =>
        {
            if (_keyHook != 0) NativeMethods.UnhookWindowsHookEx(_keyHook);
            if (_mouseHook != 0) NativeMethods.UnhookWindowsHookEx(_mouseHook);
            _keyHook = 0;
            _mouseHook = 0;
            _keysHooked = false;
        });
    }
}

