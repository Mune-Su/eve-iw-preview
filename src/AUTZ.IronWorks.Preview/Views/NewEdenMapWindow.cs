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

/// <summary>Host window for the real HISA map renderer, backed by the bundled offline universe snapshot.</summary>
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
            _manager?.SaveMapVersion((int)_version);
            LoadUniverse();
        };

        Button("Universe", ShowUniverse);
        bar.Children.Add(_versionBox);
        bar.Children.Add(_regionBox);
        Button("Region", () => { if (_regionBox.SelectedItem is RegionChoice region) ShowRegion(region.Id); });
        bar.Children.Add(_search);
        Button("Find", () => _ = Search());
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
        _search.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { _ = Search(); e.Handled = true; } };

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

            LoadUniverse();
            _characterTimer.Tick += (_, _) => RefreshCharacters();
            _activeDelay.Tick += (_, _) => ApplyPendingActive();
            _characterTimer.Start();
            RefreshCharacters();
        };
        Closed += (_, _) =>
        {
            _characterTimer.Stop();
            _activeDelay.Stop();
        };

        PopoutLayout.Track("Map", this);
    }

    private UniverseSnapshot Universe => UniverseData.For(_version);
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

    private void LoadUniverse()
    {
        var regions = Universe.Regions.Where(x => x.Systems.Length > 0).OrderBy(x => x.Name).ToArray();
        _suppressRegionSelection = true;
        _regionBox.ItemsSource = regions.Select(x => new RegionChoice { Id = x.Id, Name = x.Name }).ToArray();
        _regionBox.SelectedItem = null;
        _suppressRegionSelection = false;

        if (_version == MapVersion.V5_1 && regions.Length > 0)
        {
            var preferred = regions.FirstOrDefault(x => x.Name.Equals("The Forge", StringComparison.OrdinalIgnoreCase)) ?? regions[0];
            _suppressRegionSelection = true;
            _regionBox.SelectedItem = _regionBox.ItemsSource!.Cast<RegionChoice>().First(x => x.Id == preferred.Id);
            _suppressRegionSelection = false;
            ShowRegion(preferred.Id);
            return;
        }

        // Older dataset versions keep the region overview; V5.0 opens the full HISA universe.
        if (_version is MapVersion.V1 or MapVersion.V2 or MapVersion.V3 or MapVersion.V4) ShowRegionOverview();
        else ShowUniverse();
    }

    private void ApplyHisaDefaults()
    {
        _map.NodeColorMode = MapNodeColorMode.None;
        _map.NodeBackgroundColorMode = MapNodeColorMode.None;
        _map.ShowIndicatorSystemJumps = _showActivity;
        _map.ShowIndicatorShipKills = _showActivity;
        _map.ShowIndicatorCharacterPresence = true;
    }

    private IReadOnlyDictionary<int, (int Jumps, int Kills)>? Activity => _showActivity && _activityData.Count > 0 ? _activityData : null;

    private void ShowUniverse()
    {
        _region = null;
        _map.ViewMode = MapViewMode.Universe;
        _map.Graph = HisaMapAdapter.BuildUniverseGraph(Universe, Activity);
        ApplyHisaDefaults();
        _needsFit = true;
        SetStatus($"New Eden | {Universe.SystemsById.Count} systems | HISA universe");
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
        var region = Universe.Regions.FirstOrDefault(x => x.Id == regionId);
        if (region is null) return;
        _region = regionId;
        _map.ViewMode = MapViewMode.Region;
        _map.Graph = HisaMapAdapter.BuildRegionGraph(Universe, regionId, Activity);
        ApplyHisaDefaults();
        _needsFit = true;
        SetStatus($"{region.Name} | {region.Systems.Length} systems | HISA region detail");
    }

    /// <summary>Rebuilds the current graph without throwing away the user's camera position.</summary>
    private void RebuildGraph(bool fit = false)
    {
        var viewport = _map.GetViewportState();
        if (_region is int regionId) ShowRegion(regionId);
        else if (_version is MapVersion.V1 or MapVersion.V2 or MapVersion.V3 or MapVersion.V4) ShowRegionOverview();
        else ShowUniverse();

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

        RebuildGraph();
        SetStatus(StatusTextWithoutSummary());
    }

    private void SetStatus(string text) => _status.Text = StatusPrefix + text + CharacterSummary();
    private string StatusTextWithoutSummary() => _status.Text.Split(" | Tracking ", StringSplitOptions.None)[0];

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
        _characters = snapshot.Characters;
        ApplyCharacterPresence();

        string pending = snapshot.ActiveCharacter;
        if (!pending.Equals(_pendingActiveCharacter, StringComparison.OrdinalIgnoreCase))
        {
            _pendingActiveCharacter = pending;
            _activeDelay.Stop();
            if (pending.Length > 0) _activeDelay.Start();
            else ApplyPendingActive();
        }
        else
        {
            UpdateStatusOnly();
        }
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
        string text = _status.Text.StartsWith(prefix, StringComparison.Ordinal) ? _status.Text[prefix.Length..] : _status.Text;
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

    private async Task Search()
    {
        string term = _search.Text?.Trim() ?? "";
        if (term.Length == 0) return;
        var region = Universe.Regions.FirstOrDefault(x => x.Name.Contains(term, StringComparison.OrdinalIgnoreCase));
        if (region is not null)
        {
            ShowRegion(region.Id);
            return;
        }

        var system = Universe.SystemsByName.FirstOrDefault(x => x.Key.Contains(term, StringComparison.OrdinalIgnoreCase)).Value;
        if (system is not null)
        {
            var containing = Universe.Regions.FirstOrDefault(x => x.Systems.Contains(system.Id));
            if (containing is not null)
            {
                ShowRegion(containing.Id);
                _regionBox.SelectedItem = _regionBox.ItemsSource?.Cast<RegionChoice>().FirstOrDefault(x => x.Id == containing.Id);
                _pendingFocusNodeId = system.Id;
                SetStatus($"{containing.Name} | Found {system.Name}");
                return;
            }
        }

        SetStatus("Search the loaded regions or systems");
    }
}

