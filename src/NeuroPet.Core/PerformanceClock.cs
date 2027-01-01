namespace NeuroPet.Core;

// The media backend reports position on the 40 ms poll. Render frames between
// polls share one time sample across the cast, with no extra media calls.
internal sealed class PerformanceClock
{
    private long _when, _sampled;
    private double _position, _sample;
    private bool _running, _hasSample;

    internal void Set(double position, long now, bool running)
    {
        _position = position;
        _when = now;
        _running = running;
        _hasSample = false;
    }

    internal double Position(long now) => _position + (_running ? Math.Clamp(now - _when, 0, 500) / 1000d : 0);

    internal void Observe(double reported, long now)
    {
        if (!double.IsFinite(reported) || reported < 0) return;
        double estimate = Position(now);
        bool jump = !_running || Math.Abs(reported - estimate) > .25 || estimate < .1;
        _position = jump ? reported : estimate + (reported - estimate) * .15;
        _when = now;
        _running = true;
    }

    // Preserve the cast's 15 ms snapshot even if the media poll lands
    // between two performers rendering the same frame.
    internal double Moment(long now)
    {
        if (!_hasSample || now - _sampled > 15)
        {
            _sampled = now;
            _sample = Position(now);
            _hasSample = true;
        }
        return _sample;
    }
}
