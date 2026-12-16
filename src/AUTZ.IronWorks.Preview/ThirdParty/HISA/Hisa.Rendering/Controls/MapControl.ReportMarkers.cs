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
        foreach (var id in systems)
        {
            if (!_nodeIndexById.TryGetValue(id, out int index) || index >= _screenPositions.Length) continue;
            var point = _screenPositions[index];
            if (!viewport.Contains(point)) continue;
            var intel = IntelRecentReportsByNodeId?.GetValueOrDefault(id);
            var kills = ZkillRecentReportsByNodeId?.GetValueOrDefault(id);
            bool hasIntel = intel is { Count: > 0 };
            bool hasKills = kills is { Count: > 0 };
            var now = ReportOverlayUtcNow();
            // Ring meaning: red = hostile (a fresh intel report, a neut kill or an NPC kill), blue = a kill struck
            // by someone blue to you (nested outside the red), white = intel past its first five minutes (the ring
            // the "clr" used to leave now ages out white instead, and a "clr" removes the reports outright).
            bool hostileIntel = hasIntel && intel!.Any(r => !r.IsClear);
            bool clearedOnly = hasIntel && !hostileIntel;
            bool freshIntel = hostileIntel && intel!.Any(r => !r.IsClear && now - r.TimestampUtc < IntelFreshAge);
            bool agedIntel = hostileIntel && !freshIntel;
            bool blueKill = hasKills && kills!.Any(k => k.IsBlueKill);
            bool redKill = hasKills && kills!.Any(k => !k.IsBlueKill);      // neut and NPC losses alike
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
            double outerRadius;
            if (danger && blueKill) { Ring(17, Color.Parse("#FF344D")); Ring(29, Color.Parse("#368CFF")); outerRadius = 29; }
            else if (danger) { Ring(19, Color.Parse("#FF344D")); outerRadius = 19; }
            else if (blueKill) { Ring(19, Color.Parse("#368CFF")); outerRadius = 19; }
            else { Ring(19, Color.Parse("#FFFFFF")); outerRadius = 19; }     // cleared, or intel past its first five minutes
            _reportMarkerHits.Add((new Rect(point.X - 45, point.Y - 45, 90, 90), id, hasKills));
            // No ship/NV badge on a white, ageing ring: the badge would read as "still hot". The age on the
            // hover card explains the ring instead.
            if (hasIntel && !agedIntel) _markerChips.Add((point, intel!, outerRadius, id));
        }

        // Chips go on top of every ring, including a neighbouring system's.
        foreach (var chip in _markerChips) DrawShipChip(context, viewport, chip);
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
