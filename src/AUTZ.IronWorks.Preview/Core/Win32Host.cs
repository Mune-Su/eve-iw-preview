// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace AUTZ.IronWorks.Preview.Core;

/// <summary>
/// Windows plumbing that WPF used to give for free (HwndSource, WindowInteropHelper, SystemParameters, Screen).
/// Kept to plain P/Invoke so the app stays Avalonia-only.
/// </summary>
internal static class Win32Host
{
    /// <summary>The native handle of an Avalonia window, or 0 before it has been shown.</summary>
    public static nint Handle(this TopLevel? window)
    {
        try { return window?.TryGetPlatformHandle()?.Handle ?? 0; }
        catch { return 0; }
    }

    /// <summary>Runs on the UI thread: straight away when already on it, otherwise queued.</summary>
    public static void OnUi(Action action, DispatcherPriority? priority = null)
    {
        if (Dispatcher.UIThread.CheckAccess()) action();
        else Dispatcher.UIThread.Post(action, priority ?? DispatcherPriority.Normal);
    }

    /// <summary>Runs on the UI thread and waits for it (WPF's Dispatcher.Invoke).</summary>
    public static void InvokeOnUi(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess()) action();
        else Dispatcher.UIThread.Invoke(action);
    }

    /// <summary>Queued on the UI thread after what is already waiting (WPF's Dispatcher.BeginInvoke).</summary>
    public static void Post(Action action, DispatcherPriority? priority = null) =>
        Dispatcher.UIThread.Post(action, priority ?? DispatcherPriority.Normal);

    // ---------- monitors (physical pixels, like Windows reports them) ----------
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }
    private delegate bool MonitorEnumProc(nint monitor, nint hdc, ref RECT rect, nint data);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(nint hdc, nint clip, MonitorEnumProc proc, nint data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(nint monitor, ref MONITORINFO info);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);

    /// <summary>One monitor: its whole area, the part not covered by the taskbar, whether it is the main one,
    /// and its device name (\\.\DISPLAY1...).</summary>
    public readonly record struct Monitor(PixelRect Bounds, PixelRect WorkArea, bool Primary, string Device);

    public static IReadOnlyList<Monitor> Monitors()
    {
        var list = new List<Monitor>();
        EnumDisplayMonitors(0, 0, (nint m, nint hdc, ref RECT clip, nint data) =>
        {
            var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>(), szDevice = "" };
            if (GetMonitorInfoEx(m, ref info))
                list.Add(new Monitor(ToRect(info.rcMonitor), ToRect(info.rcWork), (info.dwFlags & 1) != 0, info.szDevice));
            return true;
        }, 0);
        if (list.Count == 0) list.Add(new Monitor(new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1040), true, ""));
        return list;
    }

    public static Monitor PrimaryMonitor()
    {
        var all = Monitors();
        foreach (var m in all) if (m.Primary) return m;
        return all[0];
    }

    /// <summary>The whole desktop across every monitor (WPF's SystemParameters.VirtualScreen*).</summary>
    public static PixelRect VirtualScreen() =>
        new(GetSystemMetrics(76), GetSystemMetrics(77), Math.Max(1, GetSystemMetrics(78)), Math.Max(1, GetSystemMetrics(79)));

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX
    {
        public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
    }
    [StructLayout(LayoutKind.Sequential)] private struct POINTSTRUCT { public int X, Y; }
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(POINTSTRUCT pt, uint flags);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfoEx(nint monitor, ref MONITORINFOEX info);

    private static string DeviceOf(nint monitor)
    {
        if (monitor == 0) return "?";
        var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>(), szDevice = "" };
        return GetMonitorInfoEx(monitor, ref info) ? info.szDevice : "?";
    }

    /// <summary>The device name of the monitor at a point (\\.\DISPLAY1...), or "?".</summary>
    public static string ScreenName(int x, int y) => DeviceOf(MonitorFromPoint(new POINTSTRUCT { X = x, Y = y }, 2));

    /// <summary>The device name of the monitor a window is on, or "?".</summary>
    public static string ScreenNameOf(nint hwnd) => DeviceOf(MonitorFromWindow(hwnd, 2));

    private static PixelRect ToRect(RECT r) => new(r.Left, r.Top, Math.Max(0, r.Right - r.Left), Math.Max(0, r.Bottom - r.Top));

    // ---------- extended window styles ----------
    /// <summary>Adds extended styles (click-through, tool window, no-activate) once the window has a handle.</summary>
    public static void AddExStyle(Window window, int flags)
    {
        nint hwnd = window.Handle();
        if (hwnd == 0) return;
        int style = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
        NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE, style | flags);
    }
}

