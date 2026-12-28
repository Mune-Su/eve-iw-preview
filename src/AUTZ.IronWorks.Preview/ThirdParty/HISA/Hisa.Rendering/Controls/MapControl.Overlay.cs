using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using Hisa.Core;
using Hisa.Core.Models;

namespace Hisa.Rendering.Controls;

public sealed partial class MapControl
{
    private static readonly IBrush OverlayTextBrush = new SolidColorBrush(Color.Parse("#EAF0F8"));
    private static readonly IBrush OverlayAgeBrush = new SolidColorBrush(Color.Parse("#D7E8FF"));
    private static readonly IBrush OverlayMutedBrush = new SolidColorBrush(Color.Parse("#A6B4C6"));
    private sealed record OverlayIcon(Action<DrawingContext, Rect> Draw, string? Url = null,
        string? Tooltip = null, double Width = MapOverlayLayout.IconSize, string? Role = null, double Height = MapOverlayLayout.IconSize);

    internal MapOverlayLayout BuildNodeOverlay(MapNode node, double maxWidth, IReadOnlySet<string>? popupReports = null, double minimumWidth = MapOverlayLayout.MinWidth)
    {
        RefreshReportOverlayAges();
        var cacheKey = (node, maxWidth, minimumWidth, popupReports is null ? "manual" : string.Join("|", popupReports.Order(StringComparer.Ordinal)));
        if (_overlayLayouts.TryGetValue(cacheKey, out var cached)) return cached;
        var reduced = popupReports is not null;
        const double iconSize = MapOverlayLayout.IconSize;
        const double gap = MapOverlayLayout.InlineGap;
        var rows = new List<(Func<double, MapOverlayRow> Measure, double Gap)>();
        string? currentReportId = null;
        void Add(Func<double, MapOverlayRow> measure, double before = MapOverlayLayout.RowGap)
        {
            var reportId = currentReportId;
            rows.Add((width =>
            {
                var row = measure(width);
                for (var i = 0; i < row.Elements.Count; i++) row.Elements[i] = row.Elements[i] with { ReportId = reportId };
                return row;
            }, before));
        }
        FormattedText Text(string value, double width, bool muted = false, FontWeight weight = FontWeight.Normal,
            double size = MapTypography.BodySize, int lines = int.MaxValue, IBrush? brush = null) =>
            MapTypography.Create(value, size, brush ?? (muted ? OverlayMutedBrush : OverlayTextBrush), weight, width, lines);

        void AddText(string? value, bool muted = false, double before = MapOverlayLayout.RowGap, IBrush? brush = null)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            Add(width =>
            {
                var row = new MapOverlayRow();
                row.AddText(value, Text(value, width, muted, brush: brush));
                return row;
            }, before);
        }

        void Separator()
        {
            Add(width =>
            {
                var row = new MapOverlayRow { PreferredWidth = 0 };
                row.Elements.Add(new(new Rect(0, 0, width, 1), (context, rect) => context.FillRectangle(
                    new SolidColorBrush(Color.Parse("#344052")), rect), Role: "separator"));
                return row;
            }, MapOverlayLayout.SectionGap);
        }

