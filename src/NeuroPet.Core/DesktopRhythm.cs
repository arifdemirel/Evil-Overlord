using System.Text.RegularExpressions;

namespace NeuroPet.Core;

public enum PlaybackKind { Ignore, Player, Browser, Other }

public static class PlaybackSource
{
    private static readonly HashSet<string> Calls = new(("discord discordcanary discordptb teams ms-teams zoom skype slack webex " +
        "ciscocollabhost telegram line whatsapp whatsapp.root signal viber wechat weixin kakaotalk qq teamspeak3 ts3client_win64 mumble").Split());
    private static readonly HashSet<string> Players = new(("spotify foobar2000 aimp musicbee itunes kkbox tidal cloudmusic qqmusic kugou kwmusic " +
        "deezer winamp wmplayer microsoft.media.player dopamine clementine strawberry mediamonkey audacious quodlibet qobuz plexamp roon " +
        "cider nuclear harmonoid resso soundcloud streetvoice mixxx rhythmbox").Split());
    private static readonly HashSet<string> Browsers = new(("chrome msedge firefox brave opera opera_gx vivaldi arc iexplore chromium waterfox " +
        "librewolf thorium zen floorp browser comet whale").Split());
    private static readonly HashSet<string> Video = new(("vlc mpv mpc-hc mpc-hc64 mpc-be mpc-be64 potplayer potplayermini potplayermini64 kmplayer gom video.ui msedgewebview2").Split());

    public static PlaybackKind Identify(string? process, bool foreground)
    {
        string source = process?.Trim().ToLowerInvariant() ?? "";
        if (source.EndsWith(".exe", StringComparison.Ordinal)) source = source[..^4];
        if (source.Length == 0 || Calls.Contains(source)) return PlaybackKind.Ignore;
        if (Players.Contains(source) || source.Contains("music")) return PlaybackKind.Player;
        if (Browsers.Contains(source)) return PlaybackKind.Browser;
        return foreground && !Video.Contains(source) ? PlaybackKind.Ignore : PlaybackKind.Other;
    }

    public static int Hint(string title, string exclusions)
    {
        if (DialogueLibrary.PrivateTitle(title, exclusions)) return 0;
        const RegexOptions flags = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        if (Regex.IsMatch(title, @"youtube music|spotify|kkbox|soundcloud|apple music|\btidal\b|bandcamp|line music|streetvoice|\bm/?v\b|official (?:music |lyrics? |hd |4k )?(?:audio|video|visuali[sz]er)|music video|\blyrics?\b|\blo-?fi\b|playlist|\bkaraoke\b|\bremix\b|\bost\b|\bbgm\b|\bf(?:ea)?t\.", flags)) return 1;
        return Regex.IsMatch(title, @"twitch|gameplay|let'?s play|walkthrough|playthrough|tutorial|\bvlog|podcast|\breview\b|\bnews\b|\blive ?stream|\bplays?\b|\bep(?:isode)?\.? ?\d", flags) ? -1 : 0;
    }
}

public readonly record struct PulseEstimate(double Period, double Origin, double Confidence)
{
    public double Bpm => 60 / Period;
}

// Only volume readings enter this rolling window. All timestamps use the same monotonic clock.
public sealed class DesktopRhythm
{
    private const int Rate = 60, Size = 8 * Rate;
    private readonly double[] _level = new double[Size], _periods = new double[6];
    private long _last = -1;
    private int _count, _seen;
    private double _score;
    public bool Playing { get; private set; }
    public PulseEstimate? Pulse { get; private set; }
    public double Duration => _count / (double)Rate;

    public void Read(double time, float peak)
    {
        if (!float.IsFinite(peak) || !double.IsFinite(time) || time < 0) return;
        long slot = (long)Math.Round(time * Rate);
        if (slot < _last) return;
        if (slot == _last) { _level[slot % Size] = Math.Max(_level[slot % Size], peak); return; }
        if (_last < 0 || slot - _last > Rate)
        {
            _count = _seen = 0;
            Playing = false;
            Pulse = null;
            _score = 0;
        }
        else
        {
            // A delayed timer repeats the last value, so sample jitter cannot change the tempo.
            for (long k = _last + 1; k < slot; k++) _level[k % Size] = _level[_last % Size];
            _count = Math.Min(Size - 1, _count + (int)(slot - _last) - 1);
        }
        _level[slot % Size] = Math.Clamp(peak, 0, 1);
        _last = slot;
        _count++;
    }

