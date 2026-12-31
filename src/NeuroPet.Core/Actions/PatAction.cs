using NeuroPet.Core.Image;

namespace NeuroPet.Core.Actions;

internal sealed class PatAction(FrameSet frames, HeadStroke hand, FrameSet? rest) : MAction
{
    private double _released, _carry;
    public override FrameSet Frames => frames;
    internal FrameSet? Rest => rest;
    internal bool SendHearts { get; set; }
    internal ImagePair Picture(bool right, double speed)
    {
        // Only the 9-by-3 pat sets are indexed. Classic and turtle packs
        // have their own timed sequences, sometimes just one frame.
        if (frames.Frames.Count == 27 && frames.Frames[0].Name.StartsWith("pat_", StringComparison.Ordinal))
            return frames.Frames[hand.Pose(right)];
        return frames.At(Elapsed * speed);
    }

    public override bool HasNext(double dt) => hand.Down || _released * 1000 < HeadStroke.LingerMs;
    public override void Tick(double dt, Mascot mascot, IGround ground)
    {
        Advance(dt);
        if (hand.Down) return;
        _released += dt;
        _carry += dt;
        while (_carry >= .04) { _carry -= .04; hand.Relax(); }
    }
}
