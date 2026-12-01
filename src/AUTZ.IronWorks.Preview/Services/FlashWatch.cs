// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using AUTZ.IronWorks.Preview.Core;
using Forms = System.Windows.Forms;

namespace AUTZ.IronWorks.Preview.Services;

/// <summary>
/// Detailed-logging diagnostics for a brief window that appears (a white flash, for example) when a
/// tray notification is shown. It never runs while Detailed logging is off and adds no UI of its own:
///  - every WPF window this app shows is logged with its bounds and monitor;
///  - for a couple of seconds after each balloon, any top-level window that becomes visible is logged
///    with its class, process, rectangle and monitor, whether or not it belongs to this app.
/// Other programs' titles are deliberately not written: the log stays shareable.
/// </summary>
internal static class FlashWatch
{
    private static int _running;
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Window, object> Tracked = new();

    /// <summary>Installs the app-window tracing. Call once, on the UI thread, before windows are created.</summary>
    public static void Install()
    {
        try
        {
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
                new RoutedEventHandler((sender, _) => Track(sender as Window)));
        }
        catch (Exception ex) { Log.Debug("FLASH", "own-window tracing couldn't start: " + ex.GetType().Name); }
    }

    /// <summary>Watches for new visible top-level windows for a short time after a notification.</summary>
    public static void Start(string reason, int milliseconds = 2500)
    {
        if (!Log.Verbose) return;
        if (Interlocked.Exchange(ref _running, 1) == 1) return;
        // Snapshot before returning, so a window that appears immediately after the caller's next line is caught.
        var before = VisibleWindows();
        Task.Run(async () =>
        {
            try
            {
                Log.Debug("FLASH", $"watching for {milliseconds} ms after {reason}; foreground={Log.Win(NativeMethods.GetForegroundWindow())}");
                long deadline = Environment.TickCount64 + milliseconds;
                var reported = new HashSet<nint>();
                while (Environment.TickCount64 < deadline)
                {
                    foreach (nint hwnd in VisibleWindows())
                    {
                        if (before.Contains(hwnd) || !reported.Add(hwnd)) continue;
                        Log.Debug("FLASH", "new window: " + Describe(hwnd) +
                                           "; foreground=" + Log.Win(NativeMethods.GetForegroundWindow()));
                    }
                    await Task.Delay(40).ConfigureAwait(false);
                }
                Log.Debug("FLASH", "watch finished");
            }
            catch (Exception ex) { Log.Debug("FLASH", "watch failed: " + ex.GetType().Name); }
            finally { Interlocked.Exchange(ref _running, 0); }
        });
    }

    /// <summary>The monitor a rectangle belongs to, or "?" when Windows cannot say.</summary>
    public static string ScreenName(int x, int y)
    {
        try { return Forms.Screen.FromPoint(new System.Drawing.Point(x, y)).DeviceName; }
        catch { return "?"; }
    }

    private static void Track(Window? window)
    {
        if (window is null || !Log.Verbose) return;
        DescribeWindow(window, "shown");
        // A flash can also be an already-loaded window being shown again, which does not raise Loaded.
        if (!Tracked.TryAdd(window, new object())) return;
        window.IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true) DescribeWindow(window, "became visible");
        };
    }

    private static void DescribeWindow(Window? window, string how)
    {
        if (window is null || !Log.Verbose) return;
        try
        {
            nint hwnd = new WindowInteropHelper(window).Handle;
            string screen = hwnd != 0 ? Forms.Screen.FromHandle(hwnd).DeviceName : ScreenName((int)window.Left, (int)window.Top);
            Log.Debug("FLASH",
                $"our window {how}: {window.GetType().Name} '{window.Title}' " +
                $"at {window.Left:0},{window.Top:0} {window.ActualWidth:0}x{window.ActualHeight:0} on {screen}");
        }
        catch (Exception ex) { Log.Debug("FLASH", "own window description failed: " + ex.GetType().Name); }
    }

    private static HashSet<nint> VisibleWindows()
    {
        var visible = new HashSet<nint>();
        try
        {
            NativeMethods.EnumWindows((hwnd, _) =>
            {
                if (NativeMethods.IsWindowVisible(hwnd)) visible.Add(hwnd);
                return true;
            }, 0);
        }
        catch (Exception ex) { Log.Debug("FLASH", "window enumeration failed: " + ex.GetType().Name); }
        return visible;
    }

    private static string Describe(nint hwnd)
    {
        try
        {
            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            string process = "?";
            try { process = Process.GetProcessById((int)pid).ProcessName; } catch { }

            var name = new StringBuilder(256);
            NativeMethods.GetClassName(hwnd, name, name.Capacity);
            NativeMethods.GetWindowRect(hwnd, out var rect);
            string screen = ScreenName(rect.Left, rect.Top);
            string title = "";
            if (pid == (uint)Environment.ProcessId)
            {
                var text = new StringBuilder(256);
                NativeMethods.GetWindowText(hwnd, text, text.Capacity);
                title = " title='" + text.ToString().Trim() + "'";
            }
            return $"0x{hwnd:X} class='{name}' process={process} " +
                   $"rect={rect.Left},{rect.Top} {rect.Right - rect.Left}x{rect.Bottom - rect.Top} screen={screen}{title}";
        }
        catch (Exception ex) { return $"0x{hwnd:X} ({ex.GetType().Name})"; }
    }
}