    public void Evaluate(PlaybackKind source, int hint)
    {
        Pulse = null;
        if (source == PlaybackKind.Ignore || _count < 4 * Rate) { Playing = false; return; }
        Span<double> db = stackalloc double[Size];
        double peak = 0;
        for (int i = 0; i < _count; i++)
        {
            db[i] = _level[(_last + 1 - _count + i) % Size];
            peak = Math.Max(peak, db[i]);
        }
        if (peak < .002) { Playing = false; _score = 0; return; }
        int buckets = (_count + 4) / 5;
        Span<double> maxima = stackalloc double[buckets];
        maxima.Clear();
        for (int i = 0; i < _count; i++)
        {
            maxima[i / 5] = Math.Max(maxima[i / 5], db[i]);
            db[i] = 20 * Math.Log10(Math.Max(db[i], peak * .01));
        }
        var estimate = Estimate(db[.._count], (_last + 1 - _count) / (double)Rate);
        Pulse = estimate;
        if (source == PlaybackKind.Player) { Playing = true; return; }
        maxima.Sort();
        double top = maxima[(int)(.95 * (buckets - 1))], low = 0, mean = 0, square = 0;
        foreach (double amplitude in maxima)
        {
            if (amplitude < .316 * top) low++;
            double value = 20 * Math.Log10(Math.Max(amplitude, Math.Max(.00001, top * .03)));
            mean += value;
            square += value * value;
        }
        mean /= buckets;
        double deviation = Math.Sqrt(Math.Max(0, square / buckets - mean * mean));
        int same = 0, compared = 0;
        for (int ago = 3; ago <= Math.Min(_seen, 6); ago++)
        {
            double ratio = _periods[(_seen - ago) % 6] / estimate.Period;
            if (Math.Abs(ratio - 1) < .025 || Math.Abs(ratio * 2 - 1) < .025 || Math.Abs(ratio / 2 - 1) < .025) same++;
            compared++;
        }
        _periods[_seen++ % 6] = estimate.Period;
        // Music.java's classifier weighs regularity, pauses, dynamic range and stable tempo.
        double evidence = -.2 + 3.78 * Math.Min(estimate.Confidence, .6) - 4.24 * Math.Min(low / buckets, .7)
            - .23 * Math.Min(deviation, 14) + 1.23 * (compared == 0 ? .3 : (double)same / compared);
        _score = Math.Clamp(_score + evidence + (hint > 0 ? 1.2 : hint < 0 ? -.5 : 0), Playing ? -4 : -2, 5);
        Playing = estimate.Confidence >= .05 && _score > (Playing ? -2.5 : hint > 0 ? .8 : 2.2);
    }

    private static PulseEstimate Estimate(ReadOnlySpan<double> db, double start)
    {
        int n = db.Length;
        Span<double> onset = stackalloc double[n];
        onset.Clear();
        double energy = 0;
        for (int i = 3; i < n; i++)
        {
            double rise = Math.Clamp(db[i] - (db[i - 1] + db[i - 2] + db[i - 3]) / 3, 0, 12);
            onset[i - 2] += .25 * rise;
            onset[i - 1] += .5 * rise;
            onset[i] += .25 * rise;
        }
        Span<double> signal = stackalloc double[n];
        double mean = 0;
        for (int i = 0; i < n; i++) mean += onset[i] / n;
        for (int i = 0; i < n; i++) { signal[i] = onset[i] - mean; energy += signal[i] * signal[i]; }
        if (energy < .001) return new(.5, start, 0);
        Span<double> similarity = stackalloc double[193];
        for (int lag = 1; lag < similarity.Length; lag++)
        {
            double product = 0;
            for (int i = lag; i < n; i++) product += signal[i] * signal[i - lag];
            similarity[lag] = product * n / ((n - lag) * energy);
        }
        double period = 30, best = -1, confidence = 0;
        for (int step = 0; step <= 240; step++)
        {
            double length = 24 + step / 10d;
            double match = 0;
            for (int count = 1; count <= 4; count++)
            {
                double lag = length * count;
                int i = Math.Min((int)lag, similarity.Length - 2);
                match += similarity[i] + (lag - i) * (similarity[i + 1] - similarity[i]);
            }
            match /= 4;
            double rank = match - Math.Abs(30 - length) * .001;
            if (rank > best) { best = rank; period = length; confidence = match; }
        }
        double phase = 0, strongest = -1;
        for (int offset = 0; offset < period; offset++)
        {
            double sum = 0;
            int count = 0;
            for (double position = offset; position < n - .5; position += period)
            { sum += onset[(int)Math.Round(position)]; count++; }
            if (sum / count > strongest) { strongest = sum / count; phase = offset; }
        }
        return new(period / Rate, start + (phase + 1) / Rate, Math.Clamp(confidence, 0, 1));
    }
}
