using System.IO;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using AUTZ.IronWorks.Preview.Core;
namespace AUTZ.IronWorks.Preview.Services;
internal static class PopoutLayout
{
    public sealed class Position
    {
        public bool Open { get; set; }
        public double Left { get; set; }
        public double Top { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public bool Maximized { get; set; }

        /// <summary>Stacking order among the tracked popouts: 0 = topmost. Null in files written before this
        /// existed, and for windows whose handle wasn't up yet when the snapshot was taken.</summary>
        public int? Z { get; set; }
    }
    private static readonly string FilePath = Path.Combine(AppInfo.DataFolder, "popout-layout.json");
    private static readonly Dictionary<string,Position> Saved = Load();
    private static readonly Dictionary<string,Window> Live = new();
    private static bool _shuttingDown;
    private static readonly HashSet<string> UserClosed = new();
    public static void MarkUserClosed(string key) => UserClosed.Add(key);
    private static Dictionary<string,Position> Load()
    {
        try { if (File.Exists(FilePath)) return JsonSerializer.Deserialize<Dictionary<string,Position>>(File.ReadAllText(FilePath)) ?? new(); }
        catch { }
        return new();
    }
    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(AppInfo.DataFolder);
            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(Saved));
            File.Move(temp, FilePath, true);
        }
        catch (Exception ex) { Log.Debug("WINDOW", "layout save failed: " + ex.GetType().Name); }
    }
    // Saved Left / Top are DIPs (as earlier versions wrote them); Avalonia places windows in physical pixels.
    private static double ScaleOf(Window window)
    {
        double s = window.DesktopScaling;
        if (s > 0) return s;
        s = window.Screens.Primary?.Scaling ?? 1;
        return s > 0 ? s : 1;
    }

    private static Position? Snapshot(Window window)
    {
        if (window.WindowState == WindowState.Minimized) return null;
        bool max = window.WindowState == WindowState.Maximized;
        double scale = ScaleOf(window);
        int? z = StackingRank(window);
        if (max)
        {
            // Avalonia has no RestoreBounds: keep the size it had before it was maximised
            var key = Live.FirstOrDefault(p => ReferenceEquals(p.Value, window)).Key;
            if (key is not null && Saved.TryGetValue(key, out var before))
                return new Position { Open = true, Left = before.Left, Top = before.Top, Width = before.Width, Height = before.Height, Maximized = true, Z = z };
            return null;
        }
        return new Position
        {
            Open = true,
            Left = window.Position.X / scale,
            Top = window.Position.Y / scale,
            Width = window.Bounds.Width > 0 ? window.Bounds.Width : window.Width,
            Height = window.Bounds.Height > 0 ? window.Bounds.Height : window.Height,
            Maximized = false,
            Z = z
        };
    }

    /// <summary>How many tracked popouts sit above this window in the Z order (0 = topmost among them).
    /// Walks GW_HWNDPREV, which the Win32 docs define as the window above in the Z order (verified against
    /// GW_HWNDFIRST). Non-popout windows along the way are ignored, so the ranks stay a dense 0..n-1.</summary>
    private static int? StackingRank(Window window)
    {
        nint hwnd = window.Handle();
        if (hwnd == 0) return null;
        var tracked = new HashSet<nint>();
        foreach (var other in Live.Values)
        {
            nint h = other.Handle();
            if (h != 0 && h != hwnd) tracked.Add(h);
        }
        if (tracked.Count == 0) return 0;
        int above = 0;
        for (nint h = NativeMethods.GetWindow(hwnd, NativeMethods.GW_HWNDPREV); h != 0; h = NativeMethods.GetWindow(h, NativeMethods.GW_HWNDPREV))
        {
            if (tracked.Contains(h)) above++;
        }
        return above;
    }

    /// <summary>Re-applies the saved stacking order (0 = topmost) after startup has reopened the popouts, which
    /// otherwise come up in the fixed order they were opened in. Raises each saved window to the top, bottom-most
    /// first, so the last raise (Z = 0) ends up on top; SWP_NOACTIVATE keeps focus where the user left it.
    /// Layout files written before Z existed have nothing to restore and are left alone.</summary>
    public static void RestoreStacking()
    {
        var ordered = Saved.Where(p => p.Value.Z is not null && Live.ContainsKey(p.Key))
                           .OrderByDescending(p => p.Value.Z!.Value)   // bottom-most first
                           .ToList();
        if (ordered.Count < 2) return;
        foreach (var (key, _) in ordered)
        {
            nint hwnd = Live[key].Handle();
            if (hwnd == 0) continue;
            NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_TOP, 0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }
        Log.Debug("WINDOW", "restored popout stacking: " + string.Join(", ", ordered.Select(p => $"{p.Key}({p.Value.Z})")));
    }

    public static void Track(string key, Window window)
    {
        Live[key] = window;
        UserClosed.Remove(key);
        if (Saved.TryGetValue(key, out var saved))
        {
            // a layout saved against another display can be garbage (NaN, absurd size, off-screen): clamp the
            // size and fall back to the default position rather than restoring something unusable
            if (double.IsNaN(saved.Left) || double.IsNaN(saved.Top) || double.IsNaN(saved.Width) || double.IsNaN(saved.Height))
            {
                Log.Write($"popout '{key}': the saved layout was unreadable, using the default position and size");
                Saved.Remove(key);
            }
            else
            {
                if (saved.Width >= window.MinWidth && saved.Height >= window.MinHeight)
                {
                    window.Width = Math.Min(saved.Width, window.MaxWidth);
                    window.Height = Math.Min(saved.Height, window.MaxHeight);
                }
                double scale = ScaleOf(window);
                int left = (int)Math.Round(saved.Left * scale), top = (int)Math.Round(saved.Top * scale);
                int width = (int)Math.Round(window.Width * scale);
                bool onScreen = Win32Host.Monitors().Select(m => m.WorkArea).Any(a =>
                    left + width > a.X + 60 && left < a.Right - 60 &&
                    top + 40 < a.Bottom && top >= a.Y - 10);
                if (onScreen)
                {
                    window.WindowStartupLocation = WindowStartupLocation.Manual;
                    window.Position = new PixelPoint(left, top);
                }
                else Log.Write($"popout '{key}': the saved position {left},{top} is off-screen, using the default position");
                if (saved.Maximized) window.WindowState = WindowState.Maximized;
            }
        }
        void Capture()
        {
            if (!window.IsVisible) return;
            var now = Snapshot(window);
            if (now is null || now.Width < 100 || now.Height < 40 || double.IsNaN(now.Left) || double.IsNaN(now.Top)) return;
            Saved[key] = now;
            Save();
        }
        window.PositionChanged += (_, _) => Capture();
        window.SizeChanged += (_, _) => Capture();
        window.PropertyChanged += (_, e) => { if (e.Property == Window.WindowStateProperty) Capture(); };
        // clicking a popout raises it without moving or resizing it: the stack changed, the bounds didn't
        window.Activated += (_, _) => Capture();
        window.Closing += (_, e) =>
        {
            if (e.Cancel) return;
            Capture();
        };
        window.Closed += (_, _) =>
        {
            Live.Remove(key);
            if (Saved.TryGetValue(key, out var item))
            {
                item.Open = _shuttingDown || !UserClosed.Remove(key);
                Save();
            }
        };
    }
    public static void Shutdown()
    {
        _shuttingDown = true;
        foreach (var (key, window) in Live.ToArray())
        {
            var now = Snapshot(window);
            if (now is not null) Saved[key] = now;
        }
        Save();
    }

    /// <summary>Writes the live window layout to disk now, without marking anything as closed. Called before an
    /// update installs, because the helper closes this app without the normal shutdown path.</summary>
    public static void Flush()
    {
        foreach (var (key, window) in Live.ToArray())
        {
            var now = Snapshot(window);
            if (now is not null) Saved[key] = now;
        }
        Save();
    }
    public static bool WasOpen(string key) => Saved.TryGetValue(key,out var item) && item.Open;
}


