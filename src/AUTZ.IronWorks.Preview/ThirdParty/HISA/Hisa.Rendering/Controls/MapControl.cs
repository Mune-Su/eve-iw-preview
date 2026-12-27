using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Hisa.Core;
using Hisa.Core.Models;
using Hisa.Rendering;
using System.Globalization;
using System.Text.Json;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Net.Http;
using NetTopologySuite.Triangulate;
using NetTopologySuite.Precision;
using NetTopologySuite.Index.Strtree;
using NtsCoordinate = NetTopologySuite.Geometries.Coordinate;
using NtsEnvelope = NetTopologySuite.Geometries.Envelope;
using NtsGeometryCollection = NetTopologySuite.Geometries.GeometryCollection;
using NtsGeometryFactory = NetTopologySuite.Geometries.GeometryFactory;
using NtsPolygon = NetTopologySuite.Geometries.Polygon;
using NtsGeometry = NetTopologySuite.Geometries.Geometry;
using NtsMultiPolygon = NetTopologySuite.Geometries.MultiPolygon;
using NtsUnaryUnionOp = NetTopologySuite.Operation.Union.UnaryUnionOp;

namespace Hisa.Rendering.Controls;

public sealed partial class MapControl : Control
{
    private sealed class VoronoiCacheModel
    {
        public required string Key { get; init; }
        public required Dictionary<long, List<PointDto>> Polygons { get; init; }
    }

    private sealed class PointDto
    {
        public double X { get; init; }
        public double Y { get; init; }
    }

    private static readonly string VoronoiCacheDirectory =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Hisa", "voronoi-cache-v2");
    private static readonly VoronoiCacheStore VoronoiMemoryCache = new();
    private static readonly JsonSerializerOptions VoronoiJsonOptions = new() { WriteIndented = false };

    private static readonly Point NodeLabelOffset = new(14, 8);
    private const double NodeLabelFontSize = MapTypography.LabelSize;
    private const double RegionNodeLabelFontSize = MapTypography.LabelSize;
    private const double EditorNodeLabelFontSize = MapTypography.LabelSize;
    private const double IndicatorRegionFontSize = MapTypography.SecondarySize;
    private const double EditorRegionConstellationFontSize = MapTypography.SecondarySize;
    private const double RegionMinNodeScale = 0.55;
    private const double RegionFullNodeSizeZoom = 2.4;
    private const double UniverseTileSize = 512.0;
    private const double UniverseTileGutter = 4.0;
    private const double IconSize = 18.0;
    private const double IndicatorIconSize = 16.0;
    private const double SovIconSize = 21.0;
    private const double IndicatorIconLeftPadding = 2.0;
    private const double IndicatorIconSlotGap = 3.0;
    private const double SovIconSlotStride = IconSize + IndicatorIconSlotGap;
    private const int PlanetIconsPerRow = 5;
    private const double IndicatorPlanetIconRowStride = IndicatorIconSize + 2.0;
    private const double IndicatorCountFontSize = MapTypography.SecondarySize;
    private const double IndicatorJumpRangeFontSize = MapTypography.SecondarySize;
    private const double IndicatorJumpRangeIconSize = 12.0;
    private const string A0BlueSmallName = "Sun A0 (Blue Small)";
    private const int A0BlueSmallTypeId = 3801;

    private const string MapBackgroundHex = "#0C0C0E";

    private static readonly IBrush BackgroundBrush = new ImmutableSolidColorBrush(Color.Parse(MapBackgroundHex));

    // Hybrid palette: one calm gate blue for every stargate line (RIFT-style web), a dusty mauve
    // dashed line for cross-region (regional) jumps so they recede into the dark theme and read as
    // a distinct line type, and dashed green Ansiblex bridges. The tier pen fields stay separate
    // even though the gate colours now match, so the highlight/animation lookups keep working.
    private static readonly DashStyle CrossRegionDash = new([3.4, 2.6], 0);
    private static readonly Pen LinksPen = new(new ImmutableSolidColorBrush(Color.Parse("#6699E0")), 1.4);
    private static readonly Pen SameConstellationPen = new(new ImmutableSolidColorBrush(Color.Parse("#6699E0")), 1.4);
    private static readonly Pen SameRegionPen = new(new ImmutableSolidColorBrush(Color.Parse("#6699E0")), 1.4);
    private static readonly Pen CrossRegionPen = new(new ImmutableSolidColorBrush(Color.Parse("#A687A8")), 1.4, dashStyle: CrossRegionDash);

    private static readonly Pen HighlightedDefaultPen = new(new ImmutableSolidColorBrush(Color.Parse("#9CC2F5")), 2.2);
    private static readonly Pen HighlightedSameConstellationPen = new(new ImmutableSolidColorBrush(Color.Parse("#9CC2F5")), 2.2);
    private static readonly Pen HighlightedSameRegionPen = new(new ImmutableSolidColorBrush(Color.Parse("#9CC2F5")), 2.2);
    private static readonly Pen HighlightedCrossRegionPen = new(new ImmutableSolidColorBrush(Color.Parse("#C9AEC9")), 2.2, dashStyle: CrossRegionDash);
    private static readonly Pen HighlightedSearchConstellationPen = new(new ImmutableSolidColorBrush(Color.Parse("#E8B75E")), 2.4);

    private static readonly Pen RegionEmphasisDefaultPen = new(new ImmutableSolidColorBrush(Color.Parse("#86ADE0")), 1.8);
    private static readonly Pen RegionEmphasisSameConstellationPen = new(new ImmutableSolidColorBrush(Color.Parse("#86ADE0")), 1.8);
    private static readonly Pen RegionEmphasisSameRegionPen = new(new ImmutableSolidColorBrush(Color.Parse("#86ADE0")), 1.8);
    private static readonly Pen RegionEmphasisCrossRegionPen = new(new ImmutableSolidColorBrush(Color.Parse("#B79CBB")), 1.8, dashStyle: CrossRegionDash);

    // Character presence: an orange ring marks any system holding your characters, green marks
    // the active character's system (matches the map legend).
    private static readonly Pen CharacterPresenceRingPen = new(new ImmutableSolidColorBrush(Color.Parse("#FF9C35")), 3.5);
    private static readonly Pen ActiveCharacterRingPen = new(new ImmutableSolidColorBrush(Color.Parse("#5FFF91")), 3.5);

    private static readonly IBrush SelectedBrush = new ImmutableSolidColorBrush(Color.Parse("#E8B75E"));
    private static readonly IBrush HoveredBrush = new ImmutableSolidColorBrush(Color.Parse("#7CC8FF"));
    private static readonly IBrush RegionSelectedBrush = new ImmutableSolidColorBrush(Color.Parse("#6BC1B5"));
    private static readonly IBrush EditorMissingConnectionBrush = new ImmutableSolidColorBrush(Color.Parse("#FF6B6B"));
    private static readonly Pen MissingConnectionRingPen = new(
        new ImmutableSolidColorBrush(Color.Parse("#C567D6")),
        1.8,
        dashStyle: new DashStyle([1.2, 2.4], 0));
    private static readonly Pen JumpRangeInRangeRingPen = new(
        new ImmutableSolidColorBrush(Color.Parse("#6FD7F7")),
        1.9,
        dashStyle: new DashStyle([2.2, 2.6], 0));
    private static readonly Pen JumpRangeOriginRingPen = new(
        new ImmutableSolidColorBrush(Color.Parse("#ffffff")),
        2.5,
        dashStyle: new DashStyle([3.2, 2.0], 0));
    private static readonly Pen LyCoverageCoveredRingPen = new(
        new ImmutableSolidColorBrush(Color.Parse("#59D38C")),
        2.0,
        dashStyle: new DashStyle([2.0, 2.2], 0));
    private static readonly Pen LyCoverageUncoveredRingPen = new(
        new ImmutableSolidColorBrush(Color.Parse("#FF6A6A")),
        2.0,
        dashStyle: new DashStyle([1.6, 1.6], 0));
    private static readonly Pen JumpRoutePathPen = new(new ImmutableSolidColorBrush(Color.Parse("#63D3FF")), 2.2);
    private static readonly Pen JumpRouteStopRingPen = new(
        new ImmutableSolidColorBrush(Color.Parse("#63D3FF")),
        1.8,
        dashStyle: new DashStyle([2.0, 2.0], 0));
    private static readonly Pen JumpRouteSkippedRingPen = new(new ImmutableSolidColorBrush(Color.Parse("#FF6A6A")), 2.1);
    private static readonly Pen IntelRingPen = new(
        new ImmutableSolidColorBrush(Color.Parse("#FFB347")),
        2.2,
        dashStyle: new DashStyle([2.2, 1.8], 0));
    private static readonly Pen AnsiblexLinkPen = new(
        new ImmutableSolidColorBrush(Color.Parse("#22C55E")),
        2.2,
        dashStyle: new DashStyle([4.2, 2.8], 0));
    private static readonly Pen AnsiblexHighlightedLinkPen = new(
        new ImmutableSolidColorBrush(Color.Parse("#6EE7A0")),
        3.1,
        dashStyle: new DashStyle([4.2, 2.8], 0));
    private static readonly Pen[] AnsiblexZonePens = CreateAnsiblexZonePens(2.2, 0);
    private static readonly Pen[] AnsiblexZoneHighlightPens = CreateAnsiblexZonePens(3.1, 0.35);
    private static readonly Pen AnsiblexCapitalRingPen = new(
        new ImmutableSolidColorBrush(Color.Parse("#F4F7FF")),
        1.8,
        dashStyle: new DashStyle([2.0, 1.6], 0));
    private static readonly Color AnimatedSameConstellationColor = Color.Parse("#A9CBFF");
    private static readonly Color AnimatedSameRegionColor = Color.Parse("#A9CBFF");
    private static readonly Color AnimatedCrossRegionColor = Color.Parse("#CBB4CE");
    private static readonly Color AnimatedDefaultLinkColor = Color.Parse("#A9CBFF");
    private static readonly Color AnimatedAnsiblexColor = Color.Parse("#6EE7A0");
    private static readonly IBrush JumpRouteNumberFillBrush = new ImmutableSolidColorBrush(Color.Parse("#63D3FF"));
    private static readonly IBrush JumpRouteNumberTextBrush = new ImmutableSolidColorBrush(Color.Parse(MapBackgroundHex));
    private static readonly IBrush EditorCrossRegionConnectorBrush = new ImmutableSolidColorBrush(Color.Parse("#8E74D8"));
    private static readonly IBrush NodeHoleBrush = new ImmutableSolidColorBrush(Color.Parse(MapBackgroundHex));
    private static readonly IBrush NodeLabelBackgroundBrush = new ImmutableSolidColorBrush(Color.Parse("#B5000000"));
    // Faint chip behind a system name that sits centred on its system (reduced intel map,
    // 40–60% zoom): light enough to see the map through it, dark enough to keep the white text readable.
    private static readonly IBrush CenteredLabelBackgroundBrush = new ImmutableSolidColorBrush(Color.Parse("#66000000"));
    private static readonly IBrush TooltipBackgroundBrush = new ImmutableSolidColorBrush(Color.Parse("#1A2536"));
    private static readonly IBrush HoverOverlayBackgroundBrush = new ImmutableSolidColorBrush(Color.Parse("#E6101722"));
    private static readonly Pen NodeOutlinePen = new(new ImmutableSolidColorBrush(Color.Parse("#88000000")), 1.1);
    private static readonly IBrush VoronoiBorderBrush = new ImmutableSolidColorBrush(Color.Parse("#AA0C0C0E"));
    private static readonly Pen TooltipBorderPen = new(new ImmutableSolidColorBrush(Color.Parse("#3B5678")), 1);
    private static readonly Pen HoverOverlayBorderPen = new(new ImmutableSolidColorBrush(Color.Parse("#465365")), 1);
    private static readonly IBrush EmptyTextBrush = new ImmutableSolidColorBrush(Color.Parse("#9FB4D2"));
    private static readonly Lazy<Bitmap?> A0StarIcon = new(LoadA0StarIcon);
    private static readonly Lazy<Bitmap?> JoveObservatoryIcon = new(LoadJoveObservatoryIcon);
    private static readonly Lazy<Bitmap?> IceFieldIcon = new(LoadIceFieldIcon);
    private static readonly Lazy<Bitmap?> StormElectricCenterIcon = new(() => LoadIcon("storm_electric_center.png"));
    private static readonly Lazy<Bitmap?> StormElectricStrongIcon = new(() => LoadIcon("storm_electric_strong.png"));
    private static readonly Lazy<Bitmap?> StormElectricWeakIcon = new(() => LoadIcon("storm_electric_weak.png"));
    private static readonly Lazy<Bitmap?> StormGammaCenterIcon = new(() => LoadIcon("storm_gamma_center.png"));
    private static readonly Lazy<Bitmap?> StormGammaStrongIcon = new(() => LoadIcon("storm_gamma_strong.png"));
    private static readonly Lazy<Bitmap?> StormGammaWeakIcon = new(() => LoadIcon("storm_gamma_weak.png"));
    private static readonly Lazy<Bitmap?> StormExoticCenterIcon = new(() => LoadIcon("storm_exotic_center.png"));
    private static readonly Lazy<Bitmap?> StormExoticStrongIcon = new(() => LoadIcon("storm_exotic_strong.png"));
    private static readonly Lazy<Bitmap?> StormExoticWeakIcon = new(() => LoadIcon("storm_exotic_weak.png"));
    private static readonly Lazy<Bitmap?> StormPlasmaCenterIcon = new(() => LoadIcon("storm_plasma_center.png"));
    private static readonly Lazy<Bitmap?> StormPlasmaStrongIcon = new(() => LoadIcon("storm_plasma_strong.png"));
    private static readonly Lazy<Bitmap?> StormPlasmaWeakIcon = new(() => LoadIcon("storm_plasma_weak.png"));
    private static readonly Lazy<Bitmap?> StormUnknownIcon = new(() => LoadIcon("storm_unknown.png"));
    private static readonly Lazy<Bitmap?> WormholeIcon = new(() => LoadIcon("wormhole.png"));
    private static readonly Lazy<Bitmap?> IncursionIcon = new(() => LoadIcon("incursion.png"));
    private static readonly Lazy<Bitmap?> SystemJumpsIcon = new(() => LoadIcon("jumps.png"));
    private static readonly Lazy<Bitmap?> ShipKillsIcon = new(() => LoadIcon("kills.png"));
    private static readonly Lazy<Bitmap?> PodKillsIcon = new(() => LoadIcon("pod.png"));
    private static readonly Lazy<Bitmap?> NpcKillsIcon = new(() => LoadIcon("npc_kills.png"));
    private static readonly Lazy<Bitmap?> KillmailIcon = new(() => LoadIcon("killmail.png"));
    private static readonly Lazy<Bitmap?> JumpRangeInRangeIcon = new(() => LoadIcon("jumpRange_onRange.png"));
    private static readonly Lazy<Bitmap?> JumpRangeOutRangeIcon = new(() => LoadIcon("jumpRange_outRange.png"));
    public double NodePaletteBrightness { get; init; } = 1.0;

    private static readonly Dictionary<string, Lazy<Bitmap?>> SovUpgradeIcons = new(StringComparer.OrdinalIgnoreCase);

    public static readonly StyledProperty<MapGraph?> GraphProperty =
        AvaloniaProperty.Register<MapControl, MapGraph?>(nameof(Graph));

    public static readonly StyledProperty<long?> SelectedNodeIdProperty =
        AvaloniaProperty.Register<MapControl, long?>(nameof(SelectedNodeId));
    public static readonly StyledProperty<MapViewMode> ViewModeProperty =
        AvaloniaProperty.Register<MapControl, MapViewMode>(nameof(ViewMode), MapViewMode.Universe);
    public static readonly StyledProperty<bool> StretchToWindowProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(StretchToWindow), true);
    public static readonly StyledProperty<MapNodeColorMode> NodeColorModeProperty =
        AvaloniaProperty.Register<MapControl, MapNodeColorMode>(nameof(NodeColorMode), MapNodeColorMode.None);
    public static readonly StyledProperty<MapNodeColorMode> NodeBackgroundColorModeProperty =
        AvaloniaProperty.Register<MapControl, MapNodeColorMode>(nameof(NodeBackgroundColorMode), MapNodeColorMode.None);
    public static readonly StyledProperty<bool> ShowIndicatorRegionProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(ShowIndicatorRegion), false);
    public static readonly StyledProperty<bool> ShowIndicatorConstellationProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(ShowIndicatorConstellation), false);
    public static readonly StyledProperty<bool> ShowIndicatorSecurityStatusProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(ShowIndicatorSecurityStatus), false);
    public static readonly StyledProperty<bool> ShowIndicatorStarClassProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(ShowIndicatorStarClass), false);
    public static readonly StyledProperty<bool> ShowIndicatorA0StarIconProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(ShowIndicatorA0StarIcon), true);
    public static readonly StyledProperty<bool> ShowIndicatorJoveObservatoryIconProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(ShowIndicatorJoveObservatoryIcon), true);
    public static readonly StyledProperty<bool> ShowIndicatorIceBeltsIconProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(ShowIndicatorIceBeltsIcon), true);
    public static readonly StyledProperty<bool> ShowIndicatorPlanetsProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(ShowIndicatorPlanets), false);
    public static readonly StyledProperty<bool> ShowIndicatorStormIconProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(ShowIndicatorStormIcon), true);
    public static readonly StyledProperty<bool> ShowIndicatorWormholeIconProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(ShowIndicatorWormholeIcon), true);
    public static readonly StyledProperty<bool> ShowIndicatorSovUpgradeIconProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(ShowIndicatorSovUpgradeIcon), true);
    public static readonly StyledProperty<bool> ShowIndicatorIncursionIconProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(ShowIndicatorIncursionIcon), true);
    public static readonly StyledProperty<bool> ShowIndicatorPharoluxCynoBeaconProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(ShowIndicatorPharoluxCynoBeacon), true);
    public static readonly StyledProperty<bool> ShowIndicatorSystemJumpsProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(ShowIndicatorSystemJumps), true);
    public static readonly StyledProperty<bool> ShowIndicatorShipKillsProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(ShowIndicatorShipKills), true);
    public static readonly StyledProperty<bool> ShowIndicatorPodKillsProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(ShowIndicatorPodKills), true);
    public static readonly StyledProperty<bool> ShowIndicatorNpcKillsProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(ShowIndicatorNpcKills), true);
    public static readonly StyledProperty<bool> ShowIndicatorCharacterPresenceProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(ShowIndicatorCharacterPresence), true);
    public static readonly StyledProperty<bool> ShowIndicatorJumpRangeLyProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(ShowIndicatorJumpRangeLy), true);
    public static readonly StyledProperty<bool> EnableLinkAnimationsProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(EnableLinkAnimations), true);
    public static readonly StyledProperty<bool> EnableIntelRingAnimationsProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(EnableIntelRingAnimations), true);
    public static readonly StyledProperty<bool> SectionedIntelRingsProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(SectionedIntelRings));
    public static readonly StyledProperty<bool> SuspendAnimationsProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(SuspendAnimations));
    public static readonly StyledProperty<bool> ShowAnsiblexNetworkProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(ShowAnsiblexNetwork), true);
    public static readonly StyledProperty<bool> ShowAnsiblexCapitalRingProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(ShowAnsiblexCapitalRing), true);
    public static readonly StyledProperty<bool> ShowAnsiblexCapitalHoverLineProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(ShowAnsiblexCapitalHoverLine), true);
    public static readonly StyledProperty<int> AnsiblexLinkOpacityPercentProperty =
        AvaloniaProperty.Register<MapControl, int>(nameof(AnsiblexLinkOpacityPercent), 70);
    public static readonly StyledProperty<IEnumerable<MapLink>?> AnsiblexLinksProperty =
        AvaloniaProperty.Register<MapControl, IEnumerable<MapLink>?>(nameof(AnsiblexLinks));
    public static readonly StyledProperty<IReadOnlyDictionary<long, AnsiblexSystemZone>?> AnsiblexZonesByNodeIdProperty =
        AvaloniaProperty.Register<MapControl, IReadOnlyDictionary<long, AnsiblexSystemZone>?>(nameof(AnsiblexZonesByNodeId));
    public static readonly StyledProperty<long?> AnsiblexCapitalSystemIdProperty =
        AvaloniaProperty.Register<MapControl, long?>(nameof(AnsiblexCapitalSystemId));
    public static readonly StyledProperty<string?> AnsiblexCapitalNameProperty =
        AvaloniaProperty.Register<MapControl, string?>(nameof(AnsiblexCapitalName));
    public static readonly StyledProperty<string?> AnsiblexShipClassNameProperty =
        AvaloniaProperty.Register<MapControl, string?>(nameof(AnsiblexShipClassName));
    public static readonly StyledProperty<double> AnsiblexShipBaseCostTjProperty =
        AvaloniaProperty.Register<MapControl, double>(nameof(AnsiblexShipBaseCostTj), 13);
    public static readonly StyledProperty<bool> ShowIndicatorAnsiblexZoneProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(ShowIndicatorAnsiblexZone), true);
    public static readonly StyledProperty<IEnumerable<string>?> IndicatorSovUpgradeFilterKeysProperty =
        AvaloniaProperty.Register<MapControl, IEnumerable<string>?>(nameof(IndicatorSovUpgradeFilterKeys));
    public static readonly StyledProperty<IEnumerable<int>?> IndicatorPlanetFilterTypeIdsProperty =
        AvaloniaProperty.Register<MapControl, IEnumerable<int>?>(nameof(IndicatorPlanetFilterTypeIds));
    public static readonly StyledProperty<bool> InfoBoxShowRegionProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(InfoBoxShowRegion), true);
    public static readonly StyledProperty<bool> InfoBoxShowConstellationProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(InfoBoxShowConstellation), true);
    public static readonly StyledProperty<bool> InfoBoxShowSecurityStatusProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(InfoBoxShowSecurityStatus), true);
    public static readonly StyledProperty<bool> InfoBoxShowStarClassProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(InfoBoxShowStarClass), false);
    public static readonly StyledProperty<bool> InfoBoxShowA0StarIconProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(InfoBoxShowA0StarIcon), true);
    public static readonly StyledProperty<bool> InfoBoxShowJoveObservatoryIconProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(InfoBoxShowJoveObservatoryIcon), true);
    public static readonly StyledProperty<bool> InfoBoxShowIceBeltsIconProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(InfoBoxShowIceBeltsIcon), true);
    public static readonly StyledProperty<bool> InfoBoxShowPlanetsProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(InfoBoxShowPlanets), false);
    public static readonly StyledProperty<bool> InfoBoxShowStormIconProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(InfoBoxShowStormIcon), true);
    public static readonly StyledProperty<bool> InfoBoxShowWormholeIconProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(InfoBoxShowWormholeIcon), true);
    public static readonly StyledProperty<bool> InfoBoxShowSovUpgradeIconProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(InfoBoxShowSovUpgradeIcon), true);
    public static readonly StyledProperty<bool> InfoBoxShowIncursionIconProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(InfoBoxShowIncursionIcon), true);
    public static readonly StyledProperty<bool> InfoBoxShowPharoluxCynoBeaconProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(InfoBoxShowPharoluxCynoBeacon), true);
    public static readonly StyledProperty<bool> InfoBoxShowSystemJumpsProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(InfoBoxShowSystemJumps), true);
    public static readonly StyledProperty<bool> InfoBoxShowShipKillsProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(InfoBoxShowShipKills), true);
    public static readonly StyledProperty<bool> InfoBoxShowPodKillsProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(InfoBoxShowPodKills), true);
    public static readonly StyledProperty<bool> InfoBoxShowNpcKillsProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(InfoBoxShowNpcKills), true);
    public static readonly StyledProperty<bool> InfoBoxShowJumpRangeLyProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(InfoBoxShowJumpRangeLy), true);
    public static readonly StyledProperty<bool> InfoBoxShowAnsiblexZoneProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(InfoBoxShowAnsiblexZone), true);
    public static readonly StyledProperty<IEnumerable<string>?> OverlaySovUpgradeFilterKeysProperty =
        AvaloniaProperty.Register<MapControl, IEnumerable<string>?>(nameof(OverlaySovUpgradeFilterKeys));
    public static readonly StyledProperty<IEnumerable<int>?> OverlayPlanetFilterTypeIdsProperty =
        AvaloniaProperty.Register<MapControl, IEnumerable<int>?>(nameof(OverlayPlanetFilterTypeIds));
    public static readonly StyledProperty<bool> AlwaysShowHubWormholesProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(AlwaysShowHubWormholes), false);
    public static readonly StyledProperty<bool> AlwaysShowIncursionsProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(AlwaysShowIncursions), false);
    public static readonly StyledProperty<bool> AlwaysShowPharoluxCynoBeaconsProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(AlwaysShowPharoluxCynoBeacons), false);
    public static readonly StyledProperty<bool> ShowNpcStationShapesProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(ShowNpcStationShapes), true);
    public static readonly StyledProperty<bool> ShowUserSystemMarksProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(ShowUserSystemMarks), true);
    public static readonly StyledProperty<IReadOnlyDictionary<long, UserSystemMarkDisplay>?> UserSystemMarksByNodeIdProperty =
        AvaloniaProperty.Register<MapControl, IReadOnlyDictionary<long, UserSystemMarkDisplay>?>(nameof(UserSystemMarksByNodeId));
    public static readonly StyledProperty<HubWormholeMarkerMode> HubWormholeMarkerModeProperty =
        AvaloniaProperty.Register<MapControl, HubWormholeMarkerMode>(nameof(HubWormholeMarkerMode), HubWormholeMarkerMode.Badge);
    public static readonly StyledProperty<bool> ShowEditorGridProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(ShowEditorGrid), false);
    public static readonly StyledProperty<bool> ShowEditorRegionLabelProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(ShowEditorRegionLabel), true);
    public static readonly StyledProperty<double> EditorGridStepProperty =
        AvaloniaProperty.Register<MapControl, double>(nameof(EditorGridStep), 0.01);
    public static readonly StyledProperty<double> MinZoomProperty =
        AvaloniaProperty.Register<MapControl, double>(nameof(MinZoom), 0.4);
    public static readonly StyledProperty<double> MaxZoomOverrideProperty =
        AvaloniaProperty.Register<MapControl, double>(nameof(MaxZoomOverride), 0.0);
    public static readonly StyledProperty<bool> AllowFitBeyondMinZoomProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(AllowFitBeyondMinZoom), false);
    public static readonly StyledProperty<bool> UseBuiltInSelectionProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(UseBuiltInSelection), true);
    public static readonly StyledProperty<IEnumerable<long>?> AdditionalSelectedNodeIdsProperty =
        AvaloniaProperty.Register<MapControl, IEnumerable<long>?>(nameof(AdditionalSelectedNodeIds));
    public static readonly StyledProperty<IEnumerable<long>?> MissingConnectionNodeIdsProperty =
        AvaloniaProperty.Register<MapControl, IEnumerable<long>?>(nameof(MissingConnectionNodeIds));
    public static readonly StyledProperty<bool> ShowMissingConnectionMarkersProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(ShowMissingConnectionMarkers), true);
    public static readonly StyledProperty<IEnumerable<long>?> CrossRegionConnectorNodeIdsProperty =
        AvaloniaProperty.Register<MapControl, IEnumerable<long>?>(nameof(CrossRegionConnectorNodeIds));
    public static readonly StyledProperty<IEnumerable<long>?> JumpRangeOriginNodeIdsProperty =
        AvaloniaProperty.Register<MapControl, IEnumerable<long>?>(nameof(JumpRangeOriginNodeIds));
    public static readonly StyledProperty<IEnumerable<long>?> JumpRangeInRangeNodeIdsProperty =
        AvaloniaProperty.Register<MapControl, IEnumerable<long>?>(nameof(JumpRangeInRangeNodeIds));
    public static readonly StyledProperty<IReadOnlyList<JumpRangeOriginDisplay>?> JumpRangeOriginsDisplayProperty =
        AvaloniaProperty.Register<MapControl, IReadOnlyList<JumpRangeOriginDisplay>?>(nameof(JumpRangeOriginsDisplay));
    public static readonly StyledProperty<IReadOnlyDictionary<long, IReadOnlyList<long>>?> JumpRangeMembershipByNodeIdProperty =
        AvaloniaProperty.Register<MapControl, IReadOnlyDictionary<long, IReadOnlyList<long>>?>(nameof(JumpRangeMembershipByNodeId));
    public static readonly StyledProperty<IReadOnlyDictionary<long, IReadOnlyList<JumpRangeDistanceDisplay>>?> JumpRangeDistancesByNodeIdProperty =
        AvaloniaProperty.Register<MapControl, IReadOnlyDictionary<long, IReadOnlyList<JumpRangeDistanceDisplay>>?>(nameof(JumpRangeDistancesByNodeId));
    public static readonly StyledProperty<IEnumerable<long>?> LyCoverageCoveredNodeIdsProperty =
        AvaloniaProperty.Register<MapControl, IEnumerable<long>?>(nameof(LyCoverageCoveredNodeIds));
    public static readonly StyledProperty<IEnumerable<long>?> LyCoverageUncoveredNodeIdsProperty =
        AvaloniaProperty.Register<MapControl, IEnumerable<long>?>(nameof(LyCoverageUncoveredNodeIds));
    public static readonly StyledProperty<IEnumerable<long>?> JumpRouteNodeIdsProperty =
        AvaloniaProperty.Register<MapControl, IEnumerable<long>?>(nameof(JumpRouteNodeIds));
    public static readonly StyledProperty<IEnumerable<long>?> JumpRouteSkippedNodeIdsProperty =
        AvaloniaProperty.Register<MapControl, IEnumerable<long>?>(nameof(JumpRouteSkippedNodeIds));
    public static readonly StyledProperty<IReadOnlyDictionary<long, int>?> CharacterPresenceCountsByNodeIdProperty =
        AvaloniaProperty.Register<MapControl, IReadOnlyDictionary<long, int>?>(nameof(CharacterPresenceCountsByNodeId));
    public static readonly StyledProperty<IReadOnlyDictionary<long, IReadOnlyList<string>>?> CharacterPresenceNamesByNodeIdProperty =
        AvaloniaProperty.Register<MapControl, IReadOnlyDictionary<long, IReadOnlyList<string>>?>(nameof(CharacterPresenceNamesByNodeId));
    public static readonly StyledProperty<IReadOnlyDictionary<long, IReadOnlyList<int>>?> CharacterPresenceCharacterIdsByNodeIdProperty =
        AvaloniaProperty.Register<MapControl, IReadOnlyDictionary<long, IReadOnlyList<int>>?>(nameof(CharacterPresenceCharacterIdsByNodeId));
    public static readonly StyledProperty<IReadOnlyDictionary<long, DateTime>?> CharacterPresenceLastUpdatedUtcByNodeIdProperty =
        AvaloniaProperty.Register<MapControl, IReadOnlyDictionary<long, DateTime>?>(nameof(CharacterPresenceLastUpdatedUtcByNodeId));
    public static readonly StyledProperty<long?> ActiveCharacterNodeIdProperty =
        AvaloniaProperty.Register<MapControl, long?>(nameof(ActiveCharacterNodeId));
    public static readonly StyledProperty<IReadOnlySet<int>?> DimmedRegionIdsProperty =
        AvaloniaProperty.Register<MapControl, IReadOnlySet<int>?>(nameof(DimmedRegionIds));
    public static readonly StyledProperty<IReadOnlyDictionary<long, IReadOnlyList<string>>?> IntelIconKeysByNodeIdProperty =
        AvaloniaProperty.Register<MapControl, IReadOnlyDictionary<long, IReadOnlyList<string>>?>(nameof(IntelIconKeysByNodeId));
    public static readonly StyledProperty<IReadOnlyDictionary<long, IReadOnlyList<IntelMapHoverReport>>?> IntelRecentReportsByNodeIdProperty =
        AvaloniaProperty.Register<MapControl, IReadOnlyDictionary<long, IReadOnlyList<IntelMapHoverReport>>?>(nameof(IntelRecentReportsByNodeId));
    public static readonly StyledProperty<IReadOnlyDictionary<long, IReadOnlyList<IntelMapHoverKillmail>>?> ZkillRecentReportsByNodeIdProperty =
        AvaloniaProperty.Register<MapControl, IReadOnlyDictionary<long, IReadOnlyList<IntelMapHoverKillmail>>?>(nameof(ZkillRecentReportsByNodeId));
    public static readonly StyledProperty<IReadOnlyDictionary<long, int>?> ZkillHourCountsByNodeIdProperty =
        AvaloniaProperty.Register<MapControl, IReadOnlyDictionary<long, int>?>(nameof(ZkillHourCountsByNodeId));
    /// <summary>Per-system sovereignty holder (public ESI), shown as the hover card's heading chip. Null hides it.</summary>
    public static readonly StyledProperty<IReadOnlyDictionary<long, SovOwnerInfo>?> SovOwnersByNodeIdProperty =
        AvaloniaProperty.Register<MapControl, IReadOnlyDictionary<long, SovOwnerInfo>?>(nameof(SovOwnersByNodeId));
    public static readonly StyledProperty<IReadOnlyDictionary<long, int>?> IntelHostileScoresByNodeIdProperty =
        AvaloniaProperty.Register<MapControl, IReadOnlyDictionary<long, int>?>(nameof(IntelHostileScoresByNodeId));
    public static readonly StyledProperty<HostileColorSettings> HostileColorSettingsProperty =
        AvaloniaProperty.Register<MapControl, HostileColorSettings>(nameof(HostileColorSettings), new HostileColorSettings());
    public static readonly StyledProperty<bool> ShowInfoBoxCharacterPresenceProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(ShowInfoBoxCharacterPresence), true);
    public static readonly StyledProperty<int> CharacterPresenceHoverMaxNamesProperty =
        AvaloniaProperty.Register<MapControl, int>(nameof(CharacterPresenceHoverMaxNames), 6);

    private Point? _lastPanPoint;
    private Point? _leftPressPoint;
    private bool _pendingClearSelectionOnLeftRelease;
    private bool _leftDragPanned;
    private Point _panOffset = new(0, 0);
    private double _zoom = 1.0;
    private Point _lastPointerPosition;
    private long? _hoveredNodeId;
    public long? HoveredNodeId => _hoveredNodeId;
    private int? _hoveredRegionId;
    private int? _selectedRegionId;
    private long? _searchHighlightedNodeId;
    private int? _searchHighlightedConstellationId;
    private int? _searchHighlightedRegionId;
    private MapGraph? _lastGraphForCaches;
    private readonly Dictionary<string, FormattedText> _nodeLabelCache = [];
    private readonly Dictionary<int, FormattedText> _regionLabelCache = [];
    private readonly Dictionary<string, FormattedText> _nodeSecondaryLabelCache = [];
    private readonly Dictionary<long, IReadOnlyList<(double X, double Y)>> _voronoiWorldPolygonsByNodeId = [];
    private MapGraph? _lastGraphForVoronoi;
    private Task<Dictionary<long, IReadOnlyList<(double X, double Y)>>>? _voronoiBuildTask;
    private CancellationTokenSource? _voronoiBuildCts;
    private string? _voronoiBuildKey;
    private string? _lastVoronoiCacheKey;
    private readonly Dictionary<long, MapNode> _nodeById = [];
    private readonly Dictionary<long, int> _nodeIndexById = [];
    private readonly Dictionary<long, StreamGeometry> _voronoiWorldGeometriesByNodeId = [];
    private readonly Dictionary<uint, IBrush> _brushCache = [];
    private MapGraph? _activityRangeGraph;
    private int _activityRangeNodeCount;
    private readonly Dictionary<MapNodeColorMode, (int Min, int Max)> _activityRangesByMode = [];
    private HashSet<long>? _ansiblexBadgeNodeIds;
    private IEnumerable<MapLink>? _ansiblexBadgeSource;
    private long? _ansiblexBadgeCapitalId;
    private Dictionary<long, int> _indicatorExplorationOverlapByNodeId = [];
    private HashSet<long> _indicatorExplorationSourceNodeIds = [];
    private Dictionary<long, int> _overlayExplorationOverlapByNodeId = [];
    private HashSet<long> _overlayExplorationSourceNodeIds = [];
    private Dictionary<long, int> _jumpRangeOverlapByNodeId = [];
    private HashSet<long> _jumpRangeOriginNodeIds = [];
    private Dictionary<long, Color> _jumpRangeOriginColorByNodeId = [];
    private static readonly HttpClient CharacterPortraitHttpClient = new();
    private static readonly ConcurrentDictionary<int, Bitmap?> CharacterPortraitCache = new();
    private static readonly ConcurrentDictionary<int, byte> CharacterPortraitLoading = new();
    private static readonly ConcurrentDictionary<int, DateTime> CharacterPortraitRetryAfterUtc = new();
    private static readonly ConcurrentDictionary<int, Bitmap?> ShipTypeIconCache = new();
    private static readonly ConcurrentDictionary<int, byte> ShipTypeIconLoading = new();
    private static readonly ConcurrentDictionary<int, DateTime> ShipTypeIconRetryAfterUtc = new();
    private static readonly string PlanetTypeIconCacheDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HISA",
        "IntelImageCache",
        "planets");
    private static readonly ConcurrentDictionary<int, Bitmap?> PlanetTypeIconCache = new();
    private static readonly ConcurrentDictionary<int, byte> PlanetTypeIconLoading = new();
    private static readonly ConcurrentDictionary<int, DateTime> PlanetTypeIconRetryAfterUtc = new();
    private static readonly ConcurrentDictionary<string, Bitmap?> OrganizationLogoCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, byte> OrganizationLogoLoading = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, DateTime> OrganizationLogoRetryAfterUtc = new(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan CharacterPortraitRetryDelay = TimeSpan.FromMinutes(2);
    private readonly List<(Rect Bounds, string Url, long NodeId)> _intelOverlayLinks = [];
    private readonly List<(Rect Bounds, MapSovUpgradeHit Hit)> _sovUpgradeIconHitTargets = [];
    private MapSovUpgradeHit? _hoveredSovUpgrade;
    private readonly List<(Rect Bounds, IReadOnlyList<UserSystemMarkDisplay> Marks, Point Anchor)> _systemMarkClusterHits = [];
    private int _hoveredSystemMarkClusterIndex = -1;
    private Point[] _screenPositions = [];
    private Point _screenCameraPan;
    private double _screenCameraZoom = double.NaN;
    private Size _screenCameraViewport;
    private double _graphMinX;
    private double _graphMaxX;
    private double _graphMinY;
    private double _graphMaxY;
    private double _typicalLinkSpacing;
    private const double BasePadding = 0.0;
    private const double FitPadding = 40.0;
    private const double EditorFitPadding = 60.0;
    private const double EditorFitPaddingWide = 40.0;
    private readonly DispatcherTimer _linkAnimationTimer;
    private readonly DispatcherTimer _universeIdleBakeTimer;
    private bool _isAttachedToVisualTree;
    private TopLevel? _animationTopLevel;
    private double _linkAnimationPhase;
    private bool _staticLayerDirty = true;
    private RenderTargetBitmap? _staticLayer;
    private bool _universeOverlayDirty = true;
    private RenderTargetBitmap? _universeOverlayLayer;
    private bool _universeOverlayOnly;
    private double _bakedZoom = double.NaN;
    private Size _bakedViewport;
    private double _bakedScaling = double.NaN;
    private readonly Dictionary<(int X, int Y), UniverseMapTile> _universeTiles = [];
    private long _universeTileUse;
    private long _universeSceneRevision;
    private long _universeTileBuildCount;
    private long _universeBaseFallbackCount;
    private bool _universeTileBuildFailed;
    internal int UniverseCachedTileCount => _universeTiles.Count;
    internal long UniverseSceneRevision => _universeSceneRevision;
    internal long UniverseTileBuildCount => _universeTileBuildCount;
    internal long UniverseBaseFallbackCount => _universeBaseFallbackCount;
    internal long UniverseCachedBitmapBytes => _universeTiles.Values.Sum(tile => tile.Bitmap is null
        ? 0
        : (long)tile.Bitmap.PixelSize.Width * tile.Bitmap.PixelSize.Height * 4);
    internal double UniverseBakedZoom => _bakedZoom;
    internal bool UniverseBakeTimerActive => _universeIdleBakeTimer.IsEnabled;
    internal double? UniverseRenderScalingOverride { get; set; }
    private DateTime _universeBakeNotBefore = DateTime.MinValue;
    private DateTime _universeWheelIdleUntil = DateTime.MinValue;
    private MapGraph? _universeSpatialGraph;
    private STRtree<int>? _universeNodeIndex;
    private STRtree<int>? _universeLinkIndex;
    private STRtree<long>? _universeVoronoiIndex;
    private int _universeIndexedPolygonCount = -1;
    private MapGraph? _regionCentroidGraph;
    private List<UniverseRegionCentroid> _regionCentroids = [];
    private readonly List<(StreamGeometry Geometry, Pen Pen)> _highlightLinkBatches = [];
    private long? _highlightBuiltSelected;
    private MapGraph? _highlightBuiltGraph;
    private long? _highlightBuiltHovered;
    private long? _highlightBuiltSearchNode;
    private int? _highlightBuiltSearchConstellation;
    private int? _highlightBuiltSearchRegion;
    private int? _highlightBuiltActiveRegion;
    private IEnumerable<long>? _highlightBuiltAdditional;
    private readonly MapOverlapCache _indicatorOverlapCache = new();
    private readonly MapOverlapCache _overlayOverlapCache = new();
    private readonly MapPenCache _penCache = new();
    private readonly ScreenPointGrid _hitTestGrid = new();
    private readonly List<int> _visibleVoronoiNodeIndexes = [];
    private readonly HashSet<long> _additionalSelectedSet = [];
    private readonly HashSet<long> _missingConnectionSet = [];
    private readonly HashSet<long> _lyCoveredSet = [];
    private readonly HashSet<long> _lyUncoveredSet = [];
    private readonly HashSet<long> _crossRegionConnectorSet = [];
    private readonly HashSet<long> _jumpRouteSkippedSet = [];
    private readonly List<long> _jumpRouteOrderedIds = [];
    private readonly Dictionary<long, int> _jumpRouteOrderByNodeId = [];
    private readonly Dictionary<long, Color> _jumpRouteColorByNodeId = [];
    private readonly List<(int FromIndex, int ToIndex, Color Color)> _jumpRouteLegs = [];
    private IEnumerable<long>? _cachedJumpRouteNodeIds;
    private IEnumerable<long>? _cachedJumpRouteSkippedNodeIds;
    private IEnumerable<long>? _cachedJumpRangeInRangeNodeIds;
    private IEnumerable<long>? _cachedJumpRangeOriginNodeIds;
    private IReadOnlyList<JumpRangeOriginDisplay>? _cachedJumpRangeOriginsDisplay;

    private const double DenseSpacingLow = 0.02;
    private const double DenseSpacingHigh = 0.07;
    private const double RegionLabelSpacingPxSparse = 48.0;
    private const double RegionLabelSpacingPxDense = 52.0;
    private const double RegionMaxZoomSparse = 6.0;
    private const double RegionMaxZoomDense = 14.0;
    public event EventHandler<int>? UniverseRegionNodeDoubleClicked;

    public MapGraph? Graph
    {
        get => GetValue(GraphProperty);
        set => SetValue(GraphProperty, value);
    }

    public long? SelectedNodeId
    {
        get => GetValue(SelectedNodeIdProperty);
        set => SetValue(SelectedNodeIdProperty, value);
    }

    public MapViewMode ViewMode
    {
        get => GetValue(ViewModeProperty);
        set => SetValue(ViewModeProperty, value);
    }

    public bool StretchToWindow
    {
        get => GetValue(StretchToWindowProperty);
        set => SetValue(StretchToWindowProperty, value);
    }

    public MapNodeColorMode NodeColorMode
    {
        get => GetValue(NodeColorModeProperty);
        set => SetValue(NodeColorModeProperty, value);
    }

    public MapNodeColorMode NodeBackgroundColorMode
    {
        get => GetValue(NodeBackgroundColorModeProperty);
        set => SetValue(NodeBackgroundColorModeProperty, value);
    }

    public bool ShowIndicatorRegion
    {
        get => GetValue(ShowIndicatorRegionProperty);
        set => SetValue(ShowIndicatorRegionProperty, value);
    }

    public bool ShowIndicatorConstellation
    {
        get => GetValue(ShowIndicatorConstellationProperty);
        set => SetValue(ShowIndicatorConstellationProperty, value);
    }

    public bool ShowIndicatorSecurityStatus
    {
        get => GetValue(ShowIndicatorSecurityStatusProperty);
        set => SetValue(ShowIndicatorSecurityStatusProperty, value);
    }

    public bool ShowIndicatorStarClass
    {
        get => GetValue(ShowIndicatorStarClassProperty);
        set => SetValue(ShowIndicatorStarClassProperty, value);
    }

    public bool ShowIndicatorA0StarIcon
    {
        get => GetValue(ShowIndicatorA0StarIconProperty);
        set => SetValue(ShowIndicatorA0StarIconProperty, value);
    }

    public bool ShowIndicatorJoveObservatoryIcon
    {
        get => GetValue(ShowIndicatorJoveObservatoryIconProperty);
        set => SetValue(ShowIndicatorJoveObservatoryIconProperty, value);
    }

    public bool ShowIndicatorIceBeltsIcon
    {
        get => GetValue(ShowIndicatorIceBeltsIconProperty);
        set => SetValue(ShowIndicatorIceBeltsIconProperty, value);
    }

    public bool ShowIndicatorPlanets
    {
        get => GetValue(ShowIndicatorPlanetsProperty);
        set => SetValue(ShowIndicatorPlanetsProperty, value);
    }

    public bool ShowIndicatorStormIcon
    {
        get => GetValue(ShowIndicatorStormIconProperty);
        set => SetValue(ShowIndicatorStormIconProperty, value);
    }

    public bool ShowIndicatorWormholeIcon
    {
        get => GetValue(ShowIndicatorWormholeIconProperty);
        set => SetValue(ShowIndicatorWormholeIconProperty, value);
    }

    public bool ShowIndicatorSovUpgradeIcon
    {
        get => GetValue(ShowIndicatorSovUpgradeIconProperty);
        set => SetValue(ShowIndicatorSovUpgradeIconProperty, value);
    }

    public bool ShowIndicatorIncursionIcon
    {
        get => GetValue(ShowIndicatorIncursionIconProperty);
        set => SetValue(ShowIndicatorIncursionIconProperty, value);
    }

    public bool ShowIndicatorPharoluxCynoBeacon
    {
        get => GetValue(ShowIndicatorPharoluxCynoBeaconProperty);
        set => SetValue(ShowIndicatorPharoluxCynoBeaconProperty, value);
    }
    public bool ShowIndicatorSystemJumps
    {
        get => GetValue(ShowIndicatorSystemJumpsProperty);
        set => SetValue(ShowIndicatorSystemJumpsProperty, value);
    }
    public bool ShowIndicatorShipKills
    {
        get => GetValue(ShowIndicatorShipKillsProperty);
        set => SetValue(ShowIndicatorShipKillsProperty, value);
    }
    public bool ShowIndicatorPodKills
    {
        get => GetValue(ShowIndicatorPodKillsProperty);
        set => SetValue(ShowIndicatorPodKillsProperty, value);
    }
    public bool ShowIndicatorNpcKills
    {
        get => GetValue(ShowIndicatorNpcKillsProperty);
        set => SetValue(ShowIndicatorNpcKillsProperty, value);
    }

    public bool ShowIndicatorCharacterPresence
    {
        get => GetValue(ShowIndicatorCharacterPresenceProperty);
        set => SetValue(ShowIndicatorCharacterPresenceProperty, value);
    }

    public bool ShowIndicatorJumpRangeLy
    {
        get => GetValue(ShowIndicatorJumpRangeLyProperty);
        set => SetValue(ShowIndicatorJumpRangeLyProperty, value);
    }

    public bool EnableLinkAnimations
    {
        get => GetValue(EnableLinkAnimationsProperty);
        set => SetValue(EnableLinkAnimationsProperty, value);
    }

    public bool EnableIntelRingAnimations
    {
        get => GetValue(EnableIntelRingAnimationsProperty);
        set => SetValue(EnableIntelRingAnimationsProperty, value);
    }

    /// <summary>Draw intel/kill rings as one tight sectioned band around the dot (the second ring style)
    /// instead of the classic halos. Off by default: the classic halos stay the shipped look.</summary>
    public bool SectionedIntelRings
    {
        get => GetValue(SectionedIntelRingsProperty);
        set => SetValue(SectionedIntelRingsProperty, value);
    }

    public bool SuspendAnimations
    {
        get => GetValue(SuspendAnimationsProperty);
        set => SetValue(SuspendAnimationsProperty, value);
    }

    public bool ShowAnsiblexNetwork
    {
        get => GetValue(ShowAnsiblexNetworkProperty);
        set => SetValue(ShowAnsiblexNetworkProperty, value);
    }

    public bool ShowAnsiblexCapitalRing
    {
        get => GetValue(ShowAnsiblexCapitalRingProperty);
        set => SetValue(ShowAnsiblexCapitalRingProperty, value);
    }

    public bool ShowAnsiblexCapitalHoverLine
    {
        get => GetValue(ShowAnsiblexCapitalHoverLineProperty);
        set => SetValue(ShowAnsiblexCapitalHoverLineProperty, value);
    }

    public int AnsiblexLinkOpacityPercent
    {
        get => GetValue(AnsiblexLinkOpacityPercentProperty);
        set => SetValue(AnsiblexLinkOpacityPercentProperty, value);
    }

    public IEnumerable<MapLink>? AnsiblexLinks
    {
        get => GetValue(AnsiblexLinksProperty);
        set => SetValue(AnsiblexLinksProperty, value);
    }

    public IReadOnlyDictionary<long, AnsiblexSystemZone>? AnsiblexZonesByNodeId
    {
        get => GetValue(AnsiblexZonesByNodeIdProperty);
        set => SetValue(AnsiblexZonesByNodeIdProperty, value);
    }

    public long? AnsiblexCapitalSystemId
    {
        get => GetValue(AnsiblexCapitalSystemIdProperty);
        set => SetValue(AnsiblexCapitalSystemIdProperty, value);
    }

    public string? AnsiblexCapitalName
    {
        get => GetValue(AnsiblexCapitalNameProperty);
        set => SetValue(AnsiblexCapitalNameProperty, value);
    }

    public string? AnsiblexShipClassName
    {
        get => GetValue(AnsiblexShipClassNameProperty);
        set => SetValue(AnsiblexShipClassNameProperty, value);
    }

    public double AnsiblexShipBaseCostTj
    {
        get => GetValue(AnsiblexShipBaseCostTjProperty);
        set => SetValue(AnsiblexShipBaseCostTjProperty, value);
    }

    public bool ShowIndicatorAnsiblexZone
    {
        get => GetValue(ShowIndicatorAnsiblexZoneProperty);
        set => SetValue(ShowIndicatorAnsiblexZoneProperty, value);
    }

    public IEnumerable<string>? IndicatorSovUpgradeFilterKeys
    {
        get => GetValue(IndicatorSovUpgradeFilterKeysProperty);
        set => SetValue(IndicatorSovUpgradeFilterKeysProperty, value);
    }

    public IEnumerable<int>? IndicatorPlanetFilterTypeIds
    {
        get => GetValue(IndicatorPlanetFilterTypeIdsProperty);
        set => SetValue(IndicatorPlanetFilterTypeIdsProperty, value);
    }

    public bool InfoBoxShowRegion
    {
        get => GetValue(InfoBoxShowRegionProperty);
        set => SetValue(InfoBoxShowRegionProperty, value);
    }

    public bool InfoBoxShowConstellation
    {
        get => GetValue(InfoBoxShowConstellationProperty);
        set => SetValue(InfoBoxShowConstellationProperty, value);
    }

    public bool InfoBoxShowSecurityStatus
    {
        get => GetValue(InfoBoxShowSecurityStatusProperty);
        set => SetValue(InfoBoxShowSecurityStatusProperty, value);
    }

    public bool InfoBoxShowStarClass
    {
        get => GetValue(InfoBoxShowStarClassProperty);
        set => SetValue(InfoBoxShowStarClassProperty, value);
    }

    public bool InfoBoxShowA0StarIcon
    {
        get => GetValue(InfoBoxShowA0StarIconProperty);
        set => SetValue(InfoBoxShowA0StarIconProperty, value);
    }

    public bool InfoBoxShowJoveObservatoryIcon
    {
        get => GetValue(InfoBoxShowJoveObservatoryIconProperty);
        set => SetValue(InfoBoxShowJoveObservatoryIconProperty, value);
    }

    public bool InfoBoxShowIceBeltsIcon
    {
        get => GetValue(InfoBoxShowIceBeltsIconProperty);
        set => SetValue(InfoBoxShowIceBeltsIconProperty, value);
    }

    public bool InfoBoxShowPlanets
    {
        get => GetValue(InfoBoxShowPlanetsProperty);
        set => SetValue(InfoBoxShowPlanetsProperty, value);
    }

    public bool InfoBoxShowStormIcon
    {
        get => GetValue(InfoBoxShowStormIconProperty);
        set => SetValue(InfoBoxShowStormIconProperty, value);
    }

    public bool InfoBoxShowWormholeIcon
    {
        get => GetValue(InfoBoxShowWormholeIconProperty);
        set => SetValue(InfoBoxShowWormholeIconProperty, value);
    }

    public bool InfoBoxShowSovUpgradeIcon
    {
        get => GetValue(InfoBoxShowSovUpgradeIconProperty);
        set => SetValue(InfoBoxShowSovUpgradeIconProperty, value);
    }

    public bool InfoBoxShowIncursionIcon
    {
        get => GetValue(InfoBoxShowIncursionIconProperty);
        set => SetValue(InfoBoxShowIncursionIconProperty, value);
    }

    public bool InfoBoxShowPharoluxCynoBeacon
    {
        get => GetValue(InfoBoxShowPharoluxCynoBeaconProperty);
        set => SetValue(InfoBoxShowPharoluxCynoBeaconProperty, value);
    }
    public bool InfoBoxShowSystemJumps
    {
        get => GetValue(InfoBoxShowSystemJumpsProperty);
        set => SetValue(InfoBoxShowSystemJumpsProperty, value);
    }
    public bool InfoBoxShowShipKills
    {
        get => GetValue(InfoBoxShowShipKillsProperty);
        set => SetValue(InfoBoxShowShipKillsProperty, value);
    }
    public bool InfoBoxShowPodKills
    {
        get => GetValue(InfoBoxShowPodKillsProperty);
        set => SetValue(InfoBoxShowPodKillsProperty, value);
    }
    public bool InfoBoxShowNpcKills
    {
        get => GetValue(InfoBoxShowNpcKillsProperty);
        set => SetValue(InfoBoxShowNpcKillsProperty, value);
    }

    public bool InfoBoxShowJumpRangeLy
    {
        get => GetValue(InfoBoxShowJumpRangeLyProperty);
        set => SetValue(InfoBoxShowJumpRangeLyProperty, value);
    }

    public bool InfoBoxShowAnsiblexZone
    {
        get => GetValue(InfoBoxShowAnsiblexZoneProperty);
        set => SetValue(InfoBoxShowAnsiblexZoneProperty, value);
    }

    public IEnumerable<string>? OverlaySovUpgradeFilterKeys
    {
        get => GetValue(OverlaySovUpgradeFilterKeysProperty);
        set => SetValue(OverlaySovUpgradeFilterKeysProperty, value);
    }

    public IEnumerable<int>? OverlayPlanetFilterTypeIds
    {
        get => GetValue(OverlayPlanetFilterTypeIdsProperty);
        set => SetValue(OverlayPlanetFilterTypeIdsProperty, value);
    }

    public bool AlwaysShowHubWormholes
    {
        get => GetValue(AlwaysShowHubWormholesProperty);
        set => SetValue(AlwaysShowHubWormholesProperty, value);
    }

    public bool AlwaysShowIncursions
    {
        get => GetValue(AlwaysShowIncursionsProperty);
        set => SetValue(AlwaysShowIncursionsProperty, value);
    }

    public bool AlwaysShowPharoluxCynoBeacons
    {
        get => GetValue(AlwaysShowPharoluxCynoBeaconsProperty);
        set => SetValue(AlwaysShowPharoluxCynoBeaconsProperty, value);
    }

    public bool ShowNpcStationShapes
    {
        get => GetValue(ShowNpcStationShapesProperty);
        set => SetValue(ShowNpcStationShapesProperty, value);
    }

    public bool ShowUserSystemMarks
    {
        get => GetValue(ShowUserSystemMarksProperty);
        set => SetValue(ShowUserSystemMarksProperty, value);
    }

    public IReadOnlyDictionary<long, UserSystemMarkDisplay>? UserSystemMarksByNodeId
    {
        get => GetValue(UserSystemMarksByNodeIdProperty);
        set => SetValue(UserSystemMarksByNodeIdProperty, value);
    }

    public HubWormholeMarkerMode HubWormholeMarkerMode
    {
        get => GetValue(HubWormholeMarkerModeProperty);
        set => SetValue(HubWormholeMarkerModeProperty, value);
    }

    public bool ShowEditorGrid
    {
        get => GetValue(ShowEditorGridProperty);
        set => SetValue(ShowEditorGridProperty, value);
    }

    public bool ShowEditorRegionLabel
    {
        get => GetValue(ShowEditorRegionLabelProperty);
        set => SetValue(ShowEditorRegionLabelProperty, value);
    }

    public double EditorGridStep
    {
        get => GetValue(EditorGridStepProperty);
        set => SetValue(EditorGridStepProperty, value);
    }

    public bool UseBuiltInSelection
    {
        get => GetValue(UseBuiltInSelectionProperty);
        set => SetValue(UseBuiltInSelectionProperty, value);
    }

    public double MinZoom
    {
        get => GetValue(MinZoomProperty);
        set => SetValue(MinZoomProperty, value);
    }

    public double MaxZoomOverride
    {
        get => GetValue(MaxZoomOverrideProperty);
        set => SetValue(MaxZoomOverrideProperty, value);
    }

    public bool AllowFitBeyondMinZoom
    {
        get => GetValue(AllowFitBeyondMinZoomProperty);
        set => SetValue(AllowFitBeyondMinZoomProperty, value);
    }

    public IEnumerable<long>? AdditionalSelectedNodeIds
    {
        get => GetValue(AdditionalSelectedNodeIdsProperty);
        set => SetValue(AdditionalSelectedNodeIdsProperty, value);
    }

    public IEnumerable<long>? MissingConnectionNodeIds
    {
        get => GetValue(MissingConnectionNodeIdsProperty);
        set => SetValue(MissingConnectionNodeIdsProperty, value);
    }

    public bool ShowMissingConnectionMarkers
    {
        get => GetValue(ShowMissingConnectionMarkersProperty);
        set => SetValue(ShowMissingConnectionMarkersProperty, value);
    }

    public IEnumerable<long>? CrossRegionConnectorNodeIds
    {
        get => GetValue(CrossRegionConnectorNodeIdsProperty);
        set => SetValue(CrossRegionConnectorNodeIdsProperty, value);
    }

    public IEnumerable<long>? JumpRangeOriginNodeIds
    {
        get => GetValue(JumpRangeOriginNodeIdsProperty);
        set => SetValue(JumpRangeOriginNodeIdsProperty, value);
    }

    public IEnumerable<long>? JumpRangeInRangeNodeIds
    {
        get => GetValue(JumpRangeInRangeNodeIdsProperty);
        set => SetValue(JumpRangeInRangeNodeIdsProperty, value);
    }

    public IReadOnlyList<JumpRangeOriginDisplay>? JumpRangeOriginsDisplay
    {
        get => GetValue(JumpRangeOriginsDisplayProperty);
        set => SetValue(JumpRangeOriginsDisplayProperty, value);
    }

    public IReadOnlyDictionary<long, IReadOnlyList<long>>? JumpRangeMembershipByNodeId
    {
        get => GetValue(JumpRangeMembershipByNodeIdProperty);
        set => SetValue(JumpRangeMembershipByNodeIdProperty, value);
    }

    public IReadOnlyDictionary<long, IReadOnlyList<JumpRangeDistanceDisplay>>? JumpRangeDistancesByNodeId
    {
        get => GetValue(JumpRangeDistancesByNodeIdProperty);
        set => SetValue(JumpRangeDistancesByNodeIdProperty, value);
    }

    public IEnumerable<long>? LyCoverageCoveredNodeIds
    {
        get => GetValue(LyCoverageCoveredNodeIdsProperty);
        set => SetValue(LyCoverageCoveredNodeIdsProperty, value);
    }

    public IEnumerable<long>? LyCoverageUncoveredNodeIds
    {
        get => GetValue(LyCoverageUncoveredNodeIdsProperty);
        set => SetValue(LyCoverageUncoveredNodeIdsProperty, value);
    }

    public IEnumerable<long>? JumpRouteNodeIds
    {
        get => GetValue(JumpRouteNodeIdsProperty);
        set => SetValue(JumpRouteNodeIdsProperty, value);
    }

    public IEnumerable<long>? JumpRouteSkippedNodeIds
    {
        get => GetValue(JumpRouteSkippedNodeIdsProperty);
        set => SetValue(JumpRouteSkippedNodeIdsProperty, value);
    }

    public IReadOnlyDictionary<long, int>? CharacterPresenceCountsByNodeId
    {
        get => GetValue(CharacterPresenceCountsByNodeIdProperty);
        set => SetValue(CharacterPresenceCountsByNodeIdProperty, value);
    }

    public IReadOnlyDictionary<long, IReadOnlyList<string>>? CharacterPresenceNamesByNodeId
    {
        get => GetValue(CharacterPresenceNamesByNodeIdProperty);
        set => SetValue(CharacterPresenceNamesByNodeIdProperty, value);
    }

    public IReadOnlyDictionary<long, IReadOnlyList<int>>? CharacterPresenceCharacterIdsByNodeId
    {
        get => GetValue(CharacterPresenceCharacterIdsByNodeIdProperty);
        set => SetValue(CharacterPresenceCharacterIdsByNodeIdProperty, value);
    }

    public IReadOnlyDictionary<long, DateTime>? CharacterPresenceLastUpdatedUtcByNodeId
    {
        get => GetValue(CharacterPresenceLastUpdatedUtcByNodeIdProperty);
        set => SetValue(CharacterPresenceLastUpdatedUtcByNodeIdProperty, value);
    }

    /// <summary>System node holding the active character; drawn with the green presence ring.</summary>
    public long? ActiveCharacterNodeId
    {
        get => GetValue(ActiveCharacterNodeIdProperty);
        set => SetValue(ActiveCharacterNodeIdProperty, value);
    }

    /// <summary>Regions drawn at reduced opacity so unreachable space reads as background.</summary>
    public IReadOnlySet<int>? DimmedRegionIds
    {
        get => GetValue(DimmedRegionIdsProperty);
        set => SetValue(DimmedRegionIdsProperty, value);
    }

    public IReadOnlyDictionary<long, IReadOnlyList<string>>? IntelIconKeysByNodeId
    {
        get => GetValue(IntelIconKeysByNodeIdProperty);
        set => SetValue(IntelIconKeysByNodeIdProperty, value);
    }

    public IReadOnlyDictionary<long, IReadOnlyList<IntelMapHoverReport>>? IntelRecentReportsByNodeId
    {
        get => GetValue(IntelRecentReportsByNodeIdProperty);
        set => SetValue(IntelRecentReportsByNodeIdProperty, value);
    }

    public IReadOnlyDictionary<long, IReadOnlyList<IntelMapHoverKillmail>>? ZkillRecentReportsByNodeId
    {
        get => GetValue(ZkillRecentReportsByNodeIdProperty);
        set => SetValue(ZkillRecentReportsByNodeIdProperty, value);
    }

    /// <summary>Per-system zKillboard kills seen in the last hour (including older than the 15-minute
    /// ring window); drives the heading's "1hr zkill" count. Null hides it.</summary>
    public IReadOnlyDictionary<long, int>? ZkillHourCountsByNodeId
    {
        get => GetValue(ZkillHourCountsByNodeIdProperty);
        set => SetValue(ZkillHourCountsByNodeIdProperty, value);
    }

    /// <summary>Per-system sovereignty holder from the public ESI sovereignty map; the hover card
    /// shows it as a chip under the system name. Null hides it.</summary>
    public IReadOnlyDictionary<long, SovOwnerInfo>? SovOwnersByNodeId
    {
        get => GetValue(SovOwnersByNodeIdProperty);
        set => SetValue(SovOwnersByNodeIdProperty, value);
    }

    public IReadOnlyDictionary<long, int>? IntelHostileScoresByNodeId
    {
        get => GetValue(IntelHostileScoresByNodeIdProperty);
        set => SetValue(IntelHostileScoresByNodeIdProperty, value);
    }

    public HostileColorSettings HostileColorSettings
    {
        get => GetValue(HostileColorSettingsProperty);
        set => SetValue(HostileColorSettingsProperty, value);
    }

    public bool ShowInfoBoxCharacterPresence
    {
        get => GetValue(ShowInfoBoxCharacterPresenceProperty);
        set => SetValue(ShowInfoBoxCharacterPresenceProperty, value);
    }

    public int CharacterPresenceHoverMaxNames
    {
        get => GetValue(CharacterPresenceHoverMaxNamesProperty);
        set => SetValue(CharacterPresenceHoverMaxNamesProperty, value);
    }

    public MapControl()
    {
        AffectsRender<MapControl>(GraphProperty, SelectedNodeIdProperty, ViewModeProperty, StretchToWindowProperty,
            ReportPopupRequestsProperty, ReportPopupsEnabledProperty, ReportPopupSecondsProperty,
            ReportPopupsShowKillmailsProperty, ReportPopupsShowInUniverseProperty);
        AffectsRender<MapControl>(
            NodeColorModeProperty,
            NodeBackgroundColorModeProperty,
            ShowIndicatorRegionProperty,
            ShowIndicatorConstellationProperty,
            ShowIndicatorSecurityStatusProperty,
            ShowIndicatorStarClassProperty,
            ShowIndicatorA0StarIconProperty,
            ShowIndicatorJoveObservatoryIconProperty,
            ShowIndicatorIceBeltsIconProperty,
            ShowIndicatorPlanetsProperty,
            ShowIndicatorStormIconProperty,
            ShowIndicatorWormholeIconProperty,
            ShowIndicatorSovUpgradeIconProperty,
            ShowIndicatorIncursionIconProperty,
            ShowIndicatorPharoluxCynoBeaconProperty,
            ShowIndicatorSystemJumpsProperty,
            ShowIndicatorShipKillsProperty,
            ShowIndicatorPodKillsProperty,
            ShowIndicatorNpcKillsProperty,
            ShowIndicatorCharacterPresenceProperty,
            ShowIndicatorJumpRangeLyProperty,
            EnableLinkAnimationsProperty,
            ShowAnsiblexNetworkProperty,
            ShowAnsiblexCapitalRingProperty,
            ShowAnsiblexCapitalHoverLineProperty,
            AnsiblexLinkOpacityPercentProperty,
            AnsiblexLinksProperty,
            AnsiblexZonesByNodeIdProperty,
            AnsiblexCapitalSystemIdProperty,
            AnsiblexCapitalNameProperty,
            AnsiblexShipClassNameProperty,
            AnsiblexShipBaseCostTjProperty,
            ShowIndicatorAnsiblexZoneProperty,
            IndicatorSovUpgradeFilterKeysProperty,
            IndicatorPlanetFilterTypeIdsProperty,
            InfoBoxShowRegionProperty,
            InfoBoxShowConstellationProperty,
            InfoBoxShowSecurityStatusProperty,
            InfoBoxShowStarClassProperty,
            InfoBoxShowA0StarIconProperty,
            InfoBoxShowJoveObservatoryIconProperty,
            InfoBoxShowIceBeltsIconProperty,
            InfoBoxShowPlanetsProperty,
            InfoBoxShowStormIconProperty,
            InfoBoxShowWormholeIconProperty,
            InfoBoxShowSovUpgradeIconProperty,
            InfoBoxShowIncursionIconProperty,
            InfoBoxShowPharoluxCynoBeaconProperty,
            InfoBoxShowSystemJumpsProperty,
            InfoBoxShowShipKillsProperty,
            InfoBoxShowPodKillsProperty,
            InfoBoxShowNpcKillsProperty,
            InfoBoxShowJumpRangeLyProperty,
            InfoBoxShowAnsiblexZoneProperty,
            OverlaySovUpgradeFilterKeysProperty,
            OverlayPlanetFilterTypeIdsProperty,
            AlwaysShowHubWormholesProperty,
            AlwaysShowIncursionsProperty,
            AlwaysShowPharoluxCynoBeaconsProperty,
            ShowNpcStationShapesProperty,
            ShowUserSystemMarksProperty,
            UserSystemMarksByNodeIdProperty,
            HubWormholeMarkerModeProperty,
            ShowEditorGridProperty,
            ShowEditorRegionLabelProperty,
            EditorGridStepProperty,
            MinZoomProperty,
            MaxZoomOverrideProperty,
            AllowFitBeyondMinZoomProperty,
            UseBuiltInSelectionProperty,
            AdditionalSelectedNodeIdsProperty,
            MissingConnectionNodeIdsProperty,
            ShowMissingConnectionMarkersProperty,
            CrossRegionConnectorNodeIdsProperty,
            JumpRangeOriginNodeIdsProperty,
            JumpRangeInRangeNodeIdsProperty,
            JumpRangeOriginsDisplayProperty,
            JumpRangeMembershipByNodeIdProperty,
            JumpRangeDistancesByNodeIdProperty,
            LyCoverageCoveredNodeIdsProperty,
            LyCoverageUncoveredNodeIdsProperty,
            JumpRouteNodeIdsProperty,
            JumpRouteSkippedNodeIdsProperty,
            CharacterPresenceCountsByNodeIdProperty,
            CharacterPresenceNamesByNodeIdProperty,
            CharacterPresenceCharacterIdsByNodeIdProperty,
            CharacterPresenceLastUpdatedUtcByNodeIdProperty,
            ActiveCharacterNodeIdProperty,
            DimmedRegionIdsProperty,
            IntelIconKeysByNodeIdProperty,
            IntelRecentReportsByNodeIdProperty,
            ZkillRecentReportsByNodeIdProperty,
            ZkillHourCountsByNodeIdProperty,
            SovOwnersByNodeIdProperty,
            IntelHostileScoresByNodeIdProperty,
            HostileColorSettingsProperty,
            ShowInfoBoxCharacterPresenceProperty,
            CharacterPresenceHoverMaxNamesProperty,
            SectionedIntelRingsProperty,
            EnableIntelRingAnimationsProperty);
        ClipToBounds = true;
        _linkAnimationTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(40), DispatcherPriority.Render, (_, _) =>
        {
            if (!NeedsAnimationFrame())
            {
                _linkAnimationTimer?.Stop();
                return;
            }

            _linkAnimationPhase += 0.012;
            InvalidateVisual();
        });
        _universeIdleBakeTimer = new DispatcherTimer(
            TimeSpan.FromMilliseconds(150),
            DispatcherPriority.Background,
            (_, _) => OnUniverseIdleBakeTick());
        InitializeReportOverlays();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _isAttachedToVisualTree = true;
        HookAnimationVisibility();
        UpdateAnimationTimerState();
        UpdateReportOverlayTimer();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _isAttachedToVisualTree = false;
        UnhookAnimationVisibility();
        _linkAnimationTimer.Stop();
        _reportOverlayTimer.Stop();
        _reportAgeTimer.Stop();
        _reportPopups.SetHovered(null);
        _overlayDrag = null;
        _raisedPopupSystem = null;
        _lastPointerPosition = new Point(-1, -1);
        _universeIdleBakeTimer.Stop();
        DisposeStaticLayer();
        DisposeUniverseOverlayLayer();
        base.OnDetachedFromVisualTree(e);
    }

    private void HookAnimationVisibility()
    {
        var top = TopLevel.GetTopLevel(this);
        if (ReferenceEquals(top, _animationTopLevel)) return;
        if (_animationTopLevel is not null) _animationTopLevel.PropertyChanged -= OnAnimationTopLevelPropertyChanged;
        _animationTopLevel = top;
        if (top is not null) top.PropertyChanged += OnAnimationTopLevelPropertyChanged;
    }

    private void UnhookAnimationVisibility()
    {
        if (_animationTopLevel is not null) _animationTopLevel.PropertyChanged -= OnAnimationTopLevelPropertyChanged;
        _animationTopLevel = null;
    }

    private void OnAnimationTopLevelPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != Visual.IsVisibleProperty && e.Property != Window.WindowStateProperty) return;
        UpdateAnimationTimerState();
        UpdateReportOverlayTimer();
        if (IsAnimationSurfaceVisible()) InvalidateVisual();
        else if (_universeOverlayLayer is not null) DisposeUniverseOverlayLayer();
    }

    private bool IsAnimationSurfaceVisible()
    {
        if (!_isAttachedToVisualTree || !IsVisible) return false;
        var top = _animationTopLevel ?? TopLevel.GetTopLevel(this);
        if (top is null || !top.IsVisible) return false;
        if (top is Window { WindowState: WindowState.Minimized }) return false;
        return true;
    }

    // The reduced-detail map does not draw link pulses, so at that zoom only report rings/markers
    // justify the 25 fps timer; otherwise a selected system would repaint the whole reduced map for nothing.
    private bool NeedsAnimationFrame() =>
        IsAnimationSurfaceVisible() &&
        !SuspendAnimations &&
        ((!HasReducedIntelDetail && ShouldAnimateAnyLink()) || HasAnimatedIntelRings() || HasAnimatedReportMarkers());

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        _universeSceneRevision++;
        DisposeUniverseTiles();
        InvalidateMap();
        UpdateAnimationTimerState();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        OnReportOverlayPropertyChanged(change.Property);
        if (change.Property == SuspendAnimationsProperty)
        {
            UpdateReportOverlayTimer();
        }
        if (change.Property == IsVisibleProperty)
        {
            UpdateAnimationTimerState();
            UpdateReportOverlayTimer();
        }
        if (change.Property == SelectedNodeIdProperty)
        {
            _universeOverlayDirty = true;
            InvalidateInteractive();
        }
        if (change.Property != SuspendAnimationsProperty &&
            change.Property != SelectedNodeIdProperty)
        {
            _staticLayerDirty = true;
            if (AffectsUniverseOverlayScene(change.Property)) _universeOverlayDirty = true;
            var baseChanged = AffectsUniverseBase(change.Property);
            if (baseChanged)
            {
                _universeSceneRevision++;
                DisposeUniverseTiles();
            }
            if (UseUniverseFastPath() && (baseChanged || NeedsUniverseRebake()))
            {
                ScheduleUniverseIdleBake(resetDeadline: true);
            }
        }

        if (change.Property == ViewModeProperty && ViewMode != MapViewMode.Universe)
        {
            DisposeStaticLayer();
            DisposeUniverseOverlayLayer();
        }

        if (change.Property == GraphProperty ||
            change.Property == SelectedNodeIdProperty ||
            change.Property == ViewModeProperty ||
            change.Property == EnableLinkAnimationsProperty ||
            change.Property == EnableIntelRingAnimationsProperty ||
            change.Property == ShowAnsiblexNetworkProperty ||
            change.Property == AnsiblexLinksProperty ||
            change.Property == IntelHostileScoresByNodeIdProperty ||
            change.Property == IntelRecentReportsByNodeIdProperty ||
            change.Property == ZkillRecentReportsByNodeIdProperty ||
            change.Property == SuspendAnimationsProperty)
        {
            UpdateAnimationTimerState();
        }
    }

    private void UpdateAnimationTimerState()
    {
        if (!NeedsAnimationFrame())
        {
            _linkAnimationTimer?.Stop();
            return;
        }

        _linkAnimationTimer?.Start();
    }

    private void InvalidateMap()
    {
        _staticLayerDirty = true;
        _universeOverlayDirty = true;
        if (UseUniverseFastPath())
        {
            if (NeedsUniverseRebake())
            {
                ScheduleUniverseIdleBake(resetDeadline: true);
            }
            else
            {
                _universeIdleBakeTimer.Stop();
            }
            InvalidateVisual();
            return;
        }

        InvalidateVisual();
    }

    private void InvalidateCamera(bool zoomChanged = false)
    {
        _universeOverlayDirty = true;
        UpdateAnimationTimerState();
        if (UseUniverseFastPath())
        {
            if (zoomChanged || _universeTiles.Count == 0)
            {
                ScheduleUniverseIdleBake(resetDeadline: true);
            }

            InvalidateVisual();
            return;
        }

        InvalidateMap();
    }

    private void InvalidateInteractive()
    {
        if (UseUniverseFastPath())
        {
            InvalidateVisual();
            return;
        }

        InvalidateMap();
    }

    private bool UseUniverseFastPath()
    {
        return ViewMode == MapViewMode.Universe &&
               !ShowEditorGrid &&
               Graph is not null &&
               Graph.Nodes.Count > 0 &&
               Bounds.Width > 2 &&
               Bounds.Height > 2;
    }

    private bool AffectsUniverseBase(AvaloniaProperty property) =>
        property == GraphProperty ||
        property == ViewModeProperty ||
        property == StretchToWindowProperty ||
        property == NodeColorModeProperty ||
        property == NodeBackgroundColorModeProperty ||
        property == DimmedRegionIdsProperty ||
        ((property == IntelHostileScoresByNodeIdProperty || property == HostileColorSettingsProperty) &&
         (NodeColorMode == MapNodeColorMode.Hostiles || NodeBackgroundColorMode == MapNodeColorMode.Hostiles)) ||
        (property == IndicatorSovUpgradeFilterKeysProperty &&
         (NodeColorMode == MapNodeColorMode.SovUpgrades || NodeBackgroundColorMode == MapNodeColorMode.SovUpgrades)) ||
        (property == AnsiblexZonesByNodeIdProperty &&
         (NodeColorMode == MapNodeColorMode.AnsiblexZone || NodeBackgroundColorMode == MapNodeColorMode.AnsiblexZone)) ||
        property == AnsiblexLinkOpacityPercentProperty;

    /// <summary>The cached universe overlay scene only holds world-space map art (labels, rings, marks,
    /// highlights). Report dictionaries and hover-card settings are drawn live on top, so assigning a new
    /// report dictionary must not force the overlay bitmap to be rebuilt.</summary>
    private static bool AffectsUniverseOverlayScene(AvaloniaProperty property) =>
        property != IntelRecentReportsByNodeIdProperty &&
        property != ZkillRecentReportsByNodeIdProperty &&
        property != ZkillHourCountsByNodeIdProperty &&
        property != SovOwnersByNodeIdProperty &&
        property != SectionedIntelRingsProperty &&
        property != ReportPopupRequestsProperty &&
        property != ReportPopupsEnabledProperty &&
        property != ReportPopupSecondsProperty &&
        property != ReportPopupsShowKillmailsProperty &&
        property != ReportPopupsShowInUniverseProperty &&
        property != ShowInfoBoxCharacterPresenceProperty &&
        property != CharacterPresenceHoverMaxNamesProperty;

    private void DisposeStaticLayer()
    {
        _staticLayer?.Dispose();
        _staticLayer = null;
        _staticLayerDirty = true;
        DisposeUniverseTiles();
    }

    private void DisposeUniverseTiles()
    {
        foreach (var tile in _universeTiles.Values)
        {
            tile.Dispose();
        }

        _universeTiles.Clear();
        _bakedZoom = double.NaN;
        _universeTileBuildFailed = false;
    }

    public void FitToView()
    {
        if (Graph is null || Graph.Nodes.Count == 0 || Bounds.Width <= 1 || Bounds.Height <= 1)
        {
            _zoom = 1.0;
            _panOffset = new Point(0, 0);
            UpdateAnimationTimerState();
            InvalidateMap();
            return;
        }

        // Node positions can change without node count changing (editor drag/move),
        // so always rebuild bounds before fitting.
        RebuildGraphCaches();

        var plot = GetPlotMetrics();
        var fitPadding = ShowEditorGrid
            ? GetEditorFitPadding(Math.Max(1e-9, _graphMaxX - _graphMinX), Math.Max(1e-9, _graphMaxY - _graphMinY))
            : FitPadding;
        var worldCenterX = (_graphMinX + _graphMaxX) * 0.5;
        var worldCenterY = (_graphMinY + _graphMaxY) * 0.5;
        var maxZoom = GetMaxZoom();
        var minZoom = AllowFitBeyondMinZoom ? 0.0001 : GetMinZoom();
        var low = minZoom;
        var high = maxZoom;
        for (var i = 0; i < 28; i++)
        {
            var mid = (low + high) * 0.5;
            if (DoesFitAtZoom(plot, worldCenterX, worldCenterY, mid, fitPadding))
            {
                low = mid;
            }
            else
            {
                high = mid;
            }
        }

        _zoom = AllowFitBeyondMinZoom
            ? Math.Min(low, maxZoom)
            : Math.Clamp(low, GetMinZoom(), maxZoom);
        _panOffset = ComputePanForWorldCenter(plot, worldCenterX, worldCenterY, _zoom);

        UpdateAnimationTimerState();
        InvalidateMap();
    }

    private static double GetEditorFitPadding(double graphWidth, double graphHeight)
    {
        // Wide maps need tighter side padding to avoid excessive empty space.
        var aspect = graphWidth / Math.Max(1e-9, graphHeight);
        return aspect >= 1.35 ? EditorFitPaddingWide : EditorFitPadding;
    }

    private bool DoesFitAtZoom(PlotMetrics plot, double worldCenterX, double worldCenterY, double zoom, double padding)
    {
        var oldZoom = _zoom;
        var oldPan = _panOffset;
        _zoom = zoom;
        _panOffset = ComputePanForWorldCenter(plot, worldCenterX, worldCenterY, zoom);
        UpdateScreenPositions(plot, Bounds.Width * 0.5, Bounds.Height * 0.5);

        var fits = _screenPositions.Length == 0;
        if (_screenPositions.Length > 0)
        {
            var minX = _screenPositions.Min(p => p.X);
            var maxX = _screenPositions.Max(p => p.X);
            var minY = _screenPositions.Min(p => p.Y);
            var maxY = _screenPositions.Max(p => p.Y);
            fits = minX >= padding &&
                   maxX <= Bounds.Width - padding &&
                   minY >= padding &&
                   maxY <= Bounds.Height - padding;
        }

        _zoom = oldZoom;
        _panOffset = oldPan;
        return fits;
    }

    private Point ComputePanForWorldCenter(PlotMetrics plot, double worldCenterX, double worldCenterY, double zoom)
    {
        var baseCenterX = plot.OriginX + (worldCenterX * plot.Width);
        var baseCenterY = plot.OriginY + (worldCenterY * plot.Height);
        var viewCenterX = Bounds.Width * 0.5;
        var viewCenterY = Bounds.Height * 0.5;

        return new Point(
            viewCenterX - (((baseCenterX - viewCenterX) * zoom) + viewCenterX),
            viewCenterY - (((baseCenterY - viewCenterY) * zoom) + viewCenterY));
    }


    public MapViewportState GetViewportState() => new()
    {
        Zoom = _zoom,
        PanOffsetX = _panOffset.X,
        PanOffsetY = _panOffset.Y
    };

    public void SetViewportState(MapViewportState state)
    {
        _zoom = Math.Clamp(state.Zoom, GetMinZoom(), GetMaxZoom());
        _panOffset = new Point(state.PanOffsetX, state.PanOffsetY);
        UpdateAnimationTimerState();
        InvalidateMap();
    }


    private void RebuildGraphCaches()
    {
        _nodeById.Clear();
        _nodeIndexById.Clear();
        _screenPositions = [];

        if (Graph is null || Graph.Nodes.Count == 0)
        {
            _graphMinX = 0;
            _graphMaxX = 0;
            _graphMinY = 0;
            _graphMaxY = 0;
            _typicalLinkSpacing = 0.01;
            UpdateAnimationTimerState();
            return;
        }

        _graphMinX = double.PositiveInfinity;
        _graphMaxX = double.NegativeInfinity;
        _graphMinY = double.PositiveInfinity;
        _graphMaxY = double.NegativeInfinity;

        for (var i = 0; i < Graph.Nodes.Count; i++)
        {
            var node = Graph.Nodes[i];
            _nodeById[node.Id] = node;
            _nodeIndexById[node.Id] = i;

            _graphMinX = Math.Min(_graphMinX, node.X);
            _graphMaxX = Math.Max(_graphMaxX, node.X);
            _graphMinY = Math.Min(_graphMinY, node.Y);
            _graphMaxY = Math.Max(_graphMaxY, node.Y);
        }

        _typicalLinkSpacing = EstimateTypicalLinkSpacing(Graph.Nodes, Graph.Links);
        UpdateAnimationTimerState();
    }

    private void EnsureScreenPositionBuffer()
    {
        if (Graph is null)
        {
            _screenPositions = [];
            return;
        }

        if (_screenPositions.Length != Graph.Nodes.Count)
        {
            _screenPositions = new Point[Graph.Nodes.Count];
        }
    }

    private void UpdateScreenPositions(PlotMetrics plot, double viewCenterX, double viewCenterY)
    {
        if (Graph is null)
        {
            return;
        }

        EnsureScreenPositionBuffer();

        for (var i = 0; i < Graph.Nodes.Count; i++)
        {
            var node = Graph.Nodes[i];
            _screenPositions[i] = ToScreenPointFast(node.X, node.Y, plot, viewCenterX, viewCenterY);
        }

        _screenCameraPan = _panOffset;
        _screenCameraZoom = _zoom;
        _screenCameraViewport = Bounds.Size;
    }

    private bool ScreenCameraMatches()
    {
        return Graph is not null &&
               _screenPositions.Length == Graph.Nodes.Count &&
               Math.Abs(_screenCameraZoom - _zoom) < 1e-6 &&
               Math.Abs(_screenCameraPan.X - _panOffset.X) < 0.5 &&
               Math.Abs(_screenCameraPan.Y - _panOffset.Y) < 0.5 &&
               Math.Abs(_screenCameraViewport.Width - Bounds.Width) < 0.5 &&
               Math.Abs(_screenCameraViewport.Height - Bounds.Height) < 0.5;
    }

    private long? FindClosestNodeAt(Point point, double threshold)
    {
        if (Graph is null || Graph.Nodes.Count == 0)
        {
            return null;
        }

        if (ViewMode == MapViewMode.UniverseRegions)
        {
            if (_screenPositions.Length != Graph.Nodes.Count)
            {
                var plot = GetPlotMetrics();
                UpdateScreenPositions(plot, Bounds.Width / 2.0, Bounds.Height / 2.0);
            }

            for (var i = 0; i < Graph.Nodes.Count; i++)
            {
                var rect = GetUniverseRegionNodeRect(Graph.Nodes[i], _screenPositions[i], 1.0);
                if (rect.Contains(point))
                {
                    return Graph.Nodes[i].Id;
                }
            }
        }

        if (_screenPositions.Length != Graph.Nodes.Count)
        {
            var plot = GetPlotMetrics();
            UpdateScreenPositions(plot, Bounds.Width / 2.0, Bounds.Height / 2.0);
            _hitTestGrid.Rebuild(_screenPositions, Graph.Nodes.Count, Bounds.Size);
        }

        var closestIndex = _hitTestGrid.FindClosestIndex(point, threshold, _screenPositions);
        return closestIndex is int index ? Graph.Nodes[index].Id : null;
    }

    public long? HitTestNode(Point point, double threshold = 10.0)
    {
        if (Graph is null || Graph.Nodes.Count == 0)
        {
            return null;
        }

        var plot = GetPlotMetrics();
        UpdateScreenPositions(plot, Bounds.Width / 2.0, Bounds.Height / 2.0);
        return FindClosestNodeAt(point, threshold);
    }

    public MapSovUpgradeHit? HitTestSovUpgrade(Point point)
    {
        for (var i = _sovUpgradeIconHitTargets.Count - 1; i >= 0; i--)
        {
            if (_sovUpgradeIconHitTargets[i].Bounds.Contains(point))
            {
                return _sovUpgradeIconHitTargets[i].Hit;
            }
        }

        return null;
    }

    // Hit targets are rebuilt every frame, so hovered hits compare by value.
    private static bool SovHitsEqual(MapSovUpgradeHit? left, MapSovUpgradeHit? right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        return left is not null && right is not null &&
               left.SolarSystemId == right.SolarSystemId &&
               left.Tier == right.Tier &&
               string.Equals(left.UpgradeName, right.UpgradeName, StringComparison.OrdinalIgnoreCase);
    }

    private static string FormatSovUpgradeLabel(MapSovUpgradeHit hit)
    {
        string label = IsSingleLevelSovUpgrade(hit.UpgradeName) ? hit.UpgradeName : $"{hit.UpgradeName} {hit.Tier}";
        return string.IsNullOrWhiteSpace(hit.Note) ? label : $"{label}  ·  {hit.Note}";
    }

    /// <summary>What the dimmed exploration-overlap marker means: either the source system's own detector, or
    /// a detector somewhere else whose range reaches this system.</summary>
    private static string ExplorationOverlapNote(int overlapCount, bool isSource) =>
        isSource ? "overlap source" : $"covered by {overlapCount} detector{(overlapCount == 1 ? "" : "s")}";

    public IReadOnlyList<long> GetNodeIdsInScreenRect(Rect screenRect)
    {
        if (Graph is null || Graph.Nodes.Count == 0)
        {
            return [];
        }

        var plot = GetPlotMetrics();
        UpdateScreenPositions(plot, Bounds.Width / 2.0, Bounds.Height / 2.0);
        var normalizedRect = new Rect(
            Math.Min(screenRect.X, screenRect.X + screenRect.Width),
            Math.Min(screenRect.Y, screenRect.Y + screenRect.Height),
            Math.Abs(screenRect.Width),
            Math.Abs(screenRect.Height));

        var result = new List<long>();
        for (var i = 0; i < Graph.Nodes.Count; i++)
        {
            if (normalizedRect.Contains(_screenPositions[i]))
            {
                result.Add(Graph.Nodes[i].Id);
            }
        }

        return result;
    }

    public bool TryScreenToWorld(Point screenPoint, out Point worldPoint)
    {
        worldPoint = default;
        if (Graph is null || Bounds.Width <= 1 || Bounds.Height <= 1)
        {
            return false;
        }

        var plot = GetPlotMetrics();
        var viewCenterX = Bounds.Width / 2.0;
        var viewCenterY = Bounds.Height / 2.0;
        var baseX = ((screenPoint.X - viewCenterX - _panOffset.X) / _zoom) + viewCenterX;
        var baseY = ((screenPoint.Y - viewCenterY - _panOffset.Y) / _zoom) + viewCenterY;
        var worldX = (baseX - plot.OriginX) / plot.Width;
        var worldY = (baseY - plot.OriginY) / plot.Height;
        worldPoint = new Point(worldX, worldY);
        return true;
    }

    public Point WorldToScreen(Point worldPoint)
    {
        var plot = GetPlotMetrics();
        return ToScreenPointFast(worldPoint.X, worldPoint.Y, plot, Bounds.Width / 2.0, Bounds.Height / 2.0);
    }

    public void PanBy(double dxPixels, double dyPixels)
    {
        _panOffset = new Point(_panOffset.X + dxPixels, _panOffset.Y + dyPixels);
        UpdateAnimationTimerState();
        if (UseUniverseFastPath())
        {
            var plot = GetPlotMetrics();
            UpdateScreenPositions(plot, Bounds.Width / 2.0, Bounds.Height / 2.0);
            _hitTestGrid.Rebuild(_screenPositions, Graph!.Nodes.Count, Bounds.Size);
        }

        InvalidateCamera();
    }

    public void ZoomBy(double factor)
    {
        if (factor <= 0)
        {
            return;
        }

        var oldZoom = _zoom;
        var newZoom = Math.Clamp(_zoom * factor, GetMinZoom(), GetMaxZoom());
        if (Math.Abs(newZoom - oldZoom) < 1e-9)
        {
            return;
        }

        var center = new Point(Bounds.Width * 0.5, Bounds.Height * 0.5);
        var plot = GetPlotMetrics();
        var viewCenterX = Bounds.Width / 2.0;
        var viewCenterY = Bounds.Height / 2.0;
        var baseX = ((center.X - viewCenterX - _panOffset.X) / oldZoom) + viewCenterX;
        var baseY = ((center.Y - viewCenterY - _panOffset.Y) / oldZoom) + viewCenterY;
        var worldX = (baseX - plot.OriginX) / plot.Width;
        var worldY = (baseY - plot.OriginY) / plot.Height;
        var newBaseX = plot.OriginX + (worldX * plot.Width);
        var newBaseY = plot.OriginY + (worldY * plot.Height);

        _zoom = newZoom;
        _panOffset = new Point(
            center.X - (((newBaseX - viewCenterX) * _zoom) + viewCenterX),
            center.Y - (((newBaseY - viewCenterY) * _zoom) + viewCenterY));
        UpdateAnimationTimerState();
        InvalidateCamera(zoomChanged: true);
    }

    private IBrush GetCachedBrush(Color color, double alpha01 = 1.0)
    {
        var a = (byte)Math.Clamp((int)(alpha01 * 255), 0, 255);
        var keyColor = Color.FromArgb(a, color.R, color.G, color.B);
        var key = ((uint)keyColor.A << 24) |
                  ((uint)keyColor.R << 16) |
                  ((uint)keyColor.G << 8) |
                  keyColor.B;

        if (_brushCache.TryGetValue(key, out var brush))
        {
            return brush;
        }

        brush = new ImmutableSolidColorBrush(keyColor);
        _brushCache[key] = brush;
        return brush;
    }

    public bool UseIntelZoomDetailBands { get; init; }

    public int GetIntelZoomPercent()
    {
        var (min, max) = GetZoomRange();
        if (_zoom <= 0 || max <= min) return 0;
        var percent = 100 * Math.Log(_zoom / min) / Math.Log(max / min);
        return (int)Math.Clamp(Math.Floor(percent + 1e-8), 0, 100);
    }

    private bool HasReducedIntelDetail => UseIntelZoomDetailBands && GetIntelZoomPercent() < 60;

    private void DrawReducedIntelMap(DrawingContext context, Rect bounds, bool showGates)
    {
        if (Graph is not { } graph) return;
        context.FillRectangle(BackgroundBrush, bounds);
        using (context.PushOpacity(showGates ? 0.55 : 1.0))
        {
            if (showGates)
            {
                foreach (var link in graph.Links)
                {
                    if (!_nodeIndexById.TryGetValue(link.FromId, out var fromIndex) ||
                        !_nodeIndexById.TryGetValue(link.ToId, out var toIndex)) continue;
                    var from = _screenPositions[fromIndex];
                    var to = _screenPositions[toIndex];
                    if (!IsSegmentPotentiallyVisible(from, to, bounds, 16)) continue;
                    context.DrawLine(GetLinkPen(LinksPen, SameConstellationPen, SameRegionPen, CrossRegionPen, link, _nodeById), from, to);
                }
            }
            for (var i = 0; i < graph.Nodes.Count; i++)
            {
                var point = _screenPositions[i];
                if (!IsPointVisible(point, bounds, 12)) continue;
                var node = graph.Nodes[i];
                var radius = GetMapNodeRadius(false, false);
                DrawMapNodeBody(context, GetCachedBrush(GetNodeBaseColor(node, NodeColorMode)), NodeOutlinePen, point, radius, node);
            }
        }
        if (!showGates) DrawUniverseRegionLabels(context);
        // Character presence remains visible in the reduced-detail map.
        // Recent intel/kill report halos are drawn by DrawReportOverlays after this method.
        for (var i = 0; i < graph.Nodes.Count; i++)
        {
            var node = graph.Nodes[i];
            var point = _screenPositions[i];
            if (!IsPointVisible(point, bounds, 48)) continue;
            var radius = GetMapNodeRadius(false, false);
            if (ShowIndicatorCharacterPresence &&
                (ActiveCharacterNodeId == node.Id ||
                 (CharacterPresenceCountsByNodeId is not null &&
                  CharacterPresenceCountsByNodeId.TryGetValue(node.Id, out var characterCount) && characterCount > 0)))
            {
                var ringPen = ActiveCharacterNodeId == node.Id ? ActiveCharacterRingPen : CharacterPresenceRingPen;
                var ringRadius = radius + 3.5;
                context.DrawEllipse(null, ringPen, point, ringRadius, ringRadius);
            }
        }

        if (showGates) // the 40% zoom gate: system names light up together with the gates
        {
            DrawBelowDotIntelLabels(context, bounds, reduced: true);
        }
    }

    // Reserve the system names before laying out any optional indicator details.
    private void DrawBelowDotIntelLabels(DrawingContext context, Rect bounds, bool reduced)
    {
        if (Graph is not { } graph) return;

        const double cellSize = 48;
        const double labelGap = 4;
        const int maxExtraRows = 3;
        var cells = new Dictionary<(int X, int Y), List<(Rect Rect, long? Owner)>>();
        var candidates = new List<(MapNode Node, Point Point, double Radius, bool Highlighted)>();
        var labels = new List<(MapNode Node, FormattedText Name, Rect Rect, bool Highlighted)>();

        for (var i = 0; i < graph.Nodes.Count; i++)
        {
            var point = _screenPositions[i];
            if (!IsPointVisible(point, bounds, 24)) continue;
            var node = graph.Nodes[i];
            bool selected = SelectedNodeId == node.Id || _additionalSelectedSet.Contains(node.Id);
            bool hovered = _hoveredNodeId == node.Id;
            bool search = _searchHighlightedNodeId == node.Id ||
                (_searchHighlightedConstellationId is not null && node.ConstellationId == _searchHighlightedConstellationId) ||
                (_searchHighlightedRegionId is not null && node.RegionId == _searchHighlightedRegionId);
            double radius = reduced ? GetMapNodeRadius(false, false) : GetMapNodeRadius(selected, hovered, search);
            if (ActiveCharacterNodeId == node.Id ||
                (CharacterPresenceCountsByNodeId is { } presence && presence.TryGetValue(node.Id, out var count) && count > 0))
                radius += 3.5;
            Reserve(new Rect(point.X - radius, point.Y - radius, radius * 2, radius * 2));
            if (bounds.Contains(point)) candidates.Add((node, point, radius, selected || hovered || search || ActiveCharacterNodeId == node.Id));
        }

        foreach (var candidate in candidates.OrderByDescending(c => c.Highlighted).ThenBy(c => c.Node.Id))
        {
            var name = GetNodeLabel(candidate.Node.Id, BuildIndicatorLabel(candidate.Node));
            double width = name.Width + MapTypography.LabelPadX * 2;
            double height = name.Height + MapTypography.LabelPadY * 2;
            // Centre the name itself, not the wider chip that can include security or icons.
            double x = width <= bounds.Width
                ? Math.Clamp(candidate.Point.X - width / 2, bounds.Left, bounds.Right - width)
                : candidate.Point.X - width / 2;
            double y = candidate.Point.Y + candidate.Radius + labelGap;
            var first = new Rect(x, y, width, height);
            if (first.Bottom > bounds.Bottom) continue;
            Rect slot = first;
            bool placed = false;
            for (var row = 0; row <= maxExtraRows; row++)
            {
                var trial = new Rect(x, y + row * (height + 2), width, height);
                if (trial.Bottom > bounds.Bottom) break;
                if (Overlaps(trial.Inflate(1))) continue;
                slot = trial;
                placed = true;
                break;
            }
            // Only the reduced zoom band suppresses crowded names. At system detail zoom,
            // the centered name remains even if there is no collision-free spot below it.
            if (!placed && reduced) continue;
            Reserve(slot, candidate.Node.Id);
            labels.Add((candidate.Node, name, slot, candidate.Highlighted));
        }

        foreach (var label in labels.OrderBy(l => l.Highlighted))
        {
            var origin = new Point(label.Rect.X + MapTypography.LabelPadX, label.Rect.Y + MapTypography.LabelPadY);
            var full = new Rect(label.Rect.TopLeft, MeasureIndicatorLabelSize(label.Node));
            bool showDetails = full.Right <= bounds.Right && full.Bottom <= bounds.Bottom &&
                !Overlaps(full.Inflate(1), label.Node.Id);
            if (showDetails) Reserve(full, label.Node.Id);
            var background = reduced ? CenteredLabelBackgroundBrush : NodeLabelBackgroundBrush;
            var alpha = !label.Highlighted && IsDimmedRegionNode(label.Node) ? DimmedRegionOpacity : 1.0;
            using var opacity = context.PushOpacity(alpha);
            if (showDetails)
                DrawIndicatorLabel(context, label.Node, origin, background);
            else
            {
                context.FillRectangle(background, label.Rect, 3);
                context.DrawText(label.Name, origin);
            }
        }

        IEnumerable<(int X, int Y)> GetCells(Rect rect)
        {
            int left = (int)Math.Floor(rect.Left / cellSize);
            int right = (int)Math.Floor(rect.Right / cellSize);
            int top = (int)Math.Floor(rect.Top / cellSize);
            int bottom = (int)Math.Floor(rect.Bottom / cellSize);
            for (int x = left; x <= right; x++)
                for (int y = top; y <= bottom; y++)
                    yield return (x, y);
        }

        void Reserve(Rect rect, long? owner = null)
        {
            foreach (var key in GetCells(rect))
            {
                if (!cells.TryGetValue(key, out var bucket)) cells[key] = bucket = new();
                bucket.Add((rect, owner));
            }
        }

        bool Overlaps(Rect rect, long? owner = null)
        {
            foreach (var key in GetCells(rect))
                if (cells.TryGetValue(key, out var bucket))
                    foreach (var entry in bucket)
                        if ((owner is null || entry.Owner != owner) && entry.Rect.Intersects(rect)) return true;
            return false;
        }
    }

    public override void Render(DrawingContext context)
    {
        RefreshGraphLocalCaches();

        var bounds = Bounds;
        if (Graph is null || Graph.Nodes.Count == 0)
        {
            _nodeOverlayViews.Clear();
            _intelOverlayLinks.Clear();
            _nodeOverlayScroll.Clear();
            _overlayScrollBars.Clear();
            _messageHits.Clear();
            _hasVisibleMarquee = false;
            UpdateReportOverlayTimer();
            context.FillRectangle(BackgroundBrush, bounds);
            DrawCenteredText(context, "No map data loaded", bounds);
            return;
        }

        PrepareVisibleState(bounds);
        if (HasReducedIntelDetail)
        {
            _sovUpgradeIconHitTargets.Clear();
            _systemMarkClusterHits.Clear();
            DrawReducedIntelMap(context, bounds, GetIntelZoomPercent() >= 40);
            DrawReportOverlays(context); // Report halos and their hover cards still draw over the reduced map.
            return;
        }
        if (UseUniverseFastPath())
        {
            RenderUniverseFast(context, bounds);
            return;
        }

        if (!TryBlitStaticLayer(context, bounds))
        {
            DrawStaticScene(context, bounds);
        }

        DrawAnimatedOverlays(context, bounds);
        if (ViewMode == MapViewMode.UniverseRegions)
        {
            DrawRegionsOverviewLabels(context, bounds);
        }
        DrawReportOverlays(context);
    }

    private void RefreshGraphLocalCaches()
    {
        if (ReferenceEquals(_lastGraphForCaches, Graph))
        {
            return;
        }

        _lastGraphForCaches = Graph;
        _nodeLabelCache.Clear();
        _nodeSecondaryLabelCache.Clear();
        _regionLabelCache.Clear();
        _voronoiWorldPolygonsByNodeId.Clear();
        _voronoiWorldGeometriesByNodeId.Clear();
        _lastGraphForVoronoi = null;
        _lastVoronoiCacheKey = null;
        _indicatorOverlapCache.Clear();
        _overlayOverlapCache.Clear();
        _cachedJumpRouteNodeIds = null;
        _cachedJumpRangeInRangeNodeIds = null;
        CancelVoronoiBuild();
        RebuildGraphCaches();
        _universeSpatialGraph = null;
        _universeNodeIndex = null;
        _universeLinkIndex = null;
        _universeVoronoiIndex = null;
        _universeIndexedPolygonCount = -1;
        _regionCentroidGraph = null;
        _screenCameraZoom = double.NaN;
        _highlightBuiltSelected = null;
        _highlightBuiltGraph = null;
        _staticLayerDirty = true;
        _universeOverlayDirty = true;
        DisposeUniverseTiles();
    }

    private void PrepareVisibleState(Rect bounds)
    {
        if (Graph is null)
        {
            return;
        }

        (_indicatorExplorationOverlapByNodeId, _indicatorExplorationSourceNodeIds) =
            _indicatorOverlapCache.GetExplorationOverlap(Graph, IndicatorSovUpgradeFilterKeys);
        (_overlayExplorationOverlapByNodeId, _overlayExplorationSourceNodeIds) =
            _overlayOverlapCache.GetExplorationOverlap(Graph, OverlaySovUpgradeFilterKeys);
        EnsureJumpRangeCaches();
        EnsureJumpRouteCaches();
        ReplaceSet(_additionalSelectedSet, AdditionalSelectedNodeIds);
        ReplaceSet(_missingConnectionSet, MissingConnectionNodeIds);
        ReplaceSet(_lyCoveredSet, LyCoverageCoveredNodeIds);
        ReplaceSet(_lyUncoveredSet, LyCoverageUncoveredNodeIds);
        ReplaceSet(_crossRegionConnectorSet, CrossRegionConnectorNodeIds);

        if (ScreenCameraMatches())
        {
            return;
        }

        var plot = GetPlotMetrics();
        UpdateScreenPositions(plot, Bounds.Width / 2.0, Bounds.Height / 2.0);
        if (_lastPanPoint is null || !UseUniverseFastPath())
        {
            _hitTestGrid.Rebuild(_screenPositions, Graph.Nodes.Count, bounds.Size);
        }
    }

    private static void ReplaceSet(HashSet<long> set, IEnumerable<long>? source)
    {
        set.Clear();
        if (source is null)
        {
            return;
        }

        foreach (var id in source)
        {
            set.Add(id);
        }
    }

    private void EnsureJumpRangeCaches()
    {
        if (!ReferenceEquals(_cachedJumpRangeInRangeNodeIds, JumpRangeInRangeNodeIds) ||
            !ReferenceEquals(_cachedJumpRangeOriginNodeIds, JumpRangeOriginNodeIds))
        {
            (_jumpRangeOverlapByNodeId, _jumpRangeOriginNodeIds) =
                MapOverlapCalculator.BuildNodeOverlapCounts(JumpRangeInRangeNodeIds, JumpRangeOriginNodeIds);
            _cachedJumpRangeInRangeNodeIds = JumpRangeInRangeNodeIds;
            _cachedJumpRangeOriginNodeIds = JumpRangeOriginNodeIds;
        }

        if (!ReferenceEquals(_cachedJumpRangeOriginsDisplay, JumpRangeOriginsDisplay))
        {
            _jumpRangeOriginColorByNodeId = BuildJumpRangeOriginColorMap(JumpRangeOriginsDisplay);
            _cachedJumpRangeOriginsDisplay = JumpRangeOriginsDisplay;
        }
    }

    private void EnsureJumpRouteCaches()
    {
        if (ReferenceEquals(_cachedJumpRouteNodeIds, JumpRouteNodeIds) &&
            ReferenceEquals(_cachedJumpRouteSkippedNodeIds, JumpRouteSkippedNodeIds))
        {
            return;
        }

        _cachedJumpRouteNodeIds = JumpRouteNodeIds;
        _cachedJumpRouteSkippedNodeIds = JumpRouteSkippedNodeIds;
        _jumpRouteOrderedIds.Clear();
        _jumpRouteOrderByNodeId.Clear();
        _jumpRouteColorByNodeId.Clear();
        _jumpRouteLegs.Clear();
        _jumpRouteSkippedSet.Clear();
        if (JumpRouteNodeIds is not null)
        {
            _jumpRouteOrderedIds.AddRange(JumpRouteNodeIds);
        }

        if (JumpRouteSkippedNodeIds is not null)
        {
            foreach (var id in JumpRouteSkippedNodeIds)
            {
                _jumpRouteSkippedSet.Add(id);
            }
        }

        for (var i = 0; i < _jumpRouteOrderedIds.Count; i++)
        {
            if (!_jumpRouteOrderByNodeId.ContainsKey(_jumpRouteOrderedIds[i]))
            {
                _jumpRouteOrderByNodeId[_jumpRouteOrderedIds[i]] = i + 1;
                _jumpRouteColorByNodeId[_jumpRouteOrderedIds[i]] = GetJumpRouteStepColor(i, Math.Max(1, _jumpRouteOrderedIds.Count - 1));
            }
        }

        if (_jumpRouteOrderedIds.Count >= 2)
        {
            for (var i = 0; i < _jumpRouteOrderedIds.Count - 1; i++)
            {
                if (!_nodeIndexById.TryGetValue(_jumpRouteOrderedIds[i], out var fromIdx) ||
                    !_nodeIndexById.TryGetValue(_jumpRouteOrderedIds[i + 1], out var toIdx))
                {
                    continue;
                }

                _jumpRouteLegs.Add((fromIdx, toIdx, GetJumpRouteStepColor(i, _jumpRouteOrderedIds.Count - 1)));
            }
        }
    }

    private bool IsUniverseInteractionActive() =>
        _lastPanPoint is not null || DateTime.UtcNow < _universeWheelIdleUntil;

    private void ScheduleUniverseIdleBake(bool resetDeadline)
    {
        if (!UseUniverseFastPath() || _universeTileBuildFailed)
        {
            _universeIdleBakeTimer.Stop();
            return;
        }

        var now = DateTime.UtcNow;
        if (resetDeadline && _lastPanPoint is null)
        {
            _universeBakeNotBefore = now.AddMilliseconds(150);
        }

        var canPrefetchPan = _lastPanPoint is not null &&
                             !double.IsNaN(_bakedZoom) &&
                             Math.Abs(_zoom - _bakedZoom) < 1e-6;
        var next = canPrefetchPan
            ? now.AddMilliseconds(8)
            : _universeBakeNotBefore > _universeWheelIdleUntil
                ? _universeBakeNotBefore
                : _universeWheelIdleUntil;
        var delay = next > now ? next - now : TimeSpan.FromMilliseconds(8);
        _universeIdleBakeTimer.Interval = delay;
        _universeIdleBakeTimer.Start();
    }

    internal void OnUniverseIdleBakeTick()
    {
        _universeIdleBakeTimer.Stop();
        if (!UseUniverseFastPath())
        {
            return;
        }

        var prefetchingPan = _lastPanPoint is not null &&
                             !double.IsNaN(_bakedZoom) &&
                             Math.Abs(_zoom - _bakedZoom) < 1e-6;
        if (!prefetchingPan && IsUniverseInteractionActive())
        {
            ScheduleUniverseIdleBake(resetDeadline: false);
            return;
        }

        if (!prefetchingPan && DateTime.UtcNow < _universeBakeNotBefore)
        {
            ScheduleUniverseIdleBake(resetDeadline: false);
            return;
        }

        RefreshGraphLocalCaches();
        EnsureUniverseTileCamera(Bounds);
        if (!prefetchingPan && Math.Abs(_zoom - _bakedZoom) > 1e-6)
        {
            DisposeUniverseTiles();
            EnsureUniverseTileCamera(Bounds);
        }

        var missingTiles = GetUniverseTileKeys(1)
            .Where(key => !_universeTiles.ContainsKey(key))
            .OrderBy(key => GetUniverseTilePriority(key))
            .ToList();
        if (missingTiles.Count == 0)
        {
            return;
        }

        try
        {
            BakeUniverseTile(missingTiles[0]);
            EvictUniverseTiles();
            InvalidateVisual();
            if (NeedsUniverseRebake())
            {
                ScheduleUniverseIdleBake(resetDeadline: false);
            }
        }
        catch
        {
            // Keep the vector fallback visible and avoid a retry loop on allocation failure.
            _universeTileBuildFailed = true;
        }
    }

    private void EnsureUniverseTileCamera(Rect bounds)
    {
        var scaling = UniverseRenderScalingOverride ?? TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        if (!double.IsNaN(_bakedZoom) &&
            (Math.Abs(bounds.Width - _bakedViewport.Width) > 0.5 ||
             Math.Abs(bounds.Height - _bakedViewport.Height) > 0.5 ||
             Math.Abs(scaling - _bakedScaling) > 1e-6))
        {
            _universeSceneRevision++;
            DisposeUniverseTiles();
        }

        if (double.IsNaN(_bakedZoom))
        {
            _bakedZoom = _zoom;
            _bakedViewport = bounds.Size;
            _bakedScaling = scaling;
            _universeTileBuildFailed = false;
        }
    }

    private bool NeedsUniverseRebake()
    {
        if (!UseUniverseFastPath() || _universeTileBuildFailed)
        {
            return false;
        }

        if (double.IsNaN(_bakedZoom) || Math.Abs(_zoom - _bakedZoom) > 1e-6)
        {
            return true;
        }

        return GetUniverseTileKeys(1).Any(key => !_universeTiles.ContainsKey(key));
    }

    private List<(int X, int Y)> GetUniverseTileKeys(int ring)
    {
        var result = new List<(int X, int Y)>();
        if (double.IsNaN(_bakedZoom) || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return result;
        }

        var ratio = _zoom / _bakedZoom;
        var centerX = Bounds.Width * 0.5;
        var centerY = Bounds.Height * 0.5;
        var left = ((-centerX - _panOffset.X) / ratio) + centerX;
        var top = ((-centerY - _panOffset.Y) / ratio) + centerY;
        var right = ((Bounds.Width - centerX - _panOffset.X) / ratio) + centerX;
        var bottom = ((Bounds.Height - centerY - _panOffset.Y) / ratio) + centerY;
        var minX = (int)Math.Floor(left / UniverseTileSize) - ring;
        var maxX = (int)Math.Floor((right - 1e-6) / UniverseTileSize) + ring;
        var minY = (int)Math.Floor(top / UniverseTileSize) - ring;
        var maxY = (int)Math.Floor((bottom - 1e-6) / UniverseTileSize) + ring;
        for (var y = minY; y <= maxY; y++)
        {
            for (var x = minX; x <= maxX; x++)
            {
                result.Add((x, y));
            }
        }

        return result;
    }

    private double GetUniverseTilePriority((int X, int Y) key)
    {
        var destination = GetUniverseTileDestination(key);
        var dx = destination.Center.X - Bounds.Width * 0.5;
        var dy = destination.Center.Y - Bounds.Height * 0.5;
        return dx * dx + dy * dy;
    }

    private Rect GetUniverseTileDestination((int X, int Y) key)
    {
        var ratio = _zoom / _bakedZoom;
        var centerX = Bounds.Width * 0.5;
        var centerY = Bounds.Height * 0.5;
        return new Rect(
            ((key.X * UniverseTileSize - centerX) * ratio) + centerX + _panOffset.X,
            ((key.Y * UniverseTileSize - centerY) * ratio) + centerY + _panOffset.Y,
            UniverseTileSize * ratio,
            UniverseTileSize * ratio);
    }

    private void RenderUniverseFast(DrawingContext context, Rect bounds)
    {
        EnsureUniverseTileCamera(bounds);
        var visibleTiles = GetUniverseTileKeys(0);
        if (_universeTiles.Count == 0)
        {
            DrawStaticScene(context, bounds);
            DrawAnimatedOverlays(context, bounds);
            DrawReportOverlays(context);
            if (NeedsUniverseRebake() && !_universeIdleBakeTimer.IsEnabled)
            {
                ScheduleUniverseIdleBake(resetDeadline: false);
            }
            return;
        }

        var viewport = new Rect(bounds.Size);
        context.FillRectangle(BackgroundBrush, viewport);
        using (context.PushClip(viewport))
        {
            foreach (var key in visibleTiles)
            {
                var destination = GetUniverseTileDestination(key);
                if (_universeTiles.TryGetValue(key, out var tile) && tile.Revision == _universeSceneRevision)
                {
                    tile.LastUse = ++_universeTileUse;
                    if (tile.Bitmap is not null)
                    {
                        var inset = UniverseTileGutter * _bakedScaling;
                        context.DrawImage(tile.Bitmap,
                            new Rect(inset, inset, UniverseTileSize * _bakedScaling, UniverseTileSize * _bakedScaling),
                            destination);
                    }
                }
                else
                {
                    DrawUniverseBaseFallback(context, destination.Intersect(viewport));
                }
            }

            DrawUniverseOverlayLayer(context, bounds);
            DrawAnimatedOverlays(context, bounds);
            DrawReportOverlays(context);
        }

        if (NeedsUniverseRebake() && !_universeIdleBakeTimer.IsEnabled)
        {
            ScheduleUniverseIdleBake(resetDeadline: false);
        }
    }

    private void DrawUniverseOverlayLayer(DrawingContext context, Rect bounds)
    {
        if (!EnsureUniverseOverlayLayer(bounds) || _universeOverlayLayer is null)
        {
            _universeOverlayOnly = true;
            try
            {
                DrawStaticScene(context, bounds);
            }
            finally
            {
                _universeOverlayOnly = false;
            }
            return;
        }

        DrawRenderTarget(context, _universeOverlayLayer, new Rect(bounds.Size));
    }

    private bool EnsureUniverseOverlayLayer(Rect bounds)
    {
        if (bounds.Width < 2 || bounds.Height < 2)
        {
            return false;
        }

        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        var pixelSize = new PixelSize(
            Math.Max(1, (int)Math.Ceiling(bounds.Width * scaling)),
            Math.Max(1, (int)Math.Ceiling(bounds.Height * scaling)));
        if (!_universeOverlayDirty &&
            _universeOverlayLayer is not null &&
            _universeOverlayLayer.PixelSize == pixelSize)
        {
            return true;
        }

        try
        {
            if (_universeOverlayLayer is null || _universeOverlayLayer.PixelSize != pixelSize)
            {
                _universeOverlayLayer?.Dispose();
                _universeOverlayLayer = new RenderTargetBitmap(pixelSize, new Vector(96 * scaling, 96 * scaling));
            }

            using (var ctx = _universeOverlayLayer.CreateDrawingContext(true))
            {
                _universeOverlayOnly = true;
                try
                {
                    DrawStaticScene(ctx, bounds);
                }
                finally
                {
                    _universeOverlayOnly = false;
                }
            }

            _universeOverlayDirty = false;
            return true;
        }
        catch
        {
            DisposeUniverseOverlayLayer();
            return false;
        }
    }

    private void DisposeUniverseOverlayLayer()
    {
        _universeOverlayLayer?.Dispose();
        _universeOverlayLayer = null;
        _universeOverlayDirty = true;
    }

    private void DrawUniverseBaseFallback(DrawingContext context, Rect screenRect)
    {
        if (screenRect.Width <= 0 || screenRect.Height <= 0)
        {
            return;
        }

        _universeBaseFallbackCount++;

        var plot = GetPlotMetrics();
        var centerX = Bounds.Width * 0.5;
        var centerY = Bounds.Height * 0.5;
        using (context.PushClip(screenRect))
        using (context.PushTransform(Matrix.CreateTranslation(screenRect.X, screenRect.Y)))
        {
            DrawCachedUniverseScene(
                context,
                new Rect(0, 0, screenRect.Width, screenRect.Height),
                WorldToTileMatrix(plot, centerX, centerY, _zoom,
                    screenRect.X - _panOffset.X, screenRect.Y - _panOffset.Y),
                screenRect.X - _panOffset.X,
                screenRect.Y - _panOffset.Y,
                centerX,
                centerY);
        }
    }

    private void BakeUniverseTile((int X, int Y) key)
    {
        var scaling = _bakedScaling;
        var plot = GetPlotMetrics();
        var centerX = Bounds.Width * 0.5;
        var centerY = Bounds.Height * 0.5;
        var originX = key.X * UniverseTileSize - UniverseTileGutter;
        var originY = key.Y * UniverseTileSize - UniverseTileGutter;
        var tileRect = new Rect(0, 0, UniverseTileSize + 2 * UniverseTileGutter,
            UniverseTileSize + 2 * UniverseTileGutter);
        EnsureUniverseSpatialIndex();
        var worldBounds = GetUniverseTileWorldBounds(plot, originX, originY, tileRect, 48);
        if (_universeNodeIndex!.Query(worldBounds).Count == 0 &&
            _universeLinkIndex!.Query(worldBounds).Count == 0 &&
            (NodeBackgroundColorMode == MapNodeColorMode.None ||
             _universeVoronoiIndex!.Query(worldBounds).Count == 0))
        {
            _universeTiles[key] = new UniverseMapTile(null)
            {
                LastUse = ++_universeTileUse,
                Revision = _universeSceneRevision
            };
            _universeTileBuildCount++;
            return;
        }

        var pixelSize = GetUniverseTilePixelSize(scaling);
        var bitmap = new RenderTargetBitmap(pixelSize, new Vector(96 * scaling, 96 * scaling));
        try
        {
            using (var tileContext = bitmap.CreateDrawingContext(true))
            {
                DrawCachedUniverseScene(
                    tileContext,
                    tileRect,
                    WorldToTileMatrix(plot, centerX, centerY, _bakedZoom, originX, originY),
                    originX,
                    originY,
                    centerX,
                    centerY);
            }

            _universeTiles[key] = new UniverseMapTile(bitmap)
            {
                LastUse = ++_universeTileUse,
                Revision = _universeSceneRevision
            };
            _universeTileBuildCount++;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    internal static PixelSize GetUniverseTilePixelSize(double scaling) => new(
        Math.Max(1, (int)Math.Ceiling((UniverseTileSize + 2 * UniverseTileGutter) * scaling)),
        Math.Max(1, (int)Math.Ceiling((UniverseTileSize + 2 * UniverseTileGutter) * scaling)));

    private void EvictUniverseTiles()
    {
        var scaling = _bakedScaling;
        var tilePixels = GetUniverseTilePixelSize(scaling).Width;
        var ringBytes = GetUniverseTileKeys(1).Count * tilePixels * tilePixels * 4;
        var budget = Math.Max(
            128L * 1024 * 1024,
            ringBytes);
        var ring = GetUniverseTileKeys(1).ToHashSet();
        foreach (var key in _universeTiles.Where(entry => entry.Value.Bitmap is null && !ring.Contains(entry.Key))
                     .Select(entry => entry.Key).ToList())
        {
            _universeTiles.Remove(key);
        }

        var keep = GetUniverseTileKeys(0).ToHashSet();
        var entries = _universeTiles.Select(entry => (
            entry.Key,
            Bytes: entry.Value.Bitmap is null ? 0L :
                (long)entry.Value.Bitmap.PixelSize.Width * entry.Value.Bitmap.PixelSize.Height * 4,
            entry.Value.LastUse)).ToList();
        foreach (var key in SelectUniverseTilesForEviction(entries, keep, budget))
        {
            _universeTiles[key].Dispose();
            _universeTiles.Remove(key);
        }
    }

    internal static IReadOnlyList<(int X, int Y)> SelectUniverseTilesForEviction(
        IReadOnlyList<((int X, int Y) Key, long Bytes, long LastUse)> entries,
        ISet<(int X, int Y)> visible,
        long budget)
    {
        var used = entries.Sum(entry => entry.Bytes);
        var evictions = new List<(int X, int Y)>();
        foreach (var entry in entries.Where(entry => !visible.Contains(entry.Key)).OrderBy(entry => entry.LastUse))
        {
            if (used <= budget)
            {
                break;
            }

            used -= entry.Bytes;
            evictions.Add(entry.Key);
        }

        return evictions;
    }

    private static double PanFreeScreenX(double worldX, PlotMetrics plot, double viewCenterX, double zoom)
    {
        var x = plot.OriginX + (worldX * plot.Width);
        return ((x - viewCenterX) * zoom) + viewCenterX;
    }

    private static double PanFreeScreenY(double worldY, PlotMetrics plot, double viewCenterY, double zoom)
    {
        var y = plot.OriginY + (worldY * plot.Height);
        return ((y - viewCenterY) * zoom) + viewCenterY;
    }

    private static Matrix WorldToTileMatrix(
        PlotMetrics plot,
        double viewCenterX,
        double viewCenterY,
        double zoom,
        double originX,
        double originY)
    {
        var scaleX = plot.Width * zoom;
        var scaleY = plot.Height * zoom;
        var offsetX = ((plot.OriginX - viewCenterX) * zoom) + viewCenterX - originX;
        var offsetY = ((plot.OriginY - viewCenterY) * zoom) + viewCenterY - originY;
        return new Matrix(scaleX, 0, 0, scaleY, offsetX, offsetY);
    }
    private bool TryBlitStaticLayer(DrawingContext context, Rect bounds)
    {
        if (!EnsureStaticLayer(bounds) || _staticLayer is null)
        {
            return false;
        }

        DrawRenderTarget(context, _staticLayer, new Rect(bounds.Size));
        return true;
    }

    private static void DrawRenderTarget(DrawingContext context, RenderTargetBitmap bitmap, Rect destination)
    {
        // DrawImage's source rect is in device pixels. Bitmap.Size is DIPs, so on a scaled
        // display that samples only the top-left of the texture and shifts the painted map
        // away from hit-testing and the live overlays.
        context.DrawImage(
            bitmap,
            new Rect(0, 0, bitmap.PixelSize.Width, bitmap.PixelSize.Height),
            destination);
    }

    private bool EnsureStaticLayer(Rect bounds)
    {
        if (bounds.Width < 2 || bounds.Height < 2)
        {
            return false;
        }

        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        var pixelSize = new PixelSize(
            Math.Max(1, (int)Math.Ceiling(bounds.Width * scaling)),
            Math.Max(1, (int)Math.Ceiling(bounds.Height * scaling)));
        if (!_staticLayerDirty &&
            _staticLayer is not null &&
            _staticLayer.PixelSize == pixelSize)
        {
            return true;
        }

        try
        {
            if (_staticLayer is null || _staticLayer.PixelSize != pixelSize)
            {
                _staticLayer?.Dispose();
                _staticLayer = new RenderTargetBitmap(pixelSize, new Vector(96 * scaling, 96 * scaling));
            }

            using (var ctx = _staticLayer.CreateDrawingContext(true))
            {
                DrawStaticScene(ctx, bounds);
            }

            _staticLayerDirty = false;
            return true;
        }
        catch
        {
            DisposeStaticLayer();
            return false;
        }
    }

    internal void DrawStaticScene(DrawingContext context, Rect bounds)
    {
        var drawInteractive = true;
        if (drawInteractive)
        {
            _intelOverlayLinks.Clear();
            _nodeOverlayViews.Clear();
            _overlayScrollBars.Clear();
            _messageHits.Clear();
            _hasVisibleMarquee = false;
            _sovUpgradeIconHitTargets.Clear();
        }

        if (!_universeOverlayOnly)
        {
            context.FillRectangle(BackgroundBrush, bounds);
        }

        var plot = GetPlotMetrics();
        if (ShowEditorGrid)
        {
            DrawEditorGrid(context, plot);
        }

        var renderVoronoiBackground = NodeBackgroundColorMode != MapNodeColorMode.None && _zoom >= GetVoronoiZoomThreshold();
        if (renderVoronoiBackground && _voronoiWorldGeometriesByNodeId.Count == 0)
        {
            EnsureVoronoiWorldPolygons();
        }

        if (!_universeOverlayOnly && renderVoronoiBackground && _voronoiWorldGeometriesByNodeId.Count > 0)
        {
                const double margin = 220;
                var worldToScreen = GetWorldToScreenMatrix(plot);
                var worldScale = Math.Max(1e-9, ((plot.Width + plot.Height) * 0.5) * _zoom);
                var voronoiBorderPen = _penCache.Get(Color.Parse("#AA0C0C0E"), 0.8 / worldScale);
                _visibleVoronoiNodeIndexes.Clear();

                using (context.PushTransform(worldToScreen))
                {
                    for (var i = 0; i < Graph!.Nodes.Count; i++)
                    {
                        var centerPoint = _screenPositions[i];
                        if (!IsPointVisible(centerPoint, bounds, margin))
                        {
                            continue;
                        }

                        _visibleVoronoiNodeIndexes.Add(i);
                        DrawVoronoiCellWorld(context, Graph.Nodes[i], voronoiBorderPen);
                    }
                }

                foreach (var index in _visibleVoronoiNodeIndexes)
                {
                    var holeRadius = 10.8 * GetUniverseNodeZoomScale();
                    context.DrawEllipse(NodeHoleBrush, null, _screenPositions[index], holeRadius, holeRadius);
                }
        }

        if (_universeOverlayOnly)
        {
            EnsureUniverseHighlightOverlay();
            var worldScale = Math.Max(1e-9, ((plot.Width + plot.Height) * 0.5) * _zoom);
            using (context.PushTransform(GetWorldToScreenMatrix(plot)))
            {
                foreach (var (geometry, pen) in _highlightLinkBatches)
                {
                    context.DrawGeometry(null, ScaleWorldPen(pen, worldScale), geometry);
                }
            }
        }

        foreach (var link in Graph!.Links)
        {
            if (_universeOverlayOnly)
            {
                break;
            }

            if (!_nodeIndexById.TryGetValue(link.FromId, out var fromIndex) ||
                !_nodeIndexById.TryGetValue(link.ToId, out var toIndex))
            {
                continue;
            }

            var from = _screenPositions[fromIndex];
            var to = _screenPositions[toIndex];

            if (!IsSegmentPotentiallyVisible(from, to, bounds, 48))
            {
                continue;
            }

            var isSelectedLink = drawInteractive &&
                                 SelectedNodeId is not null &&
                                 (link.FromId == SelectedNodeId.Value || link.ToId == SelectedNodeId.Value);
            var isHoveredLink = drawInteractive &&
                                _hoveredNodeId is not null &&
                                (link.FromId == _hoveredNodeId.Value || link.ToId == _hoveredNodeId.Value);
            var isSearchConstellationLink = drawInteractive &&
                                            _searchHighlightedConstellationId is not null &&
                                            _nodeById.TryGetValue(link.FromId, out var fromNodeForSearchConstellation) &&
                                            _nodeById.TryGetValue(link.ToId, out var toNodeForSearchConstellation) &&
                                            fromNodeForSearchConstellation.ConstellationId == _searchHighlightedConstellationId.Value &&
                                            toNodeForSearchConstellation.ConstellationId == _searchHighlightedConstellationId.Value;
            var isSearchRegionLink = drawInteractive &&
                                     _searchHighlightedRegionId is not null &&
                                     _nodeById.TryGetValue(link.FromId, out var fromNodeForSearchRegion) &&
                                     _nodeById.TryGetValue(link.ToId, out var toNodeForSearchRegion) &&
                                     (fromNodeForSearchRegion.RegionId == _searchHighlightedRegionId.Value ||
                                      toNodeForSearchRegion.RegionId == _searchHighlightedRegionId.Value);
            var activeRegionId = _selectedRegionId ?? _hoveredRegionId;
            var isRegionLink = drawInteractive &&
                               activeRegionId is not null &&
                               _nodeById.TryGetValue(link.FromId, out var fromNodeForRegion) &&
                               _nodeById.TryGetValue(link.ToId, out var toNodeForRegion) &&
                               (fromNodeForRegion.RegionId == activeRegionId.Value || toNodeForRegion.RegionId == activeRegionId.Value);

            var basePen = GetLinkPen(LinksPen, SameConstellationPen, SameRegionPen, CrossRegionPen, link, _nodeById);
            var pen = isSearchConstellationLink
                ? HighlightedSearchConstellationPen
                : isSelectedLink || isHoveredLink || isSearchRegionLink
                    ? GetHighlightedPen(basePen, LinksPen, SameConstellationPen, SameRegionPen, CrossRegionPen, HighlightedDefaultPen, HighlightedSameConstellationPen, HighlightedSameRegionPen, HighlightedCrossRegionPen)
                    : isRegionLink
                        ? GetHighlightedPen(basePen, LinksPen, SameConstellationPen, SameRegionPen, CrossRegionPen, RegionEmphasisDefaultPen, RegionEmphasisSameConstellationPen, RegionEmphasisSameRegionPen, RegionEmphasisCrossRegionPen)
                        : ApplyLinkFade(basePen);

            context.DrawLine(pen, from, to);
        }

        if (ShowAnsiblexNetwork &&
            ViewMode != MapViewMode.UniverseRegions &&
            AnsiblexLinks is not null)
        {
            foreach (var link in AnsiblexLinks)
            {
                if (!_nodeIndexById.TryGetValue(link.FromId, out var fromIndex) ||
                    !_nodeIndexById.TryGetValue(link.ToId, out var toIndex))
                {
                    continue;
                }

                var from = _screenPositions[fromIndex];
                var to = _screenPositions[toIndex];
                if (!IsSegmentPotentiallyVisible(from, to, bounds, 64))
                {
                    continue;
                }

                var isSelectedLink = drawInteractive &&
                                     SelectedNodeId is not null &&
                                     (link.FromId == SelectedNodeId.Value || link.ToId == SelectedNodeId.Value);
                var isHoveredLink = drawInteractive &&
                                    _hoveredNodeId is not null &&
                                    (link.FromId == _hoveredNodeId.Value || link.ToId == _hoveredNodeId.Value);
                DrawCurvedAnsiblexLink(context, from, to, link, highlighted: isSelectedLink || isHoveredLink, animate: false);
            }
        }

        var labelBudget = GetLabelBudget();
        var shouldShowInlineLabels = ShouldShowInlineLabels(plot);
        foreach (var (fromIdx, toIdx, legColor) in _jumpRouteLegs)
        {
            context.DrawLine(_penCache.Get(legColor, 2.5), _screenPositions[fromIdx], _screenPositions[toIdx]);
        }

        if (ViewMode == MapViewMode.UniverseRegions)
        {
            return;
        }

        var labelsDrawn = 0;

        for (var i = 0; i < Graph.Nodes.Count; i++)
        {
            var node = Graph.Nodes[i];
            var p = _screenPositions[i];

            if (!IsPointVisible(p, bounds, 24))
            {
                continue;
            }

            var isSelected = drawInteractive && (SelectedNodeId == node.Id || _additionalSelectedSet.Contains(node.Id));
            var isHovered = drawInteractive && _hoveredNodeId == node.Id;
            var isSearchHighlighted = drawInteractive && (_searchHighlightedNodeId == node.Id ||
                                      (_searchHighlightedConstellationId is not null && node.ConstellationId == _searchHighlightedConstellationId.Value) ||
                                      (_searchHighlightedRegionId is not null && node.RegionId == _searchHighlightedRegionId.Value));
            var activeRegionId = _selectedRegionId ?? _hoveredRegionId;
            var isInActiveRegion = activeRegionId is not null && node.RegionId == activeRegionId.Value;
            var isSelectedRegionNode = _selectedRegionId is not null && node.RegionId == _selectedRegionId.Value;
            var radius = GetMapNodeRadius(isSelected, isHovered, isSearchHighlighted);
            var brush = isSelected
                ? SelectedBrush
                : isHovered
                    ? HoveredBrush
                    : isSearchHighlighted
                        ? SelectedBrush
                            : isSelectedRegionNode
                                ? SelectedBrush
                                : isInActiveRegion
                                    ? RegionSelectedBrush
                                : ShowEditorGrid && _crossRegionConnectorSet.Contains(node.Id)
                                        ? EditorCrossRegionConnectorBrush
                                        : GetCachedBrush(GetNodeBaseColor(node, NodeColorMode));

            var bodyHighlighted = isSelected || isHovered || isSearchHighlighted || isInActiveRegion || isSelectedRegionNode;
            if (!_universeOverlayOnly || bodyHighlighted)
            {
                if (bodyHighlighted || !IsDimmedRegionNode(node))
                {
                    DrawMapNodeBody(context, brush, NodeOutlinePen, p, radius, node);
                }
                else
                {
                    using var dimmed = context.PushOpacity(DimmedRegionOpacity);
                    DrawMapNodeBody(context, brush, NodeOutlinePen, p, radius, node);
                }
            }

            var hostileScoreForNode = 0;
            var hasHostileScore = IntelHostileScoresByNodeId is not null &&
                                  IntelHostileScoresByNodeId.TryGetValue(node.Id, out hostileScoreForNode) &&
                                  hostileScoreForNode > 0;
            if (hasHostileScore)
            {
                IReadOnlyList<string> intelRingIcons = ["crosshair"];
                if (IntelIconKeysByNodeId is not null &&
                    IntelIconKeysByNodeId.TryGetValue(node.Id, out var configuredIcons) &&
                    configuredIcons.Count > 0)
                {
                    intelRingIcons = configuredIcons;
                }

                DrawIntelRingWithIcons(context, p, radius, intelRingIcons, hostileScoreForNode, shouldShowInlineLabels && !EnableIntelRingAnimations);
            }
            if (ShowMissingConnectionMarkers &&
                _missingConnectionSet.Contains(node.Id) &&
                (ViewMode == MapViewMode.Region || ShowEditorGrid))
            {
                var ringRadius = radius + 2.7;
                context.DrawEllipse(null, MissingConnectionRingPen, p, ringRadius, ringRadius);
            }
            if (_jumpRangeOverlapByNodeId.TryGetValue(node.Id, out var jumpRangeOverlapCount) &&
                jumpRangeOverlapCount > 0)
            {
                var inRangeRadius = radius + 3.6;
                if (JumpRangeMembershipByNodeId is not null &&
                    JumpRangeMembershipByNodeId.TryGetValue(node.Id, out var sourceOriginIds) &&
                    sourceOriginIds.Count > 0)
                {
                    DrawJumpRangeSegments(context, p, inRangeRadius, sourceOriginIds);
                }
                else
                {
                    context.DrawEllipse(null, JumpRangeInRangeRingPen, p, inRangeRadius, inRangeRadius);
                }
            }
            if (_jumpRangeOriginNodeIds.Contains(node.Id))
            {
                context.DrawEllipse(null, JumpRangeOriginRingPen, p, radius + 6.2, radius + 6.2);
            }
            if (ShowAnsiblexNetwork &&
                ShowAnsiblexCapitalRing &&
                AnsiblexCapitalSystemId is long capitalId &&
                node.Id == capitalId)
            {
                context.DrawEllipse(null, AnsiblexCapitalRingPen, p, radius + 5.4, radius + 5.4);
            }
            if (_lyCoveredSet.Contains(node.Id))
            {
                var coveredRadius = radius + 7.8;
                context.DrawEllipse(null, LyCoverageCoveredRingPen, p, coveredRadius, coveredRadius);
            }
            if (_lyUncoveredSet.Contains(node.Id))
            {
                var uncoveredRadius = radius + 9.8;
                context.DrawEllipse(null, LyCoverageUncoveredRingPen, p, uncoveredRadius, uncoveredRadius);
            }
            if (_jumpRouteOrderByNodeId.ContainsKey(node.Id))
            {
                var routeRadius = radius + 20.2;
                var routeColor = _jumpRouteColorByNodeId.TryGetValue(node.Id, out var nodeRouteColor) ? nodeRouteColor : Color.Parse("#63D3FF");
                var routePen = _penCache.Get(routeColor, 1.9);
                context.DrawEllipse(null, routePen, p, routeRadius, routeRadius);
                if (_jumpRouteOrderByNodeId.TryGetValue(node.Id, out var order))
                {
                    var numberLabel = CreateMapText(
                        order.ToString(CultureInfo.InvariantCulture),
                        MapTypography.SecondarySize,
                        JumpRouteNumberTextBrush,
                        FontWeight.SemiBold);
                    var bubbleRadius = Math.Max(7.2, numberLabel.Width / 2 + 3);
                    var bubbleHeight = Math.Max(7.2, numberLabel.Height / 2 + 1);
                    var bubbleCenter = new Point(p.X + routeRadius + 5.0, p.Y - routeRadius - 4.0);
                    context.DrawEllipse(GetCachedBrush(routeColor), null, bubbleCenter, bubbleRadius, bubbleHeight);
                    context.DrawText(
                        numberLabel,
                        new Point(
                            bubbleCenter.X - (numberLabel.Width / 2),
                            bubbleCenter.Y - (numberLabel.Height / 2)));
                }
            }
            if (_jumpRouteSkippedSet.Contains(node.Id))
            {
                var skippedRadius = radius + 23.4;
                context.DrawEllipse(null, JumpRouteSkippedRingPen, p, skippedRadius, skippedRadius);
            }
        }

        DrawUserSystemMarks(context, bounds);

        for (var i = 0; i < Graph.Nodes.Count; i++)
        {
            var node = Graph.Nodes[i];
            var p = _screenPositions[i];
            if (!IsPointVisible(p, bounds, 24))
            {
                continue;
            }

            var isSelected = drawInteractive && (SelectedNodeId == node.Id || _additionalSelectedSet.Contains(node.Id));
            var isHovered = drawInteractive && _hoveredNodeId == node.Id;
            var radius = GetMapNodeRadius(isSelected, isHovered);
            var badgeY = p.Y - radius - 9.0;
            if (AlwaysShowHubWormholes && node.HubWormholeConnections.Count > 0)
            {
                switch (HubWormholeMarkerMode)
                {
                    case HubWormholeMarkerMode.Ring:
                        DrawHubWormholeRing(context, p, node, radius);
                        break;
                    case HubWormholeMarkerMode.Halo:
                        DrawHubWormholeHalo(context, p, node, radius);
                        break;
                    default:
                    {
                        var wormholeSize = MeasureHubWormholeBadge(node);
                        var wormholeTopLeft = new Point(p.X - radius - NodeBadgeGap - wormholeSize.Width, badgeY);
                        DrawHubWormholeBeacon(context, wormholeTopLeft, node);
                        break;
                    }
                }
            }
            var hasHubWormholeBadge = AlwaysShowHubWormholes &&
                                      node.HubWormholeConnections.Count > 0 &&
                                      HubWormholeMarkerMode == HubWormholeMarkerMode.Badge;
            if (AlwaysShowIncursions && node.HasActiveIncursion)
            {
                var incursionSize = 12.0;
                var incursionX = p.X - radius - NodeBadgeGap - incursionSize;
                if (hasHubWormholeBadge)
                {
                    var wormholeSize = MeasureHubWormholeBadge(node);
                    incursionX -= NodeBadgeGap + wormholeSize.Width;
                }

                DrawIncursionBeacon(context, new Point(incursionX, badgeY));
            }
            if (AlwaysShowPharoluxCynoBeacons && node.HasPharoluxCynoBeacon)
            {
                DrawPharoluxCynoBeaconMarker(context, new Point(p.X, p.Y - radius - 5));
            }
            if (ShowIndicatorCharacterPresence &&
                (ActiveCharacterNodeId == node.Id ||
                 (CharacterPresenceCountsByNodeId is not null &&
                  CharacterPresenceCountsByNodeId.TryGetValue(node.Id, out var localCharacterCount) &&
                  localCharacterCount > 0)))
            {
                // Orange = one of your characters is here, green = the active character's system.
                var ringRadius = radius + 3.5;
                var ringPen = ActiveCharacterNodeId == node.Id ? ActiveCharacterRingPen : CharacterPresenceRingPen;
                context.DrawEllipse(null, ringPen, p, ringRadius, ringRadius);
                // The names no longer ride beside the ring: they appear in DrawCharacterPresenceBox on mouse-over.
            }

            var labelVisibilityMargin = ViewMode == MapViewMode.Universe ? 180 : 96;
            var suppressInlineLabel =
                (SelectedNodeId is not null && node.Id == SelectedNodeId.Value) ||
                (_hoveredNodeId is not null && node.Id == _hoveredNodeId.Value);
            if (ViewMode != MapViewMode.Universe && drawInteractive &&
                !suppressInlineLabel &&
                (shouldShowInlineLabels || isSelected || isHovered) &&
                labelsDrawn < labelBudget &&
                IsPointVisible(p, bounds, labelVisibilityMargin))
            {
                var labelOrigin = GetNodeLabelOrigin(p);
                DrawIndicatorLabel(context, node, labelOrigin);
                labelsDrawn++;
            }
        }

        if (ViewMode == MapViewMode.Universe && drawInteractive)
        {
            // Below the old hard threshold labels now stay queued so they can dissolve smoothly
            // with the zoom fade instead of popping off in one frame.
            if (UseIntelZoomDetailBands)
                DrawBelowDotIntelLabels(context, bounds, reduced: false);
            else
                DrawUniverseSystemLabels(context, bounds, GetUniverseLabelFadeAlpha() > 0, labelBudget);
        }

        if (!drawInteractive)
        {
            return;
        }

        DrawHoveredSystemMarkClusterOverlay(context, bounds);

        if (ShouldShowUniverseRegionLabels())
        {
            DrawUniverseRegionLabels(context);
        }
    }

    private void DrawRegionsOverviewLabels(DrawingContext context, Rect bounds)
    {
        if (Graph is null)
        {
            return;
        }

        for (var i = 0; i < Graph.Nodes.Count; i++)
        {
            var center = _screenPositions[i];
            if (!IsPointVisible(center, bounds, 24))
            {
                continue;
            }

            var node = Graph.Nodes[i];
            var isSelected = SelectedNodeId == node.Id || _additionalSelectedSet.Contains(node.Id);
            var isHovered = _hoveredNodeId == node.Id;
            var text = CreateMapText(node.Name, 12.5, Brushes.White, FontWeight.Medium);
            var baseColor = GetUniverseRegionOwnerColor(node.RegionName ?? node.Name);
            var fillColor = isSelected
                ? BlendColors(baseColor, Color.Parse("#FFFFFF"), 0.24)
                : isHovered
                    ? BlendColors(baseColor, Color.Parse("#FFFFFF"), 0.14)
                    : baseColor;
            var bgColor = BlendColors(fillColor, Color.Parse("#0B1220"), 0.68);
            var borderColor = isSelected
                ? BlendColors(baseColor, Color.Parse("#FFFFFF"), 0.48)
                : isHovered
                    ? BlendColors(baseColor, Color.Parse("#FFFFFF"), 0.32)
                    : BlendColors(baseColor, Color.Parse("#000000"), 0.16);
            var rect = GetUniverseRegionNodeRect(node, center, isHovered ? 1.04 : 1.0);

            context.FillRectangle(GetCachedBrush(Color.FromArgb(110, bgColor.R, bgColor.G, bgColor.B)), rect.Inflate(1), 6);
            context.FillRectangle(GetCachedBrush(bgColor), rect, 5);
            context.DrawRectangle(new Pen(GetCachedBrush(borderColor), isSelected ? 1.9 : 1.35), rect, 5);
            context.DrawText(text, new Point(center.X - (text.Width / 2), center.Y - (text.Height / 2)));
        }
    }

    private void EnsureUniverseSpatialIndex()
    {
        if (Graph is null)
        {
            return;
        }

        if (!ReferenceEquals(_universeSpatialGraph, Graph))
        {
            _universeSpatialGraph = Graph;
            _universeNodeIndex = new STRtree<int>();
            _universeLinkIndex = new STRtree<int>();
            for (var i = 0; i < Graph.Nodes.Count; i++)
            {
                var node = Graph.Nodes[i];
                _universeNodeIndex.Insert(new NtsEnvelope(node.X, node.X, node.Y, node.Y), i);
            }

            for (var i = 0; i < Graph.Links.Count; i++)
            {
                var link = Graph.Links[i];
                if (_nodeById.TryGetValue(link.FromId, out var from) &&
                    _nodeById.TryGetValue(link.ToId, out var to))
                {
                    _universeLinkIndex.Insert(
                        new NtsEnvelope(
                            Math.Min(from.X, to.X), Math.Max(from.X, to.X),
                            Math.Min(from.Y, to.Y), Math.Max(from.Y, to.Y)),
                        i);
                }
            }

            _universeNodeIndex.Build();
            _universeLinkIndex.Build();
            _universeVoronoiIndex = null;
            _universeIndexedPolygonCount = -1;
        }

        if (_universeVoronoiIndex is not null &&
            _universeIndexedPolygonCount == _voronoiWorldPolygonsByNodeId.Count)
        {
            return;
        }

        _universeVoronoiIndex = new STRtree<long>();
        foreach (var (nodeId, polygon) in _voronoiWorldPolygonsByNodeId)
        {
            if (polygon.Count < 3)
            {
                continue;
            }

            _universeVoronoiIndex.Insert(
                new NtsEnvelope(
                    polygon.Min(point => point.X), polygon.Max(point => point.X),
                    polygon.Min(point => point.Y), polygon.Max(point => point.Y)),
                nodeId);
        }

        _universeVoronoiIndex.Build();
        _universeIndexedPolygonCount = _voronoiWorldPolygonsByNodeId.Count;
    }

    private NtsEnvelope GetUniverseTileWorldBounds(
        PlotMetrics plot, double originX, double originY, Rect tileRect, double pixelMargin)
    {
        var centerX = Bounds.Width * 0.5;
        var centerY = Bounds.Height * 0.5;
        double WorldX(double localX) =>
            ((((originX + localX - centerX) / _zoom) + centerX) - plot.OriginX) / plot.Width;
        double WorldY(double localY) =>
            ((((originY + localY - centerY) / _zoom) + centerY) - plot.OriginY) / plot.Height;
        return new NtsEnvelope(
            WorldX(-pixelMargin), WorldX(tileRect.Width + pixelMargin),
            WorldY(-pixelMargin), WorldY(tileRect.Height + pixelMargin));
    }

    private void DrawCachedUniverseScene(
        DrawingContext context,
        Rect clearRect,
        Matrix worldToLocal,
        double originX,
        double originY,
        double viewCenterX,
        double viewCenterY)
    {
        context.FillRectangle(BackgroundBrush, clearRect);
        if (Graph is null)
        {
            return;
        }

        EnsureUniverseSpatialIndex();
        var plot = GetPlotMetrics();
        var worldScale = Math.Max(1e-9, ((plot.Width + plot.Height) * 0.5) * _zoom);
        var polygonBounds = GetUniverseTileWorldBounds(plot, originX, originY, clearRect, 2);
        if (NodeBackgroundColorMode != MapNodeColorMode.None &&
            _universeVoronoiIndex is not null)
        {
            var borderPen = ScaleWorldPen(
                new Pen(new ImmutableSolidColorBrush(Color.Parse("#AA0C0C0E")), 0.8),
                worldScale);
            using (context.PushTransform(worldToLocal))
            {
                foreach (var nodeId in _universeVoronoiIndex.Query(polygonBounds))
                {
                    if (_nodeById.TryGetValue(nodeId, out var node) &&
                        _voronoiWorldGeometriesByNodeId.TryGetValue(nodeId, out var geometry) &&
                        HasVoronoiFill(node))
                    {
                        context.DrawGeometry(GetVoronoiFill(node), borderPen, geometry);
                    }
                }
            }
        }

        var nodeBounds = GetUniverseTileWorldBounds(plot, originX, originY, clearRect, 32);
        var nodeIndexes = _universeNodeIndex!.Query(nodeBounds).OrderBy(index => index).ToList();
        if (NodeBackgroundColorMode != MapNodeColorMode.None &&
            _voronoiWorldPolygonsByNodeId.Count > 0)
        {
            var holeRadius = 10.8 * GetUniverseNodeZoomScale();
            foreach (var index in nodeIndexes)
            {
                var node = Graph.Nodes[index];
                if (!HasVoronoiFill(node))
                {
                    continue;
                }

                var point = TileLocalPoint(node, plot, viewCenterX, viewCenterY, originX, originY);
                context.DrawEllipse(NodeHoleBrush, null, point, holeRadius, holeRadius);
            }
        }

        var linkBounds = GetUniverseTileWorldBounds(plot, originX, originY, clearRect, 48);
        foreach (var index in _universeLinkIndex!.Query(linkBounds).OrderBy(index => index))
        {
            var link = Graph.Links[index];
            if (!_nodeById.TryGetValue(link.FromId, out var fromNode) ||
                !_nodeById.TryGetValue(link.ToId, out var toNode))
            {
                continue;
            }

            var from = TileLocalPoint(fromNode, plot, viewCenterX, viewCenterY, originX, originY);
            var to = TileLocalPoint(toNode, plot, viewCenterX, viewCenterY, originX, originY);
            if (!IsSegmentPotentiallyVisible(from, to, clearRect, 48))
            {
                continue;
            }

            var pen = ApplyLinkFade(GetLinkPen(LinksPen, SameConstellationPen, SameRegionPen, CrossRegionPen, link, _nodeById));
            context.DrawLine(pen, from, to);
        }

        var nodeRadius = 7.5 * GetUniverseNodeZoomScale();
        foreach (var index in nodeIndexes)
        {
            var node = Graph.Nodes[index];
            var point = TileLocalPoint(node, plot, viewCenterX, viewCenterY, originX, originY);
            if (IsPointVisible(point, clearRect, 24))
            {
                if (IsDimmedRegionNode(node))
                {
                    using var dimmed = context.PushOpacity(DimmedRegionOpacity);
                    DrawMapNodeBody(
                        context,
                        GetCachedBrush(GetNodeBaseColor(node, NodeColorMode)),
                        NodeOutlinePen,
                        point,
                        nodeRadius,
                        node);
                }
                else
                {
                    DrawMapNodeBody(
                        context,
                        GetCachedBrush(GetNodeBaseColor(node, NodeColorMode)),
                        NodeOutlinePen,
                        point,
                        nodeRadius,
                        node);
                }
            }
        }
    }
    private Point TileLocalPoint(
        MapNode node,
        PlotMetrics plot,
        double viewCenterX,
        double viewCenterY,
        double originX,
        double originY)
    {
        return new Point(
            PanFreeScreenX(node.X, plot, viewCenterX, _zoom) - originX,
            PanFreeScreenY(node.Y, plot, viewCenterY, _zoom) - originY);
    }

    private Pen ScaleWorldPen(Pen screenPen, double worldScale)
    {
        var thickness = Math.Max(1e-6, screenPen.Thickness / Math.Max(1e-9, worldScale));
        var color = screenPen.Brush is ISolidColorBrush solid ? solid.Color : Colors.White;
        return _penCache.Get(color, thickness, screenPen.DashStyle);
    }

    private bool HasVoronoiFill(MapNode node)
    {
        if (!_voronoiWorldGeometriesByNodeId.ContainsKey(node.Id))
        {
            return false;
        }

        if (NodeBackgroundColorMode == MapNodeColorMode.JoveObservatory && !node.HasJoveObservatory)
        {
            return false;
        }

        if (NodeBackgroundColorMode == MapNodeColorMode.IceBelts && node.IceFieldCount <= 0)
        {
            return false;
        }

        if (NodeBackgroundColorMode == MapNodeColorMode.Storms && node.StormEffects.Count == 0)
        {
            return false;
        }

        if (NodeBackgroundColorMode == MapNodeColorMode.Wormholes && node.HubWormholeConnections.Count == 0)
        {
            return false;
        }

        if (NodeBackgroundColorMode == MapNodeColorMode.SovUpgrades &&
            !GetVisibleSovUpgrades(node.SovUpgrades, IndicatorSovUpgradeFilterKeys).Any())
        {
            return false;
        }

        if (NodeBackgroundColorMode == MapNodeColorMode.Incursions && !node.HasActiveIncursion)
        {
            return false;
        }

        if (NodeBackgroundColorMode == MapNodeColorMode.PharoluxCynoBeacon && !node.HasPharoluxCynoBeacon)
        {
            return false;
        }

        if (NodeBackgroundColorMode == MapNodeColorMode.SystemJumps && node.SystemJumps <= 0)
        {
            return false;
        }

        if (NodeBackgroundColorMode == MapNodeColorMode.ShipKills && node.ShipKills <= 0)
        {
            return false;
        }

        if (NodeBackgroundColorMode == MapNodeColorMode.PodKills && node.PodKills <= 0)
        {
            return false;
        }

        if (NodeBackgroundColorMode == MapNodeColorMode.NpcKills && node.NpcKills <= 0)
        {
            return false;
        }

        if (NodeBackgroundColorMode == MapNodeColorMode.Hostiles &&
            (IntelHostileScoresByNodeId is null ||
             !IntelHostileScoresByNodeId.TryGetValue(node.Id, out var hostileScore) ||
             hostileScore <= 0))
        {
            return false;
        }

        return true;
    }

    private IBrush GetVoronoiFill(MapNode node)
    {
        return NodeBackgroundColorMode == MapNodeColorMode.Storms && node.StormEffects.Count > 1
            ? CreateStormBackgroundBands(node)
            : GetCachedBrush(BrightenForBackground(GetNodeBaseColor(node, NodeBackgroundColorMode)), 0.40);
    }

    private void EnsureUniverseHighlightOverlay()
    {
        var activeRegionId = _selectedRegionId ?? _hoveredRegionId;
        if (_highlightBuiltSelected == SelectedNodeId &&
            _highlightBuiltHovered == _hoveredNodeId &&
            _highlightBuiltSearchNode == _searchHighlightedNodeId &&
            _highlightBuiltSearchConstellation == _searchHighlightedConstellationId &&
            _highlightBuiltSearchRegion == _searchHighlightedRegionId &&
            _highlightBuiltActiveRegion == activeRegionId &&
            ReferenceEquals(_highlightBuiltAdditional, AdditionalSelectedNodeIds) &&
            ReferenceEquals(_highlightBuiltGraph, Graph))
        {
            return;
        }

        _highlightBuiltSelected = SelectedNodeId;
        _highlightBuiltGraph = Graph;
        _highlightBuiltHovered = _hoveredNodeId;
        _highlightBuiltSearchNode = _searchHighlightedNodeId;
        _highlightBuiltSearchConstellation = _searchHighlightedConstellationId;
        _highlightBuiltSearchRegion = _searchHighlightedRegionId;
        _highlightBuiltActiveRegion = activeRegionId;
        _highlightBuiltAdditional = AdditionalSelectedNodeIds;
        _highlightLinkBatches.Clear();
        if (Graph is null)
        {
            return;
        }

        var groups = new Dictionary<Pen, (StreamGeometry Geometry, StreamGeometryContext Context)>();
        var seen = new HashSet<(long Lo, long Hi)>();
        foreach (var link in Graph.Links)
        {
            var pen = GetUniverseOverlayLinkPen(link);
            if (pen is null ||
                !_nodeById.TryGetValue(link.FromId, out var from) ||
                !_nodeById.TryGetValue(link.ToId, out var to))
            {
                continue;
            }

            var lo = Math.Min(link.FromId, link.ToId);
            var hi = Math.Max(link.FromId, link.ToId);
            if (!seen.Add((lo, hi)))
            {
                continue;
            }

            if (!groups.TryGetValue(pen, out var group))
            {
                var geometry = new StreamGeometry();
                group = (geometry, geometry.Open());
                groups[pen] = group;
            }

            group.Context.BeginFigure(new Point(from.X, from.Y), false);
            group.Context.LineTo(new Point(to.X, to.Y));
            group.Context.EndFigure(false);
        }

        foreach (var (pen, group) in groups)
        {
            group.Context.Dispose();
            _highlightLinkBatches.Add((group.Geometry, pen));
        }

        // Node emphasis is rendered by the live overlay in DrawStaticScene.
    }

    private Pen? GetUniverseOverlayLinkPen(MapLink link)
    {
        if (!_nodeById.TryGetValue(link.FromId, out var fromNode) ||
            !_nodeById.TryGetValue(link.ToId, out var toNode))
        {
            return null;
        }

        var isSelectedLink = SelectedNodeId is not null &&
                             (link.FromId == SelectedNodeId.Value || link.ToId == SelectedNodeId.Value);
        var isHoveredLink = _hoveredNodeId is not null &&
                            (link.FromId == _hoveredNodeId.Value || link.ToId == _hoveredNodeId.Value);
        var isSearchConstellationLink = _searchHighlightedConstellationId is not null &&
                                        fromNode.ConstellationId == _searchHighlightedConstellationId.Value &&
                                        toNode.ConstellationId == _searchHighlightedConstellationId.Value;
        var isSearchRegionLink = _searchHighlightedRegionId is not null &&
                                 (fromNode.RegionId == _searchHighlightedRegionId.Value ||
                                  toNode.RegionId == _searchHighlightedRegionId.Value);
        var activeRegionId = _selectedRegionId ?? _hoveredRegionId;
        var isRegionLink = activeRegionId is not null &&
                           (fromNode.RegionId == activeRegionId.Value || toNode.RegionId == activeRegionId.Value);
        if (!isSelectedLink && !isHoveredLink && !isSearchConstellationLink && !isSearchRegionLink && !isRegionLink)
        {
            return null;
        }

        var basePen = GetLinkPen(LinksPen, SameConstellationPen, SameRegionPen, CrossRegionPen, link, _nodeById);
        if (isSearchConstellationLink)
        {
            return HighlightedSearchConstellationPen;
        }

        if (isSelectedLink || isHoveredLink || isSearchRegionLink)
        {
            return GetHighlightedPen(basePen, LinksPen, SameConstellationPen, SameRegionPen, CrossRegionPen, HighlightedDefaultPen, HighlightedSameConstellationPen, HighlightedSameRegionPen, HighlightedCrossRegionPen);
        }

        return GetHighlightedPen(basePen, LinksPen, SameConstellationPen, SameRegionPen, CrossRegionPen, RegionEmphasisDefaultPen, RegionEmphasisSameConstellationPen, RegionEmphasisSameRegionPen, RegionEmphasisCrossRegionPen);
    }

    private void DrawAnimatedOverlays(DrawingContext context, Rect bounds)
    {
        if (Graph is null || Graph.Nodes.Count == 0)
        {
            return;
        }

        var plot = GetPlotMetrics();
        var shouldShowInlineLabels = ShouldShowInlineLabels(plot);
        if (EnableLinkAnimations)
        {
            var anchorNodeId = _hoveredNodeId ?? SelectedNodeId;
            if (anchorNodeId is not null)
            {
                foreach (var link in Graph.Links)
                {
                    if (link.FromId != anchorNodeId.Value && link.ToId != anchorNodeId.Value)
                    {
                        continue;
                    }

                    if (!_nodeIndexById.TryGetValue(link.FromId, out var fromIndex) ||
                        !_nodeIndexById.TryGetValue(link.ToId, out var toIndex))
                    {
                        continue;
                    }

                    var from = _screenPositions[fromIndex];
                    var to = _screenPositions[toIndex];
                    if (!IsSegmentPotentiallyVisible(from, to, bounds, 48))
                    {
                        continue;
                    }

                    var basePen = GetLinkPen(LinksPen, SameConstellationPen, SameRegionPen, CrossRegionPen, link, _nodeById);
                    DrawAnimatedRegularLinkEffect(context, from, to, GetAnimatedRegularLinkColor(basePen), link);
                }

                if (ShowAnsiblexNetwork &&
                    ViewMode != MapViewMode.UniverseRegions &&
                    AnsiblexLinks is not null)
                {
                    foreach (var link in AnsiblexLinks)
                    {
                        if (link.FromId != anchorNodeId.Value && link.ToId != anchorNodeId.Value)
                        {
                            continue;
                        }

                        if (!_nodeIndexById.TryGetValue(link.FromId, out var fromIndex) ||
                            !_nodeIndexById.TryGetValue(link.ToId, out var toIndex))
                        {
                            continue;
                        }

                        var from = _screenPositions[fromIndex];
                        var to = _screenPositions[toIndex];
                        if (!IsSegmentPotentiallyVisible(from, to, bounds, 64))
                        {
                            continue;
                        }

                        DrawCurvedAnsiblexLink(context, from, to, link, highlighted: true, animate: true);
                    }
                }
            }
        }

        // Orbit icons follow the same zoom fade as labels: gone at galaxy fit, full strength by
        // region-detail zoom. Selected/hovered/search-highlighted systems stay lit throughout.
        var detailAlpha = ViewMode == MapViewMode.Universe
            ? GetUniverseLabelFadeAlpha()
            : shouldShowInlineLabels ? 1.0 : 0.0;
        if (!EnableIntelRingAnimations || detailAlpha <= 0 || IntelHostileScoresByNodeId is null)
        {
            return;
        }

        for (var i = 0; i < Graph.Nodes.Count; i++)
        {
            var node = Graph.Nodes[i];
            var p = _screenPositions[i];
            if (!IsPointVisible(p, bounds, 24))
            {
                continue;
            }

            if (!IntelHostileScoresByNodeId.TryGetValue(node.Id, out var hostileScore) || hostileScore <= 0)
            {
                continue;
            }

            IReadOnlyList<string> intelRingIcons = ["crosshair"];
            if (IntelIconKeysByNodeId is not null &&
                IntelIconKeysByNodeId.TryGetValue(node.Id, out var configuredIcons) &&
                configuredIcons.Count > 0)
            {
                intelRingIcons = configuredIcons;
            }

            var isSelected = SelectedNodeId == node.Id || _additionalSelectedSet.Contains(node.Id);
            var isHovered = _hoveredNodeId == node.Id;
            var isSearchHighlighted = _searchHighlightedNodeId == node.Id ||
                                      (_searchHighlightedConstellationId is not null && node.ConstellationId == _searchHighlightedConstellationId.Value) ||
                                      (_searchHighlightedRegionId is not null && node.RegionId == _searchHighlightedRegionId.Value);
            var radius = GetMapNodeRadius(isSelected, isHovered, isSearchHighlighted);
            if (isSelected || isHovered || isSearchHighlighted || detailAlpha >= 0.999)
            {
                DrawIntelOrbitIcons(context, p, radius, intelRingIcons);
            }
            else
            {
                using var _ = context.PushOpacity(detailAlpha);
                DrawIntelOrbitIcons(context, p, radius, intelRingIcons);
            }
        }
    }

    private double GetLabelZoomThreshold()
    {
        if (ShowEditorGrid)
        {
            return 1.5;
        }

        return ViewMode switch
        {
            // One continuous map: system labels arrive just as you leave the galaxy fit view
            // (~search-focus zoom), with the collision budget revealing dense areas first.
            MapViewMode.Universe => 1.5,
            MapViewMode.UniverseRegions => 0.5,
            MapViewMode.Region => 0.6,
            _ => 1.0
        };
    }

    private bool ShouldShowInlineLabels(PlotMetrics plot)
    {
        if (ShowEditorGrid)
        {
            return _zoom >= GetLabelZoomThreshold();
        }

        if (ViewMode == MapViewMode.Region)
        {
            // use screen-space spacing instead of raw zoom threshold.
            var worldScale = Math.Max(1e-9, ((plot.Width + plot.Height) * 0.5) * _zoom);
            var typicalSpacingPx = _typicalLinkSpacing * worldScale;
            var density01 = GetRegionDensity01();
            var requiredSpacingPx = RegionLabelSpacingPxSparse + ((RegionLabelSpacingPxDense - RegionLabelSpacingPxSparse) * density01);
            return typicalSpacingPx >= requiredSpacingPx;
        }

        return _zoom >= GetLabelZoomThreshold();
    }

    private int GetLabelBudget()
    {
        return ViewMode switch
        {
            MapViewMode.Universe => 1200,
            MapViewMode.UniverseRegions => 180,
            MapViewMode.Region => int.MaxValue,
            _ => 300
        };
    }

    private void DrawUniverseSystemLabels(DrawingContext context, Rect bounds, bool showOrdinaryLabels, int budget)
    {
        if (Graph is null)
        {
            return;
        }

        var candidates = new List<UniverseLabelCandidate>();
        var obstacles = new List<UniverseNodeObstacle>();
        for (var i = 0; i < Graph.Nodes.Count; i++)
        {
            var node = Graph.Nodes[i];
            var point = _screenPositions[i];
            if (!IsPointVisible(point, bounds, 24))
            {
                continue;
            }

            var isSelected = SelectedNodeId == node.Id || _additionalSelectedSet.Contains(node.Id);
            var isHovered = _hoveredNodeId == node.Id;
            var isSearchHighlighted = _searchHighlightedNodeId == node.Id ||
                                      (_searchHighlightedConstellationId is not null && node.ConstellationId == _searchHighlightedConstellationId) ||
                                      (_searchHighlightedRegionId is not null && node.RegionId == _searchHighlightedRegionId);
            var radius = GetMapNodeRadius(isSelected, isHovered, isSearchHighlighted);
            obstacles.Add(new UniverseNodeObstacle(point, radius));
            if (SelectedNodeId == node.Id || isHovered ||
                (!showOrdinaryLabels && !isSelected && _searchHighlightedNodeId != node.Id))
            {
                continue;
            }

            var hasImportantIndicator =
                (ShowUserSystemMarks && UserSystemMarksByNodeId?.ContainsKey(node.Id) == true) ||
                (IntelHostileScoresByNodeId?.TryGetValue(node.Id, out var hostileScore) == true && hostileScore > 0) ||
                _jumpRouteOrderByNodeId.ContainsKey(node.Id) || HasVisibleSovUpgrade(node);
            var priority = isSelected || isSearchHighlighted ? 0 : hasImportantIndicator ? 1 : 2;
            candidates.Add(new UniverseLabelCandidate(node.Id, point,
                MeasureIndicatorLabelSize(node), radius, priority));
        }

        var reservedRects = new List<Rect>(_systemMarkClusterHits.Count + _regionCentroids.Count);
        reservedRects.AddRange(_systemMarkClusterHits.Select(hit => hit.Bounds));
        reservedRects.AddRange(BuildUniverseRegionLabelLayouts().Select(layout => layout.Rect));

        var fadeAlpha = GetUniverseLabelFadeAlpha();
        foreach (var placement in UniverseLabelPlacement.Place(candidates, obstacles, bounds, budget, reservedRects))
        {
            if (_nodeById.TryGetValue(placement.NodeId, out var node))
            {
                var origin = placement.Origin;
                var litUp = SelectedNodeId == node.Id ||
                            _additionalSelectedSet.Contains(node.Id) ||
                            _hoveredNodeId == node.Id ||
                            _searchHighlightedNodeId == node.Id ||
                            (_searchHighlightedConstellationId is not null && node.ConstellationId == _searchHighlightedConstellationId) ||
                            (_searchHighlightedRegionId is not null && node.RegionId == _searchHighlightedRegionId);
                var dimmed = !litUp && IsDimmedRegionNode(node);
                var alpha = (litUp || (showOrdinaryLabels && HasVisibleSovUpgrade(node)) ? 1.0 : fadeAlpha) *
                            (dimmed ? DimmedRegionOpacity : 1.0);
                if (alpha >= 0.999)
                {
                    DrawIndicatorLabel(context, node, origin);
                }
                else if (alpha > 0.0)
                {
                    using var _ = context.PushOpacity(alpha);
                    DrawIndicatorLabel(context, node, origin);
                }
            }
        }
    }

    internal Size MeasureIndicatorLabelSize(MapNode node)
    {
        const double lineGap = 1.0;
        var name = GetNodeLabel(node.Id, BuildIndicatorLabel(node));
        var fontSize = GetIndicatorLabelFontSize();
        var secondaryFontSize = ShowEditorGrid ? EditorRegionConstellationFontSize : IndicatorRegionFontSize;
        double TextWidth(string value, double size, FontWeight weight) =>
            CreateMapText(value, size, Brushes.White, weight).Width;
        double TextHeight(string value, double size, FontWeight weight) =>
            CreateMapText(value, size, Brushes.White, weight).Height;

        var width = name.Width;
        var height = name.Height;
        if (ShowIndicatorSecurityStatus && node.Security is not null)
        {
            width += 7 + TextWidth(RoundSecurityForDisplay(node.Security.Value).ToString("0.0", CultureInfo.InvariantCulture), fontSize, FontWeight.SemiBold);
        }
        if (ShowIndicatorAnsiblexZone && IsAnsiblexZoneBadgeNode(node.Id) && TryGetAnsiblexZoneInfo(node.Id, out var zone))
        {
            width += 6 + TextWidth($"Z{zone.Zone}", MapTypography.SecondarySize, FontWeight.SemiBold) + 8;
        }
        if ((ShowIndicatorRegion || (ShowEditorGrid && ShowEditorRegionLabel)) && !string.IsNullOrWhiteSpace(node.RegionName))
        {
            width = Math.Max(width, TextWidth(node.RegionName, secondaryFontSize, FontWeight.Normal));
            height += lineGap + TextHeight(node.RegionName, secondaryFontSize, FontWeight.Normal);
        }
        if (ShowIndicatorConstellation && !string.IsNullOrWhiteSpace(node.ConstellationName))
        {
            width = Math.Max(width, TextWidth(node.ConstellationName, secondaryFontSize, FontWeight.Normal));
            height += lineGap + TextHeight(node.ConstellationName, secondaryFontSize, FontWeight.Normal);
        }
        var starClass = GetStarClassDisplayValue(node);
        if (ShowIndicatorStarClass && !string.IsNullOrWhiteSpace(starClass))
        {
            var star = GetNodeSecondaryLabel(node.Id, starClass);
            width = Math.Max(width, star.Width);
            height += lineGap + star.Height;
        }

        var labelHeight = height + MapTypography.LabelPadY * 2;
        width += MapTypography.LabelPadX * 2;
        var iconCount = 0;
        if (ShowIndicatorA0StarIcon && IsA0BlueSmall(node)) iconCount++;
        if (ShowIndicatorJoveObservatoryIcon && node.HasJoveObservatory) iconCount++;
        if (ShowIndicatorIceBeltsIcon && node.IceFieldCount > 0) iconCount++;
        if (ShowIndicatorStormIcon) iconCount += node.StormEffects.Count;
        if (ShowIndicatorWormholeIcon && node.HubWormholeConnections.Count > 0) iconCount++;
        if (ShowIndicatorIncursionIcon && node.HasActiveIncursion) iconCount++;
        if (ShowIndicatorPharoluxCynoBeacon && node.HasPharoluxCynoBeacon) iconCount++;
        var iconRowWidth = iconCount * (IndicatorIconSize + IndicatorIconSlotGap);
        foreach (var count in new[]
                 {
                     ShowIndicatorSystemJumps ? node.SystemJumps : 0,
                     ShowIndicatorShipKills ? node.ShipKills : 0,
                     ShowIndicatorPodKills ? node.PodKills : 0,
                     ShowIndicatorNpcKills ? node.NpcKills : 0
                 })
        {
            if (count > 0) iconRowWidth += IndicatorIconSize + 1.5 + TextWidth(count.ToString(CultureInfo.InvariantCulture), IndicatorCountFontSize, FontWeight.SemiBold) + IndicatorIconSlotGap;
        }
        var primaryRowHasIcons = iconRowWidth > 0;
        if (primaryRowHasIcons)
        {
            width = Math.Max(width, iconRowWidth + IndicatorIconLeftPadding);
            height = labelHeight + IndicatorIconSize + 2;
        }
        else
        {
            height = labelHeight;
        }

        var visiblePlanets = ShowIndicatorPlanets
            ? GetVisiblePlanetTypeIds(node.PlanetTypeIds, IndicatorPlanetFilterTypeIds)
            : [];
        var planetRows = GetPlanetIconRowCount(visiblePlanets.Count);
        if (planetRows > 0)
        {
            width = Math.Max(width, MeasurePlanetIconRowWidth(visiblePlanets.Count, IndicatorIconSize));
            height += planetRows * IndicatorPlanetIconRowStride;
        }

        var sovSlots = ShowIndicatorSovUpgradeIcon
            ? GetVisibleSovUpgrades(node.SovUpgrades, IndicatorSovUpgradeFilterKeys).Count()
            : 0;
        if (ShowIndicatorSovUpgradeIcon && _indicatorExplorationOverlapByNodeId.TryGetValue(node.Id, out var overlap) && overlap > 0)
        {
            sovSlots += 2;
        }
        if (sovSlots > 0)
        {
            width = Math.Max(width, IndicatorIconLeftPadding + (sovSlots * SovIconSlotStride));
            if (planetRows > 0)
            {
                height += SovIconSize;
            }
            else
            {
                height = labelHeight + (primaryRowHasIcons ? SovIconSize + 2 : 0) + SovIconSize;
            }
        }

        if (ShowIndicatorJumpRangeLy && JumpRangeDistancesByNodeId?.TryGetValue(node.Id, out var distances) == true && distances.Count > 0)
        {
            var best = distances.OrderByDescending(x => x.IsInRange).ThenBy(x => x.DistanceLy).First();
            var suffix = distances.Count > 1 ? $" (+{distances.Count - 1})" : string.Empty;
            width = Math.Max(width, IndicatorIconLeftPadding + IndicatorJumpRangeIconSize + 3 + TextWidth($"{best.DistanceLy:0.0} LY{suffix}", IndicatorJumpRangeFontSize, FontWeight.SemiBold));
            height += 17;
        }

        return new Size(width, height);
    }

    private double GetUniverseNodeZoomScale()
    {
        if (ViewMode == MapViewMode.Universe)
        {
            return GetUniverseNodeZoomScaleAt(_zoom);
        }

        if (ViewMode != MapViewMode.Region)
        {
            return 1.0;
        }

        return GetRegionNodeZoomScaleAt(_zoom, GetRegionDensity01(),
            Math.Min(GetMaxZoom(), RegionFullNodeSizeZoom));
    }

    internal static double GetRegionNodeZoomScaleAt(double zoom, double density01, double fullSizeZoom)
    {
        const double minZoom = 0.4;
        var minScale = RegionMinNodeScale - (0.13 * Math.Clamp(density01, 0.0, 1.0));
        var progress = (zoom - minZoom) / Math.Max(1e-9, fullSizeZoom - minZoom);
        progress = Math.Clamp(progress, 0.0, 1.0);
        return minScale + ((1.0 - minScale) * progress);
    }

    internal static double GetUniverseNodeZoomScaleAt(double zoom)
    {
        // Floors at 0.58 (Ø7.8 px at fit) so dots read like the RIFT/in-game map instead of specks.
        if (zoom <= 1.0) return 0.58;
        if (zoom <= 2.0) return 0.58 + ((zoom - 1.0) * 0.10);
        if (zoom <= 5.4) return 0.68 + (((zoom - 2.0) / 3.4) * 0.14);
        if (zoom <= 12.0) return 0.82 + (((zoom - 5.4) / 6.6) * 0.18);
        return 1.0;
    }

    private double GetMapNodeRadius(bool isSelected, bool isHovered, bool isSearchHighlighted = false)
    {
        var radius = (isSelected ? 10.3 : isHovered ? 9.3 : isSearchHighlighted ? 8.7 : 7.5)
            * GetUniverseNodeZoomScale();
        return (ViewMode == MapViewMode.Universe || ViewMode == MapViewMode.Region) &&
               (isSelected || isHovered || isSearchHighlighted)
            ? Math.Max(5.0, radius)
            : radius;
    }

    private const double DimmedRegionOpacity = 0.45;

    private bool IsDimmedRegionNode(MapNode node) =>
        DimmedRegionIds is not null &&
        node.RegionId is int regionId &&
        DimmedRegionIds.Contains(regionId);

    private void DrawMapNodeBody(
        DrawingContext context,
        IBrush brush,
        IPen? outlinePen,
        Point center,
        double radius,
        MapNode node)
    {
        if (ShowNpcStationShapes && node.HasNpcStation)
        {
            var side = radius * 2.0;
            var rect = new Rect(center.X - radius, center.Y - radius, side, side);
            context.DrawRectangle(brush, outlinePen, rect);
            return;
        }

        context.DrawEllipse(brush, outlinePen, center, radius, radius);
    }

    private double GetVoronoiZoomThreshold()
    {
        return ViewMode switch
        {
            MapViewMode.Universe => 0.4,
            MapViewMode.UniverseRegions => 0.4,
            MapViewMode.Region => 0.4,
            _ => 0.4
        };
    }

    private const double UniverseRegionLabelMinZoom = 0.4;

    // Region names stay up at every zoom, like the in-game map keeps them while you descend.
    private bool ShouldShowUniverseRegionLabels() =>
        ViewMode == MapViewMode.Universe && (UseIntelZoomDetailBands || _zoom >= UniverseRegionLabelMinZoom);

    private double GetUniverseRegionLabelZoomProgress()
    {
        var threshold = GetLabelZoomThreshold();
        return Math.Clamp((_zoom - UniverseRegionLabelMinZoom) / (threshold - UniverseRegionLabelMinZoom), 0.0, 1.0);
    }

    private void DrawUniverseRegionLabels(DrawingContext context)
    {
        if (!ShouldShowUniverseRegionLabels() || Graph is null || Graph.Nodes.Count == 0)
        {
            return;
        }

        var progress = GetUniverseRegionLabelZoomProgress();
        var idleOpacity = 0.62 + (0.16 * progress);
        var activeOpacity = 0.76 + (0.16 * progress);

        foreach (var layout in BuildUniverseRegionLabelLayouts())
        {
            var isSelected = _selectedRegionId == layout.RegionId;
            var isHovered = _hoveredRegionId == layout.RegionId;
            var opacity = isSelected || isHovered ? activeOpacity : idleOpacity;
            if (!isSelected && !isHovered && DimmedRegionIds?.Contains(layout.RegionId) == true)
            {
                opacity *= DimmedRegionOpacity;
            }
            using var _ = context.PushOpacity(opacity);
            context.FillRectangle(
                new SolidColorBrush(Color.Parse(isSelected ? "#2A3A52" : isHovered ? "#243347" : "#172333")),
                layout.Rect,
                4);
            context.DrawRectangle(
                new Pen(new SolidColorBrush(Color.Parse(isSelected ? "#74B0E5" : isHovered ? "#638FB9" : "#33506F")), 0.9),
                layout.Rect,
                4);

            var origin = new Point(layout.Rect.Center.X - ((layout.Label.Width * layout.Scale) / 2.0),
                layout.Rect.Center.Y - ((layout.Label.Height * layout.Scale) / 2.0));
            using (context.PushTransform(Matrix.CreateScale(layout.Scale, layout.Scale) * Matrix.CreateTranslation(origin.X, origin.Y)))
            {
                context.DrawText(layout.Label, new Point(0, 0));
            }
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);

        Focus();
        var point = e.GetPosition(this);
        var props = e.GetCurrentPoint(this).Properties;
        if (props.IsLeftButtonPressed && DismissReportPopupAt(point))
        {
            e.Handled = true;
            return;
        }
        if (props.IsLeftButtonPressed && BeginOverlayDrag(point))
        {
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }
        if (props.IsLeftButtonPressed && TryOpenIntelOverlayLink(point))
        {
            e.Handled = true;
            return;
        }
        if (props.IsLeftButtonPressed && _nodeOverlayViews.Any(view => view.Bounds.Contains(point)))
        {
            e.Handled = true;
            return;
        }

        if (!UseBuiltInSelection)
        {
            return;
        }

        if (e.ClickCount >= 2 &&
            ViewMode == MapViewMode.UniverseRegions &&
            props.IsLeftButtonPressed &&
            TrySelectNodeAt(point) &&
            SelectedNodeId is long selectedId)
        {
            UniverseRegionNodeDoubleClicked?.Invoke(this, (int)selectedId);
            return;
        }

        if (props.IsLeftButtonPressed)
        {
            if (TryToggleRegionSelectionFromLabel(point))
            {
                SelectedNodeId = null;
                ClearSearchHighlight();
                _universeOverlayDirty = true;
                InvalidateInteractive();
                e.Handled = true;
                return;
            }

            if (TrySelectNodeAt(point))
            {
                _selectedRegionId = null;
                ClearSearchHighlight();
                _universeOverlayDirty = true;
                InvalidateInteractive();
                return;
            }

            _leftPressPoint = point;
            _pendingClearSelectionOnLeftRelease = true;
            _leftDragPanned = false;
            _lastPanPoint = point;
            e.Pointer.Capture(this);
            return;
        }

        if (props.IsMiddleButtonPressed || props.IsRightButtonPressed)
        {
            _lastPanPoint = point;
            e.Pointer.Capture(this);
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = e.GetPosition(this);
        _lastPointerPosition = point;

        UpdateReportOverlayHover(point);
        if (DragOverlayScroll(point))
        {
            e.Handled = true;
            return;
        }

        if (_lastPanPoint is null)
        {
            UpdateHover(point);
            return;
        }

        var delta = point - _lastPanPoint.Value;
        if ((delta.X * delta.X) + (delta.Y * delta.Y) < 0.25)
        {
            return;
        }

        _leftDragPanned = true;
        _panOffset += delta;
        _lastPanPoint = point;
        UpdateAnimationTimerState();
        InvalidateCamera();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (EndOverlayDrag(e.GetPosition(this)))
        {
            e.Pointer.Capture(null);
            e.Handled = true;
            return;
        }
        var dragged = _leftDragPanned;
        if (_pendingClearSelectionOnLeftRelease && !_leftDragPanned)
        {
            SelectedNodeId = null;
            _selectedRegionId = null;
            ClearSearchHighlight();
            _universeOverlayDirty = true;
            InvalidateInteractive();
        }

        _pendingClearSelectionOnLeftRelease = false;
        _leftDragPanned = false;
        _leftPressPoint = null;
        _lastPanPoint = null;
        if (dragged && UseUniverseFastPath() && Graph is not null)
        {
            var plot = GetPlotMetrics();
            UpdateScreenPositions(plot, Bounds.Width / 2.0, Bounds.Height / 2.0);
            _hitTestGrid.Rebuild(_screenPositions, Graph.Nodes.Count, Bounds.Size);
            InvalidateVisual();
            if (NeedsUniverseRebake())
            {
                ScheduleUniverseIdleBake(resetDeadline: true);
            }
        }

        e.Pointer.Capture(null);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);

        if (HandleOverlayWheel(e.GetPosition(this), e.Delta.X, e.Delta.Y, e.KeyModifiers.HasFlag(KeyModifiers.Shift)))
        {
            e.Handled = true;
            return;
        }

        var delta = e.Delta.Y;
        var factor = delta > 0 ? 1.1 : 0.9;
        var mouse = e.GetPosition(this);
        var oldZoom = _zoom;
        var newZoom = Math.Clamp(_zoom * factor, GetMinZoom(), GetMaxZoom());
        if (Math.Abs(newZoom - oldZoom) < 1e-9)
        {
            return;
        }

        // Keep the world point under the cursor stable while zooming.
        var plot = GetPlotMetrics();
        var viewCenterX = Bounds.Width / 2.0;
        var viewCenterY = Bounds.Height / 2.0;
        var baseX = ((mouse.X - viewCenterX - _panOffset.X) / oldZoom) + viewCenterX;
        var baseY = ((mouse.Y - viewCenterY - _panOffset.Y) / oldZoom) + viewCenterY;
        var worldX = (baseX - plot.OriginX) / plot.Width;
        var worldY = (baseY - plot.OriginY) / plot.Height;
        var newBaseX = plot.OriginX + (worldX * plot.Width);
        var newBaseY = plot.OriginY + (worldY * plot.Height);

        _zoom = newZoom;
        _panOffset = new Point(
            mouse.X - (((newBaseX - viewCenterX) * _zoom) + viewCenterX),
            mouse.Y - (((newBaseY - viewCenterY) * _zoom) + viewCenterY));

        _universeWheelIdleUntil = DateTime.UtcNow.AddMilliseconds(120);
        UpdateAnimationTimerState();
        InvalidateCamera(zoomChanged: true);
    }

    private bool TrySelectNodeAt(Point point)
    {
        var closestId = FindClosestNodeAt(point, 8.0);
        if (closestId is null)
        {
            return false;
        }

        SelectedNodeId = closestId.Value;
        return true;
    }


    private void UpdateHover(Point point)
    {
        // Sov icons name themselves even while a hover card is open - the card often sits right over them.
        var sovHover = HitTestSovUpgrade(point);
        // Keep a hover card alive while its links, tooltip or scroll area are being used.
        if (_nodeOverlayViews.Any(view => view.Bounds.Contains(point)))
        {
            if (!SovHitsEqual(_hoveredSovUpgrade, sovHover))
            {
                _hoveredSovUpgrade = sovHover;
                InvalidateInteractive();
            }
            return;
        }
        if (Graph is null || Graph.Nodes.Count == 0)
        {
            if (_hoveredNodeId is not null)
            {
                _hoveredNodeId = null;
                InvalidateMap();
            }
            if (_hoveredSystemMarkClusterIndex >= 0)
            {
                _hoveredSystemMarkClusterIndex = -1;
                InvalidateMap();
            }
            if (_hoveredRegionId is not null)
            {
                _hoveredRegionId = null;
                InvalidateMap();
            }
            if (_hoveredSovUpgrade is not null)
            {
                _hoveredSovUpgrade = null;
                InvalidateMap();
            }

            return;
        }

        var hoveredRegionId = HitTestUniverseRegionLabel(point);
        var marker = HitTestReportMarker(point);
        var hoverId = marker?.System ?? (hoveredRegionId is null ? FindClosestNodeAt(point, 10.0) : null);

        var hoveredCluster = -1;
        for (var i = _systemMarkClusterHits.Count - 1; i >= 0; i--)
        {
            if (_systemMarkClusterHits[i].Bounds.Contains(point))
            {
                hoveredCluster = i;
                break;
            }
        }

        var changed = false;
        if (!SovHitsEqual(_hoveredSovUpgrade, sovHover))
        {
            _hoveredSovUpgrade = sovHover;
            changed = true;
        }

        if (_hoveredNodeId != hoverId || _hoveredReportIsKillmail != marker?.IsKillmail)
        {
            _hoveredNodeId = hoverId;
            _hoveredReportIsKillmail = marker?.IsKillmail;
            changed = true;
        }

        if (_hoveredRegionId != hoveredRegionId)
        {
            _hoveredRegionId = hoveredRegionId;
            changed = true;
        }

        if (_hoveredSystemMarkClusterIndex != hoveredCluster)
        {
            _hoveredSystemMarkClusterIndex = hoveredCluster;
            changed = true;
        }

        if (changed)
        {
            UpdateAnimationTimerState();
            _universeOverlayDirty = true;
            InvalidateInteractive();
        }
    }


    public void FocusOnSearch(MapSearchFocus focus)
    {
        if (Graph is null || Graph.Nodes.Count == 0)
        {
            return;
        }

        ClearSearchHighlight();

        if (ViewMode == MapViewMode.Region)
        {
            if (focus.Kind == MapSearchKind.SolarSystem && focus.SolarSystemId is not null)
            {
                _searchHighlightedNodeId = focus.SolarSystemId.Value;
                SelectedNodeId = focus.SolarSystemId.Value;

                if (focus.PreferPreserveZoom)
                {
                    FocusOnNode(focus.SolarSystemId.Value);
                    InvalidateMap();
                    return;
                }
            }
            else if (focus.Kind == MapSearchKind.Constellation && focus.ConstellationId is not null)
            {
                _searchHighlightedConstellationId = focus.ConstellationId.Value;
                SelectedNodeId = null;

                if (focus.PreferPreserveZoom)
                {
                    CenterOnConstellation(focus.ConstellationId.Value);
                    InvalidateMap();
                    return;
                }
            }
            else
            {
                SelectedNodeId = null;
            }

            FitToView();
            InvalidateMap();
            return;
        }

        if (ViewMode == MapViewMode.UniverseRegions)
        {
            if (focus.Kind == MapSearchKind.Region && focus.RegionId is not null)
            {
                _searchHighlightedRegionId = focus.RegionId.Value;
                SelectedNodeId = null;
                InvalidateMap();
            }

            return;
        }

        if (focus.Kind == MapSearchKind.SolarSystem && focus.SolarSystemId is not null)
        {
            _searchHighlightedNodeId = focus.SolarSystemId.Value;
            _selectedRegionId = null;
            FocusOnNode(focus.SolarSystemId.Value);
            return;
        }

        if (focus.Kind == MapSearchKind.Constellation && focus.ConstellationId is not null)
        {
            _searchHighlightedConstellationId = focus.ConstellationId.Value;
            _selectedRegionId = null;
            SelectedNodeId = null;
            FocusOnConstellation(focus.ConstellationId.Value);
            return;
        }

        if (focus.Kind == MapSearchKind.Region && focus.RegionId is not null)
        {
            _searchHighlightedRegionId = focus.RegionId.Value;
            _selectedRegionId = ViewMode == MapViewMode.Universe ? focus.RegionId.Value : null;
            SelectedNodeId = null;
            FocusOnRegion(focus.RegionId.Value);
            InvalidateMap();
        }
    }

    private void FocusOnNode(long nodeId)
    {
        if (Graph is null)
        {
            return;
        }

        if (!_nodeById.TryGetValue(nodeId, out var node))
        {
            return;
        }

        CenterOnWorld(node.X, node.Y, _zoom);
    }

    public bool FocusOnNodeWithZoomPercent(long nodeId, double zoomPercent)
    {
        if (Graph is null)
        {
            return false;
        }

        if (!_nodeById.TryGetValue(nodeId, out var node))
        {
            return false;
        }

        var minZoom = GetMinZoom();
        var maxZoom = GetMaxZoom();
        var t = Math.Clamp(zoomPercent, 0.0, 1.0);
        var targetZoom = minZoom + ((maxZoom - minZoom) * t);
        CenterOnWorld(node.X, node.Y, targetZoom);
        return true;
    }

    public bool FocusOnNodeWithZoom(long nodeId, double zoom)
    {
        if (Graph is null || !double.IsFinite(zoom) || zoom <= 0)
        {
            return false;
        }

        if (!_nodeById.TryGetValue(nodeId, out var node))
        {
            return false;
        }

        CenterOnWorld(node.X, node.Y, zoom);
        return true;
    }

    private void FocusOnConstellation(int constellationId)
    {
        if (Graph is null)
        {
            return;
        }

        var nodes = Graph.Nodes.Where(n => n.ConstellationId == constellationId).ToList();
        if (nodes.Count == 0)
        {
            return;
        }

        FocusOnNodes(nodes, 130);
    }

    private void CenterOnConstellation(int constellationId)
    {
        if (Graph is null)
        {
            return;
        }

        var nodes = Graph.Nodes.Where(n => n.ConstellationId == constellationId).ToList();
        if (nodes.Count == 0)
        {
            return;
        }

        CenterOnNodes(nodes);
    }

    /// <summary>Fly-to: frames every system of the region on the current graph (the window's region dropdown navigation).</summary>
    public void FocusOnRegion(int regionId)
    {
        if (Graph is null)
        {
            return;
        }

        var nodes = Graph.Nodes.Where(n => n.RegionId == regionId).ToList();
        if (nodes.Count == 0)
        {
            return;
        }

        FocusOnNodes(nodes, 150);
    }

    private void FocusOnNodes(IReadOnlyList<MapNode> nodes, double padding)
    {
        if (nodes.Count == 0 || Bounds.Width <= 1 || Bounds.Height <= 1)
        {
            return;
        }

        var plot = GetPlotMetrics();
        var plotWidth = plot.Width;
        var plotHeight = plot.Height;

        var minX = nodes.Min(n => n.X);
        var maxX = nodes.Max(n => n.X);
        var minY = nodes.Min(n => n.Y);
        var maxY = nodes.Max(n => n.Y);

        var graphWidthPx = Math.Max(1e-9, (maxX - minX) * plotWidth);
        var graphHeightPx = Math.Max(1e-9, (maxY - minY) * plotHeight);

        var availableWidth = Math.Max(1.0, plotWidth - (padding * 2));
        var availableHeight = Math.Max(1.0, plotHeight - (padding * 2));

        var zoomX = availableWidth / graphWidthPx;
        var zoomY = availableHeight / graphHeightPx;
        _zoom = Math.Clamp(Math.Min(zoomX, zoomY), GetMinZoom(), GetMaxZoom());

        var centerX = (minX + maxX) * 0.5;
        var centerY = (minY + maxY) * 0.5;
        CenterOnWorld(centerX, centerY, _zoom);
    }

    private void CenterOnNodes(IReadOnlyList<MapNode> nodes)
    {
        if (nodes.Count == 0)
        {
            return;
        }

        var minX = nodes.Min(n => n.X);
        var maxX = nodes.Max(n => n.X);
        var minY = nodes.Min(n => n.Y);
        var maxY = nodes.Max(n => n.Y);

        var centerX = (minX + maxX) * 0.5;
        var centerY = (minY + maxY) * 0.5;
        CenterOnWorld(centerX, centerY, _zoom);
    }

    private void CenterOnWorld(double worldX, double worldY, double zoom)
    {
        var previousZoom = _zoom;
        _zoom = Math.Clamp(zoom, GetMinZoom(), GetMaxZoom());
        var plot = GetPlotMetrics();
        var baseX = plot.OriginX + (worldX * plot.Width);
        var baseY = plot.OriginY + (worldY * plot.Height);
        var cx = Bounds.Width * 0.5;
        var cy = Bounds.Height * 0.5;
        _panOffset = new Point(
            cx - (((baseX - cx) * _zoom) + cx),
            cy - (((baseY - cy) * _zoom) + cy));
        InvalidateCamera(Math.Abs(_zoom - previousZoom) > 1e-6);
    }

    private Point ToScreenPoint(MapNode node)
    {
        var plot = GetPlotMetrics();

        var x = plot.OriginX + (node.X * plot.Width);
        var y = plot.OriginY + (node.Y * plot.Height);

        var centeredX = ((x - Bounds.Width / 2.0) * _zoom) + (Bounds.Width / 2.0) + _panOffset.X;
        var centeredY = ((y - Bounds.Height / 2.0) * _zoom) + (Bounds.Height / 2.0) + _panOffset.Y;

        return new Point(centeredX, centeredY);
    }

    private Point ToScreenPoint(double worldX, double worldY)
    {
        var plot = GetPlotMetrics();
        return ToScreenPointFast(worldX, worldY, plot, Bounds.Width / 2.0, Bounds.Height / 2.0);
    }

    private Point ToScreenPointFast(
        double worldX,
        double worldY,
        PlotMetrics plot,
        double viewCenterX,
        double viewCenterY)
    {
        var x = plot.OriginX + (worldX * plot.Width);
        var y = plot.OriginY + (worldY * plot.Height);

        return new Point(
            ((x - viewCenterX) * _zoom) + viewCenterX + _panOffset.X,
            ((y - viewCenterY) * _zoom) + viewCenterY + _panOffset.Y);
    }

    private Matrix GetWorldToScreenMatrix(PlotMetrics plot)
    {
        var viewCenterX = Bounds.Width / 2.0;
        var viewCenterY = Bounds.Height / 2.0;

        var scaleX = plot.Width * _zoom;
        var scaleY = plot.Height * _zoom;
        var offsetX = ((plot.OriginX - viewCenterX) * _zoom) + viewCenterX + _panOffset.X;
        var offsetY = ((plot.OriginY - viewCenterY) * _zoom) + viewCenterY + _panOffset.Y;

        return new Matrix(
            scaleX, 0,
            0, scaleY,
            offsetX, offsetY);
    }

    private void DrawEditorGrid(DrawingContext context, PlotMetrics plot)
    {
        var step = Math.Max(0.0001, EditorGridStep);
        if (!TryScreenToWorld(new Point(0, 0), out var worldTopLeft) ||
            !TryScreenToWorld(new Point(Bounds.Width, Bounds.Height), out var worldBottomRight))
        {
            return;
        }

        var minX = Math.Min(worldTopLeft.X, worldBottomRight.X);
        var maxX = Math.Max(worldTopLeft.X, worldBottomRight.X);
        var minY = Math.Min(worldTopLeft.Y, worldBottomRight.Y);
        var maxY = Math.Max(worldTopLeft.Y, worldBottomRight.Y);
        const double minLineSpacing = 4.0;
        var lineSpacing = step * Math.Min(plot.Width, plot.Height) * _zoom;
        step *= Math.Max(1, Math.Ceiling(minLineSpacing / lineSpacing));

        var worldScale = Math.Max(1e-9, ((plot.Width + plot.Height) * 0.5) * _zoom);
        var lineWidth = 1.0 / worldScale;
        if (lineWidth * worldScale < 0.35)
        {
            return;
        }

        var minorPen = _penCache.Get(Color.Parse("#1E6A8A9E"), 1.0 / worldScale);
        var majorPen = _penCache.Get(Color.Parse("#32AFD5F2"), 1.25 / worldScale);

        var firstX = Math.Floor(minX / step) * step;
        var firstY = Math.Floor(minY / step) * step;

        using (context.PushTransform(GetWorldToScreenMatrix(plot)))
        {
            for (var wx = firstX; wx <= maxX + (step * 0.5); wx += step)
            {
                var ix = (long)Math.Round(wx / step, MidpointRounding.AwayFromZero);
                var isMajor = Math.Abs(ix % 6) == 0;
                context.DrawLine(
                    isMajor ? majorPen : minorPen,
                    new Point(wx, minY),
                    new Point(wx, maxY));
            }

            for (var wy = firstY; wy <= maxY + (step * 0.5); wy += step)
            {
                var iy = (long)Math.Round(wy / step, MidpointRounding.AwayFromZero);
                var isMajor = Math.Abs(iy % 6) == 0;
                context.DrawLine(
                    isMajor ? majorPen : minorPen,
                    new Point(minX, wy),
                    new Point(maxX, wy));
            }
        }
    }


    private double GetMaxZoom()
    {
        if (MaxZoomOverride > 0)
        {
            return Math.Max(GetMinZoom() + 0.01, MaxZoomOverride);
        }

        return ViewMode switch
        {
            MapViewMode.Universe => 60.0,
            MapViewMode.Region => GetAdaptiveRegionMaxZoom(),
            _ => 12.0
        };
    }

    private double GetAdaptiveRegionMaxZoom()
    {
        // denser/larger regions (smaller typical spacing) get higher max zoom.
        var density01 = GetRegionDensity01();
        var maxZoom = RegionMaxZoomSparse + ((RegionMaxZoomDense - RegionMaxZoomSparse) * density01);
        return Math.Max(GetMinZoom() + 0.01, maxZoom);
    }

    private double GetRegionDensity01()
    {
        var spacing = Math.Max(1e-6, _typicalLinkSpacing);
        return Math.Clamp((DenseSpacingHigh - spacing) / Math.Max(1e-9, DenseSpacingHigh - DenseSpacingLow), 0.0, 1.0);
    }

    private double GetMinZoom()
    {
        return Math.Clamp(MinZoom, 0.01, 1000.0);
    }

    /// <summary>The zoom bounds the slider between: the same values wheel zoom and Fit clamp to.</summary>
    public (double Min, double Max) GetZoomRange() => (GetMinZoom(), GetMaxZoom());

    private PlotMetrics GetPlotMetrics()
    {
        var baseWidth = Math.Max(1.0, Bounds.Width - (BasePadding * 2));
        var baseHeight = Math.Max(1.0, Bounds.Height - (BasePadding * 2));

        if (StretchToWindow)
        {
            return new PlotMetrics(BasePadding, BasePadding, baseWidth, baseHeight);
        }

        var side = Math.Max(1.0, Math.Min(baseWidth, baseHeight));
        var originX = BasePadding + ((baseWidth - side) * 0.5);
        var originY = BasePadding + ((baseHeight - side) * 0.5);
        return new PlotMetrics(originX, originY, side, side);
    }

    private static double Distance(Point a, Point b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return Math.Sqrt((dx * dx) + (dy * dy));
    }

    private bool IsPointVisible(Point p, Rect bounds, double margin)
    {
        var pad = margin;
        return p.X >= -pad &&
               p.Y >= -pad &&
               p.X <= bounds.Width + pad &&
               p.Y <= bounds.Height + pad;
    }

    private bool IsSegmentPotentiallyVisible(Point a, Point b, Rect bounds, double margin)
    {
        var pad = margin;
        if (a.X < -pad && b.X < -pad) return false;
        if (a.Y < -pad && b.Y < -pad) return false;
        if (a.X > bounds.Width + pad && b.X > bounds.Width + pad) return false;
        if (a.Y > bounds.Height + pad && b.Y > bounds.Height + pad) return false;
        return true;
    }

    private int? HitTestUniverseRegionLabel(Point point)
    {
        if (!new Rect(Bounds.Size).Contains(point))
        {
            return null;
        }

        var layouts = BuildUniverseRegionLabelLayouts();
        for (var i = layouts.Count - 1; i >= 0; i--)
        {
            if (layouts[i].Rect.Contains(point))
            {
                return layouts[i].RegionId;
            }
        }

        return null;
    }

    private bool TryToggleRegionSelectionFromLabel(Point point)
    {
        var regionId = HitTestUniverseRegionLabel(point);
        if (regionId is null)
        {
            return false;
        }

        _selectedRegionId = _selectedRegionId == regionId ? null : regionId;
        return true;
    }

    private void ClearSearchHighlight()
    {
        _searchHighlightedNodeId = null;
        _searchHighlightedConstellationId = null;
        _searchHighlightedRegionId = null;
    }

    private void EnsureRegionCentroids()
    {
        if (ReferenceEquals(_regionCentroidGraph, Graph))
        {
            return;
        }

        _regionCentroidGraph = Graph;
        _regionCentroids = Graph is null || Graph.Nodes.Count == 0
            ? []
            : UniverseSceneBatch.BuildRegionCentroids(Graph.Nodes);
    }

    private IReadOnlyList<UniverseRegionLabelLayout> BuildUniverseRegionLabelLayouts()
    {
        if (!ShouldShowUniverseRegionLabels() || Graph is null || Graph.Nodes.Count == 0)
        {
            return [];
        }

        EnsureRegionCentroids();
        var scale = 0.74 + (0.26 * GetUniverseRegionLabelZoomProgress());
        var result = new List<UniverseRegionLabelLayout>(_regionCentroids.Count);
        foreach (var centroid in _regionCentroids)
        {
            var center = ToScreenPoint(centroid.X, centroid.Y);
            var label = GetRegionLabel(centroid.RegionId, centroid.Name);
            var width = (label.Width + 12.0) * scale;
            var height = (label.Height + 6.0) * scale;
            var rect = new Rect(
                center.X - (width / 2.0),
                center.Y - (height / 2.0),
                width,
                height);

            result.Add(new UniverseRegionLabelLayout(centroid.RegionId, rect, label, scale));
        }

        return result;
    }

    private Pen GetLinkPen(
        Pen defaultPen,
        Pen sameConstellationPen,
        Pen sameRegionPen,
        Pen crossRegionPen,
        MapLink link,
        IReadOnlyDictionary<long, MapNode> nodeById)
    {
        if (ViewMode == MapViewMode.UniverseRegions)
        {
            if (!nodeById.TryGetValue(link.FromId, out var fromRegionNode) || !nodeById.TryGetValue(link.ToId, out var toRegionNode))
            {
                return defaultPen;
            }

            var fromColor = GetUniverseRegionOwnerColor(fromRegionNode.RegionName ?? fromRegionNode.Name);
            var toColor = GetUniverseRegionOwnerColor(toRegionNode.RegionName ?? toRegionNode.Name);
            var finalColor = fromColor == toColor
                ? fromColor
                : BlendColors(fromColor, toColor, 0.5);
            var linkColor = Color.FromArgb(196, finalColor.R, finalColor.G, finalColor.B);
            return new Pen(GetCachedBrush(linkColor), 1.15);
        }

        if (!nodeById.TryGetValue(link.FromId, out var fromNode) || !nodeById.TryGetValue(link.ToId, out var toNode))
        {
            return defaultPen;
        }

        var sameConstellation = fromNode.ConstellationId is not null &&
                                toNode.ConstellationId is not null &&
                                fromNode.ConstellationId == toNode.ConstellationId;
        if (sameConstellation)
        {
            return sameConstellationPen;
        }

        var sameRegion = fromNode.RegionId is not null &&
                         toNode.RegionId is not null &&
                         fromNode.RegionId == toNode.RegionId;
        return sameRegion ? sameRegionPen : crossRegionPen;
    }

    // At galaxy-fit zoom the ~18k links recede to a calm web (RIFT img2 / EVE img5) so dots and
    // region names carry the view; full strength by region-detail zoom. Highlighted/selected/
    // route pens bypass this so interaction feedback never fades.
    private const double LinkFadeStartZoom = 1.0;
    private const double LinkFadeEndZoom = 2.5;
    private const double LinkFadeMinAlpha = 0.35;

    private Pen ApplyLinkFade(Pen pen)
    {
        if (ViewMode != MapViewMode.Universe || _zoom >= LinkFadeEndZoom)
        {
            return pen;
        }

        var t = Math.Clamp((_zoom - LinkFadeStartZoom) / (LinkFadeEndZoom - LinkFadeStartZoom), 0.0, 1.0);
        var alpha01 = LinkFadeMinAlpha + ((1.0 - LinkFadeMinAlpha) * t);
        if (alpha01 >= 0.999 || pen.Brush is not ImmutableSolidColorBrush brush)
        {
            return pen;
        }

        var alpha = (byte)Math.Clamp((int)Math.Round(alpha01 * 255.0), 1, 255);
        return _penCache.Get(Color.FromArgb(alpha, brush.Color.R, brush.Color.G, brush.Color.B), pen.Thickness, pen.DashStyle);
    }

    // Per-system detail (labels, security status, indicator chips, intel orbit icons) dissolves
    // across the band where links recede instead of popping off at the label threshold: nothing
    // at galaxy-fit zoom, full detail by region-detail zoom. Region name pills and character
    // rings are deliberately exempt, and selected/hovered/search-highlighted labels stay lit so
    // interaction feedback never fades.
    private const double LabelFadeStartZoom = 1.0;
    private const double LabelFadeEndZoom = 1.5;

    // Intel bands (the New Eden map only): system names light up at 40% zoom. From 40% to 60%
    // each name sits centred on its system over a faint chip (drawn by the reduced map), and
    // from 60% to 70% it slides out to the normal off-to-the-side position.
    private const int IntelLabelLitPercent = 40;

    private double GetUniverseLabelFadeAlpha()
    {
        if (ViewMode != MapViewMode.Universe)
        {
            return 1.0;
        }

        if (UseIntelZoomDetailBands)
        {
            return GetIntelZoomPercent() >= IntelLabelLitPercent ? 1.0 : 0.0;
        }

        if (_zoom >= LabelFadeEndZoom)
        {
            return 1.0;
        }

        if (_zoom <= LabelFadeStartZoom)
        {
            return 0.0;
        }

        return (_zoom - LabelFadeStartZoom) / (LabelFadeEndZoom - LabelFadeStartZoom);
    }

    private static Pen GetHighlightedPen(
        Pen basePen,
        Pen defaultPen,
        Pen sameConstellationPen,
        Pen sameRegionPen,
        Pen crossRegionPen,
        Pen highlightedDefaultPen,
        Pen highlightedSameConstellationPen,
        Pen highlightedSameRegionPen,
        Pen highlightedCrossRegionPen)
    {
        if (ReferenceEquals(basePen, sameConstellationPen))
        {
            return highlightedSameConstellationPen;
        }

        if (ReferenceEquals(basePen, sameRegionPen))
        {
            return highlightedSameRegionPen;
        }

        if (ReferenceEquals(basePen, crossRegionPen))
        {
            return highlightedCrossRegionPen;
        }

        return highlightedDefaultPen;
    }

    private void DrawCurvedAnsiblexLink(DrawingContext context, Point from, Point to, MapLink link, bool highlighted, bool animate)
    {
        var opacity = Math.Clamp(AnsiblexLinkOpacityPercent, 10, 100) / 100.0;
        using var opacityState = opacity < 0.999 ? context.PushOpacity(opacity) : default;
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        var length = Math.Sqrt((dx * dx) + (dy * dy));
        var dashOffset = animate ? (_linkAnimationPhase * 22.0) + ((link.FromId + link.ToId) % 13) : 0;
        var pen = CreateAnsiblexLinkPen(link, from, to, highlighted || animate, dashOffset);
        if (length < 2.0)
        {
            context.DrawLine(pen, from, to);
            if (animate)
            {
                DrawAnimatedRegularLinkEffect(context, from, to, GetAnsiblexLinkColor(link.FromId), link);
            }
            return;
        }

        var nx = -dy / length;
        var ny = dx / length;
        var sign = (((link.FromId ^ link.ToId) & 1) == 0) ? 1.0 : -1.0;
        var offset = Math.Clamp(length * 0.13, 16.0, 62.0);

        // Stronger curvature for short/medium links, where node overlap is most common.
        if (length < 120)
        {
            offset = Math.Max(offset, 34.0);
        }
        else if (length < 220)
        {
            offset = Math.Max(offset, 28.0);
        }

        // If a third node sits close to the midpoint corridor, push the curve farther out.
        var midpoint = new Point((from.X + to.X) * 0.5, (from.Y + to.Y) * 0.5);
        var nearestCenterDistance = double.MaxValue;
        for (var i = 0; i < _screenPositions.Length; i++)
        {
            var p = _screenPositions[i];
            var dpX = p.X - midpoint.X;
            var dpY = p.Y - midpoint.Y;
            var d = Math.Sqrt((dpX * dpX) + (dpY * dpY));
            if (d < nearestCenterDistance)
            {
                nearestCenterDistance = d;
            }
        }

        if (nearestCenterDistance < 34.0)
        {
            offset = Math.Min(76.0, offset + 16.0);
        }

        offset *= sign;
        var control = new Point((from.X + to.X) * 0.5 + (nx * offset), (from.Y + to.Y) * 0.5 + (ny * offset));

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(from, false);
            ctx.QuadraticBezierTo(control, to);
            ctx.EndFigure(false);
        }

        context.DrawGeometry(null, pen, geometry);
    }

    private Pen CreateAnsiblexLinkPen(MapLink link, Point from, Point to, bool highlighted, double dashOffset)
    {
        var fromZone = TryGetAnsiblexZone(link.FromId);
        var toZone = TryGetAnsiblexZone(link.ToId);
        if (fromZone is null || toZone is null)
        {
            return highlighted ? AnsiblexHighlightedLinkPen : AnsiblexLinkPen;
        }

        if (fromZone.Value == toZone.Value && dashOffset == 0)
        {
            return highlighted ? AnsiblexZoneHighlightPens[fromZone.Value] : AnsiblexZonePens[fromZone.Value];
        }

        var start = Color.Parse(AnsiblexZones.ColorHex(fromZone.Value));
        var end = Color.Parse(AnsiblexZones.ColorHex(toZone.Value));
        if (highlighted)
        {
            start = BlendColors(start, Colors.White, 0.35);
            end = BlendColors(end, Colors.White, 0.35);
        }

        var brush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(from, RelativeUnit.Absolute),
            EndPoint = new RelativePoint(to, RelativeUnit.Absolute),
            GradientStops =
            {
                new GradientStop(start, 0),
                new GradientStop(end, 1)
            }
        };
        return new Pen(brush, highlighted ? 3.2 : 2.2, dashStyle: new DashStyle([4.2, 2.8], dashOffset));
    }

    private static Pen[] CreateAnsiblexZonePens(double thickness, double brighten)
    {
        var pens = new Pen[6];
        for (var zone = 1; zone <= 5; zone++)
        {
            var color = Color.Parse(AnsiblexZones.ColorHex(zone));
            if (brighten > 0)
            {
                color = BlendColors(color, Colors.White, brighten);
            }

            pens[zone] = new Pen(
                new ImmutableSolidColorBrush(color),
                thickness,
                dashStyle: new DashStyle([4.2, 2.8], 0));
        }

        return pens;
    }

    private Color GetAnsiblexZoneColor(MapNode node)
    {
        var zone = TryGetAnsiblexZone(node.Id);
        return zone is null ? Color.Parse("#98A6B8") : Color.Parse(AnsiblexZones.ColorHex(zone.Value));
    }

    private Color GetAnsiblexLinkColor(long nodeId)
    {
        var zone = TryGetAnsiblexZone(nodeId);
        return zone is null ? AnimatedAnsiblexColor : Color.Parse(AnsiblexZones.ColorHex(zone.Value));
    }

    private int? TryGetAnsiblexZone(long nodeId)
    {
        if (AnsiblexZonesByNodeId is not null &&
            AnsiblexZonesByNodeId.TryGetValue(nodeId, out var zone))
        {
            return zone.Zone;
        }

        return null;
    }

    private bool TryGetAnsiblexZoneInfo(long nodeId, out AnsiblexSystemZone zone)
    {
        if (AnsiblexZonesByNodeId is not null &&
            AnsiblexZonesByNodeId.TryGetValue(nodeId, out var found) &&
            found is not null)
        {
            zone = found;
            return true;
        }

        zone = null!;
        return false;
    }

    private sealed class AnsiblexHoverLine
    {
        public required int Zone { get; init; }
        public string SortName { get; init; } = string.Empty;
        public required FormattedText Label { get; init; }
        public FormattedText? Meta { get; init; }
        public FormattedText? Ship { get; init; }
        public bool ShowCapitalMark { get; init; }
        public FormattedText? Outbound { get; init; }
        public int OutboundZone { get; init; }
        public FormattedText? Inbound { get; init; }
        public int InboundZone { get; init; }
    }

    private List<AnsiblexHoverLine> BuildAnsiblexHoverLines(MapNode node)
    {
        if (!ShowAnsiblexNetwork ||
            !InfoBoxShowAnsiblexZone ||
            ViewMode == MapViewMode.UniverseRegions ||
            !TryGetAnsiblexZoneInfo(node.Id, out var ownZone))
        {
            return [];
        }

        var ink = new ImmutableSolidColorBrush(Color.Parse(MapBackgroundHex));
        var partners = new List<AnsiblexHoverLine>();
        if (AnsiblexLinks is not null)
        {
            foreach (var link in AnsiblexLinks)
            {
                long? otherId = link.FromId == node.Id
                    ? link.ToId
                    : link.ToId == node.Id
                        ? link.FromId
                        : null;
                if (otherId is null ||
                    !_nodeById.TryGetValue(otherId.Value, out var otherNode) ||
                    !TryGetAnsiblexZoneInfo(otherNode.Id, out var otherZone))
                {
                    continue;
                }

                var toCost = AnsiblexZones.CostTj(AnsiblexShipBaseCostTj, otherZone.Zone);
                var backCost = AnsiblexZones.CostTj(AnsiblexShipBaseCostTj, ownZone.Zone);
                partners.Add(new AnsiblexHoverLine
                {
                    Zone = otherZone.Zone,
                    SortName = otherNode.Name,
                    Label = CreateHoverText(otherNode.Name, Brushes.White, MapTypography.BodySize),
                    Outbound = CreateHoverText(CompactAnsiblexCost(toCost) + " TJ", ink, 11, FontWeight.SemiBold),
                    OutboundZone = otherZone.Zone,
                    Inbound = CreateHoverText(CompactAnsiblexCost(backCost) + " TJ", ink, 11, FontWeight.SemiBold),
                    InboundZone = ownZone.Zone
                });
            }
        }

        partners.Sort((a, b) => string.Compare(a.SortName, b.SortName, StringComparison.OrdinalIgnoreCase));
        if (!ShowAnsiblexCapitalHoverLine)
        {
            return partners;
        }

        var capitalName = string.IsNullOrWhiteSpace(AnsiblexCapitalName) ? "capital" : AnsiblexCapitalName;
        var lines = new List<AnsiblexHoverLine>
        {
            new()
            {
                Zone = ownZone.Zone,
                Label = CreateHoverText($"{ownZone.DistanceLy:0.#} ly", Brushes.White, MapTypography.BodySize),
                Meta = CreateHoverText(capitalName, Brushes.White, MapTypography.BodySize),
                Ship = partners.Count > 0 && !string.IsNullOrWhiteSpace(AnsiblexShipClassName)
                    ? CreateHoverText(AnsiblexShipClassName, Brushes.White, MapTypography.BodySize)
                    : null,
                ShowCapitalMark = true
            }
        };
        lines.AddRange(partners);
        return lines;
    }

    private static FormattedText CreateMapText(string text, double size, IBrush? brush, FontWeight weight = default) =>
        MapTypography.Create(text, size, brush, weight);

    private static FormattedText CreateHoverText(string text, IBrush brush, double size, FontWeight weight = FontWeight.Normal) =>
        CreateMapText(text, size, brush, weight);

    private static string CompactAnsiblexCost(double costTj) =>
        costTj <= 0 ? "0" : costTj.ToString("0.#", CultureInfo.InvariantCulture);

    private static FormattedText CreateZoneChipText(int zone) =>
        CreateMapText($"Z{zone}", MapTypography.SecondarySize, new ImmutableSolidColorBrush(Color.Parse(MapBackgroundHex)), FontWeight.SemiBold);

    private const double AnsiblexDirectionArrowWidth = 12;
    private const double AnsiblexDirectionArrowHeight = 10;
    private static readonly StreamGeometry AnsiblexRightArrow = CreateAnsiblexDirectionArrow(pointsRight: true);
    private static readonly StreamGeometry AnsiblexLeftArrow = CreateAnsiblexDirectionArrow(pointsRight: false);
    private static readonly IBrush AnsiblexDirectionArrowBrush = new ImmutableSolidColorBrush(Color.Parse("#F7FAFF"));
    private static readonly Pen AnsiblexDirectionArrowPen = new(new ImmutableSolidColorBrush(Color.Parse(MapBackgroundHex)), 1.15);

    private static double AnsiblexCostPillWidth(FormattedText text) =>
        5 + AnsiblexDirectionArrowWidth + 5 + text.Width + 6;

    private double DrawAnsiblexCostPill(DrawingContext context, Point origin, FormattedText text, int zone, double height, bool pointsRight)
    {
        var width = AnsiblexCostPillWidth(text);
        var rect = new Rect(origin.X, origin.Y, width, height);
        context.FillRectangle(GetCachedBrush(Color.Parse(AnsiblexZones.ColorHex(zone))), rect, 3);
        var arrowTop = origin.Y + ((height - AnsiblexDirectionArrowHeight) / 2);
        using (context.PushTransform(Matrix.CreateTranslation(origin.X + 5, arrowTop)))
        {
            context.DrawGeometry(AnsiblexDirectionArrowBrush, AnsiblexDirectionArrowPen, pointsRight ? AnsiblexRightArrow : AnsiblexLeftArrow);
        }

        context.DrawText(text, new Point(origin.X + 5 + AnsiblexDirectionArrowWidth + 5, origin.Y + ((height - text.Height) / 2)));
        return width;
    }

    private static StreamGeometry CreateAnsiblexDirectionArrow(bool pointsRight)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            // Thick shaft with a full-height head, in a 12×10 box.
            var figure = pointsRight
                ? new Point[]
                {
                    new(0, 3),
                    new(6, 3),
                    new(6, 0),
                    new(12, 5),
                    new(6, 10),
                    new(6, 7),
                    new(0, 7)
                }
                : new Point[]
                {
                    new(12, 3),
                    new(6, 3),
                    new(6, 0),
                    new(0, 5),
                    new(6, 10),
                    new(6, 7),
                    new(12, 7)
                };
            ctx.BeginFigure(figure[0], true);
            for (var i = 1; i < figure.Length; i++)
            {
                ctx.LineTo(figure[i]);
            }

            ctx.EndFigure(true);
        }

        return geometry;
    }

    private bool IsAnsiblexZoneBadgeNode(long nodeId)
    {
        if (_ansiblexBadgeNodeIds is null
            || !ReferenceEquals(_ansiblexBadgeSource, AnsiblexLinks)
            || _ansiblexBadgeCapitalId != AnsiblexCapitalSystemId)
        {
            _ansiblexBadgeSource = AnsiblexLinks;
            _ansiblexBadgeCapitalId = AnsiblexCapitalSystemId;
            _ansiblexBadgeNodeIds = [];
            if (AnsiblexCapitalSystemId is long capitalId)
            {
                _ansiblexBadgeNodeIds.Add(capitalId);
            }

            if (AnsiblexLinks is not null)
            {
                foreach (var link in AnsiblexLinks)
                {
                    _ansiblexBadgeNodeIds.Add(link.FromId);
                    _ansiblexBadgeNodeIds.Add(link.ToId);
                }
            }
        }

        return _ansiblexBadgeNodeIds!.Contains(nodeId);
    }

    private void DrawAnimatedRegularLinkEffect(DrawingContext context, Point from, Point to, Color baseColor, MapLink link)
    {
        var glowPen = new Pen(GetCachedBrush(Color.FromArgb(176, baseColor.R, baseColor.G, baseColor.B)), 2.9);
        context.DrawLine(glowPen, from, to);

        var baseT = (_linkAnimationPhase + (((link.FromId * 17) + (link.ToId * 31)) % 100) / 100.0) % 1.0;
        for (var i = 0; i < 3; i++)
        {
            var t = (baseT + (i * 0.27)) % 1.0;
            var p = new Point(from.X + ((to.X - from.X) * t), from.Y + ((to.Y - from.Y) * t));
            var alpha = (byte)(235 - (i * 35));
            var radius = 3.15 - (i * 0.38);
            context.DrawEllipse(GetCachedBrush(Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B)), null, p, radius, radius);
        }
    }

    private static Color GetAnimatedRegularLinkColor(Pen basePen)
    {
        if (ReferenceEquals(basePen, SameConstellationPen))
        {
            return AnimatedSameConstellationColor;
        }

        if (ReferenceEquals(basePen, SameRegionPen))
        {
            return AnimatedSameRegionColor;
        }

        if (ReferenceEquals(basePen, CrossRegionPen))
        {
            return AnimatedCrossRegionColor;
        }

        return AnimatedDefaultLinkColor;
    }

    private bool ShouldAnimateAnyLink()
    {
        if (!EnableLinkAnimations || Graph is null)
        {
            return false;
        }

        var anchorNodeId = _hoveredNodeId ?? SelectedNodeId;
        if (anchorNodeId is null)
        {
            return false;
        }

        var id = anchorNodeId.Value;
        if (Graph.Links.Any(l => l.FromId == id || l.ToId == id))
        {
            return true;
        }

        if (ShowAnsiblexNetwork &&
            ViewMode != MapViewMode.UniverseRegions &&
            AnsiblexLinks is not null &&
            AnsiblexLinks.Any(l => l.FromId == id || l.ToId == id))
        {
            return true;
        }

        return false;
    }

    private bool HasAnimatedIntelRings()
    {
        if (!EnableIntelRingAnimations)
        {
            return false;
        }

        if (Graph is null ||
            Bounds.Width <= 1 ||
            Bounds.Height <= 1 ||
            IntelHostileScoresByNodeId is null ||
            IntelHostileScoresByNodeId.Count == 0)
        {
            return false;
        }

        // When zoomed out we render no orbit icons (the zoom fade has them at zero), so there is
        // no visual state to animate — avoid frame-by-frame invalidation.
        var plot = GetPlotMetrics();
        var detailAlpha = ViewMode == MapViewMode.Universe
            ? GetUniverseLabelFadeAlpha()
            : ShouldShowInlineLabels(plot) ? 1.0 : 0.0;
        if (detailAlpha <= 0)
        {
            return false;
        }

        if (_screenPositions.Length != Graph.Nodes.Count)
        {
            UpdateScreenPositions(plot, Bounds.Width / 2.0, Bounds.Height / 2.0);
        }

        var bounds = Bounds;
        foreach (var (nodeId, score) in IntelHostileScoresByNodeId)
        {
            if (score <= 0)
            {
                continue;
            }

            if (!_nodeIndexById.TryGetValue(nodeId, out var index) ||
                index < 0 ||
                index >= _screenPositions.Length)
            {
                continue;
            }

            if (IsPointVisible(_screenPositions[index], bounds, 40))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Report marker halos breathe in screen space at every zoom, so unlike the orbit
    /// icons they need the animation timer whenever a report is on the map.</summary>
    private bool HasAnimatedReportMarkers()
    {
        if (!EnableIntelRingAnimations ||
            Graph is null ||
            Bounds.Width <= 1 ||
            Bounds.Height <= 1)
        {
            return false;
        }

        bool hasIntel = IntelRecentReportsByNodeId is { Count: > 0 };
        bool hasKills = ZkillRecentReportsByNodeId is { Count: > 0 };
        if (!hasIntel && !hasKills)
        {
            return false;
        }

        if (!ScreenCameraMatches())
        {
            var plot = GetPlotMetrics();
            UpdateScreenPositions(plot, Bounds.Width / 2.0, Bounds.Height / 2.0);
        }

        var viewport = new Rect(Bounds.Size);
        if (hasIntel && AnyReportOnScreen(IntelRecentReportsByNodeId!, viewport))
        {
            return true;
        }

        return hasKills && AnyReportOnScreen(ZkillRecentReportsByNodeId!, viewport);
    }

    private bool AnyReportOnScreen<T>(IReadOnlyDictionary<long, T> reports, Rect viewport)
    {
        foreach (var nodeId in reports.Keys)
        {
            if (_nodeIndexById.TryGetValue(nodeId, out var index) &&
                index >= 0 &&
                index < _screenPositions.Length &&
                viewport.Contains(_screenPositions[index]))
            {
                return true;
            }
        }

        return false;
    }

    private double GetIndicatorLabelFontSize() => ShowEditorGrid
        ? EditorNodeLabelFontSize
        : ViewMode == MapViewMode.Region ? RegionNodeLabelFontSize : NodeLabelFontSize;

    private double GetSecondaryLabelFontSize() => ShowEditorGrid
        ? EditorRegionConstellationFontSize
        : IndicatorRegionFontSize;

    private FormattedText GetNodeLabel(long nodeId, string name)
    {
        var fontSize = GetIndicatorLabelFontSize();
        var key = $"{nodeId}:{name}:{fontSize:F1}";
        if (_nodeLabelCache.TryGetValue(key, out var text))
        {
            return text;
        }

        text = CreateMapText(name, fontSize, new SolidColorBrush(Color.Parse("#EEF6FF")), FontWeight.Medium);
        _nodeLabelCache[key] = text;
        return text;
    }

    private FormattedText GetNodeSecondaryLabel(long nodeId, string name)
    {
        var fontSize = GetSecondaryLabelFontSize();
        var key = $"{nodeId}:{name}:{fontSize:F1}";
        if (_nodeSecondaryLabelCache.TryGetValue(key, out var text))
        {
            return text;
        }

        text = CreateMapText(name, fontSize, new SolidColorBrush(Color.Parse("#E6F0FF")));
        _nodeSecondaryLabelCache[key] = text;
        return text;
    }

    private void EnsureVoronoiWorldPolygons()
    {
        if (Graph is null)
        {
            _voronoiWorldPolygonsByNodeId.Clear();
            _voronoiWorldGeometriesByNodeId.Clear();
            _lastGraphForVoronoi = null;
            _lastVoronoiCacheKey = null;
            CancelVoronoiBuild();
            return;
        }

        var cacheKey = ComputeVoronoiCacheKey(Graph);
        if (ReferenceEquals(_lastGraphForVoronoi, Graph) && _lastVoronoiCacheKey == cacheKey && _voronoiWorldPolygonsByNodeId.Count > 0)
        {
            return;
        }

        _voronoiWorldPolygonsByNodeId.Clear();
        _voronoiWorldGeometriesByNodeId.Clear();
        _lastGraphForVoronoi = Graph;
        _lastVoronoiCacheKey = cacheKey;

        if (TryLoadVoronoiFromCache(cacheKey, out var cachedPolygons))
        {
            foreach (var kvp in cachedPolygons)
            {
                _voronoiWorldPolygonsByNodeId[kvp.Key] = kvp.Value;
                _voronoiWorldGeometriesByNodeId[kvp.Key] = BuildWorldGeometry(kvp.Value);
            }
            return;
        }

        StartVoronoiBuild(cacheKey, Graph);
    }

    private void CancelVoronoiBuild()
    {
        _voronoiBuildCts?.Cancel();
        _voronoiBuildCts?.Dispose();
        _voronoiBuildCts = null;
        _voronoiBuildTask = null;
        _voronoiBuildKey = null;
    }

    private void StartVoronoiBuild(string cacheKey, MapGraph graph)
    {
        if (_voronoiBuildTask is { IsCompleted: false } && _voronoiBuildKey == cacheKey)
        {
            return;
        }

        CancelVoronoiBuild();
        _voronoiBuildCts = new CancellationTokenSource();
        _voronoiBuildKey = cacheKey;
        var token = _voronoiBuildCts.Token;

        _voronoiBuildTask = Task.Run(
            () => BuildVoronoiPolygons(graph, _graphMinX, _graphMaxX, _graphMinY, _graphMaxY, _typicalLinkSpacing, token),
            token);

        _ = _voronoiBuildTask.ContinueWith(task =>
        {
            if (task.IsCanceled || task.IsFaulted || token.IsCancellationRequested)
            {
                return;
            }

            Dispatcher.UIThread.Post(() =>
            {
                if (Graph is null || _lastVoronoiCacheKey != cacheKey || _voronoiBuildKey != cacheKey)
                {
                    return;
                }

                _voronoiWorldPolygonsByNodeId.Clear();
                _voronoiWorldGeometriesByNodeId.Clear();
                foreach (var kvp in task.Result)
                {
                    _voronoiWorldPolygonsByNodeId[kvp.Key] = kvp.Value;
                    _voronoiWorldGeometriesByNodeId[kvp.Key] = BuildWorldGeometry(kvp.Value);
                }

                SaveVoronoiToCache(cacheKey, _voronoiWorldPolygonsByNodeId);
                _universeVoronoiIndex = null;
                _universeIndexedPolygonCount = -1;
                _universeSceneRevision++;
                DisposeUniverseTiles();
                InvalidateMap();
            }, DispatcherPriority.Background);
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    private static Dictionary<long, IReadOnlyList<(double X, double Y)>> BuildVoronoiPolygons(
        MapGraph graph,
        double graphMinX,
        double graphMaxX,
        double graphMinY,
        double graphMaxY,
        double typicalLinkSpacing,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<long, IReadOnlyList<(double X, double Y)>>();
        if (graph.Nodes.Count < 2 || cancellationToken.IsCancellationRequested)
        {
            return result;
        }

        var geometryFactory = new NtsGeometryFactory();
        var minX = graphMinX;
        var maxX = graphMaxX;
        var minY = graphMinY;
        var maxY = graphMaxY;
        var spacing = typicalLinkSpacing > 0 ? typicalLinkSpacing : EstimateTypicalLinkSpacing(graph.Nodes, graph.Links);
        var nodeMaskRadius = Math.Clamp(spacing * 1.95, 0.012, 0.095);
        var linkMaskRadius = Math.Clamp(spacing * 0.72, 0.006, 0.044);
        var maxBufferedLinkLength = spacing * 3.5;
        var envelopePad = Math.Clamp(spacing * 5.0, 0.04, 0.20);

        var nodeIdsByKey = graph.Nodes
            .GroupBy(n => $"{Math.Round(n.X, 8)}:{Math.Round(n.Y, 8)}")
            .ToDictionary(g => g.Key, g => g.Select(n => n.Id).Distinct().ToList());

        var sites = graph.Nodes
            .Select(n => new NtsCoordinate(n.X, n.Y))
            .ToList();

        var territoryMask = BuildVoronoiTerritoryMask(
            graph.Nodes,
            graph.Links,
            geometryFactory,
            nodeMaskRadius,
            linkMaskRadius,
            maxBufferedLinkLength);

        if (territoryMask is null || territoryMask.IsEmpty || cancellationToken.IsCancellationRequested)
        {
            return result;
        }

        var builder = new VoronoiDiagramBuilder();
        builder.SetSites(sites);
        builder.ClipEnvelope = new NtsEnvelope(
            minX - envelopePad,
            maxX + envelopePad,
            minY - envelopePad,
            maxY + envelopePad);

        var diagram = builder.GetDiagram(geometryFactory) as NtsGeometryCollection;
        if (diagram is null)
        {
            return result;
        }

        for (var i = 0; i < diagram.NumGeometries; i++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return result;
            }

            if (diagram.GetGeometryN(i) is not NtsPolygon polygon ||
                polygon.ExteriorRing is null ||
                polygon.ExteriorRing.NumPoints < 4)
            {
                continue;
            }

            var nodeId = ResolveVoronoiOwnerNodeId(polygon, nodeIdsByKey, graph);
            if (nodeId is null)
            {
                continue;
            }

            var clipped = SafeIntersection(polygon, territoryMask);
            if (clipped is null || clipped.IsEmpty)
            {
                continue;
            }
            var points = ExtractLargestPolygonCoordinates(clipped);

            if (points.Count < 3)
            {
                continue;
            }

            result[nodeId.Value] = points;
        }
        return result;
    }

    private static NtsGeometry? SafeIntersection(NtsGeometry a, NtsGeometry b)
    {
        try
        {
            return a.Intersection(b);
        }
        catch
        {
            // Robust fallback for occasional non-noded intersections from Voronoi edges.
            try
            {
                var precision = new NetTopologySuite.Geometries.PrecisionModel(1_000_000d);
                var reducer = new GeometryPrecisionReducer(precision)
                {
                    ChangePrecisionModel = true,
                    Pointwise = false,
                    RemoveCollapsedComponents = true
                };

                var ra = NetTopologySuite.Geometries.Utilities.GeometryFixer.Fix(reducer.Reduce(a)).Buffer(0);
                var rb = NetTopologySuite.Geometries.Utilities.GeometryFixer.Fix(reducer.Reduce(b)).Buffer(0);
                return ra.Intersection(rb);
            }
            catch
            {
                return null;
            }
        }
    }

    private static string ComputeVoronoiCacheKey(MapGraph graph) => VoronoiCacheStore.ComputeKey(graph);

    private static bool TryLoadVoronoiFromCache(string key, out Dictionary<long, IReadOnlyList<(double X, double Y)>> polygons)
    {
        if (VoronoiMemoryCache.TryGet(key, out polygons))
        {
            return true;
        }

        polygons = [];
        try
        {
            var path = Path.Combine(VoronoiCacheDirectory, $"{key}.json");
            if (!File.Exists(path))
            {
                return false;
            }

            var json = File.ReadAllText(path);
            var model = JsonSerializer.Deserialize<VoronoiCacheModel>(json, VoronoiJsonOptions);
            if (model is null || model.Polygons.Count == 0)
            {
                return false;
            }

            foreach (var kvp in model.Polygons)
            {
                polygons[kvp.Key] = kvp.Value.Select(p => (p.X, p.Y)).ToList();
            }

            VoronoiMemoryCache.Set(key, polygons);
            return polygons.Count > 0;
        }
        catch
        {
            polygons = [];
            return false;
        }
    }

    private static void SaveVoronoiToCache(string key, IReadOnlyDictionary<long, IReadOnlyList<(double X, double Y)>> polygons)
    {
        if (polygons.Count == 0)
        {
            return;
        }

        var inMemory = new Dictionary<long, IReadOnlyList<(double X, double Y)>>(polygons.Count);
        foreach (var kvp in polygons)
        {
            inMemory[kvp.Key] = kvp.Value.ToList();
        }
        VoronoiMemoryCache.Set(key, inMemory);

        try
        {
            Directory.CreateDirectory(VoronoiCacheDirectory);
            var model = new VoronoiCacheModel
            {
                Key = key,
                Polygons = polygons.ToDictionary(
                    kvp => kvp.Key,
                    kvp => kvp.Value.Select(p => new PointDto { X = p.X, Y = p.Y }).ToList())
            };

            var json = JsonSerializer.Serialize(model, VoronoiJsonOptions);
            var path = Path.Combine(VoronoiCacheDirectory, $"{key}.json");
            File.WriteAllText(path, json);
        }
        catch
        {
            // Best-effort cache persistence only.
        }
    }

    private static NtsGeometry? BuildVoronoiTerritoryMask(
    IReadOnlyList<MapNode> nodes,
    IReadOnlyList<MapLink> links,
    NtsGeometryFactory geometryFactory,
    double nodeMaskRadius,
    double linkMaskRadius,
    double maxBufferedLinkLength)
    {
        var byId = nodes.ToDictionary(n => n.Id);
        var parts = new List<NtsGeometry>();

        foreach (var node in nodes)
        {
            var point = geometryFactory.CreatePoint(new NtsCoordinate(node.X, node.Y));
            parts.Add(point.Buffer(nodeMaskRadius, 8));
        }

        foreach (var link in links)
        {
            if (!byId.TryGetValue(link.FromId, out var from) ||
                !byId.TryGetValue(link.ToId, out var to))
            {
                continue;
            }

            var dx = from.X - to.X;
            var dy = from.Y - to.Y;
            var linkLength = Math.Sqrt((dx * dx) + (dy * dy));

            // Skip long map-spanning links so they don't create huge territory ribbons.
            if (linkLength > maxBufferedLinkLength)
            {
                continue;
            }

            var line = geometryFactory.CreateLineString([
                new NtsCoordinate(from.X, from.Y),
    new NtsCoordinate(to.X, to.Y)
            ]);

            parts.Add(line.Buffer(linkMaskRadius, 6));
        }

        if (parts.Count == 0)
        {
            return null;
        }

        var union = NtsUnaryUnionOp.Union(parts);

        // Small smoothing pass.
        var smoothOut = nodeMaskRadius * 0.28;
        var smoothIn = nodeMaskRadius * 0.07;

        return union
            .Buffer(smoothOut, 4)
            .Buffer(-smoothIn, 4);
    }

    private static long? ResolveVoronoiOwnerNodeId(
    NtsPolygon polygon,
    IReadOnlyDictionary<string, List<long>> nodeIdsByKey,
    MapGraph graph)
    {
        if (polygon.UserData is NtsCoordinate site)
        {
            var key = $"{Math.Round(site.X, 8)}:{Math.Round(site.Y, 8)}";
            if (nodeIdsByKey.TryGetValue(key, out var nodeIds) && nodeIds.Count > 0)
            {
                if (nodeIds.Count == 1)
                {
                    return nodeIds[0];
                }

                // Duplicate coordinates: pick deterministically by nearest to centroid,
                // with stable tie-break on node id.
                var centroidForDuplicate = polygon.Centroid;
                return nodeIds
                    .OrderBy(id =>
                    {
                        var node = graph.Nodes.FirstOrDefault(n => n.Id == id);
                        if (node is null)
                        {
                            return double.MaxValue;
                        }

                        var dx = node.X - centroidForDuplicate.X;
                        var dy = node.Y - centroidForDuplicate.Y;
                        return (dx * dx) + (dy * dy);
                    })
                    .ThenBy(id => id)
                    .First();
            }
        }

        var centroid = polygon.Centroid;

        var nearest = graph.Nodes
            .OrderBy(n =>
            {
                var dx = n.X - centroid.X;
                var dy = n.Y - centroid.Y;
                return (dx * dx) + (dy * dy);
            })
            .FirstOrDefault();

        return nearest?.Id;
    }

    private static IReadOnlyList<(double X, double Y)> ExtractLargestPolygonCoordinates(NtsGeometry geometry)
    {
        if (geometry.IsEmpty)
        {
            return [];
        }

        NtsPolygon? bestPolygon = null;
        var bestArea = 0.0;

        void Consider(NtsGeometry candidate)
        {
            if (candidate is NtsPolygon polygon &&
                polygon.ExteriorRing is not null &&
                polygon.ExteriorRing.NumPoints >= 4 &&
                polygon.Area > bestArea)
            {
                bestPolygon = polygon;
                bestArea = polygon.Area;
            }
        }

        if (geometry is NtsPolygon singlePolygon)
        {
            Consider(singlePolygon);
        }
        else if (geometry is NtsMultiPolygon multiPolygon)
        {
            for (var i = 0; i < multiPolygon.NumGeometries; i++)
            {
                Consider(multiPolygon.GetGeometryN(i));
            }
        }
        else if (geometry is NtsGeometryCollection collection)
        {
            for (var i = 0; i < collection.NumGeometries; i++)
            {
                Consider(collection.GetGeometryN(i));
            }
        }

        if (bestPolygon is null)
        {
            return [];
        }

        return bestPolygon.ExteriorRing.Coordinates
            .Take(bestPolygon.ExteriorRing.Coordinates.Length - 1)
            .Select(c => (c.X, c.Y))
            .ToList();
    }

    private static double EstimateTypicalLinkSpacing(
    IReadOnlyList<MapNode> nodes,
    IReadOnlyList<MapLink> links)
    {
        var byId = nodes.ToDictionary(n => n.Id);
        var lengths = new List<double>(links.Count);

        foreach (var link in links)
        {
            if (!byId.TryGetValue(link.FromId, out var from) ||
                !byId.TryGetValue(link.ToId, out var to))
            {
                continue;
            }

            var dx = from.X - to.X;
            var dy = from.Y - to.Y;
            var d = Math.Sqrt((dx * dx) + (dy * dy));

            if (d > 0)
            {
                lengths.Add(d);
            }
        }

        if (lengths.Count == 0)
        {
            var minX = nodes.Min(n => n.X);
            var maxX = nodes.Max(n => n.X);
            var minY = nodes.Min(n => n.Y);
            var maxY = nodes.Max(n => n.Y);

            return Math.Max((maxX - minX + maxY - minY) * 0.015, 0.01);
        }

        lengths.Sort();
        return lengths[lengths.Count / 2];
    }

    private static StreamGeometry BuildWorldGeometry(IReadOnlyList<(double X, double Y)> polygon)
    {
        var geometry = new StreamGeometry();

        using (var g = geometry.Open())
        {
            g.BeginFigure(new Point(polygon[0].X, polygon[0].Y), true);
            for (var i = 1; i < polygon.Count; i++)
            {
                g.LineTo(new Point(polygon[i].X, polygon[i].Y));
            }
            g.EndFigure(true);
        }

        return geometry;
    }

    private void DrawVoronoiCellWorld(DrawingContext context, MapNode node, Pen borderPen)
    {
        if (_voronoiWorldGeometriesByNodeId.TryGetValue(node.Id, out var geometry) && HasVoronoiFill(node))
        {
            context.DrawGeometry(GetVoronoiFill(node), borderPen, geometry);
        }
    }

    private Color GetNodeBaseColor(MapNode node, MapNodeColorMode mode)
    {
        var color = mode switch
        {
            MapNodeColorMode.Security => MapTypography.ReadableColor(GetSecurityColor(node)),
            MapNodeColorMode.Hostiles => GetIntelHostileColorForNode(node.Id),
            MapNodeColorMode.Region => GetRegionColor(node.RegionId),
            MapNodeColorMode.Star => GetStarColor(node),
            MapNodeColorMode.NullsecTrueSec => GetNullsecTrueSecColor(node),
            MapNodeColorMode.JoveObservatory => node.HasJoveObservatory ? Color.Parse("#2ED436") : Color.Parse("#98A6B8"),
            MapNodeColorMode.IceBelts => node.IceFieldCount > 0 ? Color.Parse("#58B9FF") : Color.Parse("#98A6B8"),
            MapNodeColorMode.Storms => GetStormColor(node),
            MapNodeColorMode.Wormholes => GetHubWormholeColor(node),
            MapNodeColorMode.SovUpgrades => GetSovUpgradeColor(GetVisibleSovUpgrades(node.SovUpgrades, IndicatorSovUpgradeFilterKeys).ToList()),
            MapNodeColorMode.Incursions => node.HasActiveIncursion ? Color.Parse("#A77BFF") : Color.Parse("#98A6B8"),
            MapNodeColorMode.PharoluxCynoBeacon => node.HasPharoluxCynoBeacon ? Color.Parse("#3EE0FF") : Color.Parse("#98A6B8"),
            MapNodeColorMode.SystemJumps => GetActivityHeatColor(MapNodeColorMode.SystemJumps, node.SystemJumps),
            MapNodeColorMode.ShipKills => GetActivityHeatColor(MapNodeColorMode.ShipKills, node.ShipKills),
            MapNodeColorMode.PodKills => GetActivityHeatColor(MapNodeColorMode.PodKills, node.PodKills),
            MapNodeColorMode.NpcKills => GetActivityHeatColor(MapNodeColorMode.NpcKills, node.NpcKills),
            MapNodeColorMode.AnsiblexZone => GetAnsiblexZoneColor(node),
            _ => Color.Parse("#98A6B8")
        };
        var brightness = NodePaletteBrightness;
        return brightness == 1.0 ? color : Color.FromArgb(color.A,
            (byte)Math.Round(color.R * brightness), (byte)Math.Round(color.G * brightness),
            (byte)Math.Round(color.B * brightness));
    }

    private Color GetActivityHeatColor(MapNodeColorMode mode, int value)
    {
        EnsureActivityRanges();
        if (!_activityRangesByMode.TryGetValue(mode, out var range))
        {
            return Color.Parse("#98A6B8");
        }

        var min = range.Min;
        var max = range.Max;
        if (max <= min)
        {
            max = min + 1;
        }

        var logMin = Math.Log(1.0 + min);
        var logMax = Math.Log(1.0 + max);
        var logValue = Math.Log(1.0 + Math.Max(value, 0));
        var t = Math.Clamp((logValue - logMin) / (logMax - logMin), 0.0, 1.0);
        return GetHeatRampColor(t);
    }

    private static Color GetHeatRampColor(double t)
    {
        var c0 = Color.Parse("#DDF6E6");
        var c1 = Color.Parse("#A8E6A0");
        var c2 = Color.Parse("#F3E66E");
        var c3 = Color.Parse("#F29B38");
        var c4 = Color.Parse("#FF2D2D");
        return t switch
        {
            <= 0.25 => BlendColors(c0, c1, t * 4.0),
            <= 0.5 => BlendColors(c1, c2, (t - 0.25) * 4.0),
            <= 0.75 => BlendColors(c2, c3, (t - 0.5) * 4.0),
            _ => BlendColors(c3, c4, (t - 0.75) * 4.0)
        };
    }

    private void EnsureActivityRanges()
    {
        var currentGraph = Graph;
        var nodeCount = currentGraph?.Nodes.Count ?? 0;
        if (ReferenceEquals(currentGraph, _activityRangeGraph) && nodeCount == _activityRangeNodeCount)
        {
            return;
        }

        _activityRangeGraph = currentGraph;
        _activityRangeNodeCount = nodeCount;
        _activityRangesByMode.Clear();
        if (currentGraph is null || nodeCount == 0)
        {
            return;
        }

        BuildActivityRange(currentGraph.Nodes, MapNodeColorMode.SystemJumps, static n => n.SystemJumps);
        BuildActivityRange(currentGraph.Nodes, MapNodeColorMode.ShipKills, static n => n.ShipKills);
        BuildActivityRange(currentGraph.Nodes, MapNodeColorMode.PodKills, static n => n.PodKills);
        BuildActivityRange(currentGraph.Nodes, MapNodeColorMode.NpcKills, static n => n.NpcKills);
    }

    private void BuildActivityRange(IReadOnlyList<MapNode> nodes, MapNodeColorMode mode, Func<MapNode, int> selector)
    {
        var values = nodes
            .Select(selector)
            .Where(v => v > 0)
            .ToArray();
        if (values.Length == 0)
        {
            return;
        }

        _activityRangesByMode[mode] = (values.Min(), values.Max());
    }

    private static Color GetSovUpgradeColor(IReadOnlyList<SovUpgradeEntry> upgrades)
    {
        if (upgrades.Count == 0)
        {
            return Color.Parse("#98A6B8");
        }

        if (upgrades.Any(x => x.UpgradeName.Contains("Major Threat Detection Array", StringComparison.OrdinalIgnoreCase)))
        {
            return Color.Parse("#D06A4A");
        }

        if (upgrades.Any(x => x.UpgradeName.Contains("Minor Threat Detection Array", StringComparison.OrdinalIgnoreCase)))
        {
            return Color.Parse("#E7A95D");
        }

        if (upgrades.Any(x => x.UpgradeName.Contains("Exploration Detector", StringComparison.OrdinalIgnoreCase)))
        {
            return Color.Parse("#58B9FF");
        }

        return Color.Parse("#8CC8A5");
    }

    private static Color GetHubWormholeColor(MapNode node)
    {
        var hasThera = node.HubWormholeConnections.Any(c => c.HubType == WormholeHubType.Thera);
        var hasTurnur = node.HubWormholeConnections.Any(c => c.HubType == WormholeHubType.Turnur);
        if (!hasThera && !hasTurnur)
        {
            return Color.Parse("#98A6B8");
        }

        if (hasThera && hasTurnur)
        {
            return Color.Parse("#ff0000");
        }

        return hasThera ? Color.Parse("#00ff00") : Color.Parse("#ff9c1a");
    }

    private static Color GetStormColor(MapNode node)
    {
        var primary = GetOrderedStormEffects(node).FirstOrDefault();
        return primary is null ? Color.Parse("#98A6B8") : GetStormEffectColor(primary);
    }

    private static Color GetStormEffectColor(StormEffect effect)
    {
        var baseColor = GetStormBaseColor(effect.Type);
        return effect.Strength switch
        {
            StormStrength.Center => baseColor,
            StormStrength.Strong => LerpColor(baseColor, Color.FromRgb(210, 210, 210), 0.25),
            _ => LerpColor(baseColor, Color.FromRgb(210, 210, 210), 0.50)
        };
    }

    private static Color GetStormBaseColor(StormType type)
    {
        return type switch
        {
            StormType.Electrical => Color.Parse("#4AA8FF"),
            StormType.Plasma => Color.Parse("#DE5B52"),
            StormType.Gamma => Color.Parse("#E69138"),
            StormType.Exotic => Color.Parse("#78C5A0"),
            _ => Color.Parse("#A9B2BF")
        };
    }

    internal static IEnumerable<StormEffect> GetOrderedStormEffects(MapNode node)
    {
        return node.StormEffects.Count < 2
            ? node.StormEffects
            : node.StormEffects.OrderByDescending(e => e.Strength)
                .ThenBy(e => e.Type)
                .ThenBy(e => e.CenterSolarSystemId);
    }

    private static IBrush CreateStormBackgroundBands(MapNode node)
    {
        var stops = new GradientStops();
        var index = 0;
        foreach (var effect in GetOrderedStormEffects(node))
        {
            var color = WithAlpha(BrightenForBackground(GetStormEffectColor(effect)), 0.40);
            stops.Add(new GradientStop(color, (double)index / node.StormEffects.Count));
            index++;
            stops.Add(new GradientStop(color, (double)index / node.StormEffects.Count));
        }

        // Different colors at the same offset give adjacent bands a hard edge.
        return new ImmutableLinearGradientBrush(new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
            GradientStops = stops
        });
    }

    private static Color WithAlpha(Color color, double alpha01)
    {
        var a = (byte)Math.Clamp((int)(alpha01 * 255), 0, 255);
        return Color.FromArgb(a, color.R, color.G, color.B);
    }

    private static Color GetSecurityColor(MapNode node)
    {
        var rounded = RoundSecurityForDisplay(node.Security ?? 0.0);
        return rounded switch
        {
            >= 1.0 => Color.Parse("#2C75E1"),
            >= 0.9 => Color.Parse("#399AEB"),
            >= 0.8 => Color.Parse("#4ECEF8"),
            >= 0.7 => Color.Parse("#60DBA3"),
            >= 0.6 => Color.Parse("#71E754"),
            >= 0.5 => Color.Parse("#F5FF83"),
            >= 0.4 => Color.Parse("#DC6C06"),
            >= 0.3 => Color.Parse("#CE440F"),
            >= 0.2 => Color.Parse("#BB1116"),
            >= 0.1 => Color.Parse("#731F1F"),
            _ => Color.Parse("#8D3163")
        };
    }

    private static double RoundSecurityForDisplay(double security)
    {
        if (security == 0.0d)
        {
            return 0.0d;
        }

        if (security > 0.0d && security < 0.05d)
        {
            return Math.Round((security * 10.0d) + 0.5d, MidpointRounding.AwayFromZero) / 10.0d;
        }

        return Math.Round(security * 10.0d, MidpointRounding.AwayFromZero) / 10.0d;
    }

    private string BuildIndicatorLabel(MapNode node) => node.Name;

    private static Color GetRegionColor(int? regionId)
    {
        if (regionId is null)
        {
            return Color.Parse("#8FB0D9");
        }

        var v = Math.Abs(regionId.Value);
        var r = 96 + (v * 37 % 120);
        var g = 96 + (v * 53 % 120);
        var b = 96 + (v * 71 % 120);
        return Color.FromRgb((byte)r, (byte)g, (byte)b);
    }

    private static Color GetStarColor(MapNode node)
    {
        var raw = (node.StarTypeName ?? node.SpectralClass ?? string.Empty).Trim();
        var type = raw.ToUpperInvariant();

        if (type.Length > 0)
        {
            // Explicit in-game type-name mapping first.
            // A0 Blue Small is intentionally the most visible blue.
            if (type == "SUN A0 (BLUE SMALL)")
            {
                return Color.Parse("#4AA3FF");
            }
            if (type == "SUN A0 (CAPTURED BLUE SMALL)")
            {
                return Color.Parse("#63AEFF");
            }
            if (type == "SUN A0 (DISRUPTED BLUE SMALL)")
            {
                return Color.Parse("#6DB6FF");
            }
            if (type == "SUN A0 (GLORY IMMANENCE)")
            {
                return Color.Parse("#5AA9FF");
            }
            if (type == "SUN A0IV (TURBULENT BLUE SUBGIANT)")
            {
                return Color.Parse("#7CC0FF");
            }
            if (type == "SUN B0 (BLUE)")
            {
                return Color.Parse("#79BCFF");
            }
            if (type == "SUN B0 (FRUITFUL IMMANENCE)")
            {
                return Color.Parse("#84C4FF");
            }
            if (type == "SUN B5 (WHITE DWARF)")
            {
                return Color.Parse("#EAF4FF");
            }
            if (type == "SUN F0 (WHITE)")
            {
                return Color.Parse("#F4F8FF");
            }
            if (type == "SUN G3 (PINK SMALL)")
            {
                return Color.Parse("#FFC6DA");
            }
            if (type == "SUN G5 (GOLD IMMANENCE)")
            {
                return Color.Parse("#FFD76B");
            }
            if (type == "SUN G5 (PINK)")
            {
                return Color.Parse("#FFB7D3");
            }
            if (type == "SUN G5 (YELLOW)")
            {
                return Color.Parse("#FFE08A");
            }
            if (type == "SUN K3 (YELLOW SMALL)")
            {
                return Color.Parse("#FFD98A");
            }
            if (type == "SUN K5 (ORANGE BRIGHT)")
            {
                return Color.Parse("#FFB35A");
            }
            if (type == "SUN K5 (RED GIANT)")
            {
                return Color.Parse("#FF8066");
            }
            if (type == "SUN K7 (ORANGE)")
            {
                return Color.Parse("#FFA55E");
            }
            if (type == "SUN M0 (ORANGE RADIANT)")
            {
                return Color.Parse("#FF9560");
            }
            if (type == "SUN O1 (BRIGHT BLUE)")
            {
                return Color.Parse("#66B7FF");
            }
            if (type == "SUN O1 (DIVINE IMMANENCE)")
            {
                return Color.Parse("#73BEFF");
            }

            // Fallback for compact type labels / spectral-like formats.
            var firstClassLetter = type.FirstOrDefault(c => c is >= 'A' and <= 'Z');
            switch (firstClassLetter)
            {
                case 'O': return Color.Parse("#6FA8FF");
                case 'B': return Color.Parse("#9CC4FF");
                case 'A': return Color.Parse("#E9F1FF");
                case 'F': return Color.Parse("#FFF4D6");
                case 'G': return Color.Parse("#FFE08A");
                case 'K': return Color.Parse("#FFB05A");
                case 'M': return Color.Parse("#FF6B5C");
                case 'L': return Color.Parse("#F45A46");
                case 'T': return Color.Parse("#C84B3A");
                case 'Y': return Color.Parse("#A74135");
            }
        }

        if (type.Contains("BLUE") || type.Contains("TYPE O"))
        {
            return Color.Parse("#8FB8FF");
        }
        if (type.Contains("TYPE B"))
        {
            return Color.Parse("#A5C7FF");
        }
        if (type.Contains("WHITE") || type.Contains("TYPE A"))
        {
            return Color.Parse("#EAF2FF");
        }
        if (type.Contains("TYPE F"))
        {
            return Color.Parse("#FFF6D1");
        }
        if (type.Contains("YELLOW") || type.Contains("TYPE G"))
        {
            return Color.Parse("#FFE08A");
        }
        if (type.Contains("ORANGE") || type.Contains("TYPE K"))
        {
            return Color.Parse("#FFB869");
        }
        if (type.Contains("RED") || type.Contains("TYPE M"))
        {
            return Color.Parse("#FF7E6B");
        }
        if (type.Contains("TYPE L"))
        {
            return Color.Parse("#FF985E");
        }
        if (type.Contains("TYPE T"))
        {
            return Color.Parse("#D45B4A");
        }
        if (type.Contains("TYPE Y"))
        {
            return Color.Parse("#B3433A");
        }
        if (type.Contains("DWARF"))
        {
            return Color.Parse("#E7F0FF");
        }
        if (type.Contains("CARBON"))
        {
            return Color.Parse("#FF9A87");
        }

        return Color.Parse("#C9D8EE");
    }

    private static Color GetNullsecTrueSecColor(MapNode node)
    {
        var security = node.Security ?? 0.0;
        if (security > 0.0)
        {
            return Color.Parse("#8FB0D9");
        }

        // Truesec gradient for null systems:
        // -0.1 => orange, mid => red, -1.0 => null purple.
        var clamped = Math.Clamp(security, -1.0, -0.1);
        var t = (-0.1 - clamped) / 0.9; // 0 at -0.1, 1 at -1.0

        var orange = Color.Parse("#FF9B4A");
        var red = Color.Parse("#D84545");
        var purple = Color.Parse("#8D3163");

        if (t < 0.55)
        {
            return LerpColor(orange, red, t / 0.55);
        }

        return LerpColor(red, purple, (t - 0.55) / 0.45);
    }

    private static Color LerpColor(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0.0, 1.0);
        byte Mix(byte x, byte y) => (byte)Math.Clamp((int)Math.Round(x + ((y - x) * t)), 0, 255);
        return Color.FromRgb(Mix(a.R, b.R), Mix(a.G, b.G), Mix(a.B, b.B));
    }

    private static Color BrightenForBackground(Color color)
    {
        static byte Lift(byte c)
        {
            // Lift 16% toward white to make Voronoi/background fills read clearer.
            return (byte)Math.Clamp(c + ((255 - c) * 0.16), 0, 255);
        }

        return Color.FromRgb(Lift(color.R), Lift(color.G), Lift(color.B));
    }

    private static string? GetStarClassDisplayValue(MapNode node)
    {
        if (!string.IsNullOrWhiteSpace(node.StarTypeName))
        {
            return node.StarTypeName;
        }

        if (!string.IsNullOrWhiteSpace(node.SpectralClass))
        {
            return node.SpectralClass;
        }

        return null;
    }

    private FormattedText GetRegionLabel(int regionId, string name)
    {
        if (_regionLabelCache.TryGetValue(regionId, out var text))
        {
            return text;
        }

        text = CreateMapText(name, 14, new SolidColorBrush(Color.Parse("#f1f7ff")), FontWeight.Medium);
        _regionLabelCache[regionId] = text;
        return text;
    }

    private void DrawIndicatorLabel(DrawingContext context, MapNode node, Point origin, IBrush? background = null)
    {
        const double gap = 7.0;
        const double lineGap = 1.0;
        var labelFontSize = GetIndicatorLabelFontSize();
        var regionLabelFontSize = ShowEditorGrid ? EditorRegionConstellationFontSize : IndicatorRegionFontSize;
        var nameText = BuildIndicatorLabel(node);
        var name = GetNodeLabel(node.Id, nameText);
        FormattedText? sec = null;

        if (ShowIndicatorSecurityStatus && node.Security is not null)
        {
            var rounded = RoundSecurityForDisplay(node.Security.Value);
            var securityLabel = rounded.ToString("0.0", CultureInfo.InvariantCulture);
            sec = CreateMapText(securityLabel, labelFontSize, GetCachedBrush(MapTypography.ReadableColor(GetSecurityColor(node))), FontWeight.SemiBold);
        }

        FormattedText? region = null;
        if ((ShowIndicatorRegion || (ShowEditorGrid && ShowEditorRegionLabel)) && !string.IsNullOrWhiteSpace(node.RegionName))
        {
            region = CreateMapText(node.RegionName, regionLabelFontSize, new SolidColorBrush(Color.Parse("#E6F0FF")));
        }

        FormattedText? constellation = null;
        if (ShowIndicatorConstellation && !string.IsNullOrWhiteSpace(node.ConstellationName))
        {
            constellation = CreateMapText(node.ConstellationName, regionLabelFontSize, new SolidColorBrush(Color.Parse("#E6F0FF")));
        }

        var starClass = GetStarClassDisplayValue(node);
        FormattedText? starClassText = null;
        if (ShowIndicatorStarClass && !string.IsNullOrWhiteSpace(starClass))
        {
            starClassText = GetNodeSecondaryLabel(node.Id, starClass);
        }

        FormattedText? zoneChipText = null;
        Color zoneChipColor = default;
        var zoneChipWidth = 0.0;
        const double zoneChipGap = 6.0;
        if (ShowIndicatorAnsiblexZone && IsAnsiblexZoneBadgeNode(node.Id) && TryGetAnsiblexZoneInfo(node.Id, out var ansiblexZone))
        {
            zoneChipText = CreateMapText($"Z{ansiblexZone.Zone}", MapTypography.SecondarySize, new ImmutableSolidColorBrush(Color.Parse(MapBackgroundHex)), FontWeight.SemiBold);
            zoneChipColor = Color.Parse(AnsiblexZones.ColorHex(ansiblexZone.Zone));
            zoneChipWidth = zoneChipText.Width + 8;
        }

        var firstLineWidth = name.Width
            + (sec is null ? 0 : gap + sec.Width)
            + (zoneChipText is null ? 0 : zoneChipGap + zoneChipWidth);
        var width = firstLineWidth;
        if (region is not null)
        {
            width = Math.Max(width, region.Width);
        }
        if (constellation is not null)
        {
            width = Math.Max(width, constellation.Width);
        }
        if (starClassText is not null)
        {
            width = Math.Max(width, starClassText.Width);
        }

        var height = name.Height;
        if (region is not null)
        {
            height += lineGap + region.Height;
        }
        if (constellation is not null)
        {
            height += lineGap + constellation.Height;
        }
        if (starClassText is not null)
        {
            height += lineGap + starClassText.Height;
        }

        var rect = new Rect(origin.X - MapTypography.LabelPadX, origin.Y - MapTypography.LabelPadY, width + MapTypography.LabelPadX * 2, height + MapTypography.LabelPadY * 2);
        context.FillRectangle(background ?? NodeLabelBackgroundBrush, rect, 3);

        context.DrawText(name, origin);
        var firstLineCursor = origin.X + name.Width;
        if (sec is not null)
        {
            firstLineCursor += gap;
            var secOrigin = new Point(firstLineCursor, origin.Y);
            context.DrawText(sec, secOrigin);
            firstLineCursor += sec.Width;
        }

        if (zoneChipText is not null)
        {
            firstLineCursor += zoneChipGap;
            var chipRect = new Rect(firstLineCursor, origin.Y, zoneChipWidth, name.Height);
            context.FillRectangle(GetCachedBrush(zoneChipColor), chipRect, 3);
            context.DrawText(
                zoneChipText,
                new Point(chipRect.X + 4, chipRect.Y + ((name.Height - zoneChipText.Height) / 2)));
        }

        var y = origin.Y + name.Height + lineGap;
        if (region is not null)
        {
            context.DrawText(region, new Point(origin.X, y));
            y += region.Height + lineGap;
        }

        if (constellation is not null)
        {
            context.DrawText(constellation, new Point(origin.X, y));
            y += constellation.Height + lineGap;
        }

        if (starClassText is not null)
        {
            context.DrawText(starClassText, new Point(origin.X, y));
        }

        var indicatorIconCursorX = rect.X + IndicatorIconLeftPadding;
        if (ShowIndicatorA0StarIcon && IsA0BlueSmall(node))
        {
            DrawA0Icon(context, new Point(indicatorIconCursorX, rect.Bottom), IndicatorIconSize);
            indicatorIconCursorX += IndicatorIconSize + IndicatorIconSlotGap;
        }
        if (ShowIndicatorJoveObservatoryIcon && node.HasJoveObservatory)
        {
            DrawJoveObservatoryIcon(context, new Point(indicatorIconCursorX, rect.Bottom), IndicatorIconSize);
            indicatorIconCursorX += IndicatorIconSize + IndicatorIconSlotGap;
        }
        if (ShowIndicatorIceBeltsIcon && node.IceFieldCount > 0)
        {
            DrawIceFieldIcon(context, new Point(indicatorIconCursorX, rect.Bottom), IndicatorIconSize);
            indicatorIconCursorX += IndicatorIconSize + IndicatorIconSlotGap;
        }
        if (ShowIndicatorStormIcon)
        {
            foreach (var effect in GetOrderedStormEffects(node))
            {
                DrawStormIcon(context, effect, new Point(indicatorIconCursorX, rect.Bottom), IndicatorIconSize);
                indicatorIconCursorX += IndicatorIconSize + IndicatorIconSlotGap;
            }
        }
        if (ShowIndicatorWormholeIcon && node.HubWormholeConnections.Count > 0)
        {
            DrawHubWormholeIcon(context, node, new Point(indicatorIconCursorX, rect.Bottom), IndicatorIconSize);
            indicatorIconCursorX += IndicatorIconSize + IndicatorIconSlotGap;
        }
        if (ShowIndicatorIncursionIcon && node.HasActiveIncursion)
        {
            DrawIncursionIcon(context, new Point(indicatorIconCursorX, rect.Bottom), IndicatorIconSize);
            indicatorIconCursorX += IndicatorIconSize + IndicatorIconSlotGap;
        }
        if (ShowIndicatorPharoluxCynoBeacon && node.HasPharoluxCynoBeacon)
        {
            DrawPharoluxCynoBeaconIcon(context, new Point(indicatorIconCursorX, rect.Bottom), IndicatorIconSize);
            indicatorIconCursorX += IndicatorIconSize + IndicatorIconSlotGap;
        }
        if (ShowIndicatorSystemJumps && node.SystemJumps > 0)
        {
            indicatorIconCursorX += DrawCountIconBadge(context, SystemJumpsIcon.Value, node.SystemJumps, new Point(indicatorIconCursorX, rect.Bottom), IndicatorIconSize, IndicatorCountFontSize);
        }
        if (ShowIndicatorShipKills && node.ShipKills > 0)
        {
            indicatorIconCursorX += DrawCountIconBadge(context, ShipKillsIcon.Value, node.ShipKills, new Point(indicatorIconCursorX, rect.Bottom), IndicatorIconSize, IndicatorCountFontSize);
        }
        if (ShowIndicatorPodKills && node.PodKills > 0)
        {
            indicatorIconCursorX += DrawCountIconBadge(context, PodKillsIcon.Value, node.PodKills, new Point(indicatorIconCursorX, rect.Bottom), IndicatorIconSize, IndicatorCountFontSize);
        }
        if (ShowIndicatorNpcKills && node.NpcKills > 0)
        {
            indicatorIconCursorX += DrawCountIconBadge(context, NpcKillsIcon.Value, node.NpcKills, new Point(indicatorIconCursorX, rect.Bottom), IndicatorIconSize, IndicatorCountFontSize);
        }
        FormattedText? jumpRangeIndicatorText = null;
        Bitmap? jumpRangeIndicatorIcon = null;
        if (ShowIndicatorJumpRangeLy &&
            JumpRangeDistancesByNodeId is not null &&
            JumpRangeDistancesByNodeId.TryGetValue(node.Id, out var jumpDistancesForNode) &&
            jumpDistancesForNode.Count > 0)
        {
            var best = jumpDistancesForNode
                .OrderByDescending(x => x.IsInRange)
                .ThenBy(x => x.DistanceLy)
                .First();
            var overlapSuffix = jumpDistancesForNode.Count > 1 ? $" (+{jumpDistancesForNode.Count - 1})" : string.Empty;
            jumpRangeIndicatorText = CreateMapText(
                $"{best.DistanceLy:0.0} LY{overlapSuffix}",
                IndicatorJumpRangeFontSize,
                Brushes.White,
                FontWeight.SemiBold);
            jumpRangeIndicatorIcon = best.IsInRange ? JumpRangeInRangeIcon.Value : JumpRangeOutRangeIcon.Value;
        }

        // Planet icons sit under the primary row. SOV stays on the next row and collapses upward when a row is empty.
        var primaryRowHasIcons = indicatorIconCursorX > (rect.X + IndicatorIconLeftPadding);
        var visiblePlanets = ShowIndicatorPlanets
            ? GetVisiblePlanetTypeIds(node.PlanetTypeIds, IndicatorPlanetFilterTypeIds)
            : [];
        var planetRows = GetPlanetIconRowCount(visiblePlanets.Count);
        var planetRowY = primaryRowHasIcons ? rect.Bottom + IndicatorPlanetIconRowStride : rect.Bottom;
        if (planetRows > 0)
        {
            DrawPlanetTypeIcons(context, visiblePlanets, rect.X + IndicatorIconLeftPadding, planetRowY, IndicatorIconSize, IndicatorPlanetIconRowStride);
        }

        var sovIndicatorRowY = planetRows > 0
            ? planetRowY + (planetRows * IndicatorPlanetIconRowStride)
            : primaryRowHasIcons
                ? rect.Bottom + IndicatorIconSize + 2
                : rect.Bottom;
        var sovIconSlot = 0;
        if (ShowIndicatorSovUpgradeIcon && node.SovUpgrades.Count > 0)
        {
            foreach (var sov in GetVisibleSovUpgrades(node.SovUpgrades, IndicatorSovUpgradeFilterKeys))
            {
                var iconX = rect.X + IndicatorIconLeftPadding + (sovIconSlot * SovIconSlotStride);
                var iconY = sovIndicatorRowY;
                DrawSovUpgradeIcon(context, sov, new Point(iconX, iconY), SovIconSize, sov.MiningSiteStatus == MiningSiteStatus.Available ? 1.0 : 0.32);
                _sovUpgradeIconHitTargets.Add((new Rect(iconX, iconY, SovIconSize, SovIconSize), new MapSovUpgradeHit
                {
                    SolarSystemId = node.Id,
                    UpgradeName = sov.UpgradeName,
                    Tier = sov.Tier
                }));
                sovIconSlot++;
            }
        }
        if (ShowIndicatorSovUpgradeIcon &&
            _indicatorExplorationOverlapByNodeId.TryGetValue(node.Id, out var overlapCount) &&
            overlapCount > 0)
        {
            var iconX = rect.X + IndicatorIconLeftPadding + (sovIconSlot * SovIconSlotStride);
            var iconY = sovIndicatorRowY;
            var sourceUpgrade = GetNodeExplorationDetector(node, IndicatorSovUpgradeFilterKeys)
                ?? new SovUpgradeEntry { UpgradeName = "Exploration Detector", Tier = 1 };
            var isDirectSource = _indicatorExplorationSourceNodeIds.Contains(node.Id);
            DrawSovUpgradeIcon(context, sourceUpgrade, new Point(iconX, iconY), SovIconSize, isDirectSource ? 1.0 : 0.5);

            var counterText = CreateMapText($"x{overlapCount}", MapTypography.SecondarySize, Brushes.White, FontWeight.SemiBold);
            context.DrawText(counterText, new Point(iconX + SovIconSize + 1, iconY + ((SovIconSize - counterText.Height) / 2)));
            // The dimmed overlap marker needs a hit target as well, or hovering it never names the icon.
            _sovUpgradeIconHitTargets.Add((new Rect(iconX, iconY, SovIconSize + 1 + counterText.Width, SovIconSize),
                new MapSovUpgradeHit
                {
                    SolarSystemId = node.Id,
                    UpgradeName = sourceUpgrade.UpgradeName,
                    Tier = sourceUpgrade.Tier,
                    Note = ExplorationOverlapNote(overlapCount, isDirectSource)
                }));
            sovIconSlot += 2;
        }

        if (jumpRangeIndicatorText is not null)
        {
            var indicatorY = sovIconSlot > 0
                ? sovIndicatorRowY + SovIconSize + 2
                : planetRows > 0
                    ? planetRowY + (planetRows * IndicatorPlanetIconRowStride)
                    : primaryRowHasIcons
                        ? rect.Bottom + IndicatorIconSize + 2
                        : rect.Bottom + 2;
            var textX = rect.X + IndicatorIconLeftPadding;
            if (jumpRangeIndicatorIcon is not null)
            {
                DrawBitmap(context, jumpRangeIndicatorIcon, new Point(textX, indicatorY - 1), IndicatorJumpRangeIconSize);
                textX += IndicatorJumpRangeIconSize + 3;
            }

            context.DrawText(jumpRangeIndicatorText, new Point(textX, indicatorY));
        }
    }

    private static void DrawCenteredText(DrawingContext context, string message, Rect bounds)
    {
        var text = CreateMapText(
            message,
            14,
            EmptyTextBrush);

        var origin = new Point((bounds.Width - text.Width) / 2, (bounds.Height - text.Height) / 2);
        context.DrawText(text, origin);
    }

    private static Rect GetUniverseRegionNodeRect(MapNode node, Point center, double scale = 1.0)
    {
        var text = CreateMapText(
            node.Name,
            12.5,
            Brushes.White,
            FontWeight.Medium);
        const double padX = 11.5;
        const double padY = 5.8;
        var width = (text.Width + (padX * 2)) * scale;
        var height = (text.Height + (padY * 2)) * scale;
        return new Rect(center.X - (width / 2.0), center.Y - (height / 2.0), width, height);
    }

    private static Color BlendColors(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        byte Mix(byte x, byte y) => (byte)Math.Clamp((int)Math.Round((x * (1 - t)) + (y * t)), 0, 255);
        return Color.FromArgb(Mix(a.A, b.A), Mix(a.R, b.R), Mix(a.G, b.G), Mix(a.B, b.B));
    }

    private static Color GetUniverseRegionOwnerColor(string? regionName)
    {
        if (string.IsNullOrWhiteSpace(regionName))
        {
            return Color.Parse("#7A5BAA");
        }

        var name = regionName.Trim();
        if (name.Equals("Pochven", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("Yasna Zakh", StringComparison.OrdinalIgnoreCase))
        {
            return Color.Parse("#C44A5A");
        }

        if (IsRegionNameIn(name, "The Forge", "Lonetrek", "The Citadel", "Black Rise"))
        {
            return Color.Parse("#4B87D9"); // Caldari
        }

        if (IsRegionNameIn(name, "Heimatar", "Metropolis", "Molden Heath"))
        {
            return Color.Parse("#D9823B"); // Minmatar
        }

        if (IsRegionNameIn(name, "Domain", "Tash-Murkon", "Kador", "Kor-Azor", "Devoid", "Khanid", "The Bleak Lands", "Aridia"))
        {
            return Color.Parse("#D6B94A"); // Amarr
        }

        if (IsRegionNameIn(name, "Essence", "Sinq Laison", "Verge Vendor", "Placid", "Solitude", "Everyshore"))
        {
            return Color.Parse("#4FAE67"); // Gallente
        }

        if (name.Equals("Genesis", StringComparison.OrdinalIgnoreCase))
        {
            return Color.Parse("#D6B94A"); // Amarr override
        }

        if (name.Equals("Derelik", StringComparison.OrdinalIgnoreCase))
        {
            return Color.Parse("#D9823B"); // Minmatar override
        }

        if (name.Equals("Exordium", StringComparison.OrdinalIgnoreCase))
        {
            return Color.Parse("#DCE6F5"); // White override
        }

        return Color.Parse("#7A5BAA"); // Nullsec/default
    }

    private static bool IsRegionNameIn(string value, params string[] names)
    {
        foreach (var n in names)
        {
            if (value.Equals(n, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static void DrawTooltip(DrawingContext context, Point anchor, string text)
    {
        var content = CreateMapText(
            text,
            12,
            Brushes.White);

        var padX = 8.0;
        var padY = 6.0;
        var rect = new Rect(
            anchor.X + 12,
            anchor.Y + 12,
            content.Width + (padX * 2),
            content.Height + (padY * 2));

        context.FillRectangle(TooltipBackgroundBrush, rect, 4);
        context.DrawRectangle(TooltipBorderPen, rect, 4);
        context.DrawText(content, new Point(rect.X + padX, rect.Y + padY));
    }

    private static Point GetNodeLabelOrigin(Point nodePoint)
    {
        return new Point(nodePoint.X + NodeLabelOffset.X, nodePoint.Y + NodeLabelOffset.Y);
    }

    private static string GetWormholeMassShort(string? maxShipSize)
    {
        return maxShipSize?.Trim().ToLowerInvariant() switch
        {
            "xlarge" => "XL",
            "large" => "L",
            "medium" => "M",
            "small" => "S",
            _ => "?"
        };
    }

    private static Bitmap? LoadA0StarIcon()
    {
        return LoadIcon("a0-star.png");
    }

    private static Bitmap? LoadJoveObservatoryIcon()
    {
        return LoadIcon("jove_observatory.png");
    }

    private static Bitmap? LoadIceFieldIcon()
    {
        return LoadIcon("iceField.png");
    }

    private static Bitmap? LoadIcon(string fileName)
    {
        try
        {
            var uri = new Uri($"avares://EVE-IW-Preview/Assets/Icons/{fileName}");
            using var stream = AssetLoader.Open(uri);
            return new Bitmap(stream);
        }
        catch
        {
            return null;
        }
    }

    private static void DrawSovUpgradeIcon(DrawingContext context, SovUpgradeEntry upgrade, Point topLeft, double size, double opacity = 1.0)
    {
        var icon = GetSovUpgradeIcon(upgrade);
        if (icon is null)
        {
            return;
        }

        var src = new Rect(0, 0, icon.Size.Width, icon.Size.Height);
        var dst = new Rect(topLeft.X, topLeft.Y, size, size);
        if (opacity >= 0.999)
        {
            context.DrawImage(icon, src, dst);
            return;
        }

        using (context.PushOpacity(Math.Clamp(opacity, 0.0, 1.0)))
        {
            context.DrawImage(icon, src, dst);
        }
    }

    private static Bitmap? GetSovUpgradeIcon(SovUpgradeEntry upgrade)
    {
        var fileName = BuildSovIconFileName(upgrade);
        if (!SovUpgradeIcons.TryGetValue(fileName, out var lazy))
        {
            lazy = new Lazy<Bitmap?>(() => LoadSovUpgradeIcon(fileName));
            SovUpgradeIcons[fileName] = lazy;
        }

        return lazy.Value;
    }

    private bool HasVisibleSovUpgrade(MapNode node) => ShowIndicatorSovUpgradeIcon &&
        node.SovUpgrades.Count > 0 && (IndicatorSovUpgradeFilterKeys is null ||
            GetVisibleSovUpgrades(node.SovUpgrades, IndicatorSovUpgradeFilterKeys).Any());

    private static IEnumerable<SovUpgradeEntry> GetVisibleSovUpgrades(
        IReadOnlyList<SovUpgradeEntry> upgrades,
        IEnumerable<string>? selectedKeys)
    {
        return SovUpgradeFilters.GetVisible(upgrades, selectedKeys);
    }

    private static SovUpgradeEntry? GetNodeExplorationDetector(MapNode node, IEnumerable<string>? selectedKeys)
    {
        return GetVisibleSovUpgrades(node.SovUpgrades, selectedKeys)
            .Where(u => u.UpgradeName.Equals("Exploration Detector", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(u => u.Tier)
            .FirstOrDefault();
    }

    private static string BuildSovFilterKey(SovUpgradeEntry upgrade) => SovUpgradeFilters.BuildFilterKey(upgrade);

    private static string BuildSovIconFileName(SovUpgradeEntry upgrade)
    {
        return SovUpgradeFilters.IsSingleLevel(upgrade.UpgradeName)
            ? $"{upgrade.UpgradeName}.png"
            : $"{upgrade.UpgradeName} {Math.Clamp(upgrade.Tier, 1, 3)}.png";
    }

    private static bool IsSingleLevelSovUpgrade(string upgradeName) => SovUpgradeFilters.IsSingleLevel(upgradeName);

    private static Bitmap? LoadSovUpgradeIcon(string fileName)
    {
        try
        {
            var folder = new Uri("avares://EVE-IW-Preview/Assets/Icons/SOV%20Upgrades/");
            Uri? uri = new Uri(folder, Uri.EscapeDataString(fileName));
            if (!AssetLoader.Exists(uri, null))
            {
                uri = AssetLoader.GetAssets(folder, null).FirstOrDefault(asset =>
                    string.Equals(Uri.UnescapeDataString(asset.Segments[^1]), fileName, StringComparison.OrdinalIgnoreCase));
                if (uri is null) return null;
            }
            using var stream = AssetLoader.Open(uri);
            return new Bitmap(stream);
        }
        catch
        {
            return null;
        }
    }

    private static void DrawStormIcon(DrawingContext context, StormEffect effect, Point topLeft, double size)
    {
        var icon = effect switch
        {
            { Type: StormType.Electrical, Strength: StormStrength.Center } => StormElectricCenterIcon.Value,
            { Type: StormType.Electrical, Strength: StormStrength.Strong } => StormElectricStrongIcon.Value,
            { Type: StormType.Electrical, Strength: StormStrength.Weak } => StormElectricWeakIcon.Value,
            { Type: StormType.Gamma, Strength: StormStrength.Center } => StormGammaCenterIcon.Value,
            { Type: StormType.Gamma, Strength: StormStrength.Strong } => StormGammaStrongIcon.Value,
            { Type: StormType.Gamma, Strength: StormStrength.Weak } => StormGammaWeakIcon.Value,
            { Type: StormType.Exotic, Strength: StormStrength.Center } => StormExoticCenterIcon.Value,
            { Type: StormType.Exotic, Strength: StormStrength.Strong } => StormExoticStrongIcon.Value,
            { Type: StormType.Exotic, Strength: StormStrength.Weak } => StormExoticWeakIcon.Value,
            { Type: StormType.Plasma, Strength: StormStrength.Center } => StormPlasmaCenterIcon.Value,
            { Type: StormType.Plasma, Strength: StormStrength.Strong } => StormPlasmaStrongIcon.Value,
            { Type: StormType.Plasma, Strength: StormStrength.Weak } => StormPlasmaWeakIcon.Value,
            _ => StormUnknownIcon.Value
        };
        if (icon is null)
        {
            return;
        }

        var src = new Rect(0, 0, icon.Size.Width, icon.Size.Height);
        var dst = new Rect(topLeft.X, topLeft.Y, size, size);
        context.DrawImage(icon, src, dst);
    }

    private static void DrawHubWormholeIcon(DrawingContext context, MapNode node, Point topLeft, double size)
    {
        var icon = WormholeIcon.Value;
        if (icon is null)
        {
            return;
        }

        var src = new Rect(0, 0, icon.Size.Width, icon.Size.Height);
        var dst = new Rect(topLeft.X, topLeft.Y, size, size);
        context.DrawImage(icon, src, dst);
    }

    private static Dictionary<long, Color> BuildJumpRangeOriginColorMap(IReadOnlyList<JumpRangeOriginDisplay>? origins)
    {
        var result = new Dictionary<long, Color>();
        if (origins is null)
        {
            return result;
        }

        foreach (var origin in origins)
        {
            var a = (byte)((origin.ColorArgb >> 24) & 0xFF);
            var r = (byte)((origin.ColorArgb >> 16) & 0xFF);
            var g = (byte)((origin.ColorArgb >> 8) & 0xFF);
            var b = (byte)(origin.ColorArgb & 0xFF);
            result[origin.NodeId] = Color.FromArgb(a, r, g, b);
        }

        return result;
    }

    private void DrawJumpRangeSegments(DrawingContext context, Point center, double radius, IReadOnlyList<long> originIds)
    {
        var segments = originIds
            .Select(id => _jumpRangeOriginColorByNodeId.TryGetValue(id, out var c) ? c : Color.Parse("#6FD7F7"))
            .ToList();
        if (segments.Count == 0)
        {
            return;
        }

        if (segments.Count == 1)
        {
            context.DrawEllipse(null, _penCache.Get(segments[0], 3.2), center, radius, radius);
            return;
        }

        var gapDegrees = 3.5;
        var sweep = (360.0 / segments.Count) - gapDegrees;
        for (var i = 0; i < segments.Count; i++)
        {
            var start = (360.0 / segments.Count) * i + (gapDegrees * 0.5);
            DrawArcSegment(context, center, radius, start, sweep, _penCache.Get(segments[i], 3.2));
        }
    }

    private static void DrawArcSegment(DrawingContext context, Point center, double radius, double startDegrees, double sweepDegrees, Pen pen)
    {
        if (sweepDegrees <= 0)
        {
            return;
        }

        var startRad = startDegrees * (Math.PI / 180.0);
        var endRad = (startDegrees + sweepDegrees) * (Math.PI / 180.0);
        var start = new Point(center.X + (radius * Math.Cos(startRad)), center.Y + (radius * Math.Sin(startRad)));
        var end = new Point(center.X + (radius * Math.Cos(endRad)), center.Y + (radius * Math.Sin(endRad)));

        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(start, false);
            g.ArcTo(
                end,
                new Size(radius, radius),
                0,
                sweepDegrees > 180,
                SweepDirection.Clockwise);
            g.EndFigure(false);
        }

        context.DrawGeometry(null, pen, geometry);
    }

    private static Color GetJumpRouteStepColor(int stepIndex, int stepCount)
    {
        if (stepCount <= 1)
        {
            return Color.Parse("#63D3FF");
        }

        var t = Math.Clamp(stepIndex / (double)Math.Max(1, stepCount - 1), 0.0, 1.0);
        var hue = 195.0 - (t * 95.0); // cyan -> green/yellow for visual progression
        return ColorFromHsv(hue, 0.72, 0.98);
    }

    private static Color ColorFromHsv(double hue, double saturation, double value)
    {
        var h = ((hue % 360.0) + 360.0) % 360.0;
        var c = value * saturation;
        var x = c * (1.0 - Math.Abs(((h / 60.0) % 2.0) - 1.0));
        var m = value - c;

        double rp, gp, bp;
        if (h < 60.0) { rp = c; gp = x; bp = 0.0; }
        else if (h < 120.0) { rp = x; gp = c; bp = 0.0; }
        else if (h < 180.0) { rp = 0.0; gp = c; bp = x; }
        else if (h < 240.0) { rp = 0.0; gp = x; bp = c; }
        else if (h < 300.0) { rp = x; gp = 0.0; bp = c; }
        else { rp = c; gp = 0.0; bp = x; }

        byte r = (byte)Math.Clamp((rp + m) * 255.0, 0.0, 255.0);
        byte g = (byte)Math.Clamp((gp + m) * 255.0, 0.0, 255.0);
        byte b = (byte)Math.Clamp((bp + m) * 255.0, 0.0, 255.0);
        return Color.FromRgb(r, g, b);
    }

    private static void DrawIncursionIcon(DrawingContext context, Point topLeft, double size)
    {
        var icon = IncursionIcon.Value;
        if (icon is null)
        {
            return;
        }

        var src = new Rect(0, 0, icon.Size.Width, icon.Size.Height);
        var dst = new Rect(topLeft.X, topLeft.Y, size, size);
        context.DrawImage(icon, src, dst);
    }

    private Color GetIntelHostileColorForNode(long nodeId)
    {
        if (IntelHostileScoresByNodeId is null || !IntelHostileScoresByNodeId.TryGetValue(nodeId, out var score))
        {
            return Color.Parse("#98A6B8");
        }

        return GetIntelHostileColor(score);
    }

    private static readonly ConcurrentDictionary<string, Bitmap?> ShipClassIconCache = new(StringComparer.OrdinalIgnoreCase);

    private void DrawIntelRingWithIcons(
        DrawingContext context,
        Point center,
        double nodeRadius,
        IReadOnlyList<string> iconKeys,
        int hostileScore,
        bool showOrbitIcons)
    {
        var ringColor = GetIntelHostileColor(hostileScore);
        var scaledRingRadius = nodeRadius * 2.2;
        var corePen = _penCache.Get(Color.FromArgb(220, ringColor.R, ringColor.G, ringColor.B), Math.Max(1.8, nodeRadius * 0.67));
        context.DrawEllipse(null, corePen, center, scaledRingRadius, scaledRingRadius);

        if (!showOrbitIcons)
        {
            return;
        }

        var fadePen1 = _penCache.Get(Color.FromArgb(130, ringColor.R, ringColor.G, ringColor.B), Math.Max(1.2, nodeRadius * 0.47));
        var fadePen2 = _penCache.Get(Color.FromArgb(70, ringColor.R, ringColor.G, ringColor.B), Math.Max(0.9, nodeRadius * 0.31));
        var fadeOffset1 = Math.Max(0.5, nodeRadius * 0.13);
        var fadeOffset2 = Math.Max(0.9, nodeRadius * 0.25);
        context.DrawEllipse(null, fadePen1, center, scaledRingRadius + fadeOffset1, scaledRingRadius + fadeOffset1);
        context.DrawEllipse(null, fadePen2, center, scaledRingRadius + fadeOffset2, scaledRingRadius + fadeOffset2);
        DrawIntelOrbitIcons(context, center, nodeRadius, iconKeys);
    }

    private void DrawIntelOrbitIcons(
        DrawingContext context,
        Point center,
        double nodeRadius,
        IReadOnlyList<string> iconKeys)
    {
        var scaledRingRadius = nodeRadius * 2.2;
        var icons = iconKeys.Count <= 10 ? iconKeys : iconKeys.Take(10).ToArray();
        if (icons.Count == 0)
        {
            return;
        }

        var orbitRadius = scaledRingRadius;
        var iconScale = icons.Count switch
        {
            <= 6 => 3.1,
            <= 8 => 2.65,
            _ => 2.25
        };
        var iconSize = Math.Clamp(nodeRadius * iconScale, 11.0, 33.0);
        var rotationDegrees = EnableIntelRingAnimations ? (_linkAnimationPhase * 126.0) : 0.0;
        for (var i = 0; i < icons.Count; i++)
        {
            var angle = (-90.0 + rotationDegrees + ((360.0 / icons.Count) * i)) * (Math.PI / 180.0);
            var iconX = center.X + (orbitRadius * Math.Cos(angle)) - (iconSize * 0.5);
            var iconY = center.Y + (orbitRadius * Math.Sin(angle)) - (iconSize * 0.5);
            DrawIntelIcon(context, icons[i], new Point(iconX, iconY), iconSize);
        }
    }

    private Color GetIntelHostileColor(int hostileScore)
    {
        var settings = HostileColorSettings;
        var lowMax = Math.Max(1, settings.LowMaxHostiles);
        var mediumMax = Math.Max(lowMax + 1, settings.MediumMaxHostiles);
        var highMax = Math.Max(mediumMax + 1, settings.HighMaxHostiles);
        var low = ParseHostileColor(settings.LowColorHex, "#E6D86C");
        var medium = ParseHostileColor(settings.MediumColorHex, "#EE8639");
        var high = ParseHostileColor(settings.HighColorHex, "#D90F13");
        var aboveHigh = ParseHostileColor(settings.AboveHighColorHex, "#DD008C");

        if (hostileScore <= lowMax)
        {
            return low;
        }

        if (hostileScore <= mediumMax)
        {
            return BlendColors(low, medium, (hostileScore - lowMax) / (double)(mediumMax - lowMax));
        }

        if (hostileScore <= highMax)
        {
            return BlendColors(medium, high, (hostileScore - mediumMax) / (double)(highMax - mediumMax));
        }

        // Above High has no maximum. Use the preceding band width as a smooth
        // transition span, approaching the configured Above High color thereafter.
        var highBandWidth = Math.Max(1, highMax - mediumMax);
        var aboveHighProgress = 1.0 - Math.Exp(-(hostileScore - highMax) / (double)highBandWidth);
        return BlendColors(high, aboveHigh, aboveHighProgress);
    }

    private static Color ParseHostileColor(string? value, string fallback)
    {
        try
        {
            return Color.Parse(value ?? fallback);
        }
        catch (Exception)
        {
            return Color.Parse(fallback);
        }
    }

    private static void DrawIntelIcon(DrawingContext context, string iconKey, Point topLeft, double size)
    {
        Bitmap? icon;
        if (iconKey.StartsWith("bracket:", StringComparison.Ordinal))
            icon = LoadBracket(iconKey);
        else if (string.Equals(iconKey, "question-mark", StringComparison.OrdinalIgnoreCase))
        {
            // Legacy unknown-ship marker: do not render a placeholder.
            return;
        }
        else
        {
            icon = ShipClassIconCache.GetOrAdd(iconKey, static key => LoadIcon($"Ships/{key}.png"));
        }

        if (icon is null)
        {
            // Missing icons must not reintroduce the old question-mark marker.
            return;
        }

        if (icon is null)
        {
            return;
        }

        var src = new Rect(0, 0, icon.Size.Width, icon.Size.Height);
        var dst = new Rect(topLeft.X, topLeft.Y, size, size);
        context.DrawImage(icon, src, dst);
    }

    private void DrawIntelShipIcon(DrawingContext context, IntelMapHoverShip ship, Point topLeft, double size)
    {
        Bitmap? icon = null;
        if (!ship.ShipIconKey.StartsWith("bracket:", StringComparison.Ordinal) && ship.ShipTypeId is int typeId && typeId > 0)
        {
            icon = GetShipTypeIcon(typeId);
        }

        if (icon is null)
        {
            DrawIntelIcon(context, ship.ShipIconKey, topLeft, size);
            return;
        }

        var src = new Rect(0, 0, icon.Size.Width, icon.Size.Height);
        var dst = new Rect(topLeft.X, topLeft.Y, size, size);
        context.DrawImage(icon, src, dst);
    }

    private static double DrawCountIconBadge(DrawingContext context, Bitmap? icon, int value, Point topLeft, double size, double labelFontSize = MapTypography.SecondarySize)
    {
        if (icon is null)
        {
            return size + IndicatorIconSlotGap;
        }

        DrawBitmap(context, icon, topLeft, size);
        var label = value.ToString(CultureInfo.InvariantCulture);
        var text = CreateMapText(
            label,
            labelFontSize,
            Brushes.White,
            FontWeight.SemiBold);
        context.DrawText(text, new Point(topLeft.X + size + 1.5, topLeft.Y + ((size - text.Height) / 2) - 0.5));
        return size + 1.5 + text.Width + IndicatorIconSlotGap;
    }

    private const double SystemMarkIconSize = 14.0;
    private const double NodeBadgeGap = 3.0;

    private Point GetSystemMarkAnchor(MapNode node, Point nodePoint)
    {
        var isSelected = SelectedNodeId == node.Id;
        var isHovered = _hoveredNodeId == node.Id;
        var radius = GetMapNodeRadius(isSelected, isHovered);
        var x = nodePoint.X + radius + NodeBadgeGap;
        var y = nodePoint.Y - radius - 9.0;
        return new Point(x, y);
    }

    private void DrawUserSystemMarks(DrawingContext context, Rect bounds)
    {
        _systemMarkClusterHits.Clear();
        if (!ShowUserSystemMarks ||
            UserSystemMarksByNodeId is null ||
            UserSystemMarksByNodeId.Count == 0 ||
            ViewMode == MapViewMode.UniverseRegions)
        {
            if (_hoveredSystemMarkClusterIndex >= 0)
            {
                _hoveredSystemMarkClusterIndex = -1;
            }

            return;
        }

        var visible = new List<(UserSystemMarkDisplay Mark, Point Anchor)>();
        foreach (var kvp in UserSystemMarksByNodeId)
        {
            if (!_nodeIndexById.TryGetValue(kvp.Key, out var index) ||
                index < 0 ||
                index >= _screenPositions.Length)
            {
                continue;
            }

            var nodePoint = _screenPositions[index];
            if (!IsPointVisible(nodePoint, bounds, 48) ||
                !_nodeById.TryGetValue(kvp.Key, out var markedNode))
            {
                continue;
            }

            visible.Add((kvp.Value, GetSystemMarkAnchor(markedNode, nodePoint)));
        }

        if (visible.Count == 0)
        {
            return;
        }

        var parent = new int[visible.Count];
        for (var i = 0; i < parent.Length; i++)
        {
            parent[i] = i;
        }

        int Find(int i)
        {
            while (parent[i] != i)
            {
                parent[i] = parent[parent[i]];
                i = parent[i];
            }

            return i;
        }

        const double clusterDistanceSquared = 18.0 * 18.0;
        for (var i = 0; i < visible.Count; i++)
        {
            for (var j = i + 1; j < visible.Count; j++)
            {
                var dx = visible[i].Anchor.X - visible[j].Anchor.X;
                var dy = visible[i].Anchor.Y - visible[j].Anchor.Y;
                if ((dx * dx) + (dy * dy) > clusterDistanceSquared)
                {
                    continue;
                }

                var a = Find(i);
                var b = Find(j);
                if (a != b)
                {
                    parent[b] = a;
                }
            }
        }

        var groups = new Dictionary<int, List<int>>();
        for (var i = 0; i < visible.Count; i++)
        {
            var root = Find(i);
            if (!groups.TryGetValue(root, out var members))
            {
                members = [];
                groups[root] = members;
            }

            members.Add(i);
        }

        foreach (var members in groups.Values)
        {
            if (members.Count == 1)
            {
                var item = visible[members[0]];
                var hit = DrawUserSystemMark(context, item.Anchor, item.Mark);
                _systemMarkClusterHits.Add((hit, [item.Mark], item.Anchor));
                continue;
            }

            var marks = members.Select(index => visible[index].Mark).ToList();
            var anchor = new Point(
                members.Average(index => visible[index].Anchor.X),
                members.Average(index => visible[index].Anchor.Y));
            var clusterHit = DrawUserSystemMarkCluster(context, anchor, marks);
            _systemMarkClusterHits.Add((clusterHit, marks, anchor));
        }

        if (_hoveredSystemMarkClusterIndex >= _systemMarkClusterHits.Count)
        {
            _hoveredSystemMarkClusterIndex = -1;
        }
    }

    private Rect DrawUserSystemMark(DrawingContext context, Point anchor, UserSystemMarkDisplay mark)
    {
        var color = Color.FromUInt32(mark.ColorArgb);
        const double iconSize = SystemMarkIconSize;
        var cursorX = anchor.X;
        var top = anchor.Y;
        var bottom = anchor.Y;
        var hasIcon = mark.ShowIcon && mark.IconKind is not null;
        if (hasIcon && mark.IconKind is { } iconKind)
        {
            var iconRect = new Rect(cursorX, anchor.Y, iconSize, iconSize);
            context.FillRectangle(new ImmutableSolidColorBrush(Color.FromArgb(230, 12, 18, 28)), iconRect, 3);
            context.DrawRectangle(new Pen(GetCachedBrush(color), 1.2), iconRect, 3);
            DrawSystemMarkIcon(context, iconKind, new Point(iconRect.X + 2.0, iconRect.Y + 2.0), iconSize - 4.0, color);
            cursorX = iconRect.Right + NodeBadgeGap;
            bottom = iconRect.Bottom;
        }

        if (mark.ShowLabel && !string.IsNullOrWhiteSpace(mark.Label))
        {
            var text = CreateMapText(
                mark.Label.Trim(),
                10,
                Brushes.White,
                FontWeight.SemiBold);
            var chipWidth = Math.Max(18.0, text.Width + 8.0);
            var chipHeight = Math.Max(iconSize, text.Height + 4.0);
            var chip = new Rect(cursorX, anchor.Y + ((iconSize - chipHeight) / 2.0), chipWidth, chipHeight);
            context.FillRectangle(GetCachedBrush(color, 0.9), chip, 3);
            context.DrawRectangle(new Pen(new ImmutableSolidColorBrush(Color.FromArgb(220, 8, 12, 18)), 1), chip, 3);
            context.DrawText(text, new Point(
                chip.X + ((chip.Width - text.Width) / 2.0),
                chip.Y + ((chip.Height - text.Height) / 2.0) - 0.5));
            cursorX = chip.Right;
            top = Math.Min(top, chip.Y);
            bottom = Math.Max(bottom, chip.Bottom);
        }

        return new Rect(anchor.X, top, Math.Max(iconSize, cursorX - anchor.X), Math.Max(iconSize, bottom - top));
    }

    private Rect DrawUserSystemMarkCluster(
        DrawingContext context,
        Point anchor,
        IReadOnlyList<UserSystemMarkDisplay> marks)
    {
        var first = marks[0];
        var color = Color.FromUInt32(first.ColorArgb);
        const double iconSize = SystemMarkIconSize;
        var countLabel = marks.Count.ToString(CultureInfo.InvariantCulture);
        var text = CreateMapText(
            countLabel,
            10,
            Brushes.White,
            FontWeight.Bold);
        var width = iconSize + 4.0 + text.Width + 8.0;
        var rect = new Rect(anchor.X, anchor.Y, width, iconSize);
        context.FillRectangle(new ImmutableSolidColorBrush(Color.FromArgb(220, 12, 18, 28)), rect, 4);
        context.DrawRectangle(new Pen(GetCachedBrush(color), 1.2), rect, 4);
        if (first.ShowIcon && first.IconKind is { } iconKind)
        {
            DrawSystemMarkIcon(context, iconKind, new Point(rect.X + 2.0, rect.Y + 2.0), iconSize - 4.0, color);
        }
        else
        {
            context.FillRectangle(GetCachedBrush(color), new Rect(rect.X + 3, rect.Y + 3, 8, 8), 2);
        }

        context.DrawText(text, new Point(
            rect.X + iconSize + 2.0,
            rect.Y + ((rect.Height - text.Height) / 2.0) - 0.5));
        return rect;
    }

    private void DrawHoveredSystemMarkClusterOverlay(DrawingContext context, Rect bounds)
    {
        if (_hoveredSystemMarkClusterIndex < 0 ||
            _hoveredSystemMarkClusterIndex >= _systemMarkClusterHits.Count)
        {
            return;
        }

        var hit = _systemMarkClusterHits[_hoveredSystemMarkClusterIndex];
        if (hit.Marks.Count < 2)
        {
            return;
        }

        var lines = hit.Marks
            .Take(8)
            .Select(mark =>
            {
                var label = mark.ShowLabel && !string.IsNullOrWhiteSpace(mark.Label)
                    ? mark.Label
                    : mark.IconKind is { } iconKind
                        ? SystemMarkIcons.GetDisplayName(iconKind)
                        : "Label";
                return string.IsNullOrWhiteSpace(mark.RegionName)
                    ? $"{mark.SystemName}  {label}"
                    : $"{mark.SystemName}  {label}  ({mark.RegionName})";
            })
            .ToList();
        if (hit.Marks.Count > 8)
        {
            lines.Add($"+{hit.Marks.Count - 8} more");
        }

        var body = CreateMapText(
            string.Join('\n', lines),
            11,
            Brushes.White);
        var header = CreateMapText(
            $"System Labels ({hit.Marks.Count})",
            12,
            Brushes.White,
            FontWeight.SemiBold);
        var width = Math.Max(header.Width, body.Width) + 16;
        var height = header.Height + body.Height + 16;
        var x = hit.Anchor.X + 18;
        var y = hit.Anchor.Y - height - 6;
        if (x + width > bounds.Width - 8)
        {
            x = hit.Anchor.X - width - 6;
        }

        if (y < 8)
        {
            y = hit.Anchor.Y + 18;
        }

        var rect = new Rect(x, y, width, height);
        context.FillRectangle(new ImmutableSolidColorBrush(Color.FromArgb(230, 16, 24, 36)), rect, 6);
        context.DrawRectangle(new Pen(new ImmutableSolidColorBrush(Color.FromArgb(180, 90, 130, 180)), 1), rect, 6);
        context.DrawText(header, new Point(rect.X + 8, rect.Y + 6));
        context.DrawText(body, new Point(rect.X + 8, rect.Y + 8 + header.Height));
    }

    private void DrawSystemMarkIcon(
        DrawingContext context,
        SystemMarkIconKind kind,
        Point topLeft,
        double size,
        Color color)
    {
        var geometry = SystemMarkIconGeometry.Get(kind);
        var scale = size / 16.0;
        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(topLeft.X, topLeft.Y)))
        {
            context.DrawGeometry(GetCachedBrush(color), null, geometry);
        }
    }

    private static readonly StreamGeometry PharoluxBeaconGeometry = CreatePharoluxBeaconGeometry();
    private static readonly IBrush PharoluxBeaconFill = new ImmutableSolidColorBrush(Color.Parse("#3EE0FF"));
    private static readonly IBrush PharoluxBeaconCore = new ImmutableSolidColorBrush(Color.Parse("#F7FEFF"));
    private static readonly IBrush PharoluxBeaconBacking = new ImmutableSolidColorBrush(Color.FromArgb(220, 8, 16, 24));

    private static StreamGeometry CreatePharoluxBeaconGeometry()
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(8, 0.8), true);
            ctx.LineTo(new Point(14.6, 8));
            ctx.LineTo(new Point(8, 15.2));
            ctx.LineTo(new Point(1.4, 8));
            ctx.EndFigure(true);
        }

        return geometry;
    }

    private static void DrawPharoluxCynoBeaconIcon(DrawingContext context, Point topLeft, double size)
    {
        var scale = size / 16.0;
        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(topLeft.X, topLeft.Y)))
        {
            context.DrawGeometry(PharoluxBeaconFill, null, PharoluxBeaconGeometry);
            context.DrawEllipse(PharoluxBeaconCore, null, new Point(8, 8), 2.1, 2.1);
        }
    }

    private static void DrawPharoluxCynoBeaconMarker(DrawingContext context, Point center)
    {
        const double size = 9;
        context.DrawEllipse(PharoluxBeaconBacking, null, center, 5.2, 5.2);
        DrawPharoluxCynoBeaconIcon(context, new Point(center.X - (size / 2), center.Y - (size / 2)), size);
    }

    private static void DrawIncursionBeacon(DrawingContext context, Point topLeft)
    {
        var icon = IncursionIcon.Value;
        if (icon is null)
        {
            return;
        }

        var size = 12.0;
        var rect = new Rect(topLeft.X, topLeft.Y, size, size);
        var bg = new ImmutableSolidColorBrush(Color.FromArgb(178, 74, 46, 120));
        var border = new Pen(new ImmutableSolidColorBrush(Color.FromArgb(255, 58, 110, 168)), 1);
        context.FillRectangle(bg, rect, 3);
        context.DrawRectangle(border, rect, 3);
        DrawBitmap(context, icon, new Point(rect.X + 1, rect.Y + 1), size - 2);
    }

    private void DrawCharacterPortraitChip(
        DrawingContext context,
        double x,
        double y,
        double size,
        int characterId,
        string? characterName)
    {
        var rect = new Rect(x, y, size, size);
        context.FillRectangle(new ImmutableSolidColorBrush(Color.Parse("#233248")), rect, 3);

        var portrait = GetCharacterPortrait(characterId);
        if (portrait is not null)
        {
            var src = new Rect(0, 0, portrait.Size.Width, portrait.Size.Height);
            context.DrawImage(portrait, src, rect);
        }
        else
        {
            var fallbackGlyph = string.IsNullOrWhiteSpace(characterName)
                ? "?"
                : characterName.Trim().Substring(0, 1).ToUpperInvariant();
            var fallbackText = CreateMapText(
                fallbackGlyph,
                10,
                Brushes.White,
                FontWeight.SemiBold);
            context.DrawText(
                fallbackText,
                new Point(
                    rect.X + ((rect.Width - fallbackText.Width) / 2),
                    rect.Y + ((rect.Height - fallbackText.Height) / 2) - 0.5));
        }
    }

    private static string BuildIntelMembershipTickerSummary(IntelMapHoverHostile hostile)
    {
        var corporation = string.IsNullOrWhiteSpace(hostile.CorporationTicker) ? null : $"[{hostile.CorporationTicker}]";
        var alliance = string.IsNullOrWhiteSpace(hostile.AllianceTicker) ? null : $"[{hostile.AllianceTicker}]";
        return string.Join("  ", new[] { corporation, alliance }.Where(x => x is not null));
    }

    /// <summary>"Your characters are here": a small box listing them (portrait + name), shown only while the
    /// pointer is on a system holding them and drawn directly above that system's hover card - below it, then
    /// clamped into the viewport, when there is no room up there. The border takes the same colour as the ring:
    /// green for the active character's system, orange for any other system holding one of your characters.</summary>
    private void DrawCharacterPresenceBox(DrawingContext context, MapNode node, Rect card)
    {
        if (!ShowInfoBoxCharacterPresence) return;
        if (CharacterPresenceCharacterIdsByNodeId is null ||
            !CharacterPresenceCharacterIdsByNodeId.TryGetValue(node.Id, out var ids) || ids.Count == 0) return;
        IReadOnlyList<string>? names = null;
        CharacterPresenceNamesByNodeId?.TryGetValue(node.Id, out names);

        const double portrait = 14;
        const double rowHeight = 20;
        const double padding = 6;
        int shown = Math.Min(Math.Clamp(CharacterPresenceHoverMaxNames, 1, 12), ids.Count);
        double widest = 0;
        var labels = new List<string>(shown);
        for (int i = 0; i < shown; i++)
        {
            string name = names is not null && i < names.Count && !string.IsNullOrWhiteSpace(names[i])
                ? names[i] : $"Character {ids[i]}";
            labels.Add(name);
            widest = Math.Max(widest, MapTypography.Create(name, MapTypography.LabelSize, OverlayTextBrush).Width);
        }
        string? overflow = ids.Count > shown ? $"+{ids.Count - shown}" : null;
        if (overflow is not null)
            widest = Math.Max(widest, MapTypography.Create(overflow, MapTypography.LabelSize, OverlayMutedBrush).Width);

        var viewport = new Rect(Bounds.Size);
        double width = Math.Min(padding + portrait + 5 + widest + padding, Math.Max(80, viewport.Width - 8));
        double height = padding * 2 + rowHeight * shown + (overflow is null ? 0 : rowHeight);
        double left = Math.Clamp(card.X, 4, Math.Max(4, viewport.Width - width - 4));
        double top = card.Y - height - 6;
        if (top < 4) top = card.Bottom + 6;                    // no room above: sit under the card instead
        top = Math.Clamp(top, 4, Math.Max(4, viewport.Height - height - 4));
        var box = new Rect(left, top, width, height);

        var accent = ActiveCharacterNodeId == node.Id ? ActiveCharacterRingPen : CharacterPresenceRingPen;
        context.FillRectangle(new ImmutableSolidColorBrush(Color.FromArgb(220, 12, 18, 28)), box);
        context.DrawRectangle(new Pen(accent.Brush, 1.5), box, 4);
        double y = top + padding;
        double textWidth = Math.Max(40, width - padding * 2 - portrait - 5);
        for (int i = 0; i < shown; i++)
        {
            DrawCharacterPortraitChip(context, left + padding, y + (rowHeight - portrait) / 2, portrait, ids[i], labels[i]);
            var text = MapTypography.Create(labels[i], MapTypography.LabelSize, OverlayTextBrush,
                maxWidth: textWidth, maxLines: 1);
            context.DrawText(text, new Point(left + padding + portrait + 5, y + (rowHeight - text.Height) / 2));
            y += rowHeight;
        }
        if (overflow is not null)
        {
            var text = MapTypography.Create(overflow, MapTypography.LabelSize, OverlayMutedBrush);
            context.DrawText(text, new Point(left + padding, y + (rowHeight - text.Height) / 2));
        }
    }

    private bool TryOpenIntelOverlayLink(Point point)
    {
        var url = GetNodeOverlayLink(point);
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static readonly IBrush SkullBoneBrush = new ImmutableSolidColorBrush(Color.Parse("#D9D9D2"));
    private static readonly IBrush SkullHoleBrush = new ImmutableSolidColorBrush(Color.Parse("#11161E"));
    private static readonly StreamGeometry SkullGeometry = CreateSkullGeometry();
    private static readonly StreamGeometry SkullNoseGeometry = CreateSkullNoseGeometry();
    private static readonly double[] SkullTeethGapXs = [4.24, 5.79, 7.34];

    private static StreamGeometry CreateSkullGeometry()
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            // A 12×12 skull: rounded cranium narrowing into a short jaw.
            ctx.BeginFigure(new Point(6, 0.75), true);
            ctx.CubicBezierTo(new Point(3.4, 0.75), new Point(1.1, 2.6), new Point(1.1, 5.2));
            ctx.CubicBezierTo(new Point(1.1, 6.5), new Point(1.6, 7.4), new Point(2.6, 7.9));
            ctx.CubicBezierTo(new Point(2.8, 8.8), new Point(2.9, 9.8), new Point(3.2, 10.6));
            ctx.CubicBezierTo(new Point(3.5, 11.2), new Point(4.3, 11.4), new Point(6, 11.4));
            ctx.CubicBezierTo(new Point(7.7, 11.4), new Point(8.5, 11.2), new Point(8.8, 10.6));
            ctx.CubicBezierTo(new Point(9.1, 9.8), new Point(9.2, 8.8), new Point(9.4, 7.9));
            ctx.CubicBezierTo(new Point(10.4, 7.4), new Point(10.9, 6.5), new Point(10.9, 5.2));
            ctx.CubicBezierTo(new Point(10.9, 2.6), new Point(8.6, 0.75), new Point(6, 0.75));
            ctx.EndFigure(true);
        }
        return geometry;
    }

    private static StreamGeometry CreateSkullNoseGeometry()
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(6, 6.7), true);
            ctx.LineTo(new Point(6.75, 8.3));
            ctx.QuadraticBezierTo(new Point(6.45, 8.6), new Point(6.0, 8.45));
            ctx.QuadraticBezierTo(new Point(5.55, 8.6), new Point(5.25, 8.3));
            ctx.EndFigure(true);
        }
        return geometry;
    }

    private static void DrawSkullIcon(DrawingContext context, Point topLeft, double size)
    {
        var scale = size / 12.0;
        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(topLeft.X, topLeft.Y)))
        {
            context.DrawGeometry(SkullBoneBrush, null, SkullGeometry);
            context.DrawEllipse(SkullHoleBrush, null, new Point(4.15, 5.35), 1.45, 1.65);
            context.DrawEllipse(SkullHoleBrush, null, new Point(7.85, 5.35), 1.45, 1.65);
            context.DrawGeometry(SkullHoleBrush, null, SkullNoseGeometry);
            // Four teeth separated by three dark notches.
            foreach (var x in SkullTeethGapXs)
                context.FillRectangle(SkullHoleBrush, new Rect(x, 9.35, 0.42, 2.1), 0.2f);
        }
    }

    private void DrawOrganizationLogoChip(
        DrawingContext context,
        double x,
        double y,
        double size,
        string category,
        long organizationId)
    {
        var rect = new Rect(x, y, size, size);
        context.FillRectangle(new ImmutableSolidColorBrush(Color.Parse("#233248")), rect, 3);
        var logo = GetOrganizationLogo(category, organizationId);
        if (logo is null)
        {
            var fallbackGlyph = string.Equals(category, "alliances", StringComparison.OrdinalIgnoreCase) ? "A" : "C";
            var fallbackText = CreateMapText(
                fallbackGlyph,
                10,
                Brushes.White,
                FontWeight.SemiBold);
            context.DrawText(
                fallbackText,
                new Point(
                    rect.X + ((rect.Width - fallbackText.Width) / 2),
                    rect.Y + ((rect.Height - fallbackText.Height) / 2) - 0.5));
            return;
        }

        var src = new Rect(0, 0, logo.Size.Width, logo.Size.Height);
        context.DrawImage(logo, src, rect);
    }

    private Bitmap? GetOrganizationLogo(string category, long organizationId)
    {
        if (organizationId <= 0)
        {
            return null;
        }

        var cacheKey = $"{category}:{organizationId}";
        if (OrganizationLogoCache.TryGetValue(cacheKey, out var cached))
        {
            return cached;
        }
        if (OrganizationLogoRetryAfterUtc.TryGetValue(cacheKey, out var retryAfterUtc) &&
            DateTime.UtcNow < retryAfterUtc)
        {
            return null;
        }

        if (!OrganizationLogoLoading.TryAdd(cacheKey, 0))
        {
            return null;
        }

        _ = Task.Run(async () =>
        {
            Bitmap? logo = null;
            try
            {
                var url = $"https://images.evetech.net/{category}/{organizationId}/logo?tenant=tranquility&size=64";
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.UserAgent.ParseAdd("HISA/1.0");
                using var response = await CharacterPortraitHttpClient.SendAsync(request).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    await using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
                    logo = new Bitmap(stream);
                }
            }
            catch
            {
                logo = null;
            }
            finally
            {
                if (logo is not null)
                {
                    OrganizationLogoCache[cacheKey] = logo;
                    OrganizationLogoRetryAfterUtc.TryRemove(cacheKey, out _);
                }
                else
                {
                    OrganizationLogoRetryAfterUtc[cacheKey] = DateTime.UtcNow + CharacterPortraitRetryDelay;
                }
                OrganizationLogoLoading.TryRemove(cacheKey, out _);
                Dispatcher.UIThread.Post(InvalidateMap);
            }
        });

        return null;
    }

    private static int GetPlanetIconRowCount(int count)
    {
        if (count <= 0)
        {
            return 0;
        }

        return ((count - 1) / PlanetIconsPerRow) + 1;
    }

    private static double MeasurePlanetIconRowWidth(int count, double iconSize)
    {
        var slots = Math.Min(count, PlanetIconsPerRow);
        return IndicatorIconLeftPadding + (slots * (iconSize + IndicatorIconSlotGap));
    }

    private static IReadOnlyList<int> GetVisiblePlanetTypeIds(IReadOnlyList<int> typeIds, IEnumerable<int>? selectedTypeIds)
    {
        if (selectedTypeIds is null)
        {
            return typeIds;
        }

        var selected = selectedTypeIds as IReadOnlySet<int> ?? selectedTypeIds.ToHashSet();
        if (selected.Count == 0)
        {
            return [];
        }

        var visible = new List<int>(typeIds.Count);
        foreach (var typeId in typeIds)
        {
            if (selected.Contains(typeId))
            {
                visible.Add(typeId);
            }
        }

        return visible;
    }

    private void DrawPlanetTypeIcons(
        DrawingContext context,
        IReadOnlyList<int> typeIds,
        double originX,
        double originY,
        double iconSize,
        double rowStride)
    {
        for (var i = 0; i < typeIds.Count; i++)
        {
            var icon = GetPlanetTypeIcon(typeIds[i]);
            if (icon is null)
            {
                continue;
            }

            var column = i % PlanetIconsPerRow;
            var row = i / PlanetIconsPerRow;
            DrawBitmap(
                context,
                icon,
                new Point(originX + (column * (iconSize + IndicatorIconSlotGap)), originY + (row * rowStride)),
                iconSize);
        }
    }

    private Bitmap? GetShipTypeIcon(int typeId)
    {
        if (typeId <= 0)
        {
            return null;
        }

        if (ShipTypeIconCache.TryGetValue(typeId, out var cached))
        {
            return cached;
        }

        if (ShipTypeIconRetryAfterUtc.TryGetValue(typeId, out var retryAfterUtc) &&
            DateTime.UtcNow < retryAfterUtc)
        {
            return null;
        }

        if (!ShipTypeIconLoading.TryAdd(typeId, 0))
        {
            return null;
        }

        _ = Task.Run(async () =>
        {
            Bitmap? icon = null;
            try
            {
                var url = $"https://images.evetech.net/types/{typeId}/icon?tenant=tranquility&size=64";
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.UserAgent.ParseAdd("HISA/1.0");
                using var response = await CharacterPortraitHttpClient.SendAsync(request).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    await using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
                    icon = new Bitmap(stream);
                }
            }
            catch
            {
                icon = null;
            }
            finally
            {
                if (icon is not null)
                {
                    ShipTypeIconCache[typeId] = icon;
                    ShipTypeIconRetryAfterUtc.TryRemove(typeId, out _);
                }
                else
                {
                    ShipTypeIconRetryAfterUtc[typeId] = DateTime.UtcNow + CharacterPortraitRetryDelay;
                }

                ShipTypeIconLoading.TryRemove(typeId, out _);
                Dispatcher.UIThread.Post(InvalidateMap);
            }
        });

        return null;
    }

    private Bitmap? GetPlanetTypeIcon(int typeId)
    {
        if (typeId <= 0)
        {
            return null;
        }

        if (PlanetTypeIconCache.TryGetValue(typeId, out var cached))
        {
            return cached;
        }

        if (PlanetTypeIconRetryAfterUtc.TryGetValue(typeId, out var retryAfterUtc) &&
            DateTime.UtcNow < retryAfterUtc)
        {
            return null;
        }

        if (!PlanetTypeIconLoading.TryAdd(typeId, 0))
        {
            return null;
        }

        _ = Task.Run(async () =>
        {
            Bitmap? icon = null;
            try
            {
                var filePath = Path.Combine(PlanetTypeIconCacheDirectory, $"{typeId}.png");
                icon = TryLoadPlanetTypeIconFromFile(filePath);
                if (icon is null && File.Exists(filePath))
                {
                    try
                    {
                        File.Delete(filePath);
                    }
                    catch (IOException)
                    {
                        // Leave an unreadable file in place and retry the load later.
                    }
                }

                if (icon is null && !File.Exists(filePath))
                {
                    icon = await DownloadPlanetTypeIconAsync(typeId, filePath).ConfigureAwait(false);
                }
            }
            catch
            {
                icon = null;
            }
            finally
            {
                if (icon is not null)
                {
                    PlanetTypeIconCache[typeId] = icon;
                    PlanetTypeIconRetryAfterUtc.TryRemove(typeId, out _);
                }
                else
                {
                    PlanetTypeIconRetryAfterUtc[typeId] = DateTime.UtcNow + CharacterPortraitRetryDelay;
                }

                PlanetTypeIconLoading.TryRemove(typeId, out _);
                Dispatcher.UIThread.Post(InvalidateMap);
            }
        });

        return null;
    }

    private static async Task<Bitmap?> DownloadPlanetTypeIconAsync(int typeId, string filePath)
    {
        var url = $"https://images.evetech.net/types/{typeId}/icon?tenant=tranquility&size=64";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("HISA/1.0");
        using var response = await CharacterPortraitHttpClient.SendAsync(request).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
        if (bytes.Length == 0)
        {
            return null;
        }

        try
        {
            Directory.CreateDirectory(PlanetTypeIconCacheDirectory);
            await File.WriteAllBytesAsync(filePath, bytes).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // Another instance may be writing this icon. Fall back to the bytes already downloaded.
        }

        return TryLoadPlanetTypeIconFromFile(filePath) ?? TryCreateBitmap(bytes);
    }

    private static Bitmap? TryLoadPlanetTypeIconFromFile(string filePath)
    {
        try
        {
            if (!File.Exists(filePath))
            {
                return null;
            }

            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return new Bitmap(stream);
        }
        catch
        {
            return null;
        }
    }

    private static Bitmap? TryCreateBitmap(byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            return new Bitmap(stream);
        }
        catch
        {
            return null;
        }
    }

    private void DrawCompactTooltip(DrawingContext context, Point anchor, string text)
    {
        var content = MapTypography.Create(text, MapTypography.BodySize, Brushes.White,
            maxWidth: Math.Max(1, Math.Min(348, Bounds.Width - 28)), maxLines: 6);

        var padX = 6.0;
        var padY = 3.0;
        var rect = MapOverlayLayout.Place(anchor,
            new Size(content.Width + padX * 2, content.Height + padY * 2), Bounds.Size);

        context.FillRectangle(new ImmutableSolidColorBrush(Color.Parse("#D6111A28")), rect, 4);
        context.DrawRectangle(new Pen(new ImmutableSolidColorBrush(Color.Parse("#55739A")), 1), rect, 4);
        context.DrawText(content, new Point(rect.X + padX, rect.Y + padY));
    }

    private Bitmap? GetCharacterPortrait(int characterId)
    {
        if (characterId <= 0)
        {
            return null;
        }

        if (CharacterPortraitCache.TryGetValue(characterId, out var cached))
        {
            return cached;
        }

        if (CharacterPortraitRetryAfterUtc.TryGetValue(characterId, out var retryAfterUtc) &&
            DateTime.UtcNow < retryAfterUtc)
        {
            return null;
        }

        if (!CharacterPortraitLoading.TryAdd(characterId, 0))
        {
            return null;
        }

        _ = Task.Run(async () =>
        {
            Bitmap? portrait = null;
            try
            {
                var url = $"https://images.evetech.net/characters/{characterId}/portrait?tenant=tranquility&size=64";
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.UserAgent.ParseAdd("HISA/1.0");
                using var response = await CharacterPortraitHttpClient.SendAsync(request).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    await using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
                    portrait = new Bitmap(stream);
                }
            }
            catch
            {
                portrait = null;
            }
            finally
            {
                if (portrait is not null)
                {
                    CharacterPortraitCache[characterId] = portrait;
                    CharacterPortraitRetryAfterUtc.TryRemove(characterId, out _);
                }
                else
                {
                    CharacterPortraitRetryAfterUtc[characterId] = DateTime.UtcNow + CharacterPortraitRetryDelay;
                }

                CharacterPortraitLoading.TryRemove(characterId, out _);
                Dispatcher.UIThread.Post(InvalidateMap);
            }
        });

        return null;
    }

    private string FormatRelativeAge(DateTime timestampUtc)
    {
        var utc = timestampUtc.Kind == DateTimeKind.Utc ? timestampUtc : timestampUtc.ToUniversalTime();
        return ReportAgeFormatter.Format(ReportOverlayUtcNow() - utc);
    }

    private static void DrawBitmap(DrawingContext context, Bitmap icon, Point topLeft, double size)
    {
        var src = new Rect(0, 0, icon.Size.Width, icon.Size.Height);
        var dst = new Rect(topLeft.X, topLeft.Y, size, size);
        context.DrawImage(icon, src, dst);
    }

    private static Size MeasureHubWormholeBadge(MapNode node)
    {
        var hasThera = node.HubWormholeConnections.Any(c => c.HubType == WormholeHubType.Thera);
        var hasTurnur = node.HubWormholeConnections.Any(c => c.HubType == WormholeHubType.Turnur);
        var label = hasThera && hasTurnur ? "T+U" : hasThera ? "T" : "U";
        var text = CreateMapText(
            label,
            10,
            Brushes.Black);
        return new Size(Math.Max(14, text.Width + MapTypography.LabelPadX * 2), text.Height + MapTypography.LabelPadY * 2);
    }

    private static void DrawHubWormholeBeacon(DrawingContext context, Point topLeft, MapNode node)
    {
        var hasThera = node.HubWormholeConnections.Any(c => c.HubType == WormholeHubType.Thera);
        var hasTurnur = node.HubWormholeConnections.Any(c => c.HubType == WormholeHubType.Turnur);
        var color = GetHubWormholeColor(node);
        var fill = new ImmutableSolidColorBrush(Color.FromArgb(230, color.R, color.G, color.B));
        var border = new Pen(new ImmutableSolidColorBrush(Color.FromArgb(255, 15, 20, 28)), 1);
        var label = hasThera && hasTurnur ? "T+U" : hasThera ? "T" : "U";
        var text = CreateMapText(
            label,
            10,
            Brushes.Black);

        var rect = new Rect(topLeft, MeasureHubWormholeBadge(node));
        context.FillRectangle(fill, rect, 3);
        context.DrawRectangle(border, rect, 3);
        context.DrawText(text, new Point(rect.X + ((rect.Width - text.Width) / 2), rect.Y + ((rect.Height - text.Height) / 2) - 0.5));
    }

    private static void DrawHubWormholeRing(DrawingContext context, Point nodePoint, MapNode node, double nodeRadius)
    {
        var color = GetHubWormholeColor(node);
        var pen = new Pen(new ImmutableSolidColorBrush(Color.FromArgb(220, color.R, color.G, color.B)), 2.0);
        var ringRadius = nodeRadius + 3.4;
        context.DrawEllipse(null, pen, nodePoint, ringRadius, ringRadius);
    }

    private static void DrawHubWormholeHalo(DrawingContext context, Point nodePoint, MapNode node, double nodeRadius)
    {
        var color = GetHubWormholeColor(node);
        var halo = new ImmutableSolidColorBrush(Color.FromArgb(120, color.R, color.G, color.B));
        var haloRadius = nodeRadius + 4.2;
        context.DrawEllipse(halo, null, nodePoint, haloRadius, haloRadius);
    }

    private static bool IsA0BlueSmall(MapNode node)
    {
        if (node.SunTypeId == A0BlueSmallTypeId)
        {
            return true;
        }

        var name = node.StarTypeName;
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        if (string.Equals(name, A0BlueSmallName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Fallback for minor naming differences in imported datasets.
        return name.Contains("A0", StringComparison.OrdinalIgnoreCase)
            && name.Contains("Blue", StringComparison.OrdinalIgnoreCase)
            && name.Contains("Small", StringComparison.OrdinalIgnoreCase);
    }

    private static void DrawA0Icon(DrawingContext context, Point topLeft, double size)
    {
        var icon = A0StarIcon.Value;
        if (icon is null)
        {
            return;
        }

        var src = new Rect(0, 0, icon.Size.Width, icon.Size.Height);
        var dst = new Rect(topLeft.X, topLeft.Y, size, size);
        context.DrawImage(icon, src, dst);
    }

    private static void DrawJoveObservatoryIcon(DrawingContext context, Point topLeft, double size)
    {
        var icon = JoveObservatoryIcon.Value;
        if (icon is null)
        {
            return;
        }

        var src = new Rect(0, 0, icon.Size.Width, icon.Size.Height);
        var dst = new Rect(topLeft.X, topLeft.Y, size, size);
        context.DrawImage(icon, src, dst);
    }

    private static void DrawIceFieldIcon(DrawingContext context, Point topLeft, double size)
    {
        var icon = IceFieldIcon.Value;
        if (icon is null)
        {
            return;
        }

        var src = new Rect(0, 0, icon.Size.Width, icon.Size.Height);
        var dst = new Rect(topLeft.X, topLeft.Y, size, size);
        context.DrawImage(icon, src, dst);
    }

    private sealed record UniverseRegionLabelLayout(int RegionId, Rect Rect, FormattedText Label, double Scale);
    private readonly record struct PlotMetrics(double OriginX, double OriginY, double Width, double Height);

    private sealed class UniverseMapTile(RenderTargetBitmap? bitmap) : IDisposable
    {
        public RenderTargetBitmap? Bitmap { get; } = bitmap;
        public long LastUse { get; set; }
        public long Revision { get; init; }

        public void Dispose() => Bitmap?.Dispose();
    }
}



