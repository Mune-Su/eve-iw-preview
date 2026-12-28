using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Hisa.Core.Models;

namespace Hisa.Rendering.Controls;

public sealed partial class MapControl
{
    private readonly List<(Rect Bounds, long System, bool IsKillmail)> _reportMarkerHits = new();
    private readonly HashSet<long> _markerSystemsSeen = new();
    /// <summary>Intel and kill rings expire five minutes after the sighting or kill. An explicit clear uses the remaining time.</summary>
    private static readonly TimeSpan IntelFreshAge = TimeSpan.FromMinutes(5);

    private static Bitmap? LoadBracket(string key) =>
        ShipClassIconCache.GetOrAdd(key, static k => LoadIcon($"Brackets/{k[8..]}.png"));

    /// <summary>Quantizes a breathing alpha so the shared pen cache holds a small fixed set of pens
    /// instead of growing by one entry per frame.</summary>
    private static byte QuantizeMarkerAlpha(byte alpha) =>
        (byte)Math.Min(255, (alpha + 2) & ~3);

    private (long System, bool IsKillmail)? HitTestReportMarker(Point point)
    {
        for (int i = _reportMarkerHits.Count - 1; i >= 0; i--)
            if (_reportMarkerHits[i].Bounds.Contains(point))
                return (_reportMarkerHits[i].System, _reportMarkerHits[i].IsKillmail);
        return null;
    }

    private void DrawReportMarkers(DrawingContext context)
    {
        var intelDictionary = IntelRecentReportsByNodeId;
        var killDictionary = ZkillRecentReportsByNodeId;
        if ((intelDictionary is null || intelDictionary.Count == 0) &&
            (killDictionary is null || killDictionary.Count == 0))
        {
            return;
        }

        var viewport = new Rect(Bounds.Size);
        var now = ReportOverlayUtcNow();
        double breath = EnableIntelRingAnimations ? 0.5 + 0.5 * Math.Sin(_linkAnimationPhase * Math.PI * 2) : 0.5;
        _markerSystemsSeen.Clear();
        if (intelDictionary is not null)
        {
            foreach (var id in intelDictionary.Keys)
            {
                if (_markerSystemsSeen.Add(id)) DrawMarker(id);
            }
        }
        if (killDictionary is not null)
        {
            foreach (var id in killDictionary.Keys)
            {
                if (_markerSystemsSeen.Add(id)) DrawMarker(id);
            }
        }

        return;

        void DrawMarker(long id)
        {
            if (!_nodeIndexById.TryGetValue(id, out int index) || index >= _screenPositions.Length) return;
            var point = _screenPositions[index];
            if (!viewport.Contains(point)) return;
            var rawIntel = intelDictionary?.GetValueOrDefault(id);
            var intel = rawIntel?.Where(report => now - report.TimestampUtc < IntelFreshAge &&
                (!report.IsClear || !report.ReportId.StartsWith("intel:clear:", StringComparison.Ordinal))).ToArray();
            var systemKills = killDictionary?.GetValueOrDefault(id);
            var kills = systemKills is { Count: > 0 } && now - systemKills[0].TimestampUtc < IntelFreshAge ? systemKills.ToArray() : null;
            bool hasIntel = intel is { Length: > 0 };
            bool hostileIntel = false;
            bool freshIntel = false;
            if (hasIntel)
            {
                foreach (var report in intel!)
                {
                    if (report.IsClear) continue;
                    hostileIntel = true;
                    if (now - report.TimestampUtc < IntelFreshAge) freshIntel = true;
                }
            }
            bool clearedOnly = hasIntel && !hostileIntel;
            bool agedIntel = hostileIntel && !freshIntel;
            bool hasKills = kills is { Length: > 0 };
            // One tight band around the dot: red for intel and for kills struck against you (neut
            // and NPC alike), a blue section for kills struck by your own side, grey when cleared.
            double outerRadius;
            if (!DrawSectionedRing(context, point, id, intel, kills, hostileIntel, clearedOnly, agedIntel, breath, out outerRadius)) return;
            double hit = outerRadius + 12;
            _reportMarkerHits.Add((new Rect(point.X - hit, point.Y - hit, hit * 2, hit * 2), id, hasKills));
        }
    }

    /// <summary>One tight band against the system dot - red for intel and for kills struck against you
    /// (neut and NPC alike), a blue section for kills struck by your own side, split like a pie by weight
    /// and turning slowly with the shared animation phase. The band widens with the number of ships and
    /// kills reported (three to ten pixels). A cleared system draws a grey band instead, which is the only
    /// grey: ageing intel dims its red but never turns grey. Returns false when there is nothing to draw.</summary>
    private bool DrawSectionedRing(DrawingContext context, Point point, long id,
        IReadOnlyList<IntelMapHoverReport>? intel, IReadOnlyList<IntelMapHoverKillmail>? kills,
        bool hostileIntel, bool clearedOnly, bool agedIntel, double breath, out double outerRadius)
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
        // The inner edge stays pinned to the dot: the pulse swells the band outward (±6%) instead of
        // scaling the whole ring, which would let the inner edge wobble in and out of the dot's rim.
        double swell = thickness * (0.94 + 0.12 * breath);
        double radius = inner + swell / 2;
        if (grey)
        {
            Band(radius, swell, 0xFF, 0xFF, 0xFF, 1.0, 0, Math.PI * 2);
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

        // Three-layer glow scaled to the band: a wide soft bloom, a mid halo, then the crisp band,
        // all breathing together (soft 22-67, mid 47-95, core 160-255 alpha). The bloom reaches six
        // pixels inboard of the band's inner edge - a low-alpha wash over the dot's rim. A full sweep
        // is one ellipse; the blue pie section is a polyline arc (butt caps cut it radially).
        void Band(double r, double width, byte cr, byte cg, byte cb, double dim, double start, double sweep)
        {
            Layer(width + 12, (byte)((22 + 45 * breath) * dim));
            Layer(width + 6, (byte)((47 + 48 * breath) * dim));
            Layer(width, (byte)((160 + 95 * breath) * dim));

            void Layer(double w, byte alpha)
            {
                if (alpha == 0) return;
                var pen = _penCache.Get(Color.FromArgb(QuantizeMarkerAlpha(alpha), cr, cg, cb), w);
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

}
