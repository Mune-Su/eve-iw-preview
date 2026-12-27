// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using AUTZ.IronWorks.Preview.Services;
using AUTZ.IronWorks.Preview.Models;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Hisa.Core.Models;
using Hisa.Rendering.Controls;

namespace AUTZ.IronWorks.Preview.Views;

/// <summary>
/// Host window for the real HISA map renderer: one continuous New Eden map built from the bundled
/// IronWorks snapshot placed by HISA's layout data, with region detail reached by zooming in.
/// Search, Find, the Filter dropdown and Reset live in the window header; a line-type legend
/// sits in the map's bottom-left corner.
/// </summary>
internal sealed class NewEdenMapWindow : Window
{
    private static readonly Brush ToolBackground = new SolidColorBrush(Color.FromRgb(18, 26, 38));
    private static readonly Brush ToolForeground = new SolidColorBrush(Color.FromRgb(196, 212, 234));
    private static readonly Brush ToolBorder = new SolidColorBrush(Color.FromRgb(38, 60, 85));
    private static readonly Brush ButtonBackground = new SolidColorBrush(Color.FromRgb(24, 35, 51));
    private static readonly Brush LegendMuted = new SolidColorBrush(Color.FromRgb(159, 180, 210));
    private static readonly Brush CharacterRing = new SolidColorBrush(Color.FromRgb(255, 156, 53));   // matches the ring the map draws
    private static readonly Brush ActiveRing = new SolidColorBrush(Color.FromRgb(95, 255, 145));

    /// <summary>The unreachable Jove sub-galaxy (J7HZ-F, A821-A): real map data, drawn as background.</summary>
    private static readonly IReadOnlySet<int> DimmedRegions = new HashSet<int> { 10000017, 10000019 };

    private readonly PreviewManager? _manager;
    private readonly MapReportFeed _intelFeed = new();
    private readonly MapReportFeed _killFeed = new();
    private readonly SovOwnerFeed _sovOwnerFeed = new();
    private readonly CancellationTokenSource _reportLifetime = new();
    private readonly CheckBox _showIntel = new() { Content = "Intel Reports", IsChecked = true, FontSize = 11, Classes = { "compact" } };
    private readonly CheckBox _showKills = new() { Content = "zKillboard", IsChecked = true, FontSize = 11, Classes = { "compact" } };
    private readonly CheckBox _sectionedRings = new() { Content = "Sectioned rings", FontSize = 11, Classes = { "compact" } };
    private bool _readingIntel, _readingKills;
    private AppSettings? _fallbackReportSettings;

    private void RefreshMapReports()
    {
        if (_reportLifetime.IsCancellationRequested) return;
        if (_showIntel.IsChecked == true) _ = RefreshIntelReportsAsync(_reportLifetime.Token);
        else _map.IntelRecentReportsByNodeId = null;
        if (_showKills.IsChecked == true) _ = RefreshKillReportsAsync(_reportLifetime.Token);
        else
        {
            _map.ZkillRecentReportsByNodeId = null;
            _map.ZkillHourCountsByNodeId = null;
        }
        if (_sovOwnerFeed.RefreshDue()) _ = RefreshSovOwnersAsync(_reportLifetime.Token);
    }

    /// <summary>Who holds sovereignty, for the hover card's heading chip. The saved answer (disk)
    /// shows immediately; ESI is only asked again when it is stale.</summary>
    private async Task RefreshSovOwnersAsync(CancellationToken ct)
    {
        try
        {
            var owners = await _sovOwnerFeed.RefreshAsync(ct);
            if (!ct.IsCancellationRequested && owners is not null) _map.SovOwnersByNodeId = owners;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) { Log.Debug("MAP", "Sov owners: " + ex.Message); }
    }

