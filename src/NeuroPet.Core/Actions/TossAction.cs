using NeuroPet.Core.Image;

namespace NeuroPet.Core.Actions;

internal sealed class TossAction(WindowToss motion, IReadOnlyDictionary<string, FrameSet?> frames) : MAction
{
    private string _pose = "jump";
    private double _since;
    public double PhaseTime { get; private set; }
    public WindowToss.Frame Sample { get; private set; } = motion.At(0);
    public override FrameSet? Frames => frames[_pose];
    public override bool HasNext(double dt) => !Sample.Finished;

    public override void Tick(double dt, Mascot mascot, IGround ground)
    {
        Advance(dt * mascot.Speed);
        Sample = motion.At(Elapsed);
        if (Sample.Pose != _pose) { _pose = Sample.Pose; _since = Elapsed; }
        PhaseTime = Elapsed - _since;
        mascot.LookRight = motion.Right;
        mascot.Anchor = Sample.Feet;
    }
}