        // The system heading is one row: name, centred security status, then the sovereignty holder's
        // logo and the last-hour zKillboard count (skull = N) at the right edge. Everything sits inline
        // so the card answers "whose space and how hot" on its first line.
        void AddSystemHeading(MapNode node, string? securityText, SovOwnerInfo? holder, int? hourKills)
        {
            Add(width =>
            {
                var row = new MapOverlayRow();
                const double logoSize = MapOverlayLayout.HeadingIconSize;
                const double skullSize = 12;
                FormattedText? hourText = null;
                string? hourTooltip = null;
                double hourActualWidth = 0, hourReserveWidth = 0;
                if (hourKills is { } kills)
                {
                    hourText = Text($"= {kills}", width, weight: FontWeight.Medium,
                        size: MapTypography.SecondarySize, lines: 1, brush: OverlayMutedBrush);
                    hourTooltip = $"Zkillboard kills last 1hr = {kills}";
                    // Keep enough room for "= 999" so the row never changes width as the count moves.
                    var reserveText = Text("= 999", width, weight: FontWeight.Medium,
                        size: MapTypography.SecondarySize, lines: 1, brush: OverlayMutedBrush);
                    hourActualWidth = skullSize + gap + hourText.Width;
                    hourReserveWidth = skullSize + gap + reserveText.Width;
                }
                var hasHour = hourText is not null;
                var logoSizeUsed = holder is null ? 0 : logoSize;
                var logoBudget = holder is null ? 0 : logoSize;
                var between = holder is not null && hasHour ? MapOverlayLayout.SectionGap : 0;
                var rightReserveWidth = logoBudget + between + hourReserveWidth;
                var centerText = string.IsNullOrWhiteSpace(securityText) ? null : Text(securityText, width,
                    size: MapTypography.HeadingSize, lines: 1,
                    brush: GetCachedBrush(MapTypography.ReadableColor(GetSecurityColor(node))));
                var closeSpace = reduced ? 20 : 0;
                var reserved = closeSpace + (rightReserveWidth > 0
                    ? rightReserveWidth + MapOverlayLayout.SectionGap : 0);
                var centerX = centerText is null ? 0 : Math.Max(0, (width - closeSpace - centerText.Width) / 2);
                if (centerText is not null && rightReserveWidth > 0)
                    centerX = Math.Min(centerX, Math.Max(0,
                        width - closeSpace - rightReserveWidth - MapOverlayLayout.SectionGap - centerText.Width));
                var titleBudget = width - reserved;
                if (centerText is not null)
                    titleBudget = Math.Min(titleBudget, Math.Max(0, centerX - MapOverlayLayout.SectionGap));
                var titleText = Text(node.Name, titleBudget, weight: FontWeight.SemiBold,
                    size: MapTypography.HeadingSize, lines: 2);
                var height = Math.Max(titleText.Height, Math.Max(centerText?.Height ?? 0, logoSizeUsed));
                if (hourText is not null) height = Math.Max(height, Math.Max(skullSize, hourText.Height));
                if (reduced)
                {
                    row.MinimumHeight = 20; // Keep the close target clear of metadata.
                    height = Math.Max(height, row.MinimumHeight);
                }
                var preferredTitle = Text(node.Name, double.PositiveInfinity, weight: FontWeight.SemiBold,
                    size: MapTypography.HeadingSize);
                var centerGap = centerText is null ? 0 : centerText.Width + MapOverlayLayout.SectionGap;
                row.PreferredWidth = preferredTitle.Width + reserved + centerGap;
                var actualWidth = double.IsFinite(width) ? width : preferredTitle.Width + reserved + centerGap;
                row.AddText(node.Name, titleText, 0, (height - titleText.Height) / 2, node.Name,
                    $"https://zkillboard.com/system/{node.Id}/");
                if (centerText is not null)
                    row.AddText(securityText!, centerText, centerX, (height - centerText.Height) / 2);
                var cursor = actualWidth - closeSpace;
                if (hourText is not null)
                {
                    var blockX = cursor - hourActualWidth;
                    row.Elements.Add(new(new Rect(blockX, 0, hourActualWidth, height),
                        (context, rect) =>
                        {
                            DrawSkullIcon(context,
                                new Point(rect.X, rect.Y + (rect.Height - skullSize) / 2), skullSize);
                            context.DrawText(hourText,
                                new Point(rect.X + skullSize + gap, rect.Y + (rect.Height - hourText.Height) / 2));
                        }, Tooltip: hourTooltip, Text: $"= {hourKills}"));
                    cursor -= hourActualWidth;
                }
                if (holder is not null)
                {
                    var logoX = cursor - (hasHour ? MapOverlayLayout.SectionGap : 0) - logoSize;
                    var category = holder.Category == "corporation" ? "corporations" : "alliances";
                    var name = string.IsNullOrWhiteSpace(holder.Ticker) ? holder.Name : $"[{holder.Ticker}] {holder.Name}";
                    var ticker = string.IsNullOrWhiteSpace(holder.Ticker) ? name : holder.Ticker;
                    row.Elements.Add(new(new Rect(logoX, (height - logoSize) / 2, logoSize, logoSize),
                        (context, rect) =>
                        {
                            var logo = GetOrganizationLogo(category, holder.OrganizationId);
                            if (logo is not null)
                            {
                                context.DrawImage(logo, new Rect(0, 0, logo.Size.Width, logo.Size.Height), rect);
                                return;
                            }
                            // Fixed slot: until the logo arrives (or if its request fails) a compact
                            // ticker pill stands in without changing the row layout.
                            var fallback = MapTypography.Create(ticker, 8, OverlayTextBrush, FontWeight.SemiBold,
                                Math.Max(1, rect.Width - 2), maxLines: 1);
                            context.FillRectangle(GetCachedBrush(Color.Parse("#2A3E58")), rect, 3);
                            context.DrawText(fallback, new Point(rect.X + (rect.Width - fallback.Width) / 2,
                                rect.Y + (rect.Height - fallback.Height) / 2));
                        }, Tooltip: $"Sovereignty: {name}", Text: name));
                }
                return row;
            }, 0);
        }

        void AddHeading(string title, string? right = null, IBrush? titleBrush = null, bool system = false,
            OverlayIcon? icon = null, double before = MapOverlayLayout.RowGap, string? url = null, string? center = null,
            IBrush? rightBrush = null)
        {
            Add(width =>
            {
                var row = new MapOverlayRow();
                var offset = icon is null ? 0 : icon.Width + gap;
                // On a system heading the centred piece is the security status and the right-hand text is
                // the last-hour zKillboard count (stable width so the card never jumps as kills come in).
                var rightText = string.IsNullOrWhiteSpace(right) ? null : Text(right, width,
                    weight: FontWeight.Medium, size: MapTypography.SecondarySize, lines: 1,
                    brush: system ? OverlayMutedBrush : rightBrush ?? OverlayAgeBrush);
                var rightWidth = rightText?.Width ?? 0;
                if (rightText is not null)
                    rightWidth = Math.Max(rightWidth, Text(system ? "1hr zkill = 999" : "59m 59s ago", width,
                        weight: FontWeight.Medium, size: MapTypography.SecondarySize).Width);
                var centerText = string.IsNullOrWhiteSpace(center) ? null : Text(center, width,
                    weight: system ? FontWeight.Normal : FontWeight.Medium,
                    size: system ? MapTypography.HeadingSize : MapTypography.SecondarySize, lines: 1,
                    brush: system ? GetCachedBrush(MapTypography.ReadableColor(GetSecurityColor(node))) : OverlayTextBrush);
                var closeSpace = system && reduced ? 20 : 0;
                var reserved = (rightText is null ? 0 : rightWidth + MapOverlayLayout.SectionGap) + closeSpace;
                var centerGap = centerText is null ? 0 : centerText.Width + MapOverlayLayout.SectionGap;
                // The title may run up to the centre's left edge, never under it.
                var titleBudget = width - offset - reserved;
                if (centerText is not null && double.IsFinite(width))
                    titleBudget = Math.Min(titleBudget, Math.Max(0,
                        (width - closeSpace - centerText.Width) / 2 - offset - MapOverlayLayout.SectionGap));
                var titleText = Text(title, titleBudget, weight: FontWeight.SemiBold,
                    size: system ? MapTypography.HeadingSize : MapTypography.BodySize, lines: 2, brush: titleBrush);
                var height = Math.Max(titleText.Height, Math.Max(rightText?.Height ?? 0,
                    Math.Max(centerText?.Height ?? 0, icon?.Height ?? 0)));
                if (system && reduced)
                {
                    row.MinimumHeight = 20; // Keep the close target clear of metadata.
                    height = Math.Max(height, row.MinimumHeight);
                }
                row.PreferredWidth = offset + Text(title, double.PositiveInfinity, weight: FontWeight.SemiBold,
                    size: system ? MapTypography.HeadingSize : MapTypography.BodySize).Width + reserved + centerGap;
                var actualWidth = double.IsFinite(width) ? width : offset + titleText.Width + reserved + centerGap;
                if (icon is not null)
                    row.Elements.Add(new(new Rect(0, (height - icon.Height) / 2, icon.Width, icon.Height), icon.Draw, icon.Url, icon.Tooltip));
                row.AddText(title, titleText, offset, (height - titleText.Height) / 2, title, url);
                if (centerText is not null)
                    row.AddText(center!, centerText, Math.Max(offset, (actualWidth - closeSpace - centerText.Width) / 2),
                        (height - centerText.Height) / 2);
                if (rightText is not null)
                    row.AddText(right!, rightText, actualWidth - closeSpace - rightText.Width, (height - rightText.Height) / 2);
                return row;
            }, before);
        }

