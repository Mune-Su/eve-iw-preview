// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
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
            () => Read(_jbPaste, true), () => ImportPending(true), () => ClearList(true));
        var opacityRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        opacityRow.Children.Add(new TextBlock { Text = "Line opacity", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
        opacityRow.Children.Add(_jbOpacity);
        opacityRow.Children.Add(_jbOpacityText);
        _jbOpacity.PropertyChanged += (_, e) => { if (e.Property == RangeBase.ValueProperty) _jbOpacityText.Text = $"{(int)_jbOpacity.Value}%"; };
        var jbBody = (StackPanel)jbCard.Content!;
        jbBody.Children.Add(_jbShow);
        jbBody.Children.Add(opacityRow);

        var svCard = Card("SOV UPGRADES", "Copy the alliance sov upgrades list and paste it here.",
            _svPaste, _svImport, _svStatus, _svRows,
            () => Read(_svPaste, false), () => ImportPending(false), () => ClearList(false));
        ((StackPanel)svCard.Content!).Children.Add(_svShow);

        page.Children.Add(jbCard);
        page.Children.Add(svCard);
        return new Control[] { jbCard, svCard };
    }

    private static Expander Card(string header, string hint, TextBox paste, Button import, TextBlock status, StackPanel rows,
        Action read, Action doImport, Action clear)
    {
        var body = new StackPanel();
        body.Children.Add(new SelectableTextBlock { Classes = { "desc" }, Text = hint });
        body.Children.Add(paste);
        var buttons = new WrapPanel();
        var readBtn = new Button { Content = "Read", Margin = new Thickness(0, 0, 6, 0) };
        var clearBtn = new Button { Content = "Clear", Classes = { "danger" } };
        readBtn.Click += (_, _) => read();
        import.Click += (_, _) => doImport();
        clearBtn.Click += (_, _) => clear();
        buttons.Children.Add(readBtn);
        buttons.Children.Add(import);
        buttons.Children.Add(clearBtn);
        body.Children.Add(buttons);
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

    /// <summary>Fills the import cards from a profile.</summary>
    private void LoadIntelImport(AppSettings s)
    {
        _jbList = (s.AnsiblexBridges ?? new()).ToList();
        _svList = (s.SovUpgrades ?? new()).ToList();
        _jbPending = _svPending = null;
        _jbImport.IsEnabled = _svImport.IsEnabled = false;
        _jbImport.Content = _svImport.Content = "Import";
        _jbStatus.Text = _svStatus.Text = "";
        _jbShow.IsChecked = s.ShowAnsiblexOnMap;
        _jbOpacity.Value = Math.Clamp(s.AnsiblexOpacity, 10, 100);
        _jbOpacityText.Text = $"{(int)_jbOpacity.Value}%";
        _svShow.IsChecked = s.ShowSovIconsOnMap;
        RefreshRows(true);
        RefreshRows(false);
    }

    /// <summary>Writes the import cards into the working settings.</summary>
    private void ReadIntelImport(AppSettings work)
    {
        work.AnsiblexBridges = _jbList.ToList();
        work.SovUpgrades = _svList.ToList();
        work.ShowAnsiblexOnMap = _jbShow.IsChecked == true;
        work.AnsiblexOpacity = (int)Math.Round(Math.Clamp(_jbOpacity.Value, 10, 100));
        work.ShowSovIconsOnMap = _svShow.IsChecked == true;
    }
}
