using NeuroPet.Core.Image;

namespace NeuroPet.Core.Actions;

public sealed class TasteAction(FrameSet? pose, bool bottle, bool opened) : MAction
{
    public bool Bottle => bottle;
    public bool Sipped => Bottle && Elapsed >= 24 / 25d;
    public int State => Bottle ? Sipped ? 2 : 1 : opened || Elapsed >= 4 / 25d ? 1 : 0;
    public bool Finished => Elapsed >= (Bottle ? 2.36 : opened ? .92 : 1.78);
    public override FrameSet? Frames => pose;
    public override bool HasNext(double dt) => !Finished;
    public override void Tick(double dt, Mascot mascot, IGround ground) => Advance(dt * mascot.Speed);
}
