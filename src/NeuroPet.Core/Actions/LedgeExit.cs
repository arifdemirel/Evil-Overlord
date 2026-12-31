using System.Windows;

namespace NeuroPet.Core.Actions;

// Errand.jump minimizes the walk to the edge plus the return trip on the
// lower surface. Avoid launching into the side of the monitor.
internal readonly record struct LedgeExit(int Direction, double X, double Vx, double Vy)
{
    internal static LedgeExit? Plan(Rect area, Rect ledge, double x, double destination, Random random)
    {
        if (ledge.Width < 10 || ledge.Top <= area.Top + 8) return null;
        bool left = ledge.Left > area.Left + 5;
        bool right = ledge.Right < area.Right - 5;
        if (!left && !right) return null;
        double viaLeft = Math.Abs(x - ledge.Left) + Math.Abs(destination - ledge.Left);
        double viaRight = Math.Abs(x - ledge.Right) + Math.Abs(destination - ledge.Right);
        int direction = left && (!right || viaLeft <= viaRight) ? -1 : 1;
        double inset = Math.Min(ledge.Width / 2, 20 + random.NextDouble() * 20);
        return new(direction, direction < 0 ? ledge.Left + inset : ledge.Right - inset,
            direction * (5 + random.NextDouble() * 2), -(20 + random.NextDouble() * 5));
    }
}