        void AddIconText(string label, OverlayIcon icon, bool muted = false, FontWeight weight = FontWeight.Normal, IBrush? brush = null,
            string? url = null)
        {
            Add(width =>
            {
                var row = new MapOverlayRow();
                var text = Text(label, width - icon.Width - gap, muted, weight, brush: brush);
                var height = Math.Max(iconSize, text.Height);
                row.Elements.Add(new(new Rect(0, (height - iconSize) / 2, icon.Width, iconSize), icon.Draw, icon.Url, icon.Tooltip));
                row.AddText(label, text, icon.Width + gap, (height - text.Height) / 2, label, url);
                return row;
            });
        }

        // Two lean columns: pilots on the left, ships on the right - ships are never paired to pilots.
        // Leave missing hulls blank. Only the parsed report can say no visual.
        void AddPersonShipColumns(IReadOnlyList<(string Text, string? Url)> people,
            IReadOnlyList<(string Text, string? Url)> ships, bool loss = false)
        {
            var left = people;
            var right = ships;
            if (left.Count == 0 && right.Count > 0)
            {
                left = right;
                right = [];
            }
            if (left.Count == 0) return;
            var rowCount = Math.Max(left.Count, right.Count);
            for (var i = 0; i < rowCount; i++)
            {
                // The two cells are picked before the lambda is built: the rows are only measured once the
                // whole card is laid out, long after this loop has run out, so a lambda reading the loop
                // variable itself would find rowCount there and match neither list - every row came out empty.
                var rightItem = i < right.Count ? right[i] : default((string Text, string? Url)?);
                var leftItem = i < left.Count ? left[i] : default((string Text, string? Url)?);
                Add(width =>
                {
                    var row = new MapOverlayRow();
                    var rightText = rightItem is { } ship ? Text(ship.Text, width,
                        weight: FontWeight.Medium, lines: 1, brush: ShipRoleBrush(LinkId(ship.Url, "ship"))) : null;
                    var inset = loss ? 5 : 0;
                    var leftBudget = Math.Max(40, width - inset - (rightText?.Width ?? 0)
                        - (rightText is null ? 0 : MapOverlayLayout.SectionGap));
                    var leftText = leftItem is { } person ? Text(person.Text, leftBudget,
                        weight: FontWeight.Medium, lines: 1, brush: LinkId(person.Url, "ship") is int leftShipId ? ShipRoleBrush(leftShipId) : OverlayTextBrush) : null;
                    var height = Math.Max(leftText?.Height ?? 0, rightText?.Height ?? 0);
                    row.PreferredWidth = inset + (leftText?.Width ?? 0) +
                        (rightText is null ? 0 : MapOverlayLayout.SectionGap + rightText.Width);
                    if (leftText is not null && leftItem is { } pilot)
                    {
                        row.AddText(pilot.Text, leftText, inset, (height - leftText.Height) / 2, pilot.Text, pilot.Url);
                        if (LinkId(pilot.Url, "character") is int pid)
                            row.Elements[^1] = row.Elements[^1] with { HoverTooltip = () => PilotKillTooltip(pid) };
                        else if (LinkId(pilot.Url, "ship") is int sid)
                            row.Elements[^1] = row.Elements[^1] with { HoverTooltip = () => ShipClass(sid) };
                    }
                    if (rightText is not null && rightItem is { } vessel)
                    {
                        row.AddText(vessel.Text, rightText, width - rightText.Width,
                            (height - rightText.Height) / 2, vessel.Text, vessel.Url);
                        if (LinkId(vessel.Url, "ship") is int sid)
                            row.Elements[^1] = row.Elements[^1] with { HoverTooltip = () => ShipClass(sid) };
                    }
                    if (loss)
                        row.Elements.Add(new(new Rect(0, 0, 2, height), (context, rect) =>
                            context.FillRectangle(new SolidColorBrush(Color.Parse("#C77878")), rect), Role: "loss-accent"));
                    return row;
                });
            }
        }

