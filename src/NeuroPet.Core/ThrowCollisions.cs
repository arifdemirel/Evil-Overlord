using System.Windows;

namespace NeuroPet.Core;

// Keep opaque contact IDs so the cooldown queue cannot retain closed windows.
public sealed class ThrowCollisions
{
    private readonly Queue<(object Source, object Target, long Time)> _hits = new();

    public static Rect Hitbox(Point feet, double width, double height)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0) return Rect.Empty;
        // Java derives a whole-pixel body from the rendered sprite rectangle.
        int w = (int)Math.Round(width), h = (int)Math.Round(height);
        return new Rect(Math.Round(feet.X) - w / 2 + (int)(w * .30), Math.Round(feet.Y) - h + (int)(h * .25),
            Math.Max(1, (int)(w * .40)), Math.Max(1, (int)(h * .70)));
    }

    // Java expresses velocities per 40 ms step. FallAction uses pixels per second.
    public bool TryHit(Mascot from, Rect source, Mascot to, Rect target, long now)
    {
        if (from == to || from.WorkArea != to.WorkArea || from.ThrowFlight is not { Generation: 0 or 1 } flight ||
            !to.CanReceiveKnock) return false;
        // Rectangle.intersects requires positive area. WPF accepts shared edges.
        var overlap = Rect.Intersect(source, target);
        if (overlap.IsEmpty || overlap.Width <= 0 || overlap.Height <= 0) return false;
        Vector velocity = flight.Velocity / 25;
        double speed = velocity.Length;
        if (!double.IsFinite(speed) || speed < 7) return false;
        while (_hits.TryPeek(out var first) && now - first.Time >= 1200) _hits.Dequeue();
        int recent = 0;
        foreach (var hit in _hits)
        {
            long age = now - hit.Time;
            if (age <= 1000 && ++recent >= 8) return false;
            if (hit.Source == to.ContactId || hit.Target == to.ContactId)
            {
                if (age < 700 || hit.Source == from.ContactId || hit.Target == from.ContactId) return false;
            }
        }
        double direction = Math.Sign(velocity.X);
        if (direction == 0) direction = Math.Sign(to.Anchor.X - from.Anchor.X);
        if (direction == 0) direction = Random.Shared.Next(2) == 0 ? -1 : 1;
        var knock = new Vector(Math.Clamp(velocity.X * .85 + direction * 4, -45, 45),
            Math.Clamp(Math.Min(velocity.Y, 0) * .5 - 6 - speed * .25, -28, -6));
        to.Knock(knock * 25, flight.Generation + 1);
        flight.Rebound(new Vector(-velocity.X * .3, Math.Min(velocity.Y * .5, 0) - 3) * 25);
        _hits.Enqueue((from.ContactId, to.ContactId, now));
        return true;
    }
}
