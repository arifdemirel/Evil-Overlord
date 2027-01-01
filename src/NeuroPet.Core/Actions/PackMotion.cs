using System.Windows;
using NeuroPet.Core.Image;

namespace NeuroPet.Core.Actions;

// These launch poses move the feet as well as changing the picture.
// Sample the cumulative path so crossing a pose boundary cannot lose a kick.
internal sealed class LaunchPose(FrameSet? frames, bool right, double scale) : MAction
{
    public override FrameSet? Frames => frames;
    public override bool HasNext(double dt) => frames != null && Time < frames.Seconds - 1e-8;

    public override void Tick(double dt, Mascot mascot, IGround ground)
    {
        if (frames == null) return;
        var before = frames.OffsetAt(Time);
        Advance(dt * mascot.Speed);
        var delta = (frames.OffsetAt(Time) - before) * scale;
        var area = ground.WorkArea;
        mascot.Anchor = new Point(Math.Clamp(mascot.Anchor.X + (right ? -delta.X : delta.X), area.Left, area.Right),
            Math.Clamp(mascot.Anchor.Y + delta.Y, area.Top, area.Bottom));
    }
}

// Errand.BREATH starts once the bounce has finished. Both phases use
// the pack clock, so a slower pet gets to finish the whole pose.
internal sealed class LandingRecovery(FrameSet? bounce, FrameSet? stand) : MAction
{
    private double BounceSeconds => bounce?.Seconds ?? 0;
    internal bool Standing => Time + 1e-8 >= BounceSeconds;
    internal double PoseTime => Standing ? Math.Max(0, Time - BounceSeconds) : Time;
    public override FrameSet? Frames => Standing ? stand : bounce;
    public override bool HasNext(double dt) => Time + 1e-8 < BounceSeconds + 8d / 25;
    public override void Tick(double dt, Mascot pet, IGround ground) => Advance(dt * pet.Speed);
}

// Pack velocities are displacements per 40 ms step. Keep the discrete
// acceleration and drag independent of how often WPF asks for a picture.
internal sealed class PackFall(FrameSet? frames, double vx, double vy, double scale = 1) : MAction
{
    private readonly FlightMotion _flight = new(frames?.Flight ?? new(2, .05, .1), vx, vy);
    public override FrameSet? Frames => frames;
    public override bool HasNext(double dt) => !_flight.Landed && Time < 60;

    public override void Tick(double dt, Mascot pet, IGround ground)
    {
        double elapsed = dt * pet.Speed;
        _flight.Move(elapsed * 25, scale, pet, ground, Time == 0);
        Advance(elapsed);
    }
}

// Fall.java carries the fractional parts of both velocities between 40 ms
// ticks. Interpolate the integer displacement, never reapply gravity per render.
internal sealed class FlightMotion(FrameSet.Physics physics, double vx, double vy)
{
    private double _remaining, _modX, _modY, _dx, _dy;
    public bool Landed { get; private set; }
    public Vector Velocity => new(vx, vy);
    public void Rebound(Vector velocity)
    {
        vx = velocity.X;
        vy = velocity.Y;
        _remaining = 0;
    }

    private static double Displacement(double velocity, ref double carry)
    {
        carry += velocity % 1;
        double move = Math.Truncate(velocity) + Math.Truncate(carry);
        carry %= 1;
        return move;
    }

    internal void Move(double ticks, double scale, Mascot pet, IGround ground, bool first)
    {
        if (!double.IsFinite(scale) || scale <= 0) scale = 1;
        if (!double.IsFinite(ticks) || ticks < 0) return;
        var area = ground.WorkArea;
        if (first && vy >= 0 && ground.IsOnGround(pet.Anchor))
        {
            Landed = true;
            return;
        }
        while (ticks > 1e-8 && !Landed)
        {
            if (_remaining < 1e-8)
            {
                vx = (vx / scale - vx * physics.DragX / scale) * scale;
                vy = (vy / scale - vy * physics.DragY / scale + physics.Gravity) * scale;
                _dx = Displacement(vx, ref _modX);
                _dy = Displacement(vy, ref _modY);
                _remaining = 1;
                if (vx != 0) pet.LookRight = vx > 0;
            }
            double step = Math.Min(_remaining, ticks);
            ticks -= step;
            _remaining -= step;
            var start = pet.Anchor;
            double x = start.X + _dx * step;
            double y = start.Y + _dy * step;
            if (x < area.Left || x > area.Right)
            {
                x = Math.Clamp(x, area.Left, area.Right);
                vx = _dx = _modX = 0;
            }
            if (y < area.Top)
            {
                y = area.Top;
                vy = _dy = _modY = 0;
            }
            // A falling pet can cross a short ledge between render frames.
            if (vy >= 0 && y >= start.Y)
            {
                int slices = Math.Max(1, (int)Math.Ceiling(Math.Abs(x - start.X) / 3));
                for (int i = 1; i <= slices; i++)
                {
                    double at = start.X + (x - start.X) * i / slices;
                    double floor = ground.FloorY(at);
                    if (start.Y + (y - start.Y) * i / slices < floor) continue;
                    pet.Anchor = new Point(at, floor);
                    Landed = true;
                    return;
                }
            }
            pet.Anchor = new Point(x, Math.Min(y, area.Bottom));
        }
    }
}
