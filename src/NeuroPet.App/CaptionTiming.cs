namespace NeuroPet.App;

// Each bubble gets its own clock. An asynchronous voice callback must still
// refer to this clock before it can change the current line's timing.
internal sealed class CaptionTiming
{
    private long _start;
    private double _from, _seconds;
    internal bool Typing => _seconds > 0;
    internal double Lifetime { get; }
    internal bool Dialogue { get; }

    internal CaptionTiming(long now, int elements, double minimum, bool typewriter, bool dialogue)
    {
        _start = now;
        Dialogue = dialogue;
        double reading = 1.5 + .22 * Math.Ceiling(elements * .4);
        Lifetime = dialogue ? Math.Clamp(reading, minimum, 60) : minimum;
        _seconds = typewriter ? PetCaption.RevealSeconds(elements, Lifetime) : 0;
    }

    internal double Progress(long now)
    {
        if (!Typing) return 1;
        double fraction = Math.Clamp((now - _start) / (1000 * _seconds), 0, 1);
        if (fraction >= 1) _seconds = 0;
        return _from + (1 - _from) * fraction;
    }

    internal double SyncVoice(long now, double duration)
    {
        if (!double.IsFinite(duration) || duration <= 0 || duration > 300) return 0;
        // Generated speech may arrive after several words have already appeared.
        _from = Progress(now);
        _start = now;
        if (_from < 1) _seconds = Math.Clamp(.9 * duration, .3, 9);
        return duration + 1.8;
    }
}
