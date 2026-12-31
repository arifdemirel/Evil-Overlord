using NeuroPet.Core.Image;

namespace NeuroPet.Core.Actions;

// Each segment owns its clock. Replacing this action also discards all
// subsequent steps, so a drag cannot trigger a delayed split or knockback.
internal sealed class SequenceAction(params MAction[] steps) : MAction
{
    private int _index;
    internal MAction? Current => _index < steps.Length ? steps[_index] : null;
    public override FrameSet? Frames => Current?.Frames;
    public override bool HasNext(double dt) => Current != null;
    public override void Tick(double dt, Mascot mascot, IGround ground)
    {
        Advance(dt);
        while (Current is { } step)
        {
            if (step.HasNext(dt)) { step.Tick(dt, mascot, ground); return; }
            _index++;
        }
    }
}
