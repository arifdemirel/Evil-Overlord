using System.Globalization;

namespace NeuroPet.Core;

// All timing except the calendar trigger uses the monotonic app clock.
// The party can run without a song, a speaking pet or an available partner.
public sealed class BirthdayParty
{
    public enum Cue { None, Cake, Sing, Play, Wish, Fireworks, SecondCheer, Lower, Dance, Close }
    private enum Phase { Start, Gather, Light, Intro, Track, Wish, Waiting, Out, Cheers, Second, Ending, Stay, Fade, Done }
    private Phase _phase;
    private long _since;
    private long _nextPuff;
    private int _lit;
    private readonly bool[] _out;
    public string Digits { get; }
    public bool NeedsTrackChoice => _phase == Phase.Light;
    public bool WaitingForSpeech => _phase is Phase.Gather or Phase.Intro or Phase.Wish or Phase.Cheers or Phase.Second;
    public bool Ready => _phase is Phase.Wish or Phase.Waiting;
    public bool Wished => _phase >= Phase.Out;
    public int Flames => _lit - _out.Count(x => x);
    public bool Burning(int i) => i >= 0 && i < _lit && !_out[i];
    public double Opacity(long now) => _phase switch
    {
        Phase.Fade => Math.Clamp(1 - (now - _since) / 700d, 0, 1),
        Phase.Done => 0,
        _ => 1
    };

    public BirthdayParty(int age)
    {
        Digits = age is > 0 and < 130 ? age.ToString(CultureInfo.InvariantCulture) : "***";
        _out = new bool[Digits.Length];
    }

    public bool Blow(int index, long now)
    {
        if (!Ready || !Burning(index)) return false;
        _out[index] = true;
        if (Flames == 0) Enter(Phase.Out, now);
        return true;
    }

    public double Offset(int i) => (i - (Digits.Length - 1) / 2d) *
        (Digits[0] == '*' ? 17 : Digits.Length > 2 ? 21 : 23);

    // Measurements are relative to the centre of the row of flames.
    public int Nearest(double x, double y, bool onCake)
    {
        if (!Ready) return -1;
        double best = 26;
        int hit = -1;
        for (int i = 0; i < _lit; i++)
        {
            if (!Burning(i)) continue;
            double dx = x - Offset(i);
            double d = onCake ? Math.Abs(dx) * .1 : Math.Sqrt(dx * dx + .36 * y * y);
            if (d < best) { hit = i; best = d; }
        }
        return hit;
    }

    private void Enter(Phase phase, long now) { _phase = phase; _since = now; }

    public Cue Advance(long now, bool gathered, bool speaking, bool hasTrack, bool trackPlaying, bool twoSpeakers)
    {
        long elapsed = now - _since;
        bool heard = elapsed >= 500 && (!speaking || elapsed >= 11000);
        switch (_phase)
        {
            case Phase.Start:
                Enter(Phase.Gather, now);
                return Cue.Cake;
            case Phase.Gather when heard && (gathered || elapsed >= 8000):
                _lit = 1;
                Enter(Phase.Light, now);
                break;
            case Phase.Light:
                _lit = Math.Min(Digits.Length, 1 + (int)(elapsed / 260));
                if (elapsed < Digits.Length * 260) break;
                if (!hasTrack) { Enter(Phase.Wish, now); return Cue.Wish; }
                Enter(Phase.Intro, now);
                return Cue.Sing;
            case Phase.Intro when heard:
                Enter(Phase.Track, now);
                return Cue.Play;
            case Phase.Track when !trackPlaying || elapsed >= 14200:
                Enter(Phase.Wish, now);
                return Cue.Wish;
            case Phase.Wish when heard:
                Enter(Phase.Waiting, now);
                break;
            case Phase.Waiting when elapsed >= 45000 && now >= _nextPuff:
                // One remaining flame every 180 ms. Never extinguish a clicked candle twice.
                for (int i = 0; i < _lit; i++)
                    if (Blow(i, now)) { _nextPuff = now + 180; break; }
                break;
            case Phase.Out when elapsed >= 500:
                Enter(Phase.Cheers, now);
                return Cue.Fireworks;
            case Phase.Cheers when heard && twoSpeakers:
                Enter(Phase.Second, now);
                return Cue.SecondCheer;
            case Phase.Cheers or Phase.Second when heard:
                Enter(Phase.Ending, now);
                return Cue.Lower;
            case Phase.Ending when elapsed >= 900:
                Enter(Phase.Stay, now);
                return Cue.Dance;
            case Phase.Stay when elapsed >= 22000:
                Enter(Phase.Fade, now);
                break;
            case Phase.Fade when elapsed >= 700:
                Enter(Phase.Done, now);
                return Cue.Close;
        }
        return Cue.None;
    }
}
