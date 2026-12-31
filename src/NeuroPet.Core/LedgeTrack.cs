using System.Windows;

namespace NeuroPet.Core;

// Keep only coarse color averages along the edge. No screenshot or title survives a sample.
public sealed class LedgeTrack
{
    public Rect Bounds { get; }
    private readonly int[] _bands;
    private readonly int _misses;
    private LedgeTrack(Rect bounds, int[] bands, int misses = 0)
    {
        Bounds = bounds;
        _bands = bands;
        _misses = misses;
    }

    public static LedgeTrack Describe(Rect edge, int[] pixels, int width, IReadOnlyList<Rect> covered)
    {
        int[] bands = new int[16];
        for (int band = 0; band < 16; band++)
        {
            int start = (int)(edge.Left + edge.Width * (band % 8) / 8);
            int end = (int)(edge.Left + edge.Width * (band % 8 + 1) / 8);
            int y = (int)edge.Y + (band < 8 ? -2 : 1);
            int r = 0, g = 0, b = 0, n = 0;
            for (int x = start; x < end; x += 3)
            {
                bool hidden = false;
                for (int i = 0; i < covered.Count; i++)
                    if (covered[i].Contains(x, y)) { hidden = true; break; }
                if (hidden) continue;
                int pixel = pixels[y * width + x];
                r += pixel >> 16 & 255;
                g += pixel >> 8 & 255;
                b += pixel & 255;
                n++;
            }
            bands[band] = n == 0 ? -1 : r / n << 16 | g / n << 8 | b / n;
        }
        return new(edge, bands);
    }

    private double Similarity(LedgeTrack other)
    {
        int seen = 0, same = 0;
        for (int i = 0; i < _bands.Length; i++)
        {
            int a = _bands[i], b = other._bands[i];
            if (a < 0 || b < 0) continue;
            seen++;
            if (Math.Abs((a >> 16) - (b >> 16)) <= 14 && Math.Abs((a >> 8 & 255) - (b >> 8 & 255)) <= 14 &&
                Math.Abs((a & 255) - (b & 255)) <= 14) same++;
        }
        return seen < 4 ? 0 : (double)same / seen;
    }

    public static LedgeTrack[] Advance(IReadOnlyList<LedgeTrack> previous, IReadOnlyList<LedgeTrack> stable,
        IReadOnlyList<LedgeTrack> found, IReadOnlyList<Point> feet, out Dictionary<Rect, Rect> movement)
    {
        var next = new List<LedgeTrack>(14);
        movement = new();
        bool Occupied(Rect r) => feet.Any(p => Math.Abs(p.Y - r.Top) <= 3 && p.X >= r.Left && p.X <= r.Right);
        static bool Near(Rect a, Rect b) => Math.Abs(a.Left - b.Left) <= 12 && Math.Abs(a.Right - b.Right) <= 12;
        bool Taken(Rect r) => next.Any(e => Math.Abs(e.Bounds.Top - r.Top) <= 14 &&
            Math.Min(e.Bounds.Right, r.Right) - Math.Max(e.Bounds.Left, r.Left) > 20);

        foreach (var item in stable.OrderByDescending(s => Occupied(s.Bounds)))
        {
            var old = item.Bounds;
            bool sat = Occupied(old);
            var match = found.Where(e => Near(e.Bounds, old) && !Taken(e.Bounds))
                .Select(e => (Edge: e, Distance: Math.Abs(e.Bounds.Y - old.Y), Score: item.Similarity(e)))
                .Where(c => c.Distance <= 3 || sat && c.Distance <= 700 && c.Score > .86)
                .OrderByDescending(c => c.Score).ThenBy(c => c.Distance).FirstOrDefault().Edge;
            if (match != null)
            {
                movement[old] = match.Bounds;
                next.Add(match);
            }
            else if (sat && item._misses < 2 && !Taken(old))
                next.Add(new(old, item._bands, item._misses + 1));
        }
        foreach (var item in found)
        {
            if (next.Count >= 14) break;
            if (!Taken(item.Bounds) && previous.Any(p => Near(p.Bounds, item.Bounds) &&
                Math.Abs(p.Bounds.Top - item.Bounds.Top) <= 3)) next.Add(item);
        }
        return next.ToArray();
    }
}