    private async Task RefreshIntelReportsAsync(CancellationToken ct)
    {
        if (_readingIntel) return;
        _readingIntel = true;
        try
        {
            if (_manager is not null && !_manager.IntelEnabled)      // tray's Disable Intel: no rings either
            {
                _map.IntelRecentReportsByNodeId = null;
                return;
            }
            var settings = _manager?.Settings ?? (_fallbackReportSettings ??= ProfileStore.LoadActive().Settings);
            var rows = IntelLogFeed.For(settings).Read().ToArray();
            var reports = await _intelFeed.IntelAsync(rows, ct);
            if (!ct.IsCancellationRequested && _showIntel.IsChecked == true &&
                !ReferenceEquals(_map.IntelRecentReportsByNodeId, reports))
            {
                _map.IntelRecentReportsByNodeId = reports;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) { Log.Debug("MAP", "Intel reports: " + ex.Message); }
        finally { _readingIntel = false; }
    }

    private async Task RefreshKillReportsAsync(CancellationToken ct)
    {
        if (_readingKills) return;
        _readingKills = true;
        try
        {
            MapReportFeed.SetSelfCharacters(_characters.Keys);   // blue = my own corp and alliance
            var reports = await _killFeed.KillsAsync(ct, mapBackfill: true, historySystemId: _map.HoveredNodeId);
            if (!ct.IsCancellationRequested && _showKills.IsChecked == true)
            {
                // KillsAsync and HourKillCounts return the same dictionary instance until the feed
                // content actually changes, so idle ticks no longer re-render the map.
                if (!ReferenceEquals(_map.ZkillRecentReportsByNodeId, reports))
                    _map.ZkillRecentReportsByNodeId = reports;
                // Feeds the heading's "1hr zkill = N" count alongside the fifteen-minute rings.
                var hourCounts = _killFeed.HourKillCounts();
                if (!ReferenceEquals(_map.ZkillHourCountsByNodeId, hourCounts))
                    _map.ZkillHourCountsByNodeId = hourCounts;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) { Log.Debug("MAP", "zKillboard: " + ex.Message); }
        finally { _readingKills = false; }
    }
    private readonly MapControl _map = new() { NodePaletteBrightness = 0.81, UseIntelZoomDetailBands = true };
    private readonly TextBox _search = new() { Width = 150, Height = 22, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), Classes = { "compact" } };
    private readonly ToggleButton _filterButton = new() { Width = 132, Height = 22, FontSize = 11, Padding = new Thickness(8, 2), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
    private readonly CheckBox _filterSecurity = new() { Content = "Security Status", FontSize = 11, Classes = { "compact" } };
    private readonly CheckBox _filterSov = new() { Content = "Sov Upgrades", FontSize = 11, Classes = { "compact" } };
    private readonly Slider _zoomSlider = new() { Width = 28, Height = 200, Minimum = 0, Maximum = 100,
        Orientation = Orientation.Vertical, HorizontalAlignment = HorizontalAlignment.Center,
        SmallChange = 5, LargeChange = 5, TickFrequency = 5, IsSnapToTickEnabled = true };
    private readonly TextBlock _zoomText = new() { Text = "0%", FontSize = 10, MinWidth = 32, TextAlignment = TextAlignment.Center, Foreground = LegendMuted };
    private readonly TextBlock _findFeedback = new() { FontSize = 11, IsVisible = false, MaxWidth = 240, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = LegendMuted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private readonly DispatcherTimer _feedbackTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    private readonly DispatcherTimer _characterTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer _activeDelay = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DispatcherTimer _zoomTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };

    private IReadOnlyDictionary<string, string> _characters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyDictionary<string, int> _characterIds = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    private string _activeCharacter = "";
    private string _activeSystem = "";
    private string _pendingActiveCharacter = "";
    private const double DefaultSystemFocusZoomPercent = 70;
    private bool _needsFit = true;
    private List<MapLink> _bridges = new();
    private object? _bridgeSource;
    private object? _coalitionSource;
    private IReadOnlyDictionary<long, IReadOnlyList<SovUpgradeEntry>> _sovBySystem = new Dictionary<long, IReadOnlyList<SovUpgradeEntry>>();
    private object? _sovSource;
    private bool _syncingFilter;
    private bool _syncingZoom;
    private bool _zoomDragging;
    private readonly HashSet<int> _graphRegionIds = [];
    private readonly HashSet<int> _graphSystemIds = [];

    public NewEdenMapWindow(PreviewManager? manager = null)
    {
        _manager = manager;

        Title = "New Eden Map";
        Width = 1200;
        Height = 820;
        MinWidth = 660;
        MinHeight = 450;
        Background = new SolidColorBrush(Color.FromRgb(12, 12, 14));
        Foreground = ToolForeground;

        _search.Background = _filterButton.Background = ToolBackground;
        _search.Foreground = _filterButton.Foreground = ToolForeground;
        _search.BorderBrush = _filterButton.BorderBrush = ToolBorder;
        _search.BorderThickness = _filterButton.BorderThickness = new Thickness(1);

        // Keep the original compact title-bar chrome. Flyouts overlay the map and legend.
        var headerSlot = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 5,
            Margin = new Thickness(0, 0, 4, 0)
        };
        Button Icon(string glyph) => new()
        {
            Content = glyph,
            Width = 24, Height = 22, FontSize = 13,
            Padding = new Thickness(0), Background = ButtonBackground,
            Foreground = ToolForeground, BorderBrush = ToolBorder,
            BorderThickness = new Thickness(1),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        var searchButton = Icon("⌕");
        ToolTip.SetTip(searchButton, "Search");
        var searchRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        searchRow.Children.Add(_search);
        var find = Icon("Find");
        find.Width = 42;
        find.FontSize = 11;
        find.Click += (_, _) => SearchAsync();
        searchRow.Children.Add(find);
        searchRow.Children.Add(_findFeedback);
        var searchFlyout = new Flyout
        {
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            Content = new Border
            {
                Background = ToolBackground, BorderBrush = ToolBorder,
                BorderThickness = new Thickness(1), Padding = new Thickness(6),
                Child = searchRow
            }
        };
        FlyoutBase.SetAttachedFlyout(searchButton, searchFlyout);
        searchButton.Click += (_, _) =>
        {
            FlyoutBase.ShowAttachedFlyout(searchButton);
            _search.Focus();
        };
        headerSlot.Children.Add(searchButton);
        BuildFilterControl();
        _filterButton.Content = "▽";
        _filterButton.Width = 24;
        _filterButton.FontSize = 14;
        _filterButton.Padding = new Thickness(0);
        _filterButton.Margin = new Thickness(0);
        ToolTip.SetTip(_filterButton, "Map filters");
        headerSlot.Children.Add(_filterButton);
        var focus = Icon("⊕");
        focus.Click += (_, _) =>
        {
            if (_map.ActiveCharacterNodeId is long id)
                _map.FocusOnNodeWithZoom(id, _map.GetViewportState().Zoom);
        };
        ToolTip.SetTip(focus, "Centre on active character");
        headerSlot.Children.Add(focus);

        // No toolbar row: the map fills the window, with only the corner legend and the zoom bar overlaid.
        var root = new Grid { Margin = new Thickness(10) };
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(_map, 0);
        root.Children.Add(_map);
        var legend = BuildLegend();
        Grid.SetRow(legend, 0);
        root.Children.Add(legend);
        var zoomBar = BuildZoomBar();
        Grid.SetRow(zoomBar, 0);
        root.Children.Add(zoomBar);
        Content = root;

        _search.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { SearchAsync(); e.Handled = true; } };
        _feedbackTimer.Tick += (_, _) => { _feedbackTimer.Stop(); _findFeedback.IsVisible = false; };

        // HISA supplies pan, zoom, selection, links, labels and indicators; only the colour modes are ours.
        ApplyColorModes();
        _map.ShowIndicatorCharacterPresence = true;
        _map.LayoutUpdated += (_, _) =>
        {
            if (!_needsFit || !_map.IsLoaded || _map.Bounds.Width <= 1 || _map.Bounds.Height <= 1) return;
            _needsFit = false;
            _map.FitToView();
        };

        Opened += (_, _) =>
        {
            if (Tag as string != "iron-chrome")
            {
                Tag = "iron-chrome";
                IronWindowChrome.Attach(this, "New Eden Map", headerSlot);
            }

            ReadIntelOverlay();
            _map.SovOwnersByNodeId = _sovOwnerFeed.Cached();
            LoadLegacyUniverse();
            _characterTimer.Tick += (_, _) => { RefreshCharacters(); CheckIntelOverlay(); RefreshMapReports(); };
            _activeDelay.Tick += (_, _) => ApplyPendingActive();
            _zoomTimer.Tick += (_, _) => SyncZoomBar();
            _characterTimer.Start();
            _zoomTimer.Start();
            RefreshCharacters();
            RefreshMapReports();
        };
        Closed += (_, _) =>
        {
            _reportLifetime.Cancel();
            _map.IntelRecentReportsByNodeId = null;
            _map.ZkillRecentReportsByNodeId = null;
            _map.ZkillHourCountsByNodeId = null;
            _map.SovOwnersByNodeId = null;
            _characterTimer.Stop();
            _activeDelay.Stop();
            _zoomTimer.Stop();
            // Hand the map's cached bitmaps and graph back right away instead of leaving a closed window's
            // map footprint in memory until the next collection.
            _map.Graph = null;
            _map.CharacterPresenceCountsByNodeId = null;
            _map.CharacterPresenceNamesByNodeId = null;
            _map.CharacterPresenceCharacterIdsByNodeId = null;
            _map.CharacterPresenceLastUpdatedUtcByNodeId = null;
            _map.ActiveCharacterNodeId = null;
            _map.DimmedRegionIds = null;
        };

        PopoutLayout.Track("Map", this);
    }

    private UniverseSnapshot Universe => UniverseData.Snapshot;

    private void LoadLegacyUniverse()
    {
        LoadLegacyGraph();
        _needsFit = true;
    }

    /// <summary>Rebuilds the galaxy graph in place; the camera stays untouched.</summary>
    private void LoadLegacyGraph()
    {
        _map.ViewMode = MapViewMode.Universe;
        _map.Graph = HisaMapAdapter.BuildUniverseGraph(Universe, _sovBySystem);
        ApplyHisaDefaults();
        RefreshGraphTargets();
    }

    /// <summary>Regions and systems that actually exist on the rendered graph, so Find never flies at nothing.</summary>
    private void RefreshGraphTargets()
    {
        _graphRegionIds.Clear();
        _graphSystemIds.Clear();
        if (_map.Graph is null) return;
        foreach (var node in _map.Graph.Nodes)
        {
            _graphSystemIds.Add((int)node.Id);
            if (node.RegionId is int regionId) _graphRegionIds.Add(regionId);
        }
    }

    private void ApplyHisaDefaults()
    {
        // HISA's MainWindowViewModel leaves this off, so the plot stays square and the galaxy keeps its aspect
        // instead of being stretched to the window rectangle.
        _map.StretchToWindow = false;
        ApplyColorModes();
        _map.ShowIndicatorCharacterPresence = true;
        // Unreachable Jove regions read as background, not destinations.
        _map.DimmedRegionIds = DimmedRegions;
        ApplyBridgeDisplay();
    }

    /// <summary>The Filter checklist owns security visuals: tinted dots plus the colored status under
    /// every system label, or neither. Territory cells (Voronoi backgrounds) stay off — the
    /// reference maps carry the colour on the dots alone, over a plain background.</summary>
    private void ApplyColorModes()
    {
        bool showSecurity = _filterSecurity.IsChecked == true;
        bool showSov = _filterSov.IsChecked == true;
        _map.NodeBackgroundColorMode = MapNodeColorMode.None;
        // With both on, security wins on the dots (your choice); the sov upgrades still surface as
        // the icons under the labels. Sov alone colours the dots by upgrade type.
        _map.NodeColorMode = showSecurity ? MapNodeColorMode.Security
            : showSov ? MapNodeColorMode.SovUpgrades
            : MapNodeColorMode.None;
        _map.ShowIndicatorSecurityStatus = showSecurity;
        _map.ShowIndicatorSovUpgradeIcon = showSov;
        _map.InfoBoxShowSovUpgradeIcon = showSov;
    }

    private void FilterChanged()
    {
        if (_syncingFilter) return;
        _manager?.SaveMapSecurityColoring(_filterSecurity.IsChecked == true);
        _manager?.SaveShowSovIconsOnMap(_filterSov.IsChecked == true);
        _manager?.SaveSectionedIntelRings(_sectionedRings.IsChecked == true);
        _map.SectionedIntelRings = _sectionedRings.IsChecked == true;
        _filterButton.Content = "▽";
        ApplyColorModes();
    }

    private string FilterLabel() => (_filterSecurity.IsChecked == true, _filterSov.IsChecked == true) switch
    {
        (true, true) => "Security + Sov",
        (true, false) => "Security Status",
        (false, true) => "Sov Upgrades",
        _ => "Filter"
    };

    /// <summary>The header's multi-select Filter: a checklist flyout instead of a single-select box, so
    /// security colouring and the sov-upgrade view can be on together.</summary>
    private void BuildFilterControl()
    {
        _filterSecurity.IsChecked = _manager?.Settings.MapSecurityColoring != false;
        _filterSov.IsChecked = _manager?.Settings.ShowSovIconsOnMap != false;
        _sectionedRings.IsChecked = _manager?.Settings.SectionedIntelRings == true;
        _map.SectionedIntelRings = _sectionedRings.IsChecked == true;
        _filterButton.Content = "▽";
        _filterSecurity.IsCheckedChanged += (_, _) => FilterChanged();
        _filterSov.IsCheckedChanged += (_, _) => FilterChanged();
        _sectionedRings.IsCheckedChanged += (_, _) => FilterChanged();
        var list = new StackPanel { Margin = new Thickness(8, 6, 8, 6), Spacing = 4 };
        list.Children.Add(_filterSecurity);
        list.Children.Add(_filterSov);
        list.Children.Add(_showIntel);
        list.Children.Add(_showKills);
        list.Children.Add(_sectionedRings);
        _showIntel.IsCheckedChanged += (_, _) => RefreshMapReports();
        _showKills.IsCheckedChanged += (_, _) => RefreshMapReports();
        var flyout = new Flyout
        {
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            Content = list
        };
        // The button reads as pressed only while the checklist is open; the state it summarises
        // lives on the checkboxes, not on ToggleButton.IsChecked.
        flyout.Closed += (_, _) => _filterButton.IsChecked = false;
        _filterButton.Flyout = flyout;
    }

    /// <summary>Brings the checklist back in line with the profile when Settings changes it.</summary>
    private void SyncFilterFromSettings()
    {
        var s = _manager?.Settings;
        if (s is null) return;
        bool security = s.MapSecurityColoring;
        bool sov = s.ShowSovIconsOnMap;
        bool sectioned = s.SectionedIntelRings;
        if (_filterSecurity.IsChecked == security && _filterSov.IsChecked == sov && _sectionedRings.IsChecked == sectioned) return;
        _syncingFilter = true;
        _filterSecurity.IsChecked = security;
        _filterSov.IsChecked = sov;
        _sectionedRings.IsChecked = sectioned;
        _syncingFilter = false;
        _filterButton.Content = "▽";
        _map.SectionedIntelRings = sectioned;
        ApplyColorModes();
    }

    /// <summary>Loads the Ansiblex bridges and sov upgrades imported in Settings > Intel.</summary>
    private void ReadIntelOverlay()
    {
        var s = _manager?.Settings;
        _bridgeSource = s?.AnsiblexBridges;
        _bridges = IntelImport.ToLinks(s?.AnsiblexBridges);
        _coalitionSource = s?.CoalitionAlliances;
        MapReportFeed.SetCoalition(s?.CoalitionAlliances);   // blue rings for the coalition paste-box
        _sovSource = s?.SovUpgrades;
        _sovBySystem = IntelImport.ToSov(s?.SovUpgrades);
        ToolTip.SetTip(_filterSov, _sovBySystem.Count == 0
            ? "Import a Sov list in Intel Settings."
            : $"Sov upgrades loaded for {_sovBySystem.Count} systems.");
        Log.Debug("MAP", $"Ansiblex bridges loaded: {_bridges.Count}; sov systems: {_sovBySystem.Count}");
    }

    private void ApplyBridgeDisplay()
    {
        var s = _manager?.Settings;
        _map.AnsiblexLinks = _bridges;
        _map.ShowAnsiblexNetwork = s?.ShowAnsiblexOnMap != false && _bridges.Count > 0;
        _map.AnsiblexLinkOpacityPercent = Math.Clamp(s?.AnsiblexOpacity ?? 70, 10, 100);
    }

    /// <summary>Picks up a new import or display change from Settings without reopening the map.</summary>
    private void CheckIntelOverlay()
    {
        var s = _manager?.Settings;
        if (s is null) return;
        bool bridgesChanged = !ReferenceEquals(_bridgeSource, s.AnsiblexBridges);
        bool sovChanged = !ReferenceEquals(_sovSource, s.SovUpgrades);
        bool coalitionChanged = !ReferenceEquals(_coalitionSource, s.CoalitionAlliances);
        if (bridgesChanged || sovChanged || coalitionChanged)
        {
            ReadIntelOverlay();
        }

        // Sov upgrades live on MapNode (init-only), so a new list means a graph rebuild — cheap enough
        // on the 2 s tick only when the list actually changed. The camera is left where it is.
        if (sovChanged)
        {
            LoadLegacyGraph();
        }

        ApplyBridgeDisplay();
        SyncFilterFromSettings();
    }

    private int? SystemId(string system)
    {
        string name = system.Trim().TrimEnd('*');
        return Universe.SystemsByName.TryGetValue(name, out var node) ? node.Id : null;
    }

    private void ApplyCharacterPresence()
    {
        var counts = new Dictionary<long, int>();
        var names = new Dictionary<long, IReadOnlyList<string>>();
        var ids = new Dictionary<long, IReadOnlyList<int>>();
        var updated = new Dictionary<long, DateTime>();
        foreach (var pair in _characters)
        {
            if (SystemId(pair.Value) is not int id) continue;
            long nodeId = id;
            counts[nodeId] = counts.TryGetValue(nodeId, out int count) ? count + 1 : 1;
            if (!names.TryGetValue(nodeId, out var existing)) names[nodeId] = existing = new List<string>();
            if (existing is List<string> list) list.Add(pair.Key);
            // Kept aligned with the names: 0 for a character whose id isn't known yet (the map draws a letter then).
            if (!ids.TryGetValue(nodeId, out var existingIds)) ids[nodeId] = existingIds = new List<int>();
            if (existingIds is List<int> idList) idList.Add(_characterIds.GetValueOrDefault(pair.Key));
            updated[nodeId] = DateTime.UtcNow;
        }

        // HISA draws the presence rings; the header carries no roster any more.
        _map.CharacterPresenceCountsByNodeId = counts;
        _map.CharacterPresenceNamesByNodeId = names;
        _map.CharacterPresenceCharacterIdsByNodeId = ids;
        _map.CharacterPresenceLastUpdatedUtcByNodeId = updated;
        _map.ActiveCharacterNodeId = (_characters.TryGetValue(_activeCharacter, out var activeSystem) ? SystemId(activeSystem) : null) is int activeId ? activeId : null;
    }

    private void RefreshCharacters()
    {
        if (_manager is null) return;
        var snapshot = _manager.MapCharacters();
        bool charactersChanged = !SameCharacters(_characters, snapshot.Characters);
        // The ids arrive one ESI lookup after the names, so an id change alone must rebuild the presence
        // layer too - otherwise the portraits next to the rings never appear.
        bool idsChanged = !SameCharacterIds(_characterIds, snapshot.CharacterIds);
        if (idsChanged) _characterIds = snapshot.CharacterIds;
        if (charactersChanged)
        {
            var currentSystem = snapshot.Characters.TryGetValue(snapshot.ActiveCharacter, out var newSystem) ? newSystem : "(unknown)";
            Log.Debug("MAP-FOCUS", $"roster refreshed: active='{snapshot.ActiveCharacter}' cachedSystem='{currentSystem}' previousActive='{_activeCharacter}'");
            _characters = snapshot.Characters;
        }
        // New dictionaries make the HISA map rebuild its character-presence layer. Only hand it a new
        // set when something really changed; otherwise the 2 s refresh would invalidate the map forever.
        if (charactersChanged || idsChanged) ApplyCharacterPresence();

        string pending = snapshot.ActiveCharacter;
        string pendingSystem = _characters.TryGetValue(pending, out var location) ? location : "(unknown)";
        bool activeChanged = !pending.Equals(_pendingActiveCharacter, StringComparison.OrdinalIgnoreCase);
        // The presence ring already moves when the active character jumps to another system; make the
        // view follow them too, instead of waiting for a different client to be focused first.
        bool activeSystemChanged = charactersChanged &&
            pending.Equals(_activeCharacter, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(pendingSystem, _activeSystem, StringComparison.OrdinalIgnoreCase);
        if (activeChanged || activeSystemChanged)
        {
            _pendingActiveCharacter = pending;
            Log.Debug("MAP-FOCUS", activeChanged
                ? $"switch requested: previous='{_activeCharacter}' pending='{pending}' cachedSystem='{pendingSystem}' delay=3s"
                : $"system change requested: active='{pending}' cachedSystem='{pendingSystem}' was='{_activeSystem}' delay=3s");
            _activeDelay.Stop();
            if (pending.Length > 0) _activeDelay.Start();
            else ApplyPendingActive();
        }
    }

    private static bool SameCharacters(
        IReadOnlyDictionary<string, string> current,
        IReadOnlyDictionary<string, string> next)
    {
        if (current.Count != next.Count) return false;
        foreach (var pair in next)
        {
            if (!current.TryGetValue(pair.Key, out string? system) ||
                !system.Equals(pair.Value, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }

    private static bool SameCharacterIds(
        IReadOnlyDictionary<string, int> current,
        IReadOnlyDictionary<string, int> next)
    {
        if (current.Count != next.Count) return false;
        foreach (var pair in next)
        {
            if (!current.TryGetValue(pair.Key, out int id) || id != pair.Value) return false;
        }
        return true;
    }

    private void ApplyPendingActive()
    {
        _activeDelay.Stop();
        var previousCharacter = _activeCharacter;
        var previousSystem = _activeSystem;
        _activeCharacter = _pendingActiveCharacter;
        _activeSystem = _characters.TryGetValue(_activeCharacter, out string? system) ? system : "";
        _map.ActiveCharacterNodeId = SystemId(_activeSystem) is int id ? id : null;
        Log.Debug("MAP-FOCUS", $"focus decision: previous='{previousCharacter}' previousSystem='{previousSystem}' active='{_activeCharacter}' cachedSystem='{_activeSystem}' nodeId={_map.ActiveCharacterNodeId?.ToString() ?? "(unknown)"}");
        if (_map.ActiveCharacterNodeId is long nodeId &&
            (!string.Equals(previousCharacter, _activeCharacter, StringComparison.OrdinalIgnoreCase) ||
             !string.Equals(previousSystem, _activeSystem, StringComparison.OrdinalIgnoreCase)))
        {
            var target = ZoomAtSlider(DefaultSystemFocusZoomPercent);
            var succeeded = _map.FocusOnNodeWithZoom(nodeId, target);
            var viewport = _map.GetViewportState();
            Log.Debug("MAP-FOCUS", $"focus result: active='{_activeCharacter}' system='{_activeSystem}' nodeId={nodeId} succeeded={succeeded} zoom={viewport.Zoom:0.###} panX={viewport.PanOffsetX:0.###} panY={viewport.PanOffsetY:0.###}");
        }
        else
        {
            Log.Debug("MAP-FOCUS", $"focus skipped: active='{_activeCharacter}' system='{_activeSystem}' resolved={_map.ActiveCharacterNodeId is not null}");
        }
    }

    private void SearchAsync()
    {
        string term = _search.Text?.Trim() ?? "";
        if (term.Length == 0) return;

        var region = Universe.Regions.FirstOrDefault(x =>
            x.Name.Contains(term, StringComparison.OrdinalIgnoreCase) && _graphRegionIds.Contains(x.Id));
        if (region is not null)
        {
            // Same map: fly to the region instead of swapping to a region graph.
            _map.FocusOnRegion(region.Id);
            ShowFindFeedback($"{region.Name} focused");
            return;
        }

        var system = Universe.SystemsByName.FirstOrDefault(x => x.Key.Contains(term, StringComparison.OrdinalIgnoreCase)).Value;
        if (system is not null && _graphSystemIds.Contains(system.Id))
        {
            _map.FocusOnNodeWithZoom(system.Id, Math.Max(1.5, _map.GetViewportState().Zoom));
            ShowFindFeedback($"Found {system.Name}");
            return;
        }

        ShowFindFeedback($"Nothing on this map matches \"{term}\"");
    }

    /// <summary>Transient Find result next to the button: the status line is gone, so this is the
    /// only visible feedback for a search. Clears itself after a few seconds.</summary>
    private void ShowFindFeedback(string text)
    {
        _findFeedback.Text = text;
        _findFeedback.IsVisible = true;
        _feedbackTimer.Stop();
        _feedbackTimer.Start();
    }

    /// <summary>Corner legend: the three line types plus the character rings, stacked vertically.
    /// Not hit-testable, so panning and clicking pass straight through to the map underneath.</summary>
    private Control BuildLegend()
    {
        var rows = new StackPanel { Orientation = Orientation.Vertical };

        static Control LineSample(Brush stroke, double[]? dash)
        {
            var canvas = new Canvas { Width = 16, Height = 8, VerticalAlignment = VerticalAlignment.Center };
            var line = new Line
            {
                StartPoint = new Point(0, 4),
                EndPoint = new Point(16, 4),
                Stroke = stroke,
                StrokeThickness = 2
            };
            if (dash is not null)
            {
                var dashes = new Avalonia.Collections.AvaloniaList<double>();
                foreach (var d in dash) dashes.Add(d);
                line.StrokeDashArray = dashes;
            }

            canvas.Children.Add(line);
            return canvas;
        }

        void Row(Control sample, string text)
        {
            sample.VerticalAlignment = VerticalAlignment.Center;
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1) };
            row.Children.Add(sample);
            row.Children.Add(new TextBlock
            {
                Text = text,
                Foreground = LegendMuted,
                FontSize = 10,
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            rows.Children.Add(row);
        }

        Row(LineSample(new SolidColorBrush(Color.Parse("#6699E0")), null), "Gates");
        Row(LineSample(new SolidColorBrush(Color.Parse("#A687A8")), new[] { 3.4, 2.6 }), "Regional");
        Row(LineSample(new SolidColorBrush(Color.Parse("#22C55E")), new[] { 4.2, 2.8 }), "Ansiblex");
        Row(new Ellipse { Width = 9, Height = 9, Stroke = CharacterRing, StrokeThickness = 2 }, "Your characters");
        Row(new Ellipse { Width = 9, Height = 9, Stroke = ActiveRing, StrokeThickness = 2 }, "Active");

        return new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(200, 12, 12, 14)),
            BorderBrush = ToolBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8, 5),
            Child = rows,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 4, 0, 0),
            IsHitTestVisible = false
        };
    }

    /// <summary>Bottom-right zoom control: a draggable slider over the map's log zoom range with a live
    /// percentage readout. A 100 ms poll keeps it in step with wheel, Find, Reset and Fit, which all
    /// move the zoom without touching the slider.</summary>
    private Control BuildZoomBar()
    {
        _zoomSlider.Foreground = LegendMuted;
        _zoomSlider.AddHandler(InputElement.PointerPressedEvent, (_, _) => _zoomDragging = true, RoutingStrategies.Tunnel);
        _zoomSlider.AddHandler(InputElement.PointerReleasedEvent, (_, _) => _zoomDragging = false, RoutingStrategies.Tunnel);
        _zoomSlider.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) => _zoomDragging = false, RoutingStrategies.Bubble);
        _zoomSlider.ValueChanged += (_, _) => ApplyZoomTarget();

