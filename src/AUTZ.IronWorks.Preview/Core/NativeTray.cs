// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using System.Runtime.InteropServices;

namespace AUTZ.IronWorks.Preview.Core;

/// <summary>One line of the tray menu. Leave Children empty for a normal item; Separator draws a line.</summary>
internal sealed class TrayItem
{
    public string Text = "";
    public bool Enabled = true;
    public bool Checked;
    public bool Bold;
    public bool Separator;
    public Action? Click;
    public List<TrayItem> Children { get; } = new();

    public static TrayItem Line() => new() { Separator = true };
}

/// <summary>
/// The notification-area icon, done straight with Shell_NotifyIcon (WinForms' NotifyIcon did this before).
/// Right-click builds the menu fresh each time, double-click and balloon clicks raise events, and the icon comes back
/// by itself when Windows Explorer restarts.
/// </summary>
internal sealed class NativeTray : IDisposable
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public int cbSize; public nint hWnd; public uint uID; public uint uFlags; public uint uCallbackMessage; public nint hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState; public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags; public Guid guidItem; public nint hBalloonIcon;
    }
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(uint message, ref NOTIFYICONDATA data);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern uint ExtractIconEx(string file, int index, nint[]? large, nint[]? small, uint count);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll")] private static extern nint LoadIcon(nint instance, nint name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(nint menu, uint flags, nint id, string? text);
    [DllImport("user32.dll")] private static extern bool SetMenuDefaultItem(nint menu, uint item, uint byPosition);
    [DllImport("user32.dll")] private static extern int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint hwnd, nint tpm);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool PostMessage(nint hwnd, uint msg, nint wParam, nint lParam);

    private const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4;
    private const uint NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4, NIF_INFO = 0x10, NIF_SHOWTIP = 0x80;
    private const uint NIIF_INFO = 1;
    private const uint NOTIFYICON_VERSION_4 = 4;
    private const int WM_CALLBACK = 0x8000 + 0x51;        // WM_APP + 0x51
    private const int WM_CONTEXTMENU = 0x007B, WM_LBUTTONDBLCLK = 0x0203, WM_RBUTTONUP = 0x0205;
    private const int NIN_BALLOONSHOW = 0x0402, NIN_BALLOONHIDE = 0x0403, NIN_BALLOONTIMEOUT = 0x0404, NIN_BALLOONUSERCLICK = 0x0405;
    private const uint MF_STRING = 0, MF_GRAYED = 1, MF_CHECKED = 8, MF_POPUP = 0x10, MF_SEPARATOR = 0x800;
    private const uint TPM_RIGHTBUTTON = 2, TPM_RETURNCMD = 0x100, TPM_NONOTIFY = 0x80;

    private readonly MessageWindow _window = new("EVE-IW-Preview tray", receivesBroadcasts: true);   // gets "TaskbarCreated"
    private readonly uint _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private readonly nint _icon;
    private readonly bool _ownsIcon;
    private string _tip;
    private bool _added;

    /// <summary>Builds the menu each time it opens (so it always shows the current state).</summary>
    public Func<List<TrayItem>>? MenuBuilder { get; set; }
    public event Action? DoubleClick;
    public event Action? BalloonShown;
    public event Action? BalloonClosed;
    public event Action? BalloonClicked;

    public NativeTray(string tip)
    {
        _tip = tip.Length > 127 ? tip[..127] : tip;
        (_icon, _ownsIcon) = LoadAppIcon();
        _window.AddHook(WndProc);
        Add();
    }

    /// <summary>The exe's own icon (Assets\app.ico), small size.</summary>
    private static (nint, bool) LoadAppIcon()
    {
        try
        {
            string? path = Environment.ProcessPath;
            if (path is not null)
            {
                var small = new nint[1];
                if (ExtractIconEx(path, 0, null, small, 1) > 0 && small[0] != 0) return (small[0], true);
            }
        }
        catch { }
        return (LoadIcon(0, new nint(32512)), false);      // IDI_APPLICATION
    }

    private NOTIFYICONDATA Data(uint flags) => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _window.Handle,
        uID = 1,
        uFlags = flags,
        uCallbackMessage = WM_CALLBACK,
        hIcon = _icon,
        szTip = _tip,
        szInfo = "",
        szInfoTitle = ""
    };

    private void Add()
    {
        var data = Data(NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP);
        _added = Shell_NotifyIcon(NIM_ADD, ref data);
        data.uVersion = NOTIFYICON_VERSION_4;
        Shell_NotifyIcon(NIM_SETVERSION, ref data);
    }

    /// <summary>A Windows notification from the tray icon.</summary>
    public void ShowBalloon(string title, string text, int milliseconds)
    {
        if (!_added) Add();
        var data = Data(NIF_INFO);
        data.szInfoTitle = title.Length > 63 ? title[..63] : title;
        data.szInfo = text.Length > 255 ? text[..255] : text;
        data.dwInfoFlags = NIIF_INFO;
        data.uVersion = (uint)Math.Clamp(milliseconds, 1000, 30000);     // timeout (ignored by newer Windows)
        Shell_NotifyIcon(NIM_MODIFY, ref data);
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (_taskbarCreated != 0 && msg == (int)_taskbarCreated)
        {
            Add();                                           // Explorer restarted: put the icon back
            return 0;
        }
        if (msg != WM_CALLBACK) return 0;
        handled = true;
        int what = (int)(lParam.ToInt64() & 0xFFFF);        // NOTIFYICON_VERSION_4: the event is in the low word
        switch (what)
        {
            case WM_LBUTTONDBLCLK: DoubleClick?.Invoke(); break;
            case WM_RBUTTONUP:
            case WM_CONTEXTMENU: ShowMenu(); break;
            case NIN_BALLOONSHOW: BalloonShown?.Invoke(); break;
            case NIN_BALLOONHIDE:
            case NIN_BALLOONTIMEOUT: BalloonClosed?.Invoke(); break;
            case NIN_BALLOONUSERCLICK: BalloonClicked?.Invoke(); break;
        }
        return 0;
    }

    private void ShowMenu()
    {
        var items = MenuBuilder?.Invoke();
        if (items is null || items.Count == 0) return;
        var actions = new Dictionary<int, Action>();
        var menus = new List<nint>();
        int next = 1;

        nint Build(List<TrayItem> list)
        {
            nint menu = CreatePopupMenu();
            menus.Add(menu);
            uint position = 0;
            foreach (var item in list)
            {
                if (item.Separator) { AppendMenu(menu, MF_SEPARATOR, 0, null); position++; continue; }
                uint flags = MF_STRING | (item.Enabled ? 0 : MF_GRAYED) | (item.Checked ? MF_CHECKED : 0);
                if (item.Children.Count > 0)
                {
                    AppendMenu(menu, flags | MF_POPUP, Build(item.Children), item.Text);
                }
                else
                {
                    int id = next++;
                    if (item.Click is not null) actions[id] = item.Click;
                    AppendMenu(menu, flags, id, item.Text);
                }
                if (item.Bold) SetMenuDefaultItem(menu, position, 1);
                position++;
            }
            return menu;
        }

        nint root = Build(items);
        try
        {
            GetCursorPos(out var at);
            SetForegroundWindow(_window.Handle);             // so the menu closes when you click elsewhere
            int chosen = TrackPopupMenuEx(root, TPM_RIGHTBUTTON | TPM_RETURNCMD | TPM_NONOTIFY, at.X, at.Y, _window.Handle, 0);
            PostMessage(_window.Handle, 0, 0, 0);            // WM_NULL, as Windows asks
            if (chosen != 0 && actions.TryGetValue(chosen, out var action))
            {
                try { action(); }
                catch (Exception ex) { AUTZ.IronWorks.Preview.Services.Log.Write("Tray menu action failed: " + ex.Message); }
            }
        }
        finally
        {
            DestroyMenu(root);                               // destroys the submenus with it
        }
    }

    public void Dispose()
    {
        if (_added)
        {
            var data = Data(0);
            Shell_NotifyIcon(NIM_DELETE, ref data);
            _added = false;
        }
        if (_ownsIcon && _icon != 0) DestroyIcon(_icon);
        _window.Dispose();
    }
}
