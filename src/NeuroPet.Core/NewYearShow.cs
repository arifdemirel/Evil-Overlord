namespace NeuroPet.Core;

// A rehearsal and a standalone fireworks request never mark a calendar year.
public sealed class NewYearShow
{
    public enum Kind { Midnight, Practice, CatchUp, Fireworks }
    public Kind Mode { get; }
    public int Year { get; }
    public int Duration => Mode switch { Kind.Midnight => 42, Kind.Practice => 11, Kind.CatchUp => 16, _ => 12 };
    public bool Counting => Mode is Kind.Midnight or Kind.Practice;
    public bool Annual => Mode is Kind.Midnight or Kind.CatchUp;
    public bool Ended { get; private set; }
    public bool Finale { get; private set; }
    private bool _minute;
    private int _last = 11, _after;
    private double _nextTry = double.NegativeInfinity;
    private double? _lastTime;

    public NewYearShow(Kind mode, int year) { Mode = mode; Year = year; }

    public readonly record struct Cues(bool Gather = false, bool Minute = false, int Number = 0,
        bool Midnight = false, int After = 0, bool Lower = false);

    // t is seconds relative to midnight, negative during the countdown.
    public Cues Advance(double t, bool singing, bool talking, int speakers, bool grouped)
    {
        if (Ended) return default;
        if (Finale)
        {
            if (t >= Duration + .7) Ended = true;
            if (t >= Duration) return new(Lower: true);
            if (Mode == Kind.Midnight && !singing && !talking && _after < Math.Min(2, speakers) && t >= 9 * (_after + 1))
                return new(After: ++_after);
            return default;
        }
        // A clock jump or a suspended computer should not replay a stale countdown.
        if (Counting && (t >= 1 && _last == 11 || _lastTime is double prev && t < prev - 2))
        {
            Ended = true;
            return default;
        }
        _lastTime = t;
        if (t >= 0)
        {
            Finale = true;
            return new(Midnight: true);
        }
        bool minute = Mode == Kind.Midnight && !_minute && !singing && !talking && t is > -58 and < -12;
        if (minute) _minute = true;
        bool gather = Counting && t is > -46 and < -1.5 && !grouped && !singing &&
            (Mode == Kind.Practice || !talking) && t >= _nextTry;
        if (gather) _nextTry = t + 3;
        int number = (int)Math.Ceiling(-t);
        if (number < _last) _last = number;
        else number = 0;
        return new(Gather: gather, Minute: minute, Number: singing ? 0 : number);
    }
}
