// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using AUTZ.IronWorks.Preview.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Hisa.Core.Models;
using Hisa.Rendering.Controls;

namespace AUTZ.IronWorks.Preview.Views;

/// <summary>
/// Host window for the real HISA map renderer. V5.0 and V5.1 read HISA's own SDE and layout databases;
/// the older map versions keep using the bundled IronWorks snapshots.
/// </summary>
internal sealed class NewEdenMapWindow : Window
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25) };

    private static readonly Brush ToolBackground = new SolidColorBrush(Color.FromRgb(18, 26, 38));
    private static readonly Brush ToolForeground = new SolidColorBrush(Color.FromRgb(196, 212, 234));
    private static readonly Brush ToolBorder = new SolidColorBrush(Color.FromRgb(38, 60, 85));
    private static readonly Brush ButtonBackground = new SolidColorBrush(Color.FromRgb(24, 35, 51));
    private static readonly Brush LegendMuted = new SolidColorBrush(Color.FromRgb(159, 180, 210));
    private static readonly Brush CharacterRing = new SolidColorBrush(Color.FromRgb(249, 115, 22));
    private static readonly Brush ActiveRing = new SolidColorBrush(Color.FromRgb(74, 222, 128));

    private readonly PreviewManager? _manager;
    private readonly MapControl _map = new();
    private readonly ComboBox _regionBox = new() { Width = 190, Height = 24, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), Classes = { "compact" } };
    private readonly ComboBox _versionBox = new() { Width = 205, Height = 24, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), Classes = { "compact" } };
    private readonly TextBox _search = new() { Width = 160, Height = 24, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 5, 0), Classes = { "compact" } };
    private readonly TextBlock _status = new() { FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
    private readonly CheckBox _activity = new() { Content = "Activity", IsChecked = false, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
    private readonly DispatcherTimer _characterTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer _activeDelay = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly Dictionary<int, (int Jumps, int Kills)> _activityData = new();
    private readonly Dictionary<int, string> _hisaRegionNames = new();

    private IReadOnlyDictionary<string, string> _characters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private string _activeCharacter = "";
    private string _activeSystem = "";
    private string _pendingActiveCharacter = "";
    private int? _region;
    private MapVersion _version;
    private bool _showActivity;
    private bool _suppressRegionSelection;
    private bool _needsFit = true;
    private long? _pendingFocusNodeId;
    private CancellationTokenSource? _loadCts;
    private List<MapLink> _bridges = new();
    private Dictionary<long, IReadOnlyList<SovUpgradeEntry>> _sov = new();
    private object? _bridgeSource;
    private object? _sovSource;

    private sealed class RegionChoice
    {
        public int Id { get; init; }
        public string Name { get; init; } = "";
        public override string ToString() => Name;
    }

    private sealed class MapChoice
    {
        public MapVersion Version { get; init; }
        public override string ToString() => VersionName(Version);
    }

    public NewEdenMapWindow(PreviewManager? manager = null)
    {
        _manager = manager;
        int savedVersion = _manager?.Settings.MapVersion ?? (int)MapVersion.V1;
        _version = Enum.IsDefined(typeof(MapVersion), savedVersion) ? (MapVersion)savedVersion : MapVersion.V1;

        Title = "New Eden Map";
        Width = 1200;
        Height = 820;
        MinWidth = 660;
        MinHeight = 450;
        Background = new SolidColorBrush(Color.FromRgb(13, 19, 29));
        Foreground = ToolForeground;

        _status.Foreground = ToolForeground;
        _activity.Foreground = ToolForeground;
        _versionBox.Background = _regionBox.Background = _search.Background = ToolBackground;
        _versionBox.Foreground = _regionBox.Foreground = _search.Foreground = ToolForeground;
        _versionBox.BorderBrush = _regionBox.BorderBrush = _search.BorderBrush = ToolBorder;
        _versionBox.BorderThickness = _regionBox.BorderThickness = _search.BorderThickness = new Thickness(1);

        var root = new Grid { Margin = new Thickness(10) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        void Button(string text, Action action)
        {
            var button = new Button
            {
                Content = text,
                FontSize = 11,
                Margin = new Thickness(0, 0, 6, 0),
                Padding = new Thickness(8, 3),
                Background = ButtonBackground,
                Foreground = ToolForeground,
                BorderBrush = ToolBorder,
                BorderThickness = new Thickness(1)
            };
            button.Click += (_, _) => action();
            bar.Children.Add(button);
        }

        var choices = Enum.GetValues<MapVersion>().Select(version => new MapChoice { Version = version }).ToArray();
        _versionBox.ItemsSource = choices;
        _versionBox.SelectedItem = choices.First(x => x.Version == _version);
        _versionBox.SelectionChanged += (_, _) =>
        {
            if (_versionBox.SelectedItem is not MapChoice choice || choice.Version == _version) return;
            _version = choice.Version;
            _region = null;
            _manager?.SaveMapVersion((int)_version);
            _ = LoadUniverseAsync();
        };

        Button("Universe", ShowUniverse);
        bar.Children.Add(_versionBox);
        bar.Children.Add(_regionBox);
        Button("Region", () => { if (_regionBox.SelectedItem is RegionChoice region) ShowRegion(region.Id); });
        bar.Children.Add(_search);
        Button("Find", () => _ = SearchAsync());
        Button("+", () => _map.ZoomBy(1.25));
        Button("-", () => _map.ZoomBy(0.8));
        Button("Reset", () => _map.FitToView());
        bar.Children.Add(_activity);

        var legend = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        legend.Children.Add(new Ellipse { Width = 10, Height = 10, Stroke = CharacterRing, StrokeThickness = 2 });
        legend.Children.Add(new TextBlock { Text = "your characters", Foreground = LegendMuted, FontSize = 11, Margin = new Thickness(3, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center });
        legend.Children.Add(new Ellipse { Width = 10, Height = 10, Stroke = ActiveRing, StrokeThickness = 2 });
        legend.Children.Add(new TextBlock { Text = "active", Foreground = LegendMuted, FontSize = 11, Margin = new Thickness(3, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        bar.Children.Add(legend);
        bar.Children.Add(_status);

        Grid.SetRow(bar, 0);
        Grid.SetRow(_map, 1);
        root.Children.Add(bar);
        root.Children.Add(_map);
        Content = root;

        _regionBox.SelectionChanged += (_, _) =>
        {
            if (_suppressRegionSelection || _regionBox.SelectedItem is not RegionChoice region) return;
            ShowRegion(region.Id);
        };
        _activity.IsCheckedChanged += (_, _) => _ = ActivityChanged();
        _search.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { _ = SearchAsync(); e.Handled = true; } };

        // HISA supplies pan, zoom, selection, links, labels and indicators. Only defaults are used here.
        _map.NodeColorMode = MapNodeColorMode.None;
        _map.NodeBackgroundColorMode = MapNodeColorMode.None;
        _map.ShowIndicatorCharacterPresence = true;
        _map.LayoutUpdated += (_, _) =>
        {
            if (!_needsFit || !_map.IsLoaded || _map.Bounds.Width <= 1 || _map.Bounds.Height <= 1) return;
            _needsFit = false;
            _map.FitToView();
            if (_pendingFocusNodeId is long nodeId)
            {
                _pendingFocusNodeId = null;
                _map.FocusOnNodeWithZoom(nodeId, Math.Max(1.5, _map.GetViewportState().Zoom));
            }
        };

        Opened += (_, _) =>
        {
            if (Tag as string != "iron-chrome")
            {
                Tag = "iron-chrome";
                IronWindowChrome.Attach(this, "New Eden Map");
            }

            ReadIntelOverlay();
            _ = LoadUniverseAsync();
            _characterTimer.Tick += (_, _) => { RefreshCharacters(); CheckIntelOverlay(); };
            _activeDelay.Tick += (_, _) => ApplyPendingActive();
            _characterTimer.Start();
            RefreshCharacters();
        };
        Closed += (_, _) =>
        {
            _characterTimer.Stop();
            _activeDelay.Stop();
            _loadCts?.Cancel();
            // Hand the map's cached bitmaps and graph back right away instead of leaving a closed window's
            // map footprint in memory until the next collection.
            _map.Graph = null;
            _map.CharacterPresenceCountsByNodeId = null;
            _map.CharacterPresenceNamesByNodeId = null;
            _map.CharacterPresenceLastUpdatedUtcByNodeId = null;
        };

        PopoutLayout.Track("Map", this);
    }

    private UniverseSnapshot Universe => UniverseData.For(_version);
    private bool IsHisa => _version is MapVersion.V5_0 or MapVersion.V5_1;
    private static string VersionName(MapVersion version) => version switch
    {
        MapVersion.V2 => "MapV2 - DOTLAN",
        MapVersion.V3 => "MapV3 - EVE Nexus",
        MapVersion.V4 => "MapV4 - Circuit Neon",
        MapVersion.V5_0 => "MapV5.0 - HISA",
        MapVersion.V5_1 => "MapV5.1 - HISA Region",
        _ => "MapV1 - IronWorks"
    };
    private string StatusPrefix => VersionName(_version) + " | ";

    /// <summary>Cancels a graph load that is still in flight and hands out the token for the new one.</summary>
    private CancellationToken BeginLoad()
    {
        var cts = new CancellationTokenSource();
        var previous = _loadCts;
        _loadCts = cts;
        previous?.Cancel();
        return cts.Token;
    }

    private async Task LoadUniverseAsync()
    {
        if (!IsHisa)
        {
            LoadLegacyUniverse();
            return;
        }

        if (!HisaMapData.DatabasesPresent)
        {
            SetStatus("HISA map data is missing from Data");
            return;
        }

        var token = BeginLoad();
        try
        {
            SetStatus("Loading HISA map data...");
            var regions = await HisaMapData.Instance.Service.GetRegionsAsync(token);
            if (token.IsCancellationRequested) return;

            _hisaRegionNames.Clear();
            foreach (var region in regions) _hisaRegionNames[region.RegionId] = region.RegionName;

            var choices = regions.Select(x => new RegionChoice { Id = x.RegionId, Name = x.RegionName }).ToArray();
            _suppressRegionSelection = true;
            _regionBox.ItemsSource = choices;
            _regionBox.SelectedItem = null;

            if (_version == MapVersion.V5_1 && choices.Length > 0)
            {
                var preferred = choices.FirstOrDefault(x => x.Name.Equals("The Forge", StringComparison.OrdinalIgnoreCase)) ?? choices[0];
                _region = preferred.Id;
                _regionBox.SelectedItem = preferred;
            }
            else
            {
                _region = null;
            }

            _suppressRegionSelection = false;
            await LoadHisaGraphAsync(fit: true, token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Log.Debug("MAP", "HISA region list failed: " + ex.GetType().Name);
            SetStatus("HISA map data could not be opened");
        }
    }

    private void LoadLegacyUniverse()
    {
        var regions = Universe.Regions.Where(x => x.Systems.Length > 0).OrderBy(x => x.Name).ToArray();
        _suppressRegionSelection = true;
        _regionBox.ItemsSource = regions.Select(x => new RegionChoice { Id = x.Id, Name = x.Name }).ToArray();
        _regionBox.SelectedItem = null;
        _suppressRegionSelection = false;

        // Older dataset versions keep the region overview.
        ShowRegionOverview();
    }

    private void ApplyHisaDefaults()
    {
        // HISA's MainWindowViewModel leaves this off, so the plot stays square and the galaxy keeps its aspect
        // instead of being stretched to the window rectangle.
        _map.StretchToWindow = false;
        _map.NodeColorMode = MapNodeColorMode.None;
        _map.NodeBackgroundColorMode = MapNodeColorMode.None;
        _map.ShowIndicatorSystemJumps = _showActivity;
        _map.ShowIndicatorShipKills = _showActivity;
        _map.ShowIndicatorCharacterPresence = true;
        ApplyBridgeDisplay();
    }

    /// <summary>Loads the Ansiblex bridges and sov upgrades imported in Settings > Intel > Settings.</summary>
    private void ReadIntelOverlay()
    {
        var s = _manager?.Settings;
        _bridgeSource = s?.AnsiblexBridges;
        _sovSource = s?.SovUpgrades;
        _bridges = IntelImport.ToLinks(s?.AnsiblexBridges);
        _sov = IntelImport.ToSov(s?.SovUpgrades);
    }

    private void ApplyBridgeDisplay()
    {
        var s = _manager?.Settings;
        _map.AnsiblexLinks = _bridges;
        _map.ShowAnsiblexNetwork = s?.ShowAnsiblexOnMap != false && _bridges.Count > 0;
        _map.AnsiblexLinkOpacityPercent = Math.Clamp(s?.AnsiblexOpacity ?? 70, 10, 100);
        _map.ShowIndicatorSovUpgradeIcon = s?.ShowSovIconsOnMap != false;
    }

    /// <summary>Picks up a new import or display change from Settings without reopening the map.</summary>
    private void CheckIntelOverlay()
    {
        var s = _manager?.Settings;
        if (s is null) return;
        bool sovChanged = !ReferenceEquals(_sovSource, s.SovUpgrades);
        if (!ReferenceEquals(_bridgeSource, s.AnsiblexBridges) || sovChanged) ReadIntelOverlay();
        ApplyBridgeDisplay();
        if (sovChanged && IsHisa) RebuildGraph();
    }

    private IReadOnlyDictionary<int, (int Jumps, int Kills)>? Activity => _showActivity && _activityData.Count > 0 ? _activityData : null;

    private void ShowUniverse()
    {
        _region = null;
        if (IsHisa)
        {
            _ = LoadHisaGraphAsync(fit: true, BeginLoad());
            return;
        }

        _map.ViewMode = MapViewMode.Universe;
        _map.Graph = HisaMapAdapter.BuildUniverseGraph(Universe, Activity);
        ApplyHisaDefaults();
        _needsFit = true;
        SetStatus($"New Eden | {Universe.SystemsById.Count} systems | IronWorks snapshot");
    }

    private void ShowRegionOverview()
    {
        _region = null;
        _map.ViewMode = MapViewMode.UniverseRegions;
        _map.Graph = HisaMapAdapter.BuildRegionOverviewGraph(Universe);
        ApplyHisaDefaults();
        _needsFit = true;
        SetStatus($"New Eden | {Universe.Regions.Count} regions | HISA region overview");
    }

    private void ShowRegion(int regionId)
    {
        _region = regionId;
        if (IsHisa)
        {
            _ = LoadHisaGraphAsync(fit: true, BeginLoad());
            return;
        }

        var region = Universe.Regions.FirstOrDefault(x => x.Id == regionId);
        if (region is null) return;
        _map.ViewMode = MapViewMode.Region;
        _map.Graph = HisaMapAdapter.BuildRegionGraph(Universe, regionId, Activity);
        ApplyHisaDefaults();
        _needsFit = true;
        SetStatus($"{region.Name} | {region.Systems.Length} systems | IronWorks snapshot");
    }

    /// <summary>Loads the current V5 graph from HISA's databases, keeping the camera unless <paramref name="fit"/>.</summary>
    private async Task LoadHisaGraphAsync(bool fit, CancellationToken token, long? focusNodeId = null)
    {
        var viewport = _map.GetViewportState();
        try
        {
            var (graph, viewMode, label) = _region is int regionId
                ? (await HisaMapData.Instance.Service.GetRegionGraphAsync(regionId, MapCoordinateMode.SdePlanarXY, token),
                   MapViewMode.Region,
                   $"{RegionName(regionId)} | HISA region detail")
                : (await HisaMapData.Instance.Service.GetUniverseGraphAsync(MapCoordinateMode.SdePlanarXY, token),
                   MapViewMode.Universe,
                   "New Eden | HISA universe");
            if (token.IsCancellationRequested) return;

            graph = HisaMapData.WithActivity(graph, Activity, _sov);
            _map.ViewMode = viewMode;
            _map.Graph = graph;
            ApplyHisaDefaults();

            if (fit)
            {
                _needsFit = true;
                _pendingFocusNodeId = focusNodeId;
            }
            else
            {
                _needsFit = false;
                _map.SetViewportState(viewport);
                if (focusNodeId is long nodeId) _map.FocusOnNodeWithZoom(nodeId, Math.Max(1.5, _map.GetViewportState().Zoom));
            }

            SetStatus($"{label} | {graph.Nodes.Count} systems");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Log.Debug("MAP", "HISA graph failed: " + ex.GetType().Name);
            SetStatus("HISA map data could not be loaded");
        }
    }

    private string RegionName(int regionId) =>
        _hisaRegionNames.TryGetValue(regionId, out var name) ? name
        : Universe.Regions.FirstOrDefault(x => x.Id == regionId)?.Name
        ?? regionId.ToString();

    /// <summary>Rebuilds the current graph without throwing away the user's camera position.</summary>
    private void RebuildGraph(bool fit = false)
    {
        if (IsHisa)
        {
            _ = LoadHisaGraphAsync(fit, BeginLoad());
            return;
        }

        var viewport = _map.GetViewportState();
        if (_region is int regionId) ShowRegion(regionId);
        else ShowRegionOverview();

        if (!fit && _map.Graph is not null)
        {
            _needsFit = false;
            _map.SetViewportState(viewport);
        }
    }

    private async Task ActivityChanged()
    {
        if (_activity.IsChecked == true)
        {
            await LoadActivity();
            _showActivity = true;
        }
        else
        {
            _showActivity = false;
        }

        if (IsHisa) await LoadHisaGraphAsync(fit: false, BeginLoad(), _pendingFocusNodeId);
        else RebuildGraph();
    }

    private void SetStatus(string text) => _status.Text = StatusPrefix + text + CharacterSummary();
    private string StatusTextWithoutSummary() => (_status.Text ?? "").Split(" | Tracking ", StringSplitOptions.None)[0];

    private int? SystemId(string system)
    {
        string name = system.Trim().TrimEnd('*');
        return Universe.SystemsByName.TryGetValue(name, out var node) ? node.Id : null;
    }

    private string CharacterSummary()
    {
        if (_characters.Count == 0)
            return " | Tracking online characters from Local chat: none with a known system";
        var rows = _characters
            .Select(pair => (pair.Key, pair.Value, Id: SystemId(pair.Value)))
            .GroupBy(x => x.Value, StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x.Key)
            .Select(g => $"{g.Key}: {string.Join(", ", g.Select(x => x.Key + (x.Key.Equals(_activeCharacter, StringComparison.OrdinalIgnoreCase) ? " (active)" : "")))}");
        return $" | Tracking {_characters.Count} online character(s): " + string.Join(" | ", rows);
    }

    private void ApplyCharacterPresence()
    {
        var counts = new Dictionary<long, int>();
        var names = new Dictionary<long, IReadOnlyList<string>>();
        var updated = new Dictionary<long, DateTime>();
        foreach (var pair in _characters)
        {
            if (SystemId(pair.Value) is not int id) continue;
            long nodeId = id;
            counts[nodeId] = counts.TryGetValue(nodeId, out int count) ? count + 1 : 1;
            if (!names.TryGetValue(nodeId, out var existing)) names[nodeId] = existing = new List<string>();
            if (existing is List<string> list) list.Add(pair.Key);
            updated[nodeId] = DateTime.UtcNow;
        }

        // HISA draws its own character-presence badges; status text remains the detailed roster.
        _map.CharacterPresenceCountsByNodeId = counts;
        _map.CharacterPresenceNamesByNodeId = names;
        _map.CharacterPresenceLastUpdatedUtcByNodeId = updated;
    }

    private void RefreshCharacters()
    {
        if (_manager is null) return;
        var snapshot = _manager.MapCharacters();
        bool charactersChanged = !SameCharacters(_characters, snapshot.Characters);
        if (charactersChanged)
        {
            _characters = snapshot.Characters;
            // New dictionaries make the HISA map rebuild its character-presence layer. Only hand it a new
            // set when something really changed; otherwise the 2 s refresh would invalidate the map forever.
            ApplyCharacterPresence();
        }

        string pending = snapshot.ActiveCharacter;
        bool activeChanged = !pending.Equals(_pendingActiveCharacter, StringComparison.OrdinalIgnoreCase);
        if (activeChanged)
        {
            _pendingActiveCharacter = pending;
            _activeDelay.Stop();
            if (pending.Length > 0) _activeDelay.Start();
            else ApplyPendingActive();
        }
        else if (charactersChanged)
        {
            UpdateStatusOnly();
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

    private void ApplyPendingActive()
    {
        _activeDelay.Stop();
        _activeCharacter = _pendingActiveCharacter;
        _activeSystem = _characters.TryGetValue(_activeCharacter, out string? system) ? system : "";
        UpdateStatusOnly();
    }

    private void UpdateStatusOnly()
    {
        string prefix = StatusPrefix;
        string text = _status.Text ?? "";
        if (text.StartsWith(prefix, StringComparison.Ordinal)) text = text[prefix.Length..];
        int split = text.IndexOf(" | Tracking ", StringComparison.Ordinal);
        if (split >= 0) text = text[..split];
        SetStatus(text);
    }

    private async Task LoadActivity()
    {
        try
        {
            using var jumps = await Json("universe/system_jumps/");
            using var kills = await Json("universe/system_kills/");
            if (jumps is not null)
                foreach (var row in jumps.RootElement.EnumerateArray())
                {
                    int id = row.GetProperty("system_id").GetInt32();
                    int count = row.GetProperty("ship_jumps").GetInt32();
                    _activityData[id] = (count, _activityData.TryGetValue(id, out var previous) ? previous.Kills : 0);
                }
            if (kills is not null)
                foreach (var row in kills.RootElement.EnumerateArray())
                {
                    int id = row.GetProperty("system_id").GetInt32();
                    int count = row.GetProperty("ship_kills").GetInt32() + row.GetProperty("pod_kills").GetInt32();
                    _activityData[id] = (_activityData.TryGetValue(id, out var previous) ? previous.Jumps : 0, count);
                }
        }
        catch (Exception ex) { Log.Debug("MAP", "activity unavailable: " + ex.GetType().Name); }
    }

    private static async Task<JsonDocument?> Json(string route)
    {
        try { return await Http.GetFromJsonAsync<JsonDocument>("https://esi.evetech.net/latest/" + route + "?datasource=tranquility"); }
        catch (Exception ex) { Log.Debug("MAP", "ESI request failed " + ex.GetType().Name); return null; }
    }

    private void SelectRegionInDropdown(int regionId)
    {
        var match = _regionBox.ItemsSource?.Cast<RegionChoice>().FirstOrDefault(x => x.Id == regionId);
        if (match is null) return;
        _suppressRegionSelection = true;
        _regionBox.SelectedItem = match;
        _suppressRegionSelection = false;
    }

    private async Task SearchAsync()
    {
        string term = _search.Text?.Trim() ?? "";
        if (term.Length == 0) return;
        if (IsHisa)
        {
            await SearchHisaAsync(term);
            return;
        }

        var region = Universe.Regions.FirstOrDefault(x => x.Name.Contains(term, StringComparison.OrdinalIgnoreCase));
        if (region is not null)
        {
            SelectRegionInDropdown(region.Id);
            ShowRegion(region.Id);
            return;
        }

        var system = Universe.SystemsByName.FirstOrDefault(x => x.Key.Contains(term, StringComparison.OrdinalIgnoreCase)).Value;
        if (system is not null)
        {
            var containing = Universe.Regions.FirstOrDefault(x => x.Systems.Contains(system.Id));
            if (containing is not null)
            {
                SelectRegionInDropdown(containing.Id);
                _region = containing.Id;
                _map.ViewMode = MapViewMode.Region;
                _map.Graph = HisaMapAdapter.BuildRegionGraph(Universe, containing.Id, Activity);
                ApplyHisaDefaults();
                _needsFit = true;
                _pendingFocusNodeId = system.Id;
                SetStatus($"{containing.Name} | Found {system.Name}");
                return;
            }
        }

        SetStatus("Search the loaded regions or systems");
    }

    /// <summary>Regions, constellations and systems come straight from HISA's SDE search.</summary>
    private async Task SearchHisaAsync(string term)
    {
        if (!HisaMapData.DatabasesPresent)
        {
            SetStatus("HISA map data is missing from Data");
            return;
        }

        var token = BeginLoad();
        try
        {
            var results = await HisaMapData.Instance.Service.SearchAsync(term, token);
            if (token.IsCancellationRequested) return;

            var system = results.FirstOrDefault(x => x.Kind == MapSearchKind.SolarSystem);
            if (system?.SolarSystemId is long systemId && system.RegionId is int systemRegion)
            {
                _region = systemRegion;
                SelectRegionInDropdown(systemRegion);
                await LoadHisaGraphAsync(fit: true, token, systemId);
                SetStatus($"{RegionName(systemRegion)} | Found {system.Name}");
                return;
            }

            var region = results.FirstOrDefault(x => x.Kind == MapSearchKind.Region);
            if (region?.RegionId is int regionId)
            {
                _region = regionId;
                SelectRegionInDropdown(regionId);
                await LoadHisaGraphAsync(fit: true, token);
                return;
            }

            SetStatus($"HISA has no region or system matching \"{term}\"");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Log.Debug("MAP", "HISA search failed: " + ex.GetType().Name);
            SetStatus("HISA search failed");
        }
    }
}
