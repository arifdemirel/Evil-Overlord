using System.Windows;

namespace NeuroPet.Core;

/// <summary>Assign each loose snack to at most one available pet and avoid
/// changing an active claim merely because two distances are nearly equal.</summary>
public static class SnackPursuit
{
    public const double FlightGravity = 1320;
    public const double WallBounce = .55;
    public readonly record struct Candidate(int Pet, int Snack, double Distance,
        bool Owner = false, bool Previous = false, bool Turtle = false);

    public static IReadOnlyList<Candidate> Assign(IEnumerable<Candidate> candidates)
    {
        var pets = new HashSet<int>();
        var snacks = new HashSet<int>();
        var chosen = new List<Candidate>();
        foreach (var candidate in candidates.OrderByDescending(c => c.Owner)
            .ThenBy(c => c.Distance + (c.Turtle ? 500 : 0) - (c.Previous ? 45 : 0))
            .ThenBy(c => c.Pet).ThenBy(c => c.Snack))
        {
            if (pets.Contains(candidate.Pet) || snacks.Contains(candidate.Snack)) continue;
            pets.Add(candidate.Pet);
            snacks.Add(candidate.Snack);
            chosen.Add(candidate);
        }
        return chosen;
    }

    // Intercept a flick on its descending leg. Ignore unrelated pets well
    // outside the original trajectory and leave wall bounces to free flight.
    public static (Vector Velocity, double Miss)? Aim(Point from, Vector flick, Point hands, Rect area, double scale)
    {
        if (flick.Length < Math.Max(350, 200 * scale) || !area.Contains(hands)) return null;
        double up = flick.Y, dx = hands.X - from.X;
        if (from.Y > hands.Y - 30 * scale)
            up = Math.Min(up, -Math.Sqrt(2 * FlightGravity * (from.Y - hands.Y + 40 * scale)));
        if (up < 0 && from.Y - up * up / (2 * FlightGravity) < area.Top + 12 * scale) return null;
        double disc = up * up + 2 * FlightGravity * (hands.Y - from.Y);
        if (disc <= 0) return null;
        double seconds = (Math.Sqrt(disc) - up) / FlightGravity;
        if (seconds < .06 || seconds > 4) return null;
        double travel = flick.X * seconds, miss = Math.Abs(travel - dx);
        if (Math.Abs(dx) > 60 * scale && (dx * travel <= 0 || dx / travel is < .12 or > 2.6) && miss > 170 * scale)
            return null;
        return (new Vector(dx / seconds, up), miss);
    }

    public static Vector Pass(Point from, Point to, double ceiling)
    {
        double seconds = Math.Clamp(Math.Abs(to.X - from.X) / 760, .38, 1.2);
        double headroom = Math.Max(0, Math.Min(from.Y, to.Y) - ceiling);
        seconds = Math.Min(seconds, Math.Max(.12, Math.Sqrt(8 * headroom / FlightGravity)));
        return new Vector((to.X - from.X) / seconds, (to.Y - from.Y) / seconds - FlightGravity * seconds / 2);
    }

    /// <summary>Predict first contact with the work-area floor with the same
    /// gravity and side-wall reflections used by the visible cookie.</summary>
    public static double LandingX(Rect area, Point center, Vector velocity, double radius)
    {
        double left = area.Left + radius, right = area.Right - radius;
        double top = area.Top + radius, floor = area.Bottom - radius;
        if (left >= right || top >= floor) return area.Left + area.Width / 2;
        for (int i = 0; i < 120 * 8; i++)
        {
            const double dt = 1d / 120;
            velocity.Y += FlightGravity * dt;
            var next = center + velocity * dt;
            if (next.X < left || next.X > right) velocity.X *= -WallBounce;
            if (next.Y < top) velocity.Y = Math.Abs(velocity.Y) * .35;
            center = new Point(Math.Clamp(next.X, left, right), Math.Clamp(next.Y, top, floor));
            if (next.Y >= floor && velocity.Y >= 0) break;
        }
        return center.X;
    }
}