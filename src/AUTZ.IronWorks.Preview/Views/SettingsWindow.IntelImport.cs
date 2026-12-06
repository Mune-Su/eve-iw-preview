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
using AUTZ.IronWorks.Preview.Core;
using AUTZ.IronWorks.Preview.Models;
using AUTZ.IronWorks.Preview.Services;

namespace AUTZ.IronWorks.Preview.Views;

/// <summary>Intel > Settings: paste-in Ansiblex network and sov upgrades for the map.</summary>
public partial class SettingsWindow
{
    private const int ImportListLimit = 400;

    private readonly TextBox _jbPaste = PasteBox();
    private readonly TextBlock _jbStatus = StatusLine();
    private readonly StackPanel _jbRows = new();
    private readonly Button _jbImport = new() { Content = "Import", Classes = { "primary" }, IsEnabled = false, Margin = new Thickness(0, 0, 6, 0) };
    private readonly CheckBox _jbShow = new() { Content = "Show on map" };
    private readonly Slider _jbOpacity = new() { Minimum = 10, Maximum = 100, Width = 160, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _jbOpacityText = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
    private List<string> _jbList = new();
    private List<string>? _jbPending;

    private readonly TextBox _svPaste = PasteBox();
    private readonly TextBlock _svStatus = StatusLine();
    private readonly StackPanel _svRows = new();
    private readonly Button _svImport = new() { Content = "Import", Classes = { "primary" }, IsEnabled = false, Margin = new Thickness(0, 0, 6, 0) };
    private readonly CheckBox _svShow = new() { Content = "Show icons on map" };
    private List<string> _svList = new();
    private List<string>? _svPending;

    private readonly TextBox _coPaste = PasteBox();
    private readonly TextBlock _coStatus = StatusLine();
    private readonly StackPanel _coRows = new();
    private readonly Button _coLoad = new() { Content = "Load", Classes = { "primary" }, IsEnabled = false, Margin = new Thickness(0, 0, 6, 0) };
    private List<string> _coList = new();

    private static TextBox PasteBox() => new()
    {
        AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, MinHeight = 80, MaxHeight = 160,
        VerticalContentAlignment = VerticalAlignment.Top, Watermark = "Paste here", Margin = new Thickness(0, 0, 0, 8)
    };

    private static TextBlock StatusLine() => new() { Margin = new Thickness(0, 6, 0, 6), TextWrapping = TextWrapping.Wrap };

    /// <summary>Adds the two import cards under the Intel settings card and returns them for search.</summary>
    private Control[] BuildIntelImportCards()
    {
        var page = NewPage("PageIntelSettings").Content as StackPanel
                   ?? throw new InvalidOperationException("Intel settings page layout changed");

        var jbCard = Card("ANSIBLEX NETWORK", "Copy the alliance Ansiblex list (Ctrl+A, Ctrl+C) and paste it here.",
            _jbPaste, _jbImport, _jbStatus, _jbRows,
            () => Read(_jbPaste, true), () => ImportPending(true), () => ClearList(true), "Ansiplex Bridges",
            StargateWikiUrl, "Opens the Goonswarm wiki Stargate page.");
        var opacityRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        opacityRow.Children.Add(new TextBlock { Text = "Line opacity", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
        opacityRow.Children.Add(_jbOpacity);
        opacityRow.Children.Add(_jbOpacityText);
        _jbOpacity.PropertyChanged += (_, e) => { if (e.Property == RangeBase.ValueProperty) _jbOpacityText.Text = $"{(int)_jbOpacity.Value}%"; };
        var jbBody = (StackPanel)jbCard.Content!;
        jbBody.Children.Add(_jbShow);
        jbBody.Children.Add(opacityRow);

        var coCard = BuildCoalitionCard();

        var svCard = Card("SOV UPGRADES", "Copy the alliance sov upgrades list and paste it here.",
            _svPaste, _svImport, _svStatus, _svRows,
            () => Read(_svPaste, false), () => ImportPending(false), () => ClearList(false), "SoV Upgrades",
            SovListUrl, "Opens the current sov upgrades list. Copy it and paste it here.");
        ((StackPanel)svCard.Content!).Children.Add(_svShow);

        page.Children.Add(jbCard);
        page.Children.Add(coCard);
        page.Children.Add(svCard);
        return new Control[] { jbCard, coCard, svCard };
    }

    /// <summary>The coalition paste-box: alliance names whose kills draw a blue ring on the map.
    /// Your own corp and alliance are added automatically from the logged-in characters.</summary>
    private Expander BuildCoalitionCard()
    {
        var body = new StackPanel();
        body.Children.Add(new SelectableTextBlock
        {
            Classes = { "desc" },
            Text = "One alliance per line. A kill by any of these (or by your own corp and alliance) draws a blue map ring. " +
                   "Your own standings are worked out from the characters that are logged in — nothing to paste for those."
        });
        _coPaste.Watermark = "Paste alliance names here, one per line";
        _coPaste.TextChanged += (_, _) => _coLoad.IsEnabled = (_coPaste.Text ?? "").Split('\n')
            .Any(x => x.Trim().Length > 0);
        body.Children.Add(_coPaste);
        var buttons = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        var clear = new Button { Content = "Clear", Classes = { "danger" } };
        _coLoad.Click += (_, _) => LoadCoalition();
        clear.Click += (_, _) =>
        {
            _coList = new List<string>();
            _coPaste.Text = "";
            RefreshCoalitionRows();
            SetStatus(_coStatus, "Cleared. Apply or Save to keep it.", IronTheme.Muted);
        };
        buttons.Children.Add(_coLoad);
        buttons.Children.Add(clear);
        body.Children.Add(buttons);
        body.Children.Add(_coStatus);
        body.Children.Add(new Border
        {
            BorderBrush = IronTheme.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3),
            Background = IronTheme.Input, Margin = new Thickness(0, 0, 0, 10),
            Child = new ScrollViewer { MaxHeight = 200, Content = _coRows, Padding = new Thickness(8, 4) }
        });
        return new Expander { Header = "COALITION ALLIANCES", Classes = { "card" }, IsExpanded = false, Content = body };
    }

    private void LoadCoalition()
    {
        var found = (_coPaste.Text ?? "").Split('\n')
            .Select(x => x.Trim().TrimEnd(','))
            .Where(x => x.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (found.Count == 0)
        {
            SetStatus(_coStatus, "Nothing pasted.", IronTheme.Danger);
            return;
        }
        _coList = found;
        _coPaste.Text = "";
        _coLoad.IsEnabled = false;
        RefreshCoalitionRows();
        SetStatus(_coStatus, $"{_coList.Count} alliance name(s) loaded. Apply or Save to keep it.", IronTheme.Success);
    }

    private void RefreshCoalitionRows()
    {
        _coRows.Children.Clear();
        if (_coList.Count == 0)
        {
            _coRows.Children.Add(new TextBlock { Text = "None loaded", Foreground = IronTheme.Dim, Margin = new Thickness(0, 4) });
            return;
        }
        _coRows.Children.Add(new TextBlock
        {
            Text = $"{_coList.Count} alliance(s) · blue rings",
            Foreground = IronTheme.Muted, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 2, 0, 4)
        });
        foreach (string entry in _coList.Take(ImportListLimit))
            _coRows.Children.Add(new TextBlock
            {
                Text = entry, Foreground = IronTheme.Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2)
            });
        if (_coList.Count > ImportListLimit)
            _coRows.Children.Add(new TextBlock { Text = $"+ {_coList.Count - ImportListLimit} more", Foreground = IronTheme.Dim });
    }

    private const string SovListUrl = "https://pst.snipereagle.xyz/CzBCAmihFap.txt";
    private const string StargateWikiUrl = "https://wiki.goonswarm.org/w/Alliance:Stargate";

    private static Expander Card(string header, string hint, TextBox paste, Button import, TextBlock status, StackPanel rows,
        Action read, Action doImport, Action clear, string linkText, string linkUrl, string linkTip)
    {
        var body = new StackPanel();
        body.Children.Add(new SelectableTextBlock { Classes = { "desc" }, Text = hint });
        body.Children.Add(paste);
        var buttons = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        var readBtn = new Button { Content = "Read", Margin = new Thickness(0, 0, 6, 0) };
        var clearBtn = new Button { Content = "Clear", Classes = { "danger" } };
        readBtn.Click += (_, _) => read();
        import.Click += (_, _) => doImport();
        clearBtn.Click += (_, _) => clear();
        buttons.Children.Add(readBtn);
        buttons.Children.Add(import);
        buttons.Children.Add(clearBtn);
        var link = new Button
        {
            Content = linkText + "  ↗", Classes = { "compact" }, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            Foreground = IronTheme.Info, Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center
        };
        ToolTip.SetTip(link, linkTip);
        link.Click += (_, _) => OpenUrl(linkUrl);
        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(link, 1);
        bar.Children.Add(buttons);
        bar.Children.Add(link);
        body.Children.Add(bar);
        body.Children.Add(status);
        body.Children.Add(new Border
        {
            BorderBrush = IronTheme.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3),
            Background = IronTheme.Input, Margin = new Thickness(0, 0, 0, 10),
            Child = new ScrollViewer { MaxHeight = 200, Content = rows, Padding = new Thickness(8, 4) }
        });
        return new Expander { Header = header, Classes = { "card" }, IsExpanded = true, Content = body };
    }

