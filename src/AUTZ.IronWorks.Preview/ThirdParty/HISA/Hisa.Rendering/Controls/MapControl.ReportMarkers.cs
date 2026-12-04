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
            var x = point.X + 8;
            void Draw(Bitmap? icon, IBrush tint, bool isKillmail = false)
            {
                var rect = new Rect(x, point.Y - 19, 16, 16);
                x += 17;
                if (icon is null) context.DrawEllipse(tint, null, rect.Center, 3, 3);
                else
                {
                    using var mask = context.PushOpacityMask(new ImageBrush(icon) { Stretch = Stretch.Fill }, rect);
                    context.FillRectangle(tint, rect);
                }
                _reportMarkerHits.Add((rect, id, isKillmail));
            }
            if (intel is { Count: > 0 })
            {
                var icons = intel.SelectMany(r => r.Ships).Select(s => s.ShipIconKey)
                    .Where(k => k.StartsWith("bracket:", StringComparison.Ordinal)).Distinct().Take(5).ToArray();
                if (icons.Length == 0) Draw(QuestionMarkIcon.Value, IntelBracketRed);
                else foreach (var key in icons) Draw(LoadBracket(key) ?? QuestionMarkIcon.Value, IntelBracketRed);
            }
            if (kills is { Count: > 0 }) Draw(KillmailIcon.Value, KillmailBlue, isKillmail: true);
        }
    }
}
