// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using AUTZ.IronWorks.Preview.Core;
using AUTZ.IronWorks.Preview.Models;

namespace AUTZ.IronWorks.Preview.Views;

/// <summary>
/// One live thumbnail per EVE client.
/// Click to switch. Shift + right-drag to move. Shift + drag the orange corner to resize.
/// It never takes focus from the game.
/// </summary>
public sealed class ThumbnailWindow : Window
{
    private const int DragThreshold = 4;     // pixels before a Shift + right-click turns into a drag
    private const double GripSize = 18;      // size of the resize corner, in DIPs
    private const double MinWidthDip = 80;
    private const double MaxWidthDip = 1600;
    private const double MinHeightDip = 45;

    private readonly AppSettings _settings;
    private nint _thumbnail;
    private LabelWindow? _label;

    private LabelSpec? _labelSpec;
    private BorderSpec? _borderSpec;
    private bool _excluded;

    private bool _dragging;
    private bool _dragMoved;
    private NativeMethods.POINT _dragStartCursor;
    private NativeMethods.RECT _dragStartRect;

    // Shift is polled only while the mouse is over this thumbnail (nothing runs the rest of the time), so the corner
    // appears the moment Shift goes down even if the mouse is not moving
    private readonly DispatcherTimer _shiftTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(80) };

    private bool _resizing;
    private NativeMethods.POINT _resizeStartCursor;
    private NativeMethods.RECT _resizeStartRect;
    private IPointer? _captured;

    public EveClientWindow Client { get; }

    /// <summary>Returns the screen rectangles of the other thumbnails, used for snapping.</summary>
    internal Func<ThumbnailWindow, IReadOnlyList<NativeMethods.RECT>>? SnapTargets { get; set; }

    public event Action<ThumbnailWindow>? Clicked;
    public event Action<ThumbnailWindow>? Moved;
    public new event Action<ThumbnailWindow>? Resized;      // hides Avalonia's own Resized: the manager wants the thumbnail

    /// <summary>Raised while resizing, with the new size in DIPs, so other thumbnails can follow.</summary>
    public event Action<ThumbnailWindow, double, double>? Resizing;

    // ---------- position in DIPs (saved layouts use these, as the WPF version did) ----------
    private double Scale => DesktopScaling > 0 ? DesktopScaling : 1;

    /// <summary>Left edge in DIPs.</summary>
    public double Left
    {
        get => Position.X / Scale;
        set => Position = new PixelPoint((int)Math.Round(value * Scale), Position.Y);
    }

    /// <summary>Top edge in DIPs.</summary>
    public double Top
    {
        get => Position.Y / Scale;
        set => Position = new PixelPoint(Position.X, (int)Math.Round(value * Scale));
    }

    public double ActualWidth => Bounds.Width > 0 ? Bounds.Width : Width;
    public double ActualHeight => Bounds.Height > 0 ? Bounds.Height : Height;

    public ThumbnailWindow(EveClientWindow client, AppSettings settings, double width, double height, double left, double top)
    {
        Client = client;
        _settings = settings;

        Title = AppInfo.Name + " - " + client.CharacterName;
        SystemDecorations = SystemDecorations.None;
        CanResize = false;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = settings.AlwaysOnTop;
        Background = Brushes.Black;
        Cursor = DefaultCursor;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = width;
        Height = height;
        var primary = Screens.Primary;
        double startScale = primary?.Scaling > 0 ? primary.Scaling : 1;
        Position = new PixelPoint((int)Math.Round(left * startScale), (int)Math.Round(top * startScale));

        Opened += OnOpened;
        SizeChanged += (_, _) => { UpdateThumbnail(); _label?.SyncToOwner(); };
        PositionChanged += (_, _) => _label?.SyncToOwner();
        ScalingChanged += (_, _) => UpdateThumbnail();
        PointerPressed += OnPointerPressed;
        PointerReleased += OnPointerReleased;
        PointerMoved += OnMouseMoved;
        _shiftTimer.Tick += (_, _) =>
        {
            UpdateGrip();
            UpdateCursor(CursorInWindow());
        };
        PointerEntered += (_, _) =>
        {
            _shiftTimer.Start();
            UpdateGrip();
        };
        PointerExited += (_, _) =>
        {
            if (!_resizing && !_dragging) _shiftTimer.Stop();
            UpdateGrip();
        };
        PointerCaptureLost += (_, _) =>
        {
            _captured = null;
            bool moved = _dragging && _dragMoved;
            bool resized = _resizing;
            _dragging = false;
            _resizing = false;
            UpdateGrip();
            if (moved) Moved?.Invoke(this);
            if (resized) Resized?.Invoke(this);
        };
        Closed += OnClosed;
        // the overlay follows the thumbnail when it is hidden (hide-when-EVE-not-focused, hide-active) and shown again
        PropertyChanged += (_, e) =>
        {
            if (e.Property != IsVisibleProperty || _label is null) return;
            if (IsVisible) ShowOverlay();
            else _label.Hide();
        };
    }

    private void ShowOverlay()
    {
        if (_label is null || _label.IsVisible) return;
        _label.SyncToOwner();
        try { _label.Show(this); }                       // owned: always just above its thumbnail, like WPF's Owner
        catch (InvalidOperationException) { _label.Show(); }
    }

    /// <summary>Character thumbnails and login screen thumbnails each have their own "clickable" option.</summary>
    private bool CanClick => Client.IsLoginScreen ? _settings.LoginScreensClickable : _settings.ThumbnailsClickable;

    private Cursor DefaultCursor => new(CanClick ? StandardCursorType.Hand : StandardCursorType.Arrow);

    internal NativeMethods.RECT GetBounds()
    {
        NativeMethods.GetWindowRect(this.Handle(), out var rect);
        return rect;
    }

    public void SetLabel(LabelSpec spec)
    {
        _labelSpec = spec;
        _label?.SetLabel(spec);
    }

    public void SetBorder(BorderSpec? spec)
    {
        _borderSpec = spec;
        _label?.SetBorder(spec);
    }

    public void SetExcluded(bool excluded)
    {
        _excluded = excluded;
        _label?.SetExcluded(excluded);
    }

    /// <summary>Re-applies size and opacity to the DWM thumbnail (used after settings change).</summary>
    public void RefreshThumbnail() => UpdateThumbnail();

    private static bool ShiftHeld() =>
        (NativeMethods.GetAsyncKeyState(NativeMethods.VK_SHIFT) & 0x8000) != 0;

    private static nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_MOUSEACTIVATE)
        {
            handled = true;
            return NativeMethods.MA_NOACTIVATE;          // deliver the click, but don't activate this window
        }
        return 0;
    }

    public void SetAlwaysOnTop(bool onTop)
    {
        Topmost = onTop;
        if (_label is not null) _label.Topmost = onTop;
    }

    /// <summary>The overlay window on top of this thumbnail (label, border, resize corner).</summary>
    internal LabelWindow? Overlay => _label;

    /// <summary>Where the mouse is, in this window's DIPs (for the Shift timer, which has no pointer event).</summary>
    private Point CursorInWindow()
    {
        NativeMethods.GetCursorPos(out var cursor);
        return new Point((cursor.X - Position.X) / RenderScaling, (cursor.Y - Position.Y) / RenderScaling);
    }

    /// <summary>The orange resize corner shows only while Shift is held over the thumbnail (or while it is being resized).</summary>
    private void UpdateGrip() =>
        _label?.SetGripVisible(!_settings.LockPositions && (_resizing || (IsPointerOver && ShiftHeld())));

    /// <summary>Cursor hints: corner (Shift held) = resize, Shift = move, otherwise a hand only when clicking does something.</summary>
    private void UpdateCursor(Point p)
    {
        if (_resizing || _dragging) return;
        bool shift = ShiftHeld();
        if (!_settings.LockPositions && shift && IsInGrip(p)) Cursor = new Cursor(StandardCursorType.BottomRightCorner);
        else if (!_settings.LockPositions && shift) Cursor = new Cursor(StandardCursorType.SizeAll);
        else Cursor = DefaultCursor;
    }

    // ---------- thumbnail ----------

    private void OnOpened(object? sender, EventArgs e)
    {
        nint hwnd = this.Handle();

        // An overlay: out of Alt+Tab and the taskbar, and it never takes focus when clicked (so a click can't pull
        // the taskbar up over a full-screen game).
        Win32Host.AddExStyle(this, NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE);
        WindowSubclass.Add(hwnd, WndProc);

        if (NativeMethods.DwmRegisterThumbnail(hwnd, Client.Handle, out _thumbnail) != 0) _thumbnail = 0;
        UpdateThumbnail();

        if (_label is not null) return;
        _label = new LabelWindow { Host = this, Topmost = Topmost };
        if (_labelSpec is not null) _label.SetLabel(_labelSpec);
        _label.SetBorder(_borderSpec);
        _label.SetExcluded(_excluded);
        ShowOverlay();
        UpdateThumbnail();
    }

    private void UpdateThumbnail()
    {
        if (_thumbnail == 0) return;
        nint hwnd = this.Handle();
        if (hwnd == 0 || !NativeMethods.GetClientRect(hwnd, out var rect)) return;

        byte opacity = (byte)Math.Clamp((int)Math.Round(_settings.ThumbnailOpacityPercent * 255 / 100.0), 25, 255);

        var props = new NativeMethods.DWM_THUMBNAIL_PROPERTIES
        {
            Flags = NativeMethods.DWM_TNP_RECTDESTINATION | NativeMethods.DWM_TNP_VISIBLE |
                    NativeMethods.DWM_TNP_OPACITY | NativeMethods.DWM_TNP_SOURCECLIENTAREAONLY,
            Destination = new NativeMethods.RECT
            {
                Left = 0,
                Top = 0,
                Right = Math.Max(1, rect.Right),
                Bottom = Math.Max(1, rect.Bottom)
            },
            Opacity = opacity,
            Visible = true,
            SourceClientAreaOnly = true
        };
        NativeMethods.DwmUpdateThumbnailProperties(_thumbnail, ref props);
    }

    // ---------- mouse ----------

    private bool IsInGrip(Point p) => p.X >= ActualWidth - GripSize && p.Y >= ActualHeight - GripSize;

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        e.Handled = true;
        if (point.Properties.PointerUpdateKind == PointerUpdateKind.LeftButtonPressed)
        {
            // the corner only exists while Shift is held; without Shift a click there is a normal click
            if (ShiftHeld() && IsInGrip(point.Position))
            {
                if (!_settings.LockPositions) BeginResize(e.Pointer);
                return; // the corner never switches clients
            }

            // the left button only ever switches (or, in the corner, resizes): it never moves the thumbnail
            if (CanClick) Clicked?.Invoke(this);
            else AUTZ.IronWorks.Preview.Services.Log.Debug("SWITCH", "thumbnail click ignored: clicking is switched off for " + (Client.IsLoginScreen ? "login screen" : "character") + " thumbnails (Thumbnails > Interaction)");
        }
        else if (point.Properties.PointerUpdateKind == PointerUpdateKind.RightButtonPressed)
        {
            if (ShiftHeld() && !_settings.LockPositions) BeginDrag(e.Pointer);     // Shift + right-drag moves the thumbnail; a plain right-click does nothing
        }
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        var kind = e.GetCurrentPoint(this).Properties.PointerUpdateKind;
        if (kind == PointerUpdateKind.LeftButtonReleased && _resizing)
        {
            e.Handled = true;
            EndResize();
        }
        else if (kind == PointerUpdateKind.RightButtonReleased && _dragging)
        {
            e.Handled = true;
            FinishDrag();
        }
    }

    private void Capture(IPointer pointer)
    {
        _captured = pointer;
        pointer.Capture(this);
    }

    private void Release()
    {
        var pointer = _captured;
        _captured = null;
        pointer?.Capture(null);
    }

    private void BeginResize(IPointer pointer)
    {
        NativeMethods.GetCursorPos(out _resizeStartCursor);
        NativeMethods.GetWindowRect(this.Handle(), out _resizeStartRect);
        _resizing = true;
        UpdateGrip();
        Capture(pointer);
    }

    private void DoResize(PointerEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { EndResize(); return; }

        NativeMethods.GetCursorPos(out var cursor);
        int dx = cursor.X - _resizeStartCursor.X;
        int dy = cursor.Y - _resizeStartCursor.Y;

        int startW = Math.Max(1, _resizeStartRect.Right - _resizeStartRect.Left);
        int startH = Math.Max(1, _resizeStartRect.Bottom - _resizeStartRect.Top);
        double ratio = startW / (double)startH;

        double dpi = RenderScaling;
        double minW = Math.Max(MinWidthDip * dpi, MinHeightDip * dpi * ratio);
        double maxW = Math.Max(MaxWidthDip * dpi, minW);

        // follow whichever direction you pulled further, and keep the original shape
        double scale = Math.Max((startW + dx) / (double)startW, (startH + dy) / (double)startH);
        int newW = (int)Math.Round(Math.Clamp(startW * scale, minW, maxW));
        int newH = Math.Max(1, (int)Math.Round(newW / ratio));

        // Avalonia sizes are in DIPs: setting them keeps its layout in step with the native window
        Width = newW / dpi;
        Height = newH / dpi;

        Resizing?.Invoke(this, newW / dpi, newH / dpi);
    }

    private void EndResize()
    {
        _resizing = false;
        Release();
        if (!IsPointerOver) _shiftTimer.Stop();
        UpdateGrip();
        Resized?.Invoke(this);
    }

    private void BeginDrag(IPointer pointer)
    {
        NativeMethods.GetCursorPos(out _dragStartCursor);
        NativeMethods.GetWindowRect(this.Handle(), out _dragStartRect);
        _dragging = true;
        _dragMoved = false;
        Capture(pointer);
    }

    private void OnMouseMoved(object? sender, PointerEventArgs e)
    {
        if (_resizing) { DoResize(e); return; }

        if (!_dragging)
        {
            UpdateCursor(e.GetPosition(this));
            return;
        }

        if (!e.GetCurrentPoint(this).Properties.IsRightButtonPressed) { FinishDrag(); return; }
        if (_settings.LockPositions) return;

        NativeMethods.GetCursorPos(out var cursor);
        int dx = cursor.X - _dragStartCursor.X;
        int dy = cursor.Y - _dragStartCursor.Y;
        if (!_dragMoved && Math.Abs(dx) < DragThreshold && Math.Abs(dy) < DragThreshold) return;
        _dragMoved = true;

        int width = _dragStartRect.Right - _dragStartRect.Left;
        int height = _dragStartRect.Bottom - _dragStartRect.Top;
        int x = _dragStartRect.Left + dx;
        int y = _dragStartRect.Top + dy;

        if (_settings.SnapEnabled && SnapTargets is not null)
            (x, y) = SnapHelper.Snap(x, y, width, height, SnapTargets(this), _settings.SnapDistance);

        Position = new PixelPoint(x, y);
    }

    private void FinishDrag()
    {
        bool moved = _dragMoved;
        _dragging = false;
        _dragMoved = false;
        Release();
        if (!IsPointerOver) _shiftTimer.Stop();
        if (moved) Moved?.Invoke(this);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _shiftTimer.Stop();
        if (_thumbnail != 0)
        {
            NativeMethods.DwmUnregisterThumbnail(_thumbnail);
            _thumbnail = 0;
        }
        _label?.Close();
        _label = null;
    }
}
