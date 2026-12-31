
// Ported from original_neuro_pet_repo/source/src/com/group_finity/mascot/environment/MonitorGeometry.java
// Pure geometry: union of monitors, work area, containment, clamping.
using System.Windows;

namespace NeuroPet.Core.Geometry;

public static class MonitorGeometry
{
    public static Rect Bounds(IReadOnlyList<Rect> monitors)
    {
        Rect result = default; bool any = false;
        foreach (var r in monitors)
        {
            if (r.Width <= 0 || r.Height <= 0) continue;
            result = any ? Rect.Union(result, r) : r; any = true;
        }
        return any ? result : new Rect();
    }

    public static Rect WorkArea(Rect screen, Thickness insets)
    {
        double l = Math.Max(0, insets.Left), r = Math.Max(0, insets.Right);
        double t = Math.Max(0, insets.Top), b = Math.Max(0, insets.Bottom);
        if (l + r >= screen.Width || t + b >= screen.Height) return screen;
        return new Rect(screen.X + l, screen.Y + t, screen.Width - l - r, screen.Height - t - b);
    }

    public static bool Contains(Rect r, Point p) =>
        r.Width > 0 && r.Height > 0 && p.X >= r.X && p.X <= r.X + r.Width && p.Y >= r.Y && p.Y <= r.Y + r.Height;

    public static bool ContainsAny(IReadOnlyList<Rect> monitors, Point p) => monitors.Any(m => Contains(m, p));

    public static Point Clamp(Rect r, Point p) => new(
        Math.Max(r.X, Math.Min(r.X + r.Width, p.X)),
        Math.Max(r.Y, Math.Min(r.Y + r.Height, p.Y)));
}
