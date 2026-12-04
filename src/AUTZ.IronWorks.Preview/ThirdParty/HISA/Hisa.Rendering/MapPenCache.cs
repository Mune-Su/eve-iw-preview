using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Hisa.Rendering;

internal sealed class MapPenCache
{
    private readonly Dictionary<(long Key, IDashStyle? Dash), Pen> _pens = [];

    public Pen Get(Color color, double width, IDashStyle? dashStyle = null)
    {
        var key = (Pack(color, width), dashStyle);
        if (_pens.TryGetValue(key, out var pen))
        {
            return pen;
        }

        pen = dashStyle is null
            ? new Pen(new ImmutableSolidColorBrush(color), width)
            : new Pen(new ImmutableSolidColorBrush(color), width, dashStyle);
        _pens[key] = pen;
        return pen;
    }

    public void Clear() => _pens.Clear();

    private static long Pack(Color color, double width)
    {
        var widthMilli = Math.Clamp((int)Math.Round(width * 100.0), 0, 100_000);
        return ((long)color.ToUInt32() << 20) | (uint)widthMilli;
    }
}
