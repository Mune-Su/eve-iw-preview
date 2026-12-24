using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Hisa.Core.Models;

namespace Hisa.Rendering.Controls;

public sealed partial class MapControl
{
    private readonly List<(Rect Bounds, long System, bool IsKillmail)> _reportMarkerHits = new();
    // Ring pass first, chips second: drawing a chip inside the per-system loop let the next
    // system's rings paint over it. Reused across frames so the animation tick allocates nothing.
    private readonly List<(Point Point, IReadOnlyList<IntelMapHoverReport> Intel, double OuterRadius, long Id)> _markerChips = new();
    private static readonly IBrush IntelBracketRed = new SolidColorBrush(Color.Parse("#FF5B63"));
    private static readonly IBrush KillmailBlue = new SolidColorBrush(Color.Parse("#85C8FF"));
    /// <summary>An intel ring reads red for this long, then white for the same again until the feed drops it at ten minutes.</summary>
    private static readonly TimeSpan IntelFreshAge = TimeSpan.FromMinutes(5);

    private static Bitmap? LoadBracket(string key) =>
        ShipClassIconCache.GetOrAdd(key, static k => LoadIcon($"Brackets/{k[8..]}.png"));

    private (long System, bool IsKillmail)? HitTestReportMarker(Point point)
    {
        for (int i = _reportMarkerHits.Count - 1; i >= 0; i--)
            if (_reportMarkerHits[i].Bounds.Contains(point))
                return (_reportMarkerHits[i].System, _reportMarkerHits[i].IsKillmail);
        return null;
    }