        var row = new StackPanel { Orientation = Orientation.Vertical, Spacing = 5 };
        row.Children.Add(_zoomText);
        row.Children.Add(_zoomSlider);

        return new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(200, 12, 12, 14)),
            BorderBrush = ToolBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8, 5),
            Child = row,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 4)
        };
    }

    /// <summary>Slider position (0..100) to zoom, logarithmically so each step is a ratio rather than a span.</summary>
    private double ZoomAtSlider(double value)
    {
        var (min, max) = _map.GetZoomRange();
        return min * Math.Pow(max / min, Math.Clamp(value / 100, 0, 1));
    }

    /// <summary>Pushes the slider's target zoom onto the map, about the view centre like the wheel does.</summary>
    private void ApplyZoomTarget()
    {
        if (_syncingZoom) return;
        double target = ZoomAtSlider(_zoomSlider.Value);
        double current = _map.GetViewportState().Zoom;
        if (current <= 0) return;
        double factor = target / current;
        if (Math.Abs(factor - 1.0) > 1e-6) _map.ZoomBy(factor);
        double value = _map.GetIntelZoomPercent();
        _lastZoomBarValue = value;
        _zoomText.Text = FormatZoom(value);
    }

    /// <summary>Reads the real zoom back into the slider, unless the user is dragging it right now.</summary>
    private void SyncZoomBar()
    {
        if (_zoomDragging) return;
        double value = _map.GetIntelZoomPercent();
        if (value.Equals(_lastZoomBarValue)) return;
        _lastZoomBarValue = value;
        _syncingZoom = true;
        _zoomSlider.Value = value;
        _syncingZoom = false;
        _zoomText.Text = FormatZoom(value);
    }

    private double _lastZoomBarValue = double.NaN;

    private static string FormatZoom(double zoom) => $"{zoom:0}%";
}