        var securityText = InfoBoxShowSecurityStatus && node.Security is { } security
            ? RoundSecurityForDisplay(security).ToString("0.0", CultureInfo.InvariantCulture) : null;
        // The last-hour zKillboard count sits at the heading's right edge; it vanishes when no feed is attached.
        var hourKills = ZkillHourCountsByNodeId is { } hourCounts && hourCounts.TryGetValue(node.Id, out var count) ? count : (int?)null;
        var sovOwner = SovOwnersByNodeId?.TryGetValue(node.Id, out var owner) == true ? owner : null;
        AddSystemHeading(node, securityText, sovOwner, hourKills);
        if (!reduced)
        {
            if (InfoBoxShowStarClass) AddText(GetStarClassDisplayValue(node), muted: true);
            if (InfoBoxShowIncursionIcon && node.HasActiveIncursion) AddText("Incursion: Active");
            if (InfoBoxShowPharoluxCynoBeacon && node.HasPharoluxCynoBeacon) AddText("Pharolux Cyno Beacon");
            if (ShowUserSystemMarks && UserSystemMarksByNodeId?.TryGetValue(node.Id, out var mark) == true)
                AddText($"System label: {(mark.ShowLabel && !string.IsNullOrWhiteSpace(mark.Label) ? mark.Label : mark.IconKind is { } kind ? SystemMarkIcons.GetDisplayName(kind) : "Present")}");
            foreach (var storm in GetOrderedStormEffects(node))
                AddText($"Storm: {storm.Strength} {storm.Type}");

            foreach (var line in BuildAnsiblexHoverLines(node))
            {
                // Keep direction arrows, zone colors and cost pills, wrapping individual pieces as necessary.
                Add(width => MeasureAnsiblexOverlayRow(line, width));
            }
            if (InfoBoxShowJumpRangeLy && JumpRangeDistancesByNodeId?.TryGetValue(node.Id, out var distances) == true)
                foreach (var distance in distances.OrderBy(d => d.DistanceLy))
                {
                    var label = distance.DistanceLy <= 0 ? $"{distance.OriginSystemName}: 0.00 LY (origin)"
                        : $"{distance.OriginSystemName}: {distance.DistanceLy:0.00} LY / {distance.MaxLy:0.0} LY{(distance.IsInRange ? " (in)" : " (out)")}";
                    AddIconText(label, new((context, rect) =>
                    {
                        var bitmap = distance.IsInRange ? JumpRangeInRangeIcon.Value : JumpRangeOutRangeIcon.Value;
                        if (bitmap is not null) DrawBitmap(context, bitmap, rect.TopLeft, iconSize);
                    }), brush: _jumpRangeOriginColorByNodeId.TryGetValue(distance.OriginNodeId, out var color) ? GetCachedBrush(MapTypography.ReadableColor(color)) : null);
                }
            // Sov upgrades are no longer listed here; hovering a sov icon on the map shows its name instead.
            if (InfoBoxShowSovUpgradeIcon &&
                _overlayExplorationOverlapByNodeId.TryGetValue(node.Id, out var overlap) && overlap > 0)
            {
                var source = GetNodeExplorationDetector(node, OverlaySovUpgradeFilterKeys) ?? new SovUpgradeEntry { UpgradeName = "Exploration Detector", Tier = 1 };
                bool overlapSource = _overlayExplorationSourceNodeIds.Contains(node.Id);
                string sourceName = IsSingleLevelSovUpgrade(source.UpgradeName) ? source.UpgradeName : $"{source.UpgradeName} {source.Tier}";
                AddIconText($"Exploration overlap x{overlap}", new((context, rect) => DrawSovUpgradeIcon(context, source,
                    rect.TopLeft, iconSize, overlapSource ? 1 : 0.5),
                    Tooltip: $"{sourceName}  ·  {ExplorationOverlapNote(overlap, overlapSource)}"));
            }
            foreach (var wh in node.HubWormholeConnections.OrderBy(c => c.HubType))
                Add(width => MeasureWormholeOverlayRow(wh, width));

            // Your characters are no longer listed in the card: they get their own box above it on mouse-over
            // (DrawCharacterPresenceBox), so the card stays about the system itself.

        }
        if (!reduced)
        {
            var footer = new List<OverlayIcon>();
            if (InfoBoxShowA0StarIcon && IsA0BlueSmall(node)) footer.Add(new((c, r) => DrawA0Icon(c, r.TopLeft, iconSize), Tooltip: "A0 star"));
            if (InfoBoxShowJoveObservatoryIcon && node.HasJoveObservatory) footer.Add(new((c, r) => DrawJoveObservatoryIcon(c, r.TopLeft, iconSize), Tooltip: "Jove Observatory"));
            if (InfoBoxShowIceBeltsIcon && node.IceFieldCount > 0) footer.Add(new((c, r) => DrawIceFieldIcon(c, r.TopLeft, iconSize), Tooltip: "Ice fields"));
            if (InfoBoxShowStormIcon)
            {
                foreach (var storm in GetOrderedStormEffects(node))
                {
                    footer.Add(new((c, r) => DrawStormIcon(c, storm, r.TopLeft, iconSize),
                        Tooltip: $"{storm.Strength} {storm.Type} storm"));
                }
            }
            if (InfoBoxShowWormholeIcon && node.HubWormholeConnections.Count > 0) footer.Add(new((c, r) => DrawHubWormholeIcon(c, node, r.TopLeft, iconSize), Tooltip: "Wormholes"));
            if (InfoBoxShowPharoluxCynoBeacon && node.HasPharoluxCynoBeacon) footer.Add(new((c, r) => DrawPharoluxCynoBeaconIcon(c, r.TopLeft, iconSize), Tooltip: "Pharolux Cyno Beacon"));
            // Incursion and activity counts appear once; the count icons retain the full values.
            void CountIcon(bool enabled, int value, Func<Avalonia.Media.Imaging.Bitmap?> bitmap, string label)
            {
                if (!enabled || value <= 0) return;
                var text = MapTypography.Create(value.ToString(CultureInfo.InvariantCulture), MapTypography.SecondarySize, OverlayTextBrush, FontWeight.SemiBold);
                footer.Add(new((context, rect) =>
                {
                    if (bitmap() is { } image) DrawBitmap(context, image, rect.TopLeft, iconSize);
                    context.DrawText(text, new Point(rect.X + iconSize + gap, rect.Y + (iconSize - text.Height) / 2));
                }, Tooltip: $"{label}: {value}", Width: iconSize + gap + text.Width));
            }
            CountIcon(InfoBoxShowSystemJumps, node.SystemJumps, () => SystemJumpsIcon.Value, "Jumps");
            CountIcon(InfoBoxShowShipKills, node.ShipKills, () => ShipKillsIcon.Value, "Ship kills");
            CountIcon(InfoBoxShowPodKills, node.PodKills, () => PodKillsIcon.Value, "Pod kills");
            CountIcon(InfoBoxShowNpcKills, node.NpcKills, () => NpcKillsIcon.Value, "NPC kills");
            if (footer.Count > 0) Add(width => MeasureOverlayIconFlow(footer, width), MapOverlayLayout.SectionGap);
            if (InfoBoxShowPlanets)
            {
                var planets = GetVisiblePlanetTypeIds(node.PlanetTypeIds, OverlayPlanetFilterTypeIds)
                    .Select(id => new OverlayIcon((context, rect) =>
                    {
                        if (GetPlanetTypeIcon(id) is { } bitmap) DrawBitmap(context, bitmap, rect.TopLeft, iconSize);
                    })).ToList();
                if (planets.Count > 0) Add(width => MeasureOverlayIconFlow(planets, width, PlanetIconsPerRow));
            }
        }

