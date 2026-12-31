using NeuroPet.Core.Image;

namespace NeuroPet.Core.Actions;

// Keep the bite clock with the action. Callers can inspect the last bite
// even when a drag or a new command has already replaced this action.
public sealed class MealAction(FrameSet? frames, int eaten) : MAction
{
    public override FrameSet? Frames => frames;
    private double _skip;
    public double FrameTime => Elapsed + _skip;
    private double Length => Frames is { Seconds: > 0 } ? Frames.Seconds : 6;
    public override bool HasNext(double dt) => FrameTime < Length;
    public override void Tick(double dt, Mascot mascot, IGround ground) => Advance(dt * mascot.Speed);

    public int Bites => !HasNext(0) ? 4 : Frames?.BiteAt(FrameTime) is >= 0 and var position
        ? Math.Max(position, eaten) : eaten + (int)((4 - eaten) * FrameTime / Length);
    public int Removed => Math.Min(4, Bites + (Frames?.Chewing(FrameTime) == true ? 1 : 0));

    public bool Split()
    {
        if (Bites == 2 && Removed == 2) return true;
        if (Bites != 1 || Frames == null || Frames.BiteAt(FrameTime) < 0) return false;
        _skip += Frames.StartOfBite(2) - FrameTime;
        return true;
    }
}
