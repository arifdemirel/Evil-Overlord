using System.Windows;
using NeuroPet.Core.Image;

namespace NeuroPet.Core.Actions;

// Typed translations of the shared floor and window-top sequences. No pack scripts are evaluated.
internal sealed class SurfaceRoutine : MAction
{
    private readonly MAction[] _steps;
    private int _index;
    internal MAction? Current => _index < _steps.Length ? _steps[_index] : null;
    internal bool Grounded => Current is StayAction or MoveAction;
    public override FrameSet? Frames => Current?.Frames;
    public override bool HasNext(double dt) => Current != null;
    private SurfaceRoutine(params MAction[] steps) => _steps = steps;

    internal void Shift(double dx)
    {
        if (Current is MoveAction step) step.Shift(dx);
    }

    public override void Tick(double dt, Mascot mascot, IGround ground)
    {
        Advance(dt);
        while (Current is { } step)
        {
            if (!step.HasNext(dt)) { _index++; continue; }
            if (step is RestPose { Direction: { } right }) mascot.LookRight = right;
            if (step is RestPose { Watch: true, Elapsed: 0 }) mascot.FaceCursor();
            step.Tick(dt, mascot, ground);
            if (step is MoveAction { LostGround: true }) mascot.ReleaseDrag(mascot.LookRight ? 60 : -60);
            return;
        }
    }

    private sealed class RestPose(FrameSet? frames, double seconds, bool? direction = null, bool watch = false)
        : StayAction(frames, seconds)
    {
        internal bool? Direction => direction;
        internal bool Watch => watch;
    }

    internal static SurfaceRoutine? Create(string name, Rect surface, IReadOnlyDictionary<string, FrameSet?> frames,
        Random random, double speed, bool longRest, ActivityLevel level)
    {
        double seconds = 1 / (25 * Math.Max(.1, speed));
        double Duration(int ticks, int spread, bool idle = false) =>
            seconds * level.StayTicks((int)((ticks + spread * random.NextDouble()) * (idle && !longRest ? .1 : 1)));
        FrameSet? Pose(string id) => frames.GetValueOrDefault(id) ?? frames["stay"];
        RestPose Sit() => new(Pose("sit"), Duration(500, 1000, true));
        bool right = name.Contains("Right", StringComparison.Ordinal);
        double Target(bool jump = false)
        {
            // Keep both sitting and launch points on small windows and negative-coordinate screens.
            double inset = jump ? random.NextDouble() * 50 : 100 + random.NextDouble() * 300;
            inset = Math.Clamp(inset, Math.Min(5, surface.Width / 2), surface.Width / 2);
            return right ? surface.Right - inset : surface.Left + inset;
        }
        MoveAction Go(bool run, bool jump = false) =>
            new(Pose(run ? "approach" : "walk"), Target(jump), run ? 185 : 70) { UsePoseSpeed = true };
        switch (name)
        {
            case "WalkLeftAlongFloorAndSit": case "WalkRightAlongFloorAndSit":
            case "WalkLeftAndSit": case "WalkRightAndSit":
                return new(Go(!name.Contains("Along")), new RestPose(Pose("stay"), Duration(20, 20)),
                    new RestPose(Pose("stay"), Duration(20, 20), !right), Sit());
            case "SitOnTheLeftEdgeOfIE": case "SitOnTheRightEdgeOfIE":
            case "WalkLeftAlongIEAndSit": case "WalkRightAlongIEAndSit":
                return new(Go(name.StartsWith("Walk")), new RestPose(Pose("stay"), Duration(100, 100)), Sit());
            case "WalkLeftAlongIEAndJump": case "WalkRightAlongIEAndJump":
            case "JumpFromLeftEdgeOfIE": case "JumpFromRightEdgeOfIE":
                bool run = name.StartsWith("Walk");
                var launch = new FallAction(Pose("fall"), (right ? 1 : -1) * (15 + random.NextDouble() * 5) * 25,
                    -(20 + random.NextDouble() * 5) * 25, 25);
                var land = new PerformAction(Pose("land"), Pose("land")?.Seconds / Math.Max(.1, speed) ?? .48);
                return run ? new(Go(true, true), launch, land) :
                    new(Go(false, true), new RestPose(Pose("stay"), Duration(50, 50)), launch, land);
            case "SitWhileDanglingLegs":
                var up = frames.GetValueOrDefault("SitWithLegsUp") ?? Pose("sit");
                var down = frames.GetValueOrDefault("SitWithLegsDown") ?? Pose("sit");
                return new(new RestPose(up, Duration(10, 0)), new RestPose(down, Duration(100, 200, true)),
                    new RestPose(Pose("dangle"), Duration(500, 100, true)), new RestPose(down, Duration(100, 200, true)),
                    new RestPose(up, Duration(10, 0)));
            case "SitAndFaceMouse":
                var look = frames.GetValueOrDefault("lookAtMouse") ?? Pose("sit");
                return new(Enumerable.Range(0, 10).Select(_ => (MAction)new RestPose(look, Duration(10, 10), watch: true)).ToArray());
            default: return null;
        }
    }
}
