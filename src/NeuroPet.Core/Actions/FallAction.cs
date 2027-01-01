// Pointer velocities are in pixels per second. The pack uses pixels per tick.
using System.Windows;
using NeuroPet.Core.Image;

namespace NeuroPet.Core.Actions;

public sealed class FallAction : MAction
{
    private readonly FlightMotion _flight;
    private readonly double _rate;
    public override FrameSet? Frames { get; }
    public FallAction(FrameSet? frames, double initialVx = 0, double initialVy = 0, double rate = 25, double? gravity = null)
    {
        if (!double.IsFinite(rate) || rate <= 0) throw new ArgumentOutOfRangeException(nameof(rate));
        Frames = frames;
        _rate = rate;
        var physics = frames?.Flight ?? new FrameSet.Physics(2, .05, .1);
        if (gravity.HasValue) physics = physics with { Gravity = gravity.Value / (rate * rate) };
        _flight = new(physics, initialVx / rate, initialVy / rate);
    }

    internal int Generation { get; init; } = -1;
    internal Vector Velocity => _flight.Velocity * _rate;
    internal void Rebound(Vector velocity) => _flight.Rebound(velocity / _rate);
    public override bool HasNext(double dt) => !_flight.Landed && Time < 60;

    public override void Tick(double dt, Mascot mascot, IGround ground)
    {
        double elapsed = dt * mascot.Speed;
        _flight.Move(elapsed * _rate, mascot.MotionScale, mascot, ground, Time == 0);
        Advance(elapsed);
    }
}

public sealed class JumpAction : MAction
{
    private readonly Point _target;
    private readonly double _duration;
    private readonly Point _start;
    internal bool Vertical { get; init; }
    public override FrameSet? Frames { get; }
    public JumpAction(FrameSet? frames, Point start, Point target, double duration = 0.7)
    { Frames = frames; _start = start; _target = target; _duration = duration; }
    public override bool HasNext(double dt) => Time < _duration;
    public override void Tick(double dt, Mascot mascot, IGround ground)
    {
        Advance(dt);
        double t = Math.Min(1, Time / _duration);
        if (Vertical)
        {
            mascot.Anchor = new Point(_start.X, Math.Max(ground.WorkArea.Top, _start.Y + (_target.Y - _start.Y) * t));
            return;
        }
        mascot.LookRight = _target.X >= _start.X;
        mascot.Anchor = t >= 1 ? _target : new Point(
            _start.X + (_target.X - _start.X) * t,
            _start.Y + (_target.Y - _start.Y) * t - Math.Sin(t * Math.PI) * 120);

    }
}
