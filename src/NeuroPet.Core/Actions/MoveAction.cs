// Ported from original action/Move.java + BorderedAction.java: moves the
// anchor toward a target on the floor/wall; leaving the border = LostGround.
using System.Windows;
using NeuroPet.Core.Image;

namespace NeuroPet.Core.Actions;

public sealed class MoveAction : MAction
{
    private double _targetX;
    private readonly double _speed;
    public bool LostGround { get; private set; }
    public override FrameSet? Frames { get; }

    public MoveAction(FrameSet? frames, double targetX, double speed = 70)
    { Frames = frames; _targetX = targetX; _speed = speed; }

    private bool _arrived;
    internal void Retarget(double x)
    {
        _targetX = x;
        _arrived = false;
    }
    internal void Shift(double dx) => _targetX += dx;
    public bool SitAfter { get; init; }
    public bool FaceCursorAfter { get; init; }
    internal bool UsePoseSpeed { get; init; }
    internal double MotionTime { get; private set; }
    internal double PoseTime => Math.Max(0, Math.Ceiling(MotionTime * 25 - 1e-8) - 1) / 25;

    public override bool HasNext(double dt) => !_arrived && !LostGround;

    public override void Tick(double dt, Mascot mascot, IGround ground)
    {
        Advance(dt);
        if (!ground.IsOnGround(mascot.Anchor)) { LostGround = true; return; }
        double dir = Math.Sign(_targetX - mascot.Anchor.X);
        if (dir != 0) mascot.LookRight = dir > 0;
        double elapsed = dt * mascot.Speed;
        double travel = UsePoseSpeed && Frames != null
            ? Frames.Travel(MotionTime + elapsed, _speed) - Frames.Travel(MotionTime, _speed)
            : _speed * elapsed;
        MotionTime += elapsed;
        double nextX = mascot.Anchor.X + dir * Math.Min(Math.Abs(_targetX - mascot.Anchor.X), travel);
        // A fractional approach can finish just shy of an exact group slot.
        if (Math.Abs(nextX - _targetX) < .01) nextX = _targetX;
        // Stepping past a screen edge = LostGround (original BorderedAction).
        if (nextX < ground.WorkArea.X || nextX > ground.WorkArea.X + ground.WorkArea.Width)
        { LostGround = true; return; }
        mascot.Anchor = new Point(nextX, mascot.Anchor.Y);
        if (!ground.IsOnGround(mascot.Anchor)) LostGround = true;
        _arrived = nextX == _targetX;
    }
}

public class StayAction : MAction
{
    private readonly double _duration;
    public override FrameSet? Frames { get; }
    public StayAction(FrameSet? frames, double duration = 3) { Frames = frames; _duration = duration; }
    public override bool HasNext(double dt) => Time < _duration;
    public override void Tick(double dt, Mascot mascot, IGround ground) => Advance(dt);
}

public sealed class DraggedAction : MAction
{
    public override FrameSet? Frames { get; }
    public DraggedAction(FrameSet? frames) { Frames = frames; }
    public override bool HasNext(double dt) => true;
    public override void Tick(double dt, Mascot mascot, IGround ground) => Advance(dt);
}