        var intelReports = IntelRecentReportsByNodeId?.GetValueOrDefault(node.Id) ?? [];
        var killReports = ZkillRecentReportsByNodeId?.GetValueOrDefault(node.Id) ?? [];
        void AddIntel(IntelMapHoverReport intel)
        {
            // No "Intel report" label on every entry: the timer alone heads the block, and the
            // separators between timeline entries mark where one report ends and the next begins.
            AddHeading("", $"{Math.Max(0, (int)(ReportOverlayUtcNow() - intel.TimestampUtc).TotalMinutes)}m",
                rightBrush: GetCachedBrush(MapTypography.ReadableColor(GetIntelHostileColor(intel.HostileCount))));
            List<(string Text, string? Url)> people = [.. intel.Hostiles.Select(hostile => (
                hostile.Name,
                hostile.CharacterId is > 0 ? $"https://zkillboard.com/character/{hostile.CharacterId}/" : null))];
            // Just the hull name: the "1×"/"2×" prefix is noise on the card.
            List<(string Text, string? Url)> ships = [.. intel.Ships
                .Where(ship => !string.IsNullOrWhiteSpace(ship.ShipDisplayName)
                    && !string.Equals(ship.ShipDisplayName, "Unknown", StringComparison.OrdinalIgnoreCase))
                .Select(ship => (
                    ship.ShipDisplayName,
                    ship.ShipTypeId is > 0 ? $"https://zkillboard.com/ship/{ship.ShipTypeId}/" : null))];
            AddPersonShipColumns(people, ships);
            if (intel.StatusText.Length > 0) AddText(intel.StatusText, muted: true);
            var overflow = new List<string>();
            if (intel.HiddenShipCount > 0) overflow.Add($"+{intel.HiddenShipCount} ships");
            // "Mune Su +5": the line names one pilot and adds five more it does not name. Just "+5",
            // exactly as the report wrote it.
            if (intel.HiddenHostileCount > 0) overflow.Add($"+{intel.HiddenHostileCount}");
            AddText(string.Join(" · ", overflow), muted: true);
        }
        void AddKill(IntelMapHoverKillmail kill, bool showAge)
        {
            var count = kill.AttackerCount > 0 ? kill.AttackerCount : kill.Attackers.Count + kill.HiddenAttackerCount;
            Add(width =>
            {
                var row = new MapOverlayRow();
                var elapsed = ReportOverlayUtcNow() - kill.TimestampUtc;
                var seconds = Math.Max(0, (int)elapsed.TotalSeconds);
                var age = showAge ? $"{seconds / 60}m" : "";
                var time = Text(age, Math.Max(1, width * 0.46), muted: true, lines: 1);
                var label = $"zKill · {(kill.IsNpcLoss ? "PVE" : "PVP")} · {count} {(count == 1 ? "pilot" : "pilots")}";
                var involved = Text(label, Math.Max(1, width - time.Width - 6), lines: 1);
                row.AddText(label, involved, url: kill.KillmailUrl);
                row.Elements[0] = row.Elements[0] with { DrawHoverTooltip = (ctx, point) => InvolvedShipsTooltip(ctx, point, kill) };
                row.AddText(age, time, width - time.Width);
                row.PreferredWidth = involved.Width + time.Width + 14;
                return row;
            });
            Add(width =>
            {
                var row = new MapOverlayRow();
                var shipLabel = kill.VictimShipDisplayName + (kill.FollowupPodUrl is null ? "" : " / Capsule");
                var ship = Text(shipLabel, Math.Max(1, width * 0.43), lines: 1, brush: ShipRoleBrush(kill.VictimShipTypeId));
                const double iconSize = 15;
                var id = kill.VictimAllianceId;
                var x = id is > 0 ? iconSize + 4 : 0;
                var pilot = Text(kill.VictimName, Math.Max(1, width - ship.Width - x - 6), lines: 1);
                var height = Math.Max(Math.Max(pilot.Height, ship.Height), x > 0 ? iconSize : 0);
                if (id is > 0)
                {
                    var alliance = id.Value;
                    row.Elements.Add(new(new Rect(0, (height - iconSize) / 2, iconSize, iconSize), (ctx, rect) =>
                    {
                        if (GetOrganizationLogo("alliances", alliance) is { } logo) DrawBitmap(ctx, logo, rect.TopLeft, iconSize);
                        else ctx.DrawText(Text("A", iconSize, muted: true, lines: 1), rect.TopLeft);
                    }, Url: $"https://zkillboard.com/alliance/{alliance}/", HoverTooltip: () =>
                        KillTooltipData($"https://esi.evetech.net/alliances/{alliance}/", j => KillString(j, "name")) ?? "Alliance unavailable"));
                }
                row.AddText(kill.VictimName, pilot, x, (height - pilot.Height) / 2,
                    url: kill.VictimCharacterId is > 0 ? $"https://zkillboard.com/character/{kill.VictimCharacterId}/" : null);
                if (kill.VictimCharacterId is > 0)
                    row.Elements[^1] = row.Elements[^1] with { HoverTooltip = () => PilotKillTooltip(kill.VictimCharacterId.Value) };
                row.AddText(shipLabel, ship, width - ship.Width, (height - ship.Height) / 2,
                    url: kill.VictimShipTypeId is > 0 ? $"https://zkillboard.com/ship/{kill.VictimShipTypeId}/" : null);
                if (kill.VictimShipTypeId is int shipId)
                    row.Elements[^1] = row.Elements[^1] with { HoverTooltip = () => ShipClass(shipId) + (kill.FollowupPodUrl is null ? "" : " / Capsule") };
                row.PreferredWidth = x + pilot.Width + ship.Width + 12;
                return row;
            });
        }