/// <summary>
/// Hooks the messages of an existing window (WPF's HwndSource.AddHook). Avalonia doesn't expose its window procedure,
/// so the window is subclassed: our hook runs first, everything else goes on to Avalonia.
/// </summary>
internal static class WindowSubclass
{
    private delegate nint WndProcDelegate(nint hwnd, uint msg, nint wParam, nint lParam);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);
    [DllImport("user32.dll", EntryPoint = "CallWindowProcW")] private static extern nint CallWindowProc(nint previous, nint hwnd, uint msg, nint wParam, nint lParam);
    private const int GWLP_WNDPROC = -4;
    private const uint WM_NCDESTROY = 0x0082;

    private sealed class Entry
    {
        public nint Previous;
        public WndProcDelegate Proc = null!;          // kept alive while the window lives
        public MessageWindow.Hook Hook = null!;
    }
    private static readonly Dictionary<nint, Entry> Live = new();

    /// <summary>Adds a hook to a window. Only one per window; a second call replaces the hook.</summary>
    public static void Add(nint hwnd, MessageWindow.Hook hook)
    {
        if (hwnd == 0) return;
        lock (Live)
        {
            if (Live.TryGetValue(hwnd, out var existing)) { existing.Hook = hook; return; }
            var entry = new Entry { Hook = hook };
            entry.Proc = (h, msg, w, l) =>
            {
                if (msg == WM_NCDESTROY)
                {
                    SetWindowLongPtr(h, GWLP_WNDPROC, entry.Previous);
                    lock (Live) Live.Remove(h);
                    return CallWindowProc(entry.Previous, h, msg, w, l);
                }
                bool handled = false;
                nint result = entry.Hook(h, (int)msg, w, l, ref handled);
                return handled ? result : CallWindowProc(entry.Previous, h, msg, w, l);
            };
            entry.Previous = SetWindowLongPtr(hwnd, GWLP_WNDPROC, Marshal.GetFunctionPointerForDelegate(entry.Proc));
            Live[hwnd] = entry;
        }
    }
}

/// <summary>
/// A hidden message-only window (WPF's HwndSource with HWND_MESSAGE as parent). WM_HOTKEY and other posted messages
/// for it arrive on the UI thread through Avalonia's normal message loop.
/// </summary>
internal sealed class MessageWindow : IDisposable
{
    public delegate nint Hook(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled);

    private delegate nint WndProcDelegate(nint hwnd, uint msg, nint wParam, nint lParam);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint cbSize; public uint style; public nint lpfnWndProc; public int cbClsExtra; public int cbWndExtra;
        public nint hInstance; public nint hIcon; public nint hCursor; public nint hbrBackground;
        public string? lpszMenuName; public string lpszClassName; public nint hIconSm;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ushort RegisterClassEx(ref WNDCLASSEX wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowEx(int exStyle, string className, string windowName, int style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern nint DefWindowProc(nint hwnd, uint msg, nint wParam, nint lParam);

    private static readonly HashSet<string> Registered = new();
    private static readonly WndProcDelegate SharedProc = Dispatch;           // kept alive for the life of the app
    private static readonly Dictionary<nint, MessageWindow> Live = new();
    private readonly List<Hook> _hooks = new();

    public nint Handle { get; private set; }

    /// <param name="receivesBroadcasts">
    /// True for an invisible top-level window instead of a message-only one: only top-level windows get broadcasts such as
    /// WM_DISPLAYCHANGE and "TaskbarCreated" (Explorer restarted).
    /// </param>
    public MessageWindow(string name, bool receivesBroadcasts = false)
    {
        string cls = "EVE-IW-Preview.Msg." + name.Replace(' ', '.');
        nint instance = NativeMethods.GetModuleHandle(null);
        lock (Registered)
        {
            if (Registered.Add(cls))
            {
                var wc = new WNDCLASSEX
                {
                    cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                    lpfnWndProc = Marshal.GetFunctionPointerForDelegate(SharedProc),
                    hInstance = instance,
                    lpszClassName = cls
                };
                RegisterClassEx(ref wc);
            }
        }
        // -3 = HWND_MESSAGE. The top-level kind is a never-shown tool window (WS_EX_TOOLWINDOW, WS_POPUP), so it is not in Alt+Tab.
        Handle = receivesBroadcasts
            ? CreateWindowEx(0x80, cls, name, unchecked((int)0x80000000), 0, 0, 0, 0, 0, 0, instance, 0)
            : CreateWindowEx(0, cls, name, 0, 0, 0, 0, 0, new nint(-3), 0, instance, 0);
        if (Handle != 0) lock (Live) Live[Handle] = this;
    }

    public void AddHook(Hook hook) => _hooks.Add(hook);

    private static nint Dispatch(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        MessageWindow? owner;
        lock (Live) Live.TryGetValue(hwnd, out owner);
        if (owner is not null)
        {
            foreach (var hook in owner._hooks.ToArray())
            {
                bool handled = false;
                nint result = hook(hwnd, (int)msg, wParam, lParam, ref handled);
                if (handled) return result;
            }
        }
        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    public void Dispose()
    {
        if (Handle == 0) return;
        lock (Live) Live.Remove(Handle);
        DestroyWindow(Handle);
        Handle = 0;
    }
}