    private void Read(TextBox paste, bool bridges)
    {
        string text = paste.Text ?? "";
        var status = bridges ? _jbStatus : _svStatus;
        var import = bridges ? _jbImport : _svImport;
        List<string> found;
        int skipped;
        if (bridges) { var r = IntelImport.ParseBridges(text); found = r.Bridges; skipped = r.Skipped; }
        else { var r = IntelImport.ParseSov(text); found = r.Lines; skipped = r.Skipped; }

        if (found.Count == 0)
        {
            SetStatus(status, text.Trim().Length == 0 ? "Nothing pasted." : "No systems found in that text.", IronTheme.Danger);
            import.IsEnabled = false;
            if (bridges) _jbPending = null; else _svPending = null;
            return;
        }

        string what = bridges ? $"{found.Count} connections" : $"{found.Count} systems";
        SetStatus(status, $"Found {what}" + (skipped > 0 ? $" · {skipped} skipped" : ""), IronTheme.Success);
        import.Content = $"Import {what}";
        import.IsEnabled = true;
        if (bridges) _jbPending = found; else _svPending = found;
    }

    private void ImportPending(bool bridges)
    {
        var pending = bridges ? _jbPending : _svPending;
        if (pending is null) return;
        if (bridges) { _jbList = pending; _jbPending = null; _jbPaste.Text = ""; }
        else { _svList = pending; _svPending = null; _svPaste.Text = ""; }
        var import = bridges ? _jbImport : _svImport;
        import.IsEnabled = false;
        import.Content = "Import";
        RefreshRows(bridges);
        SetStatus(bridges ? _jbStatus : _svStatus, "Loaded. Apply or Save to keep it.", IronTheme.Success);
    }

