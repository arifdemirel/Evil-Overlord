namespace NeuroPet.Core;

public enum BedCue { None, Yawn, Urge, Sleep, Nap }

/// <summary>Shared nightly routine. Only the primary pet advances the clock.</summary>
public sealed class Bedtime
{
    private DateTimeOffset _next, _offUntil;
    private DateOnly? _night;
    private int _stage;
    public bool Begun { get; private set; }
    public bool NeuroFirst { get; private set; }
    public int Generation { get; private set; }
    public static (int First, int Second) DelayMs(BedCue cue) => cue switch
    {
        BedCue.Yawn => (620, 4200),
        BedCue.Urge => (2600, 0),
        BedCue.Sleep => (2300, 5200),
        _ => (0, 0)
    };
    public void Enough(DateTimeOffset now)
    {
        _offUntil = now.AddHours(6);
        Reset();
    }

    private void Reset()
    {
        if (_night != null) Generation++;
        Begun = false;
        _night = null;
        _stage = 0;
        _next = default;
    }

    public static bool InWindow(DateTimeOffset now, int hour) => hour switch
    {
        // Keep existing daytime reminder hours usable for shift workers.
        >= 20 and <= 23 => now.Hour >= hour || now.Hour < 5,
        >= 0 and < 5 => now.Hour >= hour && now.Hour < 5,
        >= 5 and < 20 => now.Hour == hour,
        _ => false
    };

    public BedCue Tick(DateTimeOffset now, int hour, bool blocked, uint idleMs, bool ready, double random,
        bool canDescend = false)
    {
        var night = DateOnly.FromDateTime(now.DateTime);
        if (hour >= 20 && now.Hour < 5) night = night.AddDays(-1);
        if (!InWindow(now, hour) || now < _offUntil || night is { Month: 12, Day: 31 }) { Reset(); return BedCue.None; }
        if (_night != night)
        {
            Reset();
            _night = night;
            _next = now.AddSeconds(90 * (1 + random));
            NeuroFirst = random < .5;
        }
        if (now < _next) return BedCue.None;
        if (blocked) { _next = now.AddSeconds(20); return BedCue.None; }
        if (!ready && !(canDescend && (_stage == 2 || idleMs > 300000)))
        { _next = now.AddSeconds(30); return BedCue.None; }
        if (idleMs > 300000) { _next = now.AddMinutes(10); return BedCue.Nap; }
        if (idleMs > 60000) { _next = now.AddSeconds(15); return BedCue.None; }

        Begun = true;
        _next = now.AddMinutes((_stage < 2 ? 14 : 40) * (.8 + .4 * random));
        if (_stage > 0) NeuroFirst = !NeuroFirst;
        if (_stage == 0) { _stage = 1; return BedCue.Yawn; }
        if (_stage == 1) { _stage = 2; return BedCue.Urge; }
        _stage = 1;
        return BedCue.Sleep;
    }
}
