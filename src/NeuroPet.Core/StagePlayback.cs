namespace NeuroPet.Core;

// All performers share one media clock. Poll from the existing song timer.
// Times are monotonic milliseconds, independent of animation speed.
public sealed class StagePlayback(long requested)
{
    public enum Cue { Wait, Start, Pause, Resume, Stop }
    private long? _firstReady;
    private readonly long _requested = requested;
    private long _lastReady = requested;
    private bool _awaitingReply = true;
    public bool Started { get; private set; }
    public bool Running { get; private set; }

    public Cue Update(long now, bool anyReady, bool allReady, bool riderSeated, bool speaking)
    {
        long elapsed = now - _requested;
        if (_awaitingReply && (!speaking || elapsed >= 7000)) _awaitingReply = false;
        if (!anyReady)
        {
            long away = now - _lastReady;
            if (away > (Started ? 20000 : 30000)) return Cue.Stop;
            if (Running && away > 260)
            {
                Running = false;
                return Cue.Pause;
            }
            return Cue.Wait;
        }

        _lastReady = now;
        _firstReady ??= now;
        if (Running) return Cue.Wait;
        if (Started)
        {
            Running = true;
            return Cue.Resume;
        }
        if (_awaitingReply || elapsed < 400 || (!allReady && elapsed < 9000) ||
            (!riderSeated && now - _firstReady.Value < 7500)) return Cue.Wait;
        Running = Started = true;
        return Cue.Start;
    }

    // Move toward the target in the same increments as the 40 ms player loop.
    public static double Mix(double level, int volume, bool speaking, bool dictating)
    {
        double goal = Math.Clamp(volume, 0, 100) * (dictating ? .12 : speaking ? .30 : 1);
        if (volume <= 0 || level < 0) return goal;
        return level + Math.Clamp(goal - level, dictating ? -30 : -8, 4);
    }
}