    private void ClearList(bool bridges)
    {
        if (bridges) { _jbList = new(); _jbPending = null; _jbImport.IsEnabled = false; _jbImport.Content = "Import"; }
        else { _svList = new(); _svPending = null; _svImport.IsEnabled = false; _svImport.Content = "Import"; }
        RefreshRows(bridges);
        SetStatus(bridges ? _jbStatus : _svStatus, "Cleared. Apply or Save to keep it.", IronTheme.Muted);
    }

    private static void SetStatus(TextBlock status, string text, IBrush brush)
    {
        status.Text = text;
        status.Foreground = brush;
    }

    private void RefreshRows(bool bridges)
    {
        var rows = bridges ? _jbRows : _svRows;
        var list = bridges ? _jbList : _svList;
        rows.Children.Clear();
        if (list.Count == 0)
        {
            rows.Children.Add(new TextBlock { Text = "None loaded", Foreground = IronTheme.Dim, Margin = new Thickness(0, 4) });
            return;
        }

        rows.Children.Add(new TextBlock
        {
            Text = bridges ? $"{list.Count} connections" : $"{list.Count} systems",
            Foreground = IronTheme.Muted, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 2, 0, 4)
        });
        foreach (string entry in list.Take(ImportListLimit))
            rows.Children.Add(bridges ? BridgeRow(entry) : SovRow(entry));
        if (list.Count > ImportListLimit)
            rows.Children.Add(new TextBlock { Text = $"+ {list.Count - ImportListLimit} more", Foreground = IronTheme.Dim });
    }

    private static Run SystemRun(string name) => new(name) { Foreground = IronTheme.Text, FontWeight = FontWeight.SemiBold };

    private static Run RegionRun(string name)
    {
        string region = UniverseData.SystemsByName.TryGetValue(name, out var sys) ? IntelImport.RegionOf(sys.Id) : "";
        return new Run(region.Length > 0 ? "  " + region : "") { Foreground = IronTheme.Dim, FontSize = 11 };
    }

    private static TextBlock BridgeRow(string entry)
    {
        var row = new TextBlock { Margin = new Thickness(0, 2), TextWrapping = TextWrapping.Wrap };
        int cut = entry.IndexOf(" - ", StringComparison.Ordinal);
        if (cut < 0) { row.Text = entry; return row; }
        string a = entry[..cut], b = entry[(cut + 3)..];
        row.Inlines = new InlineCollection
        {
            SystemRun(a), RegionRun(a),
            new Run("   ⟷   ") { Foreground = IronTheme.Accent },
            SystemRun(b), RegionRun(b)
        };
        return row;
    }

    private static TextBlock SovRow(string entry)
    {
        var row = new TextBlock { Margin = new Thickness(0, 2), TextWrapping = TextWrapping.Wrap };
        int arrow = entry.IndexOf("<-", StringComparison.Ordinal);
        if (arrow < 0) { row.Text = entry; return row; }
        string name = entry[..arrow].Trim();
        var inlines = new InlineCollection { SystemRun(name), RegionRun(name), new Run("   ") };
        var ups = entry[(arrow + 2)..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = 0; i < ups.Length; i++)
        {
            if (i > 0) inlines.Add(new Run("  ·  ") { Foreground = IronTheme.Dim });
            string u = ups[i];
            int sp = u.LastIndexOf(' ');
            if (sp > 0 && int.TryParse(u[(sp + 1)..], out int tier))
            {
                inlines.Add(new Run(u[..sp] + " ") { Foreground = IronTheme.Muted });
                inlines.Add(new Run("T" + tier) { Foreground = IronTheme.Success, FontWeight = FontWeight.SemiBold });
            }
            else inlines.Add(new Run(u) { Foreground = IronTheme.Muted });
        }
        row.Inlines = inlines;
        return row;
    }

    private static void OpenUrl(string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { Log.Write("Couldn't open link: " + ex.Message); }
    }

    // ---------- Intel chat channels: add, select, remove ----------

    private readonly List<string> _channels = new();
    private int _channelSelected = -1;
    private bool _channelsWired;

    private TextBox ChannelInput => this.FindControl<TextBox>("IntelChannelInput") ?? throw new InvalidOperationException("Missing IntelChannelInput");
    private Button ChannelRemoveBtn => this.FindControl<Button>("IntelChannelRemoveBtn") ?? throw new InvalidOperationException("Missing IntelChannelRemoveBtn");
    private StackPanel ChannelList => this.FindControl<StackPanel>("IntelChannelList") ?? throw new InvalidOperationException("Missing IntelChannelList");
    private TextBlock ChannelError => this.FindControl<TextBlock>("IntelChannelError") ?? throw new InvalidOperationException("Missing IntelChannelError");

    private void WireChannels()
    {
        if (_channelsWired) return;
        _channelsWired = true;
        (this.FindControl<Button>("IntelChannelAddBtn") ?? throw new InvalidOperationException("Missing IntelChannelAddBtn")).Click += (_, _) => AddChannel();
        ChannelRemoveBtn.Click += (_, _) => RemoveChannel();
        ChannelInput.AddHandler(InputElement.KeyDownEvent, (object? _, Avalonia.Input.KeyEventArgs e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter) { AddChannel(); e.Handled = true; }
        }, RoutingStrategies.Tunnel);
    }

    private void ChannelMessage(string text)
    {
        ChannelError.Text = text;
        ChannelError.IsVisible = text.Length > 0;
    }

    private void AddChannel()
    {
        string name = (ChannelInput.Text ?? "").Trim();
        if (name.Length == 0) { ChannelMessage("Type a channel name first."); return; }
        if (name.Length > 100) { ChannelMessage("Channel names are 1 to 100 characters."); return; }
        if (name.Contains('/') || name.Contains('\\')) { ChannelMessage("No / or \\ in channel names."); return; }
        if (_channels.Contains(name, StringComparer.OrdinalIgnoreCase)) { ChannelMessage("Already in the list."); return; }
        _channels.Add(name);
        _channelSelected = -1;
        ChannelInput.Text = "";
        ChannelMessage("");
        DrawChannels();
        ChannelInput.Focus();
    }

    private void RemoveChannel()
    {
        if (_channelSelected < 0 || _channelSelected >= _channels.Count) return;
        _channels.RemoveAt(_channelSelected);
        _channelSelected = -1;
        ChannelMessage("");
        DrawChannels();
    }

    private void DrawChannels()
    {
        var list = ChannelList;
        list.Children.Clear();
        ChannelRemoveBtn.IsEnabled = _channelSelected >= 0;
        if (_channels.Count == 0)
        {
            list.Children.Add(new TextBlock { Text = "No channels yet", Foreground = IronTheme.Dim, Margin = new Thickness(10, 8) });
            return;
        }
        for (int i = 0; i < _channels.Count; i++)
        {
            int index = i;
            bool selected = i == _channelSelected;
            var row = new Border
            {
                Background = selected ? IronTheme.Selected : Brushes.Transparent,
                BorderBrush = selected ? IronTheme.Accent : Brushes.Transparent,
                BorderThickness = new Thickness(3, 0, 0, 0),
                Padding = new Thickness(8, 6),
                Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
                Child = new TextBlock { Text = _channels[i], Foreground = IronTheme.Text, TextWrapping = TextWrapping.Wrap }
            };
            row.PointerEntered += (_, _) => { if (index != _channelSelected) row.Background = IronTheme.Hover; };
            row.PointerExited += (_, _) => { if (index != _channelSelected) row.Background = Brushes.Transparent; };
            row.PointerPressed += (_, _) =>
            {
                _channelSelected = index == _channelSelected ? -1 : index;
                DrawChannels();
            };
            list.Children.Add(row);
        }
    }

    private void LoadChannels(AppSettings s)
    {
        WireChannels();
        _channels.Clear();
        foreach (string c in s.IntelChannels ?? new List<string>())
            if (!string.IsNullOrWhiteSpace(c) && !_channels.Contains(c.Trim(), StringComparer.OrdinalIgnoreCase)) _channels.Add(c.Trim());
        _channelSelected = -1;
        ChannelInput.Text = "";
        ChannelMessage("");
        DrawChannels();
    }

    private List<string> ReadChannels() => _channels.ToList();

    // ---------- Jabber: one button that connects or disconnects ----------

    private void UpdateJabberToggle()
    {
        var button = this.FindControl<Button>("JabberToggleBtn");
        if (button is null) return;
        var jabber = JabberHub.Instance;
        bool live = jabber.IsConnected || jabber.IsBusy;
        button.Content = live ? "Disconnect" : "Connect";
        SetClass(button, "primary", !live);
        SetClass(button, "danger", live);
    }

    private static void SetClass(Control control, string name, bool on)
    {
        if (on && !control.Classes.Contains(name)) control.Classes.Add(name);
        else if (!on) control.Classes.Remove(name);
    }

    private void JabberToggle_Click(object sender, RoutedEventArgs e)
    {
        var jabber = JabberHub.Instance;
        if (jabber.IsConnected || jabber.IsBusy) jabber.Disconnect();
        else
        {
            if (!SaveJabberSettings(false))
            {
                Dialogs.Info(this, "Enter a username and domain separately.");
                return;
            }
            jabber.Connect();
        }
        UpdateJabberToggle();
    }

    /// <summary>Fills the import cards from a profile.</summary>
    private void LoadIntelImport(AppSettings s)
    {
        _jbList = (s.AnsiblexBridges ?? new()).ToList();
        _svList = (s.SovUpgrades ?? new()).ToList();
        _coList = (s.CoalitionAlliances ?? new()).ToList();
        _jbPending = _svPending = null;
        _jbImport.IsEnabled = _svImport.IsEnabled = false;
        _jbImport.Content = _svImport.Content = "Import";
        _jbStatus.Text = _svStatus.Text = "";
        _coStatus.Text = "";
        _coPaste.Text = "";
        _coLoad.IsEnabled = false;
        _jbShow.IsChecked = s.ShowAnsiblexOnMap;
        _jbOpacity.Value = Math.Clamp(s.AnsiblexOpacity, 10, 100);
        _jbOpacityText.Text = $"{(int)_jbOpacity.Value}%";
        _svShow.IsChecked = s.ShowSovIconsOnMap;
        RefreshRows(true);
        RefreshRows(false);
        RefreshCoalitionRows();
    }

    /// <summary>Writes the import cards into the working settings.</summary>
    private void ReadIntelImport(AppSettings work)
    {
        work.AnsiblexBridges = _jbList.ToList();
        work.SovUpgrades = _svList.ToList();
        work.CoalitionAlliances = _coList.ToList();
        work.ShowAnsiblexOnMap = _jbShow.IsChecked == true;
        work.AnsiblexOpacity = (int)Math.Round(Math.Clamp(_jbOpacity.Value, 10, 100));
        work.ShowSovIconsOnMap = _svShow.IsChecked == true;
    }
}

