// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using AUTZ.IronWorks.Preview.Services;

namespace AUTZ.IronWorks.Preview.Views;

/// <summary>A box that records a hotkey: click it, then press a key, mouse button or combo. ✕ clears it.</summary>
public sealed class HotkeyField : UserControl
{
    private readonly TextBox _box = new();
    private readonly Button _clear = new();
    private readonly List<string> _peak = new();
    private readonly HashSet<string> _held = new();
    private string _before = "";

    public event Action? TextChanged;

    /// <summary>Raised with true when any hotkey box gets the keyboard (it is about to record a key) and false when it lets go.</summary>
    public static event Action<bool>? RecordingChanged;

    /// <summary>The text in the box before the last recording started: a recording that isn't accepted is put back to this.</summary>
    public string TextBeforeRecording => _before;

    public string Text
    {
        get => (_box.Text ?? "").Trim();
        set
        {
            _held.Clear();
            _peak.Clear();
            _box.Text = value ?? "";
            _before = value ?? "";
        }
    }

    public bool IsValid => HotkeyParser.IsValid(Text);

    /// <summary>
    /// v0.19.31: a numpad press of a key that exists twice (arrows, Home, Enter...) is saved as NumLeft, NumEnter...
    /// Avalonia reports which physical key it was, so no raw key messages are needed.
    /// </summary>
    private static bool IsNumpad(KeyEventArgs e) => e.PhysicalKey is
        PhysicalKey.NumPad0 or PhysicalKey.NumPad1 or PhysicalKey.NumPad2 or PhysicalKey.NumPad3 or PhysicalKey.NumPad4 or
        PhysicalKey.NumPad5 or PhysicalKey.NumPad6 or PhysicalKey.NumPad7 or PhysicalKey.NumPad8 or PhysicalKey.NumPad9 or
        PhysicalKey.NumPadDecimal or PhysicalKey.NumPadEnter;

    private static string Token(KeyEventArgs e)
    {
        int vk = VirtualKeys.FromKey(e.Key);
        if (!HotkeyParser.IsDualKey(vk)) return HotkeyParser.TokenForKey(e.Key);
        return HotkeyParser.TokenForKey(e.Key, IsNumpad(e));
    }

    public HotkeyField()
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _box.IsReadOnly = true;
        _box.Margin = new Thickness(0);
        _box.Cursor = new Cursor(StandardCursorType.Arrow);
        ToolTip.SetTip(_box, "Click, then press a key, a mouse button or a combination");
        _box.IsUndoEnabled = false;
        _box.ContextMenu = null;
        _box.ContextFlyout = null;
        InputMethod.SetIsInputMethodEnabled(_box, false);

        _clear.Content = "✕";
        _clear.Margin = new Thickness(6, 0, 0, 0);
        _clear.Padding = new Thickness(11, 0, 11, 0);
        _clear.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch;
        ToolTip.SetTip(_clear, "Clear this hotkey");
        _clear.Click += (_, _) =>
        {
            _held.Clear();
            _peak.Clear();
            _box.Text = "";
            TextChanged?.Invoke();
        };

        Grid.SetColumn(_clear, 1);
        grid.Children.Add(_box);
        grid.Children.Add(_clear);
        Content = grid;

        // tunnel handlers run before the text box's own, like WPF's Preview events
        _box.AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        _box.AddHandler(KeyUpEvent, OnKeyUp, RoutingStrategies.Tunnel);
        _box.AddHandler(PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
        _box.AddHandler(PointerReleasedEvent, OnPointerReleased, RoutingStrategies.Tunnel);
        _box.AddHandler(PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel);
        _box.GotFocus += (_, _) => RecordingChanged?.Invoke(true);
        _box.LostFocus += (_, _) =>
        {
            Finish();
            RecordingChanged?.Invoke(false);
        };
    }

    private void Press(string token)
    {
        if (_held.Count == 0)
        {
            _peak.Clear();                                // a new chord starts: remember what the box said before it
            _before = _box.Text ?? "";
        }
        _held.Add(token);
        if (!_peak.Contains(token)) _peak.Add(token);
        _box.Text = HotkeyParser.Format(_peak);
    }

    private void Release(string token)
    {
        _held.Remove(token);
        if (_held.Count == 0) Finish();
    }

    /// <summary>Everything has been let go: the chord on screen becomes the hotkey.</summary>
    private void Finish()
    {
        _held.Clear();
        if (_peak.Count == 0) return;
        _box.Text = HotkeyParser.Format(_peak);
        _peak.Clear();
        TextChanged?.Invoke();
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.None) return;
        if (e.Key == Key.Tab && e.KeyModifiers == KeyModifiers.None && _held.Count == 0) return;   // let Tab move on

        e.Handled = true;
        string token = Token(e);
        if (_held.Contains(token)) return;                  // key repeat while it is held down
        Press(token);
    }

    private void OnKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.None) return;
        e.Handled = true;
        Release(Token(e));
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var kind = e.GetCurrentPoint(_box).Properties.PointerUpdateKind;
        if (!_box.IsFocused)
        {
            _box.Focus();                                    // the first click only focuses the box
            e.Handled = true;
            return;
        }

        e.Handled = true;
        var button = HotkeyParser.ButtonOf(kind);
        if (button is null) return;
        // a plain left-click is how you click the box: only record it together with another key or button
        if (button == MouseButton.Left && _held.Count == 0) return;
        Press(HotkeyParser.TokenForMouse(button.Value));
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        e.Handled = true;
        var button = HotkeyParser.ButtonOf(e.GetCurrentPoint(_box).Properties.PointerUpdateKind);
        if (button is null) return;
        Release(HotkeyParser.TokenForMouse(button.Value));
    }

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if (!_box.IsFocused || e.Delta.Y == 0) return;
        e.Handled = true;
        string token = e.Delta.Y > 0 ? "WheelUp" : "WheelDown";
        Press(token);
        Release(token);
    }
}