        var timeline = intelReports.Select(intel => (intel.TimestampUtc, Id: IntelReportId(intel), Intel: (IntelMapHoverReport?)intel, Kill: (IntelMapHoverKillmail?)null))
            .Concat(killReports.Take(1).Select(kill => (kill.TimestampUtc, Id: KillReportId(kill), Intel: (IntelMapHoverReport?)null, Kill: (IntelMapHoverKillmail?)kill)))
            // A clear marker exists for the sectioned style's grey ring only; the card lists live intel,
            // so a cleared system's card reads exactly as it did before markers existed.
            .Where(entry => entry.Intel is null || !entry.Intel.IsClear)
            .Where(entry => popupReports is null || popupReports.Contains(entry.Id))
            .Where(entry => ReportOverlayUtcNow() - entry.TimestampUtc < IntelFreshAge)
            .OrderByDescending(entry => entry.TimestampUtc).ThenBy(entry => entry.Id, StringComparer.Ordinal);
        foreach (var entry in timeline)
        {
            currentReportId = entry.Id;
            Separator();
            if (entry.Intel is not null) AddIntel(entry.Intel);
            if (entry.Kill is not null)
                foreach (var kill in killReports) AddKill(kill, ReferenceEquals(kill, entry.Kill));
        }
        currentReportId = null;

