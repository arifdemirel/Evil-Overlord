// Timed performance actions from the original neuro actions (Sing, Dance,
// Pat): play a frame set for a duration, then return to the idle cycle.
using NeuroPet.Core.Image;

namespace NeuroPet.Core.Actions;

public sealed class PerformAction : MAction
{
    private readonly double _duration;
    public override FrameSet? Frames { get; }
    public PerformAction(FrameSet? frames, double duration) { Frames = frames; _duration = duration; }
    public override bool HasNext(double dt) => Time + 1e-8 < _duration;
    public override void Tick(double dt, Mascot mascot, IGround ground)
    {
        Advance(dt);
        if (_emitted || Frames?.Effect is not { } effect) return;
        if (Time * Math.Max(.1, mascot.Speed) + 1e-8 >= Frames.Seconds)
        {
            _emitted = true;
            mascot.EmitEffect?.Invoke(effect);
        }
    }

    private bool _emitted;
}