    private void DrawReportMarkers(DrawingContext context)
    {
        var viewport = new Rect(Bounds.Size);
        _markerChips.Clear();
        var systems = (IntelRecentReportsByNodeId?.Keys ?? Enumerable.Empty<long>())
            .Concat(ZkillRecentReportsByNodeId?.Keys ?? Enumerable.Empty<long>()).Distinct();
        bool sectioned = SectionedIntelRings;
        foreach (var id in systems)
        {
            if (!_nodeIndexById.TryGetValue(id, out int index) || index >= _screenPositions.Length) continue;
            var point = _screenPositions[index];
            if (!viewport.Contains(point)) continue;
            var intel = IntelRecentReportsByNodeId?.GetValueOrDefault(id);
            var kills = ZkillRecentReportsByNodeId?.GetValueOrDefault(id);
            // A clear marker exists only for the sectioned style's grey band: the classic halos draw
            // nothing for a cleared system, exactly as they did before the markers existed.
            if (!sectioned && intel is not null && intel.Any(r => r.IsClear))
                intel = intel.Where(r => !r.IsClear).ToArray();
            bool hasIntel = intel is { Count: > 0 };
            bool hasKills = kills is { Count: > 0 };
            var now = ReportOverlayUtcNow();
            // Ring meaning (classic): red = hostile (a fresh intel report, a neut kill or an NPC kill), blue = a kill
            // struck by someone blue to you (nested outside the red), white = intel past its first five minutes. The
            // sectioned style replaces the halos with one tight band - see DrawSectionedRing.
            bool hostileIntel = hasIntel && intel!.Any(r => !r.IsClear);
            bool clearedOnly = hasIntel && !hostileIntel;
            bool freshIntel = hostileIntel && intel!.Any(r => !r.IsClear && now - r.TimestampUtc < IntelFreshAge);
            bool agedIntel = hostileIntel && !freshIntel;
            bool blueKill = hasKills && kills!.Any(k => k.IsBlueKill);
            bool redKill = hasKills && kills!.Any(k => !k.IsBlueKill);      // neut and NPC losses alike
            double outerRadius;
            if (sectioned)
            {
                if (!DrawSectionedRing(context, point, id, intel, kills, hostileIntel, clearedOnly, agedIntel, out outerRadius)) continue;
            }
            else
            {
                bool danger = freshIntel || redKill;
                if (!danger && !blueKill && !clearedOnly && !agedIntel) continue;
                // Strong, screen-space halos remain visible at low map zoom.
                // They breathe on the shared animation phase (~3.3 s per cycle) so an active report
                // reads as live; with ring animations off they hold the neutral midpoint.
                void Ring(double radius, Color color)
                {
                    double breath = EnableIntelRingAnimations ? 0.5 + 0.5 * Math.Sin(_linkAnimationPhase * Math.PI * 2) : 0.5;
                    double r = radius * (0.94 + 0.12 * breath);
                    byte soft = (byte)(45 * (0.5 + breath));
                    byte mid = (byte)(95 * (0.5 + breath));
                    byte core = (byte)(160 + 95 * breath);
                    context.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(soft, color.R, color.G, color.B)), 16), point, r, r);
                    context.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(mid, color.R, color.G, color.B)), 10), point, r, r);
                    context.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(core, color.R, color.G, color.B)), 4.5), point, r, r);
                }
                // The halo hugs the dot: rings are sized from the node's own screen radius, so they sit against
                // the edge at every zoom instead of floating ~9 px out from a fixed distance.
                double inner = GetMapNodeRadius(id == SelectedNodeId, id == _hoveredNodeId) + 6;
                if (danger && blueKill) { Ring(inner, Color.Parse("#FF344D")); Ring(inner + 12, Color.Parse("#368CFF")); outerRadius = inner + 12; }
                else if (danger) { Ring(inner, Color.Parse("#FF344D")); outerRadius = inner; }
                else if (blueKill) { Ring(inner, Color.Parse("#368CFF")); outerRadius = inner; }
                else { Ring(inner, Color.Parse("#FFFFFF")); outerRadius = inner; }     // intel past its first five minutes
            }
            double hit = outerRadius + 12;
            _reportMarkerHits.Add((new Rect(point.X - hit, point.Y - hit, hit * 2, hit * 2), id, hasKills));
            // No ship/NV badge on a white, ageing ring: the badge would read as "still hot". The age on the
            // hover card explains the ring instead. The sectioned style never shows badges - hovering the
            // band opens the card, which lists the pilots and ships.
            if (!sectioned && hasIntel && !agedIntel) _markerChips.Add((point, intel!, outerRadius, id));
        }

        // Chips go on top of every ring, including a neighbouring system's.
        foreach (var chip in _markerChips) DrawShipChip(context, viewport, chip);
    }

    /// <summary>The second ring style: one band tight against the system dot - red for intel and for kills
    /// struck against you (neut and NPC alike), a blue section for kills struck by your own side, split like
    /// a pie by weight and turning slowly with the shared animation phase. The band widens with the number of
    /// ships and kills reported (three to ten pixels) and pulses like the classic halos. A cleared system
    /// draws a grey band instead, which is the only grey: ageing intel dims its red but never turns grey.
    /// Returns false when there is nothing to draw.</summary>
    private bool DrawSectionedRing(DrawingContext context, Point point, long id,
        IReadOnlyList<IntelMapHoverReport>? intel, IReadOnlyList<IntelMapHoverKillmail>? kills,
        bool hostileIntel, bool clearedOnly, bool agedIntel, out double outerRadius)
    {
        outerRadius = 0;
        int redKills = 0, blueKills = 0;
        if (kills is not null)
            foreach (var kill in kills)
                if (kill.IsBlueKill) blueKills++;
                else redKills++;
        int contacts = 0;
        if (intel is not null)
            foreach (var report in intel)
            {
                if (report.IsClear) continue;
                contacts += report.Hostiles.Count;
                // "+6" in the raw line is the reporter plus six unnamed pilots: they weigh the band down too.
                contacts += report.HiddenHostileCount;
                foreach (var ship in report.Ships) contacts += ship.Count > 0 ? ship.Count : 1;
            }
        double red = contacts + redKills;
        double blue = blueKills;
        bool grey = clearedOnly && red == 0 && blue == 0;
        if (!grey && red == 0 && blue == 0 && !hostileIntel) return false;
        // Thickness grows with activity: three pixels for a whisper of intel, ten for a busy system.
        double inner = GetMapNodeRadius(id == SelectedNodeId, id == _hoveredNodeId) + 1;   // tight on the dot, no gap
        double thickness = Math.Clamp(3 + 0.6 * (red + blue), 3, 10);
        outerRadius = inner + thickness;
        double breath = EnableIntelRingAnimations ? 0.5 + 0.5 * Math.Sin(_linkAnimationPhase * Math.PI * 2) : 0.5;
        // The inner edge stays pinned to the dot: the pulse swells the band outward (±6%) instead of
        // scaling the whole ring, which would let the inner edge wobble in and out of the dot's rim.
        double swell = thickness * (0.94 + 0.12 * breath);
        double radius = inner + swell / 2;
        if (grey)
        {
            Band(radius, swell, 0xA8, 0xB4, 0xC4, 1.0, 0, Math.PI * 2);
            return true;
        }
        // Red fills the whole band first and the blue share lays over it, so the pie reads red+blue only.
        // Intel past its first five minutes (with no kill to keep it hot) dims but stays red.
        double dim = agedIntel && redKills == 0 ? 0.45 : 1.0;
        if (red > 0 || blue == 0) Band(radius, swell, 0xFF, 0x34, 0x4D, dim, 0, Math.PI * 2);
        else Band(radius, swell, 0x36, 0x8C, 0xFF, 1.0, 0, Math.PI * 2);
        if (red > 0 && blue > 0)
        {
            // The whole ring turns slowly (~24 s per revolution) and the split turns with it.
            double spin = EnableIntelRingAnimations ? _linkAnimationPhase * Math.PI * 2 / 7.2 : 0;
            Band(radius, swell, 0x36, 0x8C, 0xFF, 1.0, spin, Math.PI * 2 * blue / (red + blue));
        }
        return true;

        // The classic halos' three-layer glow, scaled to the band: a wide soft bloom, a mid halo, then the
        // crisp band itself, all breathing together (soft 22-67, mid 47-95, core 160-255 alpha) so the
        // sectioned ring glows and pulses as visibly as the old rings. The bloom reaches six pixels inboard
        // of the band's inner edge - a low-alpha wash over the dot's rim, like the classic halo's overlap.
        // A full sweep is one ellipse; the blue pie section is a polyline arc (butt caps cut it radially).
        void Band(double r, double width, byte cr, byte cg, byte cb, double dim, double start, double sweep)
        {
            Layer(width + 12, (byte)((22 + 45 * breath) * dim));
            Layer(width + 6, (byte)((47 + 48 * breath) * dim));
            Layer(width, (byte)((160 + 95 * breath) * dim));

            void Layer(double w, byte alpha)
            {
                if (alpha == 0) return;
                var pen = new Pen(new SolidColorBrush(Color.FromArgb(alpha, cr, cg, cb)), w);
                if (sweep >= Math.PI * 2) { context.DrawEllipse(null, pen, point, r, r); return; }
                int steps = Math.Max(4, (int)Math.Ceiling(sweep / (Math.PI / 12)));   // ~15 degrees per segment
                var geometry = new StreamGeometry();
                using (var ctx = geometry.Open())
                {
                    ctx.BeginFigure(On(r, start), false);
                    for (int i = 1; i <= steps; i++) ctx.LineTo(On(r, start + sweep * i / steps));
                    ctx.EndFigure(false);
                }
                context.DrawGeometry(null, pen, geometry);
            }
        }

        Point On(double r, double angle) => new(point.X + Math.Cos(angle) * r, point.Y + Math.Sin(angle) * r);
    }

    /// <summary>One chip per intel system: a bracket icon per named hull class with how many
    /// reports named it, or "N× NV" (no vision) with the distinct hostile-pilot count when no
    /// hull was called out.</summary>
    private void DrawShipChip(DrawingContext context, Rect viewport, (Point Point, IReadOnlyList<IntelMapHoverReport> Intel, double OuterRadius, long Id) chip)
    {
        var (point, intel, outerRadius, id) = chip;
        var classes = intel.SelectMany(r => r.Ships)
            .Where(ship => ship.ShipIconKey.StartsWith("bracket:", StringComparison.Ordinal))
            .GroupBy(ship => ship.ShipIconKey, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Icon: g.Key, Count: Math.Max(1, g.Sum(s => s.Count > 0 ? s.Count : 1))))
            .OrderByDescending(x => x.Count)
            .Take(5)
            .ToArray();
        if (classes.Length == 0)
        {
            // An intel line often carries only pilot names. Distinct names, not mentions, so three
            // reports of the same pilot still read 1x; the reporter is already excluded upstream.
            int pilots = intel.SelectMany(r => r.Hostiles).Select(h => h.Name)
                .Distinct(StringComparer.OrdinalIgnoreCase).Count();
            if (pilots <= 0) return;
            classes = [("nv", pilots)];          // no hull was named: say NV (no vision) instead of an icon
        }

        const double iconSize = 18;
        const double pad = 4;
        const double classGap = 7;
        const double textGap = 2;
        var labels = classes.Select(c => MapTypography.Create($"{c.Count}×", MapTypography.LabelSize, OverlayTextBrush)).ToArray();
        // The NV slot is text, so it is measured; hull slots keep the fixed icon box.
        var nvSlots = classes.Select(c => c.Icon == "nv"
            ? MapTypography.Create("NV", MapTypography.LabelSize, OverlayTextBrush, FontWeight.SemiBold)
            : null).ToArray();
        double SlotWidth(int i) => nvSlots[i]?.Width ?? iconSize;
        double width = pad * 2;
        for (int i = 0; i < classes.Length; i++)
        {
            width += labels[i].Width + textGap + SlotWidth(i);
            if (i < classes.Length - 1) width += classGap;
        }
        double height = iconSize + pad;
        // Anchor outside the outermost halo so the box never sits on a white NPC ring,
        // and flip to the other side rather than run off the right edge of the map.
        double extent = outerRadius + 8;
        double left = point.X + extent + 6;
        if (left + width > viewport.Width - 4) left = point.X - extent - 6 - width;
        left = Math.Clamp(left, 4, Math.Max(4, viewport.Width - width - 4));
        double top = point.Y - height / 2;
        var box = new Rect(left, top, width, height);
        context.FillRectangle(new SolidColorBrush(Color.FromArgb(220, 12, 18, 28)), box);
        context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#36506A")), 1), box);
        double x = left + pad;
        for (int i = 0; i < classes.Length; i++)
        {
            context.DrawText(labels[i], new Point(x, top + (height - labels[i].Height) / 2));
            x += labels[i].Width + textGap;
            if (nvSlots[i] is { } nv) context.DrawText(nv, new Point(x, top + (height - nv.Height) / 2));
            else DrawIntelIcon(context, classes[i].Icon, new Point(x, top + (height - iconSize) / 2), iconSize);
            x += SlotWidth(i) + (i < classes.Length - 1 ? classGap : 0);
        }
        _reportMarkerHits.Add((box, id, false));
    }
}
