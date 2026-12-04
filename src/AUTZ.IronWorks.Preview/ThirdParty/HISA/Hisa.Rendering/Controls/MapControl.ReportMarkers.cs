using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Hisa.Rendering.Controls;

public sealed partial class MapControl
{
    private readonly List<(Rect Bounds, long System, bool IsKillmail)> _reportMarkerHits = new();
    private static readonly IBrush IntelBracketRed = new SolidColorBrush(Color.Parse("#FF5B63"));
    private static readonly IBrush KillmailBlue = new SolidColorBrush(Color.Parse("#85C8FF"));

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
            bool hasNpc = hasKills && kills!.Any(k => k.IsNpcLoss);
            bool hasPlayer = hasKills && kills!.Any(k => !k.IsNpcLoss);
            if (!hasIntel && !hasKills) continue;
            // Strong, screen-space halos remain visible at low map zoom.
            void Ring(double radius, Color color)
            {
                context.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(45, color.R, color.G, color.B)), 16), point, radius, radius);
                context.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(95, color.R, color.G, color.B)), 10), point, radius, radius);
                context.DrawEllipse(null, new Pen(new SolidColorBrush(color), 4.5), point, radius, radius);
            }
            // Intel sightings are red. Killmail colours are event-type indicators;
            // alliance-relative loss/kill classification requires alliance membership data.
            if (hasIntel) Ring(17, Color.Parse("#FF344D"));
            if (hasPlayer) Ring(hasIntel ? 29 : 19, Color.Parse("#368CFF"));
            if (hasNpc) Ring(hasIntel || hasPlayer ? 40 : 19, Color.Parse("#FFFFFF"));
            _reportMarkerHits.Add((new Rect(point.X - 45, point.Y - 45, 90, 90), id, hasKills));

            var icons = hasIntel
                ? intel!.SelectMany(r => r.Ships).Select(ship => ship.ShipIconKey)
                    .Where(key => key.StartsWith("bracket:", StringComparison.Ordinal))
                    .Distinct(StringComparer.OrdinalIgnoreCase).Take(5).ToArray()
                : Array.Empty<string>();
            if (icons.Length > 0)
            {
                double left = point.X + 48;
                double top = point.Y - 10;
                var box = new Rect(left - 3, top - 3, icons.Length * 18 + 6, 22);
                context.FillRectangle(new SolidColorBrush(Color.FromArgb(220, 12, 18, 28)), box);
                context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#36506A")), 1), box);
                for (int i = 0; i < icons.Length; i++)
                {
                    var bitmap = LoadBracket(icons[i]);
                    if (bitmap is null) continue;
                    var dest = new Rect(left + i * 18, top, 16, 16);
                    context.DrawImage(bitmap, new Rect(bitmap.Size), dest);
                }
                _reportMarkerHits.Add((box, id, false));
            }
        }
    }
}

