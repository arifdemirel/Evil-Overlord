using System.Diagnostics;
using System.Xml.Linq;
using NeuroPet.Core.Image;

namespace NeuroPet.Core.Actions;

// The dispatcher owns the clock. Every dancer samples the same phase, even at different pet speeds.
public sealed class DanceClock
{
    private readonly Func<double>? _beatSource;
    public DanceClock() { }
    internal DanceClock(Func<double> beatSource) => _beatSource = beatSource;
    public static double Seconds => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    public double Period { get; private set; } = .5;
    private double _zero, _correction, _changed;
    public double At(double time) => (time - _zero) / Period + _correction * Math.Exp(-Math.Max(0, time - _changed) / .35);
    public double Ahead => _beatSource?.Invoke() ?? At(Seconds) + .07 / Period;

    public bool Follow(PulseEstimate pulse, double now, bool starting)
    {
        if (!double.IsFinite(pulse.Origin) || !double.IsFinite(pulse.Period) || pulse.Period is < .3 or > 1 ||
            pulse.Confidence < (starting ? .12 : .22)) return false;
        double current = At(now);
        double detected = (now - pulse.Origin) / pulse.Period;
        double multiple = starting ? 2 : 1;
        detected += multiple * Math.Round((current - detected) / multiple);
        if (!starting && (Math.Abs(pulse.Period / Period - 1) > .08 || Math.Abs(detected - current) > .3)) return false;
        _zero = now - detected * pulse.Period;
        _correction = starting ? 0 : current - detected;
        _changed = now;
        Period = pulse.Period;
        return true;
    }
}

internal sealed record DanceTiming(int FramesPerBeat, int Intro, int Outro, int Body, int[] Home)
{
    internal static DanceTiming? Parse(XElement action, int ticks)
    {
        int Number(string key) => int.TryParse((string?)action.Attribute(key), out int n) ? n : -1;
        int rate = Number("Beat"), intro = Number("In"), outro = Number("Out");
        if (rate is < 2 or > 100 || intro < 0 || intro >= ticks || outro <= 0 || outro >= ticks - intro) return null;
        int body = ticks - intro - outro;
        if (body % rate != 0) return null;
        int[] home = ((string?)action.Attribute("Home") ?? "0").Split(',')
            .Select(x => int.TryParse(x, out int beat) ? beat : -1)
            .Where(x => x >= 0 && x < body / rate).Distinct().Order().ToArray();
        return home.Length == 0 ? null : new(rate, intro, outro, body, home);
    }

    internal double Door(double beat)
    {
        int cycle = Body / FramesPerBeat;
        double start = cycle * Math.Floor(beat / cycle);
        foreach (int entrance in Home)
            if (start + entrance >= beat - 1e-6) return start + entrance;
        return start + cycle + Home[0];
    }

    internal int PoseTick(double now, double start, double body, double end, bool smooth)
    {
        int rate = FramesPerBeat;
        int tick = now < start ? 0 :
            now < body ? Math.Min(Intro - 1, (int)((now - start) * rate)) :
            now < end ? Intro + (int)(((long)Math.Floor(now * rate) % Body + Body) % Body) :
            Intro + Body + Math.Clamp((int)((now - end) * rate), 0, Outro - 1);
        if (!smooth) tick -= tick % (rate / 2);
        return tick;
    }
}

internal sealed class DanceAction : MAction
{
    public override FrameSet Frames { get; }
    private readonly DanceTiming? _timing;
    private readonly DanceClock _clock;
    private readonly double _start, _body;
    private double _end;
    internal bool Automatic { get; }

    internal DanceAction(FrameSet frames, DanceClock clock, double beats, bool automatic)
    {
        Frames = frames;
        _clock = clock;
        Automatic = automatic;
        _timing = frames.Dance;
        double now = clock.Ahead;
        if (_timing == null) { _start = _body = now; _end = now + beats; return; }
        double intro = (double)_timing.Intro / _timing.FramesPerBeat;
        _body = _timing.Door(now + intro + .15);
        _start = _body - intro;
        _end = _timing.Door(_body + Math.Max(4, beats) - .5);
    }

    internal void Finish()
    {
        double now = _clock.Ahead;
        _end = _timing == null ? now : Math.Clamp(_timing.Door(now), _body, _end);
    }

    public override bool HasNext(double dt) => _clock.Ahead < _end +
        (_timing == null ? 0 : (double)_timing.Outro / _timing.FramesPerBeat);
    public override void Tick(double dt, Mascot mascot, IGround ground) => Advance(dt);

    internal ImagePair Pose(FrameMode mode)
    {
        double now = _clock.Ahead;
        if (_timing is not { } t) return Frames.At(Math.Max(0, now - _start) * .5);
        int tick = t.PoseTick(now, _start, _body, _end, mode == FrameMode.Smooth);
        return Frames.At((tick + .01) / 25);
    }
}
