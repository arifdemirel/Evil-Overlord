// Ported from original action/Fall.java: gravity + resistance, initial
// velocity; ends when the anchor reaches the floor or a wall.
using System.Windows;
using NeuroPet.Core.Image;

namespace NeuroPet.Core.Actions;

public sealed class FallAction : MAction
{
    private double _vx, _vy;
    private bool _landed;
    private readonly double _rate, _gravity;
    public override FrameSet? Frames { get; }
    public FallAction(FrameSet? frames, double initialVx = 0, double initialVy = 0, double rate = 30, double gravity = 1500)
    { Frames = frames; _vx = initialVx; _vy = initialVy; _rate = rate; _gravity = gravity; }

    internal int Generation { get; init; } = -1;
    internal Vector Velocity => new(_vx, _vy);
    internal void Rebound(Vector velocity) => (_vx, _vy) = (velocity.X, velocity.Y);
    public override bool HasNext(double dt) => !_landed;

    public override void Tick(double dt, Mascot mascot, IGround ground)
    {
        Advance(dt);
        _vy += _gravity * dt;
        _vx *= Math.Pow(0.95, dt * _rate);
        _vy *= Math.Pow(0.99, dt * _rate);
        var area = ground.WorkArea;
        double x = Math.Clamp(mascot.Anchor.X + _vx * dt, area.Left, area.Right);
        double y = mascot.Anchor.Y + _vy * dt;
        if (y < area.Top) { y = area.Top; _vy = Math.Abs(_vy) * 0.25; }
        double floor = ground.FloorY(x);
        if (y >= floor && _vy >= 0)
        {
            mascot.Anchor = new Point(x, floor);
            _landed = true;
            return;
        }
        if ((x == area.Left && _vx < 0) || (x == area.Right && _vx > 0))
            _vx *= -0.38;
        mascot.Anchor = new Point(x, Math.Min(y, area.Bottom));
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
