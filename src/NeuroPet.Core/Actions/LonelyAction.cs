using System.Windows;
using NeuroPet.Core.Image;

namespace NeuroPet.Core.Actions;

// Movement uses the individual pet's speed. Once on the floor everyone
// follows the same wall clock, even if a render tick was missed.
internal sealed class LonelyAction : MAction
{
    private const int Step = 40, Raise = 8 * Step, Turn = 24 * Step;
    private readonly StageAction _walk;
    private readonly FrameSet? _poses;
    private readonly bool _inward;
    private long _lower = long.MaxValue;
    private long _now;
    public long Zero { get; private set; } = long.MaxValue;
    public bool Ready => _walk.Ready;
    private bool Showing => Ready && _now >= Zero - Raise && (_now < _lower || _now - _lower < Raise);
    public double LegTime => _walk.LegTime;
    public override FrameSet? Frames => Showing ? _poses : _walk.Frames;

    internal LonelyAction(IReadOnlyDictionary<string, FrameSet?> frames, Mascot pet, double x, bool inward, double scale)
    {
        _walk = new(frames, pet.Anchor, new Point(x, pet.WorkArea.Bottom), photo: true, scale, frames["lonely"]);
        _poses = frames["lonely"] ?? frames["dance"] ?? frames["walk"] ?? frames["stay"];
        _poses?.WarmOnce();
        _inward = inward;
    }

    private static long Boundary(long time, long zero) =>
        zero + Math.Max(0, (time - zero + Turn - 1) / Turn) * Turn;

    public void Begin(long now, long? leader = null) =>
        Zero = leader.HasValue ? Boundary(now + Raise, leader.Value) : now + Raise;

    public long Lower(long now)
    {
        _lower = Boundary(now, Zero);
        return _lower + Raise;
    }

    public void Sample(long now, Mascot pet)
    {
        _now = now;
        if (Ready) pet.LookRight = now < Zero - Raise && _inward;
    }

    public ImagePair? Picture(FrameMode mode)
    {
        if (_poses == null || !Showing) return _walk.ApproachPicture;
        int index;
        if (_now >= _lower) index = 7 - (int)((_now - _lower) / Step);
        else if (_now < Zero) index = (int)((_now - Zero + Raise) / Step);
        else
        {
            int turn = (int)((_now - Zero) % Turn / Step);
            if (mode != FrameMode.Smooth) turn -= turn % 3;
            index = 8 + turn;
        }
        if (_poses.Role is { } role) return _poses.Frames[role.Walk + role.Run + 1 + index];
        // Classic packs may supply only a standard dance.
        if (_poses.ActionName != "lonely") return _poses.At(index * .04);
        return _poses.Named(index < 8 ? $"lonely_i{index:00}" : $"lonely_l{index - 8:00}") ?? _poses.Frames[0];
    }

    public override bool HasNext(double dt) => true;
    public override void Tick(double dt, Mascot mascot, IGround ground)
    {
        Advance(dt);
        if (!Ready) _walk.Tick(dt, mascot, ground);
    }
}