        var layout = MapOverlayLayout.Measure(rows, maxWidth, minimumWidth);
        _overlayLayouts[cacheKey] = layout;
        return layout;
    }

    // Only hover requests these fields. Completed values and in-flight requests are shared across cards.
    private static readonly HttpClient KillTooltipHttp = new() { Timeout = TimeSpan.FromSeconds(8) };
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string,
        (DateTime Expires, Lazy<Task<string?>> Value)> KillTooltipCache = new();
    private static readonly System.Threading.SemaphoreSlim KillTooltipGate = new(3);
    private static readonly System.Threading.SemaphoreSlim KillStatsGate = new(1);
    private static event Action? HoverDataUpdated;
    private bool _hoverDataEventsHooked;

    private void HookHoverDataEvents()
    {
        if (_hoverDataEventsHooked) return;
        _hoverDataEventsHooked = true;
        PilotZkillStats.Updated += OnHoverDataUpdated;
        HoverDataUpdated += OnHoverDataUpdated;
    }

    private void UnhookHoverDataEvents()
    {
        if (!_hoverDataEventsHooked) return;
        _hoverDataEventsHooked = false;
        PilotZkillStats.Updated -= OnHoverDataUpdated;
        HoverDataUpdated -= OnHoverDataUpdated;
    }

    private void OnHoverDataUpdated() => Dispatcher.UIThread.Post(() =>
    {
        if (_isAttachedToVisualTree) InvalidateInteractive();
    });

    private string? KillTooltipData(string url, Func<JsonElement, string?> read)
    {
        var now = DateTime.UtcNow;
        if (KillTooltipCache.Count > 512)
            foreach (var pair in KillTooltipCache.Where(p => p.Value.Expires <= now))
                KillTooltipCache.TryRemove(pair.Key, out _);
        var entry = KillTooltipCache.GetOrAdd(url, _ => NewEntry());
        if (entry.Expires <= now)
        {
            KillTooltipCache.TryUpdate(url, NewEntry(), entry);
            entry = KillTooltipCache[url];
        }
        var task = entry.Value.Value;
        return task.IsCompletedSuccessfully ? task.Result : null;

        (DateTime, Lazy<Task<string?>>) NewEntry() =>
            (now.AddMinutes(15), new Lazy<Task<string?>>(() => FetchKillTooltipData(url, read)));
    }

    private static async Task<string?> FetchKillTooltipData(string url, Func<JsonElement, string?> read)
    {
        bool stats = url.StartsWith("https://zkillboard.com/", StringComparison.Ordinal);
        var gate = stats ? KillStatsGate : KillTooltipGate;
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd("EVE-IW-Preview (https://github.com/Mune-Su)");
            using var response = await KillTooltipHttp.SendAsync(request).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
            return read(doc.RootElement);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException) { return null; }
        finally
        {
            if (stats) await Task.Delay(1100).ConfigureAwait(false);
            gate.Release();
            HoverDataUpdated?.Invoke();
        }
    }

    private static string? KillString(JsonElement value, string field) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(field, out var fieldValue)
            && fieldValue.ValueKind == JsonValueKind.String ? fieldValue.GetString() : null;

    private static double? KillStat(JsonElement value, string field) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(field, out var stat)
            && stat.ValueKind == JsonValueKind.Number && stat.TryGetDouble(out double number) ? number : null;

    private static int? LinkId(string? url, string kind)
    {
        var prefix = $"https://zkillboard.com/{kind}/";
        return url != null && url.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(url[prefix.Length..].TrimEnd('/'), out int id) ? id : null;
    }
    private static readonly Lazy<Dictionary<int, string>> OfflineShipClasses = new(() =>
    {
        var result = new Dictionary<int, string>();
        using var stream = typeof(MapControl).Assembly.GetManifestResourceStream("IWShipNames.json");
        if (stream is null) return result;
        using var doc = JsonDocument.Parse(stream);
        var groups = doc.RootElement.GetProperty("groups").EnumerateArray().Select(g => g.GetString() ?? "Unknown").ToArray();
        foreach (var row in doc.RootElement.GetProperty("types").EnumerateObject())
            if (int.TryParse(row.Name, out int id) && row.Value[1].TryGetInt32(out int index) && index >= 0 && index < groups.Length)
                result[id] = groups[index];
        return result;
    });
    private string ShipClass(int? type)
    {
        if (type is not int id) return "Unknown";
        if (OfflineShipClasses.Value.TryGetValue(id, out var group)) return group;
        var data = KillTooltipData($"https://esi.evetech.net/universe/types/{id}/", j => (KillString(j, "name") ?? "") + "|" + (KillStat(j, "group_id") ?? 0));
        var parts = data?.Split('|');
        return parts?.Length == 2 ? KillTooltipData($"https://esi.evetech.net/universe/groups/{parts[1]}/", j => KillString(j, "name")) ?? "Unknown" : "Unknown";
    }
    private static readonly HashSet<int> CynoHullIds = [11172, 11182, 11188, 11192, 11957, 11963, 11965, 11969, 11995, 12013, 12017, 12021, 12729, 12733, 12735, 12743, 32790, 42245, 44993, 97904];
    private IBrush ShipRoleBrush(int? type) => type is int id && CynoHullIds.Contains(id) ? GetCachedBrush(Color.Parse("#F472B6")) : ShipRoleBrushForClass(ShipClass(type));
    private IBrush ShipRoleBrushForClass(string group) => GetCachedBrush(Color.Parse(group switch
    {
        "Frigate" or "Destroyer" or "Interceptor" or "Interdictor" or "Covert Ops" or "Assault Frigate" or "Stealth Bomber" or "Tactical Destroyer" or "Command Destroyer" => "#38BDF8",
        "Logistics" or "Logistics Frigate" or "Force Auxiliary" => "#2DD4BF",
        "Force Recon Ship" or "Combat Recon Ship" or "Electronic Attack Ship" or "Heavy Interdiction Cruiser" => "#C084FC",
        "Cruiser" or "Heavy Assault Cruiser" or "Strategic Cruiser" or "Combat Battlecruiser" or "Attack Battlecruiser" or "Command Ship" or "Flag Cruiser" => "#FACC15",
        "Battleship" or "Black Ops" or "Marauder" => "#FB923C",
        "Dreadnought" or "Lancer Dreadnought" or "Carrier" or "Supercarrier" or "Titan" or "Command Carrier" => "#F87171",
        _ => "#94A3B8"
    }));

    private string PilotKillTooltip(int id)
    {
        var sec = KillTooltipData($"https://esi.evetech.net/characters/{id}/", j =>
            KillStat(j, "security_status")?.ToString("0.00", CultureInfo.InvariantCulture));
        PilotZkillStats.Request(id, priority: true);
        var danger = PilotZkillStats.State(id) switch
        {
            PilotZkillStats.DangerState.Ready => PilotZkillStats.Danger(id) ?? "No zKill data",
            PilotZkillStats.DangerState.NoData => "No zKill data",
            PilotZkillStats.DangerState.Failed => "retrying...",
            _ => "loading..."
        };
        return $"Sec status: {sec ?? "Unavailable"}\nDanger: {danger}";
    }

    private void InvolvedShipsTooltip(DrawingContext context, Point anchor, IntelMapHoverKillmail kill)
    {
        var rows = new List<(string Name, string Group, int Count, int TypeId)>();
        foreach (var group in kill.InvolvedShipTypeIds.GroupBy(id => id))
        {
            var type = group.Key;
            var data = KillTooltipData($"https://esi.evetech.net/universe/types/{type}/", j =>
                (KillString(j, "name") ?? $"Type {type}") + "|" + (KillStat(j, "group_id") ?? 0));
            var parts = data?.Split('|');
            var name = parts?[0] ?? kill.Attackers.FirstOrDefault(a => a.ShipTypeId == type)?.ShipDisplayName ?? $"Type {type}";
            var category = OfflineShipClasses.Value.GetValueOrDefault(type) ?? (parts?.Length == 2 ? KillTooltipData($"https://esi.evetech.net/universe/groups/{parts[1]}/", j => KillString(j, "name")) : null);
            rows.Add((name, category ?? "Unknown", group.Count(), type));
        }
        int SizeRank(string group) {
            string[] sizes = ["Titan", "Supercarrier", "Dreadnought", "Carrier", "Force Auxiliary", "Battleship", "Battlecruiser", "Cruiser", "Destroyer", "Frigate"];
            if (group.Contains("Marauder") || group.Contains("Black Ops")) return 5;
            if (group.Contains("Command Ship")) return 6;
            if (group.Contains("Interdictor")) return 8;
            if (group.Contains("Interceptor") || group.Contains("Covert Ops") || group.Contains("Assault Frigate")) return 9;
            for (int i=0;i<sizes.Length;i++) if (group.Contains(sizes[i], StringComparison.OrdinalIgnoreCase)) return i;
            return sizes.Length;
        }
        int Tier(string group) => group.Contains("Strategic") || group.Contains("Tactical") ? 0 : group.Contains("Assault") || group.Contains("Interceptor") || group.Contains("Interdictor") || group.Contains("Marauder") || group.Contains("Heavy") || group.Contains("Recon") || group.Contains("Black Ops") ? 1 : 3;
        if (kill.IsNpcLoss)
        {
            DrawCompactTooltip(context, anchor, string.Join("\n", rows.Select(r => r.Name + (r.Count > 1 ? $" x{r.Count}" : ""))));
            return;
        }
        string[] icons = ["titan", "supercarrier", "dreadnought", "carrier", "forceAuxiliary", "battleship", "battleCruiser", "cruiser", "destroyer", "frigate"];
        var display = new List<(string? Icon, FormattedText Text)>();
        var maxWidth = Math.Max(1, Bounds.Width - 52);
        foreach (var group in rows.GroupBy(r => SizeRank(r.Group)).OrderBy(g => g.Key))
        {
            bool first = true;
            foreach (var row in group.OrderBy(r => Tier(r.Group)).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase))
            {
                string? icon = first && group.Key < icons.Length ? "bracket:" + icons[group.Key] + "_16" : null;
                display.Add((icon, MapTypography.Create(row.Name + (row.Count > 1 ? $" x{row.Count}" : ""), MapTypography.BodySize, ShipRoleBrush(row.TypeId), maxWidth: maxWidth, maxLines: 1)));
                first = false;
            }
        }
        var heading = MapTypography.Create("Attacker ships", MapTypography.BodySize, Brushes.White);
        const double pad = 6, column = 22, rowHeight = 18, iconSize = 16;
        var width = Math.Max(heading.Width, display.Select(r => r.Text.Width + column).DefaultIfEmpty(0).Max()) + pad * 2;
        var height = heading.Height + 5 + display.Count * rowHeight + pad * 2;
        var rect = MapOverlayLayout.Place(anchor, new Size(width, height), Bounds.Size);
        context.FillRectangle(new ImmutableSolidColorBrush(Color.Parse("#D6111A28")), rect, 4);
        context.DrawRectangle(new Pen(new ImmutableSolidColorBrush(Color.Parse("#55739A")), 1), rect, 4);
        using var clip = context.PushClip(rect);
        var x = rect.X + pad;
        var y = rect.Y + pad;
        context.DrawText(heading, new Point(x, y));
        y += heading.Height + 5;
        foreach (var row in display)
        {
            if (row.Icon is not null) DrawIntelIcon(context, row.Icon, new Point(x, y + 1), iconSize);
            context.DrawText(row.Text, new Point(x + column, y + (rowHeight - row.Text.Height) / 2));
            y += rowHeight;
        }
    }

    private static string IntelReportId(IntelMapHoverReport report) => string.IsNullOrEmpty(report.ReportId)
        ? $"intel:{report.TimestampUtc.Ticks}:{report.ReporterName}:{report.MessageText}" : report.ReportId;
    private static string KillReportId(IntelMapHoverKillmail report) => string.IsNullOrEmpty(report.ReportId)
        ? $"kill:{report.KillmailUrl}:{report.TimestampUtc.Ticks}" : report.ReportId;

    private static MapOverlayRow FlowOverlayParts(IReadOnlyList<(Size Size, Action<DrawingContext, Rect> Draw)> parts, double width)
    {
        var row = new MapOverlayRow();
        double x = 0, y = 0, lineHeight = 0;
        foreach (var part in parts)
        {
            if (x > 0 && x + part.Size.Width > width)
            {
                x = 0;
                y += lineHeight + MapOverlayLayout.RowGap;
                lineHeight = 0;
            }
            row.Elements.Add(new(new Rect(x, y, part.Size.Width, part.Size.Height), part.Draw));
            x += part.Size.Width + MapOverlayLayout.InlineGap;
            lineHeight = Math.Max(lineHeight, part.Size.Height);
        }
        return row;
    }

    private MapOverlayRow MeasureAnsiblexOverlayRow(AnsiblexHoverLine line, double width)
    {
        var parts = new List<(Size Size, Action<DrawingContext, Rect> Draw)>();
        var chip = CreateZoneChipText(line.Zone);
        const double height = 18;
        parts.Add((new Size(chip.Width + 8, height), (context, rect) =>
        {
            context.FillRectangle(GetCachedBrush(Color.Parse(AnsiblexZones.ColorHex(line.Zone))), rect, 3);
            context.DrawText(chip, new Point(rect.X + 4, rect.Y + (height - chip.Height) / 2));
        }));
        void AddTextPart(FormattedText? text)
        {
            if (text is null) return;
            if (double.IsFinite(width)) text.MaxTextWidth = Math.Max(1, width);
            var partHeight = Math.Max(height, text.Height);
            parts.Add((new Size(text.Width, partHeight), (context, rect) =>
                context.DrawText(text, new Point(rect.X, rect.Y + (partHeight - text.Height) / 2))));
        }
        AddTextPart(line.Label);
        if (line.ShowCapitalMark)
            parts.Add((new Size(8, height), (context, rect) => context.DrawEllipse(null, AnsiblexCapitalRingPen,
                new Point(rect.X + 4, rect.Y + height / 2), 3.5, 3.5)));
        AddTextPart(line.Meta);
        AddTextPart(line.Ship);
        void AddCost(FormattedText? cost, int zone, bool pointsRight)
        {
            if (cost is null) return;
            if (double.IsFinite(width)) cost.MaxTextWidth = Math.Max(1, width - 5 - AnsiblexDirectionArrowWidth - 5 - 6);
            var partHeight = Math.Max(height, cost.Height);
            parts.Add((new Size(AnsiblexCostPillWidth(cost), partHeight), (context, rect) =>
                DrawAnsiblexCostPill(context, rect.TopLeft, cost, zone, partHeight, pointsRight)));
        }
        AddCost(line.Outbound, line.OutboundZone, true);
        AddCost(line.Inbound, line.InboundZone, false);
        return FlowOverlayParts(parts, width);
    }

    private static MapOverlayRow MeasureWormholeOverlayRow(HubWormholeConnection wh, double width)
    {
        var parts = new List<(Size Size, Action<DrawingContext, Rect> Draw)>();
        void Part(string label, string color)
        {
            var text = MapTypography.Create(label, MapTypography.BodySize, new SolidColorBrush(Color.Parse(color)), maxWidth: width);
            parts.Add((new Size(text.Width, text.Height), (context, rect) => context.DrawText(text, rect.TopLeft)));
        }
        Part($"{wh.HubType}", "#EAF0F8");
        Part($"[{(string.IsNullOrWhiteSpace(wh.InSignature) ? "-" : wh.InSignature)}]", "#5EDC8A");
        Part($"[{(string.IsNullOrWhiteSpace(wh.OutSignature) ? "-" : wh.OutSignature)}]", "#F07171");
        Part($"[{GetWormholeMassShort(wh.MaxShipSize)}]", "#F5C06A");
        return FlowOverlayParts(parts, width);
    }

    private static MapOverlayRow MeasureOverlayIconFlow(IReadOnlyList<OverlayIcon> icons, double width, int maxColumns = int.MaxValue)
    {
        var row = new MapOverlayRow();
        double x = 0, y = 0;
        var column = 0;
        foreach (var icon in icons)
        {
            if (x > 0 && (x + icon.Width > width || column >= maxColumns))
            {
                x = 0;
                column = 0;
                y += MapOverlayLayout.IconSize + MapOverlayLayout.RowGap;
            }
            row.Elements.Add(new(new Rect(x, y, icon.Width, MapOverlayLayout.IconSize), icon.Draw, icon.Url, icon.Tooltip));
            x += icon.Width + MapOverlayLayout.InlineGap;
            column++;
        }
        return row;
    }

}



