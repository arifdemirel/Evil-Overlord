using System.Windows;

namespace NeuroPet.Core;

/// <summary>Adjacent audience seats outside the singer or duet footprint,
/// spaced like the original stage. Prefer near rows and avoid reserved seats.</summary>
public static class StageSeating
{
    public static Point Destination(Rect area, Point start, double scale, int placement,
        Func<Point, bool> supported, Point? partner = null)
    {
        bool raised = start.Y < area.Bottom - 2;
        bool stay = placement == 2 || placement == 1 && start.Y >= area.Top + area.Height / 2;
        if (raised && stay && area.Contains(start) && supported(start)) return start;
        double desired = start.X;
        if (raised && partner is { } other)
        {
            double dx = desired - other.X;
            double extra = Math.Abs(dx) - 240 * Math.Max(1, scale);
            if (extra > 0) desired -= Math.Sign(dx) * Math.Min(360, extra);
        }
        double x = Performer(area, desired, scale, partner?.X);
        return new Point(Math.Abs(x - start.X) > 14 ? x : start.X, area.Bottom);
    }

    public static double Performer(Rect area, double from, double scale, double? partner = null)
    {
        double margin = Math.Min(area.Width / 2, 120 * Math.Max(.5, scale));
        double low = area.Left + margin, high = area.Right - margin;
        double x = Math.Clamp(from, low, high);
        if (partner is not double other || Math.Abs(x - other) >= 150) return x;
        double distance = 240 * Math.Max(1, scale);
        double direction = x == other ? (other < (low + high) / 2 ? 1 : -1) : Math.Sign(x - other);
        double preferred = other + distance * direction;
        if (preferred < low || preferred > high) preferred = other - distance * direction;
        if (preferred < low || preferred > high) return other - low > high - other ? low : high;
        return preferred;
    }

    public static Point? AudienceSpot(Rect area, IReadOnlyList<double> singers, IEnumerable<double> reserved,
        double listenerX, double scale, double stageY, Func<Point, bool> onGround)
    {
        var seats = reserved.ToArray();
        if (stageY < area.Bottom - 2)
        {
            var raised = Seat(area, singers, seats, listenerX, scale, x => onGround(new Point(x, stageY)));
            if (raised.HasValue) return new Point(raised.Value, stageY);
        }
        var floor = Seat(area, singers, seats, listenerX, scale);
        return floor.HasValue ? new Point(floor.Value, area.Bottom) : null;
    }

    public static double? Seat(Rect area, IReadOnlyList<double> singers, IEnumerable<double> reserved,
        double listenerX, double scale, Func<double, bool>? allowed = null)
    {
        if (singers.Count == 0 || area.IsEmpty) return null;
        scale = Math.Clamp(scale, .5, 3);
        double left = singers.Min(), right = singers.Max();
        // The Java stage uses a whole-pixel row stride, even at fractional scales.
        int step = (int)(128 * scale);
        double margin = 70 * Math.Max(1, scale);
        var occupied = reserved as double[] ?? reserved.ToArray();
        double? best = null;
        double bestCost = double.PositiveInfinity;
        for (int row = 1; row <= 6; row++)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                double x = side < 0 ? left - step * row : right + step * row;
                if (x < area.Left + margin || x > area.Right - margin || allowed?.Invoke(x) == false) continue;
                double cost = Math.Abs(listenerX - x) + 420 * (row - 1);
                if (cost >= bestCost) continue;
                bool free = true;
                foreach (double seat in occupied)
                    if (Math.Abs(seat - x) <= step / 2) { free = false; break; }
                if (!free) continue;
                bestCost = cost;
                best = x;
            }
        }
        return best;
    }
}
