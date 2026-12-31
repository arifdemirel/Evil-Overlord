using System.Windows;
using NeuroPet.Core.Image;

namespace NeuroPet.Core.Actions;

// ChaseMouse has two short approaches, then a live cursor target with a
// fixed offset. Looking at the pointer is a separate, interruptible action.
internal sealed class CursorChaseAction : MAction
{
    private readonly IReadOnlyDictionary<string, FrameSet?> _frames;
    private readonly Random _random;
    private MAction _step = null!;
    private readonly int _index, _count;
    private readonly double _spacing;
    private int _leg, _falls;
    private LedgeExit? _exit;
    private double? _launchY;
    private double _gap;
    internal string Phase { get; private set; } = "";
    internal double PhaseTime { get; private set; }
    internal bool AtEdge => Phase == "edge";
    public override FrameSet? Frames => _step.Frames;
    public override bool HasNext(double dt) => Phase != "done" && Time < 60 && _falls <= 6;

    internal CursorChaseAction(Mascot pet, IReadOnlyDictionary<string, FrameSet?> frames, Random random,
        int index = 0, int count = 0, double spacing = 110)
    {
        _frames = frames;
        _random = random;
        _index = index;
        _count = count;
        _spacing = spacing;
        ResetExit(pet);
    }

    // Plan from the current support after every landing. Don't repeat a
    // jump if the ceiling or an overlapping window put us back on top.
    internal void ResetExit(Mascot pet)
    {
        _exit = null;
        bool blocked = _launchY.HasValue && Math.Abs(_launchY.Value - pet.Anchor.Y) <= 2;
        _launchY = null;
        if (!pet.IsOnGround(pet.Anchor)) Fall(0, 0);
        else if (Math.Abs(pet.Anchor.Y - pet.WorkArea.Bottom) <= 2) Approach(pet);
        else if (!blocked && pet.ExitToward(pet.Anchor.X, _random) is { } edge)
        {
            _exit = edge;
            Dash("edge", edge.X);
        }
        else
        {
            pet.Anchor = new Point(pet.Anchor.X, Math.Min(pet.WorkArea.Bottom, pet.Anchor.Y + 4));
            Fall(0, 0);
        }
    }

    internal void Shift(double dx)
    {
        if (AtEdge && _step is MoveAction run) run.Shift(dx);
    }

    private void Enter(string phase, MAction step)
    {
        Phase = phase;
        PhaseTime = 0;
        _step = step;
    }

    private void Dash(string phase, double x) =>
        Enter(phase, new MoveAction(_frames["dash"], x, 200) { UsePoseSpeed = true });

    private void Fall(double vx, double vy)
    {
        _falls++;
        _exit = null;
        Enter("fall", new PackFall(_frames["fall"], vx, vy));
    }

    private static double Target(Mascot pet, double x) =>
        Math.Clamp(x, pet.WorkArea.Left + 4, pet.WorkArea.Right - 4);

    private double Destination(Mascot pet)
    {
        double pointer = pet.CursorPosition.X;
        if (_count <= 1) return Target(pet, pointer + _gap);
        // Move the entire row inward at the screen edges. Clamping each
        // pet separately would put several pets in the same spot.
        double stride = Math.Min(_spacing, (pet.WorkArea.Width - 8) / _count);
        double half = stride * (_count - 1) / 2;
        double padding = 4 + stride * _count / 2;
        double center = Math.Clamp(pointer, pet.WorkArea.Left + padding,
            Math.Max(pet.WorkArea.Left + padding, pet.WorkArea.Right - padding));
        return center - half + stride * _index;
    }

    private void Approach(Mascot pet)
    {
        double x = pet.Anchor.X, dx = Destination(pet) - x;
        if (_leg < 2)
        {
            double fraction = _random.NextDouble() * (_leg == 0 ? .5 : 1);
            Dash("approach", Target(pet, x + dx * fraction));
            return;
        }
        if (_count <= 1) _gap = -Math.Sign(dx) * Math.Min(Math.Abs(dx), _random.NextDouble() * 200);
        Dash("chase", Destination(pet));
    }

    public override void Tick(double dt, Mascot pet, IGround ground)
    {
        if (!HasNext(dt)) return;
        Advance(dt);
        if ((_count == 0 && !pet.WorkArea.Contains(pet.CursorPosition)) || pet.Focusing || pet.WorkArea.Width < 10)
        {
            Phase = "done";
            return;
        }
        if (Phase == "chase" && _step is MoveAction run)
            run.Retarget(Destination(pet));
        if (_step is not PackFall && !ground.IsOnGround(pet.Anchor)) Fall(0, 0);
        var start = PhaseTime;
        PhaseTime += dt * pet.Speed;
        if (Phase == "trip" && Frames is { } trip)
        {
            PhaseTime = Math.Min(PhaseTime, trip.Seconds);
            double shift = trip.Travel(PhaseTime, 0) - trip.Travel(start, 0);
            pet.Anchor = new Point(Target(pet, pet.Anchor.X + (pet.LookRight ? shift : -shift)), pet.Anchor.Y);
        }
        _step.Tick(dt, pet, ground);
        if (_step is LandingRecovery landing) PhaseTime = landing.PoseTime;
        if (_step is MoveAction { LostGround: true }) { Fall(0, 0); return; }
        if (_step.HasNext(dt)) return;
        switch (Phase)
        {
            case "edge" when _exit is { } launch:
                _launchY = pet.Anchor.Y;
                pet.LookRight = launch.Direction > 0;
                Fall(launch.Vx, launch.Vy);
                break;
            case "fall":
                Enter("land", new LandingRecovery(_frames["land"], _frames.GetValueOrDefault("stay")));
                break;
            case "land":
                ResetExit(pet);
                break;
            case "approach":
                _leg++;
                if (_frames.GetValueOrDefault("Tripping") is { } stumble && _random.NextDouble() < .05)
                    Enter("trip", new PerformAction(stumble, stumble.Seconds / Math.Max(.1, pet.Speed)));
                else Approach(pet);
                break;
            case "trip":
                Approach(pet);
                break;
            default:
                Phase = "done";
                break;
        }
    }
}
