using NeuroPet.Core.Image;

namespace NeuroPet.Core.Actions;

public sealed class RpsAction : MAction
{
    public override FrameSet? Frames { get; }
    private readonly char _sign;
    private readonly FrameSet? _bet;
    private double Round => Time - (_bet != null ? 1.48 : 0);
    private readonly double _late;
    private double SwingEnd => 1.92 + _late;
    public bool Revealed => Round + 1e-8 >= SwingEnd;
    public bool ReadyAgain => !_lowerAt.HasValue && Round >= SwingEnd + 1.25;
    public ImagePair? Stake => Round < 0 ? _bet?.Named($"bet_{Math.Min(36, (int)(Time / 0.04)):00}") : null;
    public RpsAction(FrameSet? frames, int sign, FrameSet? bet = null, bool late = false) { _late = late ? .52 : 0; Frames = frames; _bet = bet; _sign = sign == 0 ? 'r' : sign == 1 ? 's' : 'p'; }
    // The result belongs to this exact round. Replacing the action (pickup,
    // photo, pause or a new match) also cancels the pending reaction.
    internal enum Reaction { None, Celebrate, Sit }
    internal Reaction After { get; private set; }
    private double? _lowerAt;
    internal bool Standing => _lowerAt is double at && Time + 1e-8 >= at + .24;
    internal void Finish(Reaction reaction)
    {
        if (!Revealed || _lowerAt.HasValue) return;
        After = reaction;
        _lowerAt = Time + 1.20;
    }

    public string FrameName => Picture(true);
    internal string Picture(bool smooth)
    {
        if (_lowerAt is double at && Time + 1e-8 >= at)
            return $"rps_i{Math.Clamp(5 - (int)((Time - at + 1e-8) / .04), 0, 5):00}";
        double t = Math.Max(0, Round + 1e-8);
        if (t < .24) return $"rps_i{(int)(t / .04):00}";
        if (t < .48) return "rps_s00";
        if (t < 1.92)
        {
            int swing = (int)((t - .48) / .04) % 12;
            return $"rps_s{(smooth ? swing : swing - swing % 3):00}";
        }
        if (t < SwingEnd) return $"rps_s{(int)((t - 1.92) * 5 / _late):00}";
        double shown = t - SwingEnd;
        int sign = shown < .24 ? (int)(shown / .04) : 6 + (smooth ? (int)((shown - .24) / .11) % 12 : 0);
        return $"rps_t{_sign}{sign:00}";
    }

    public override bool HasNext(double dt) => _lowerAt is double at ? Time + 1e-8 < at + .55 : Round < 4.0 + _late;
    public override void Tick(double dt, Mascot mascot, IGround ground) => Advance(dt);
}
