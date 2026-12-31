using System.Globalization;
using System.IO;

namespace NeuroPet.Core;

internal sealed class SingScore
{
    private readonly double[] _beats;
    private readonly char[] _kinds;
    private readonly int[] _since;
    private readonly string _mouth, _neuro, _evil, _rider;

    private SingScore(double[] beats, string big, string mouth, string neuro, string evil, string rider)
    {
        _beats = beats; _mouth = mouth; _neuro = neuro; _evil = evil; _rider = rider;
        _kinds = new char[beats.Length]; _since = new int[beats.Length];
        char kind = 'a'; int from = 0;
        for (int b = 0; b < beats.Length; b++)
        {
            if (kind is 'u' or 'd') { kind = kind == 'u' ? 'b' : 'a'; from = b; }
            else if ((b - from) % 2 == 0) { int i = (b + 1) / 2; bool want = b < beats.Length - 5 && i < big.Length && big[i] == '1'; if (want != (kind == 'b')) { kind = want ? 'u' : 'd'; from = b; } }
            _kinds[b] = kind; _since[b] = from;

        }
    }

    public static SingScore Load(string path)
    {
        double[]? beats = null;
        string big = "", mouth = "", neuro = "", evil = "", rider = "";
        try
        {
            string score = SongPlayer.Sidecar(path, ".sing");
            if (File.Exists(score))
            foreach (string line in File.ReadLines(score))
            {
                if (line.StartsWith("beats=", StringComparison.Ordinal)) beats = line[6..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                else if (line.StartsWith("big=", StringComparison.Ordinal)) big = line[4..].Trim();
                else if (line.StartsWith("mouth=", StringComparison.Ordinal)) mouth = line[6..].Trim();
                else if (line.StartsWith("neuro=", StringComparison.Ordinal)) neuro = line[6..].Trim();
                else if (line.StartsWith("evil=", StringComparison.Ordinal)) evil = line[5..].Trim();
                else if (line.StartsWith("him=", StringComparison.Ordinal)) rider = line[4..].Trim();

            }
        }
        catch (Exception) { beats = null; big = mouth = neuro = evil = rider = ""; }
        if (beats == null || beats.Length < 2 || beats.Any(v => !double.IsFinite(v)) || beats.Zip(beats.Skip(1), (a, b) => b <= a).Any(x => x))
        beats = Enumerable.Range(0, 2400).Select(i => i * 0.55).ToArray();
        return new SingScore(beats, big, mouth, neuro, evil, rider);

    }

    public double Beat(double t)
    {
        int i = Array.BinarySearch(_beats, t);
        if (i < 0) i = ~i - 1;
        i = Math.Clamp(i, 0, _beats.Length - 2);
        return i + (t - _beats[i]) / (_beats[i + 1] - _beats[i]);
    }

    public bool Loud(double time) => _kinds[(int)Math.Clamp(Beat(time), 0, _kinds.Length - 1)] is 'u' or 'b';

    private string MouthTrack(string character, bool duet) =>
        _mouth.Length == 0 || !duet || _neuro.Length == 0 || _evil.Length == 0 ? _mouth :
        PetResources.SocialRole(character) switch { "Neuron" => _neuro, "Eviling" => _evil, _ => _mouth };

    internal (string First, string? Second) Speakers(TimedCaptions.Line line, string lead, string? partner, bool rider)
    {
        int Count(string track)
        {
            int count = 0;
            for (int i = Math.Max(0, (int)Math.Round(line.Start * 25)); i < track.Length && i < line.End * 25; i++)
                if (track[i] is '1' or '2') count++;
            return count;
        }
        int a = Count(MouthTrack(lead, partner != null));
        int b = partner == null ? 0 : Count(MouthTrack(partner, true));
        int c = rider ? Count(_rider) : 0;
        double floor = Math.Max(1, .4 * Math.Max(a, Math.Max(b, c)));
        string? turtle = c >= floor ? "Tuteling" : null;
        if (a >= floor) return (lead, b >= floor ? partner : turtle);
        if (b >= floor) return (partner!, turtle);
        return (turtle ?? lead, null);
    }

    public bool Sounds(double seconds, string character, bool duet)
    {
        string track = MouthTrack(character, duet);
        if (track.Length == 0) return true;
        int i = (int)(seconds * 25);
        for (int sample = Math.Max(0, i - 15); sample < track.Length && sample < i + 25; sample += 3)
            if (track[sample] > '0') return true;
        return false;
    }

    public int RiderMouth(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0) return 0;
        int sample = (int)((seconds + .07) * 25);
        return (uint)sample < _rider.Length && _rider[sample] is '1' or '2' ? _rider[sample] - '0' : 0;
    }

    public string FrameName(double seconds, string character, bool duet = false, bool sway = true, bool smooth = true)
    {
        double t = double.IsFinite(seconds) ? Math.Max(0, seconds + 0.07) : 0;
        double beat = Beat(t);
        int whole = (int)Math.Clamp(Math.Floor(beat), 0, _beats.Length - 1);
        char kind = _kinds[whole];
        double q = Math.Max(0, beat - _since[whole]);
        bool two = kind is 'a' or 'b';
        int frame = Math.Clamp((int)((two ? q % 2 : Math.Min(q, 0.999)) * 12), 0, two ? 23 : 11);
        int sample = (int)Math.Min(t * 25, int.MaxValue);
        string m = MouthTrack(character, duet);
        if (!smooth) frame -= frame % 6;
        if (!sway) { kind = 'a'; frame = 0; }
        int mouth = m.Length == 0 ? "0121120210122100"[sample / 3 % 16] - '0' : sample < m.Length ? m[sample] - '0' : 0;
        return $"sing_{kind}{frame:00}_{Math.Clamp(mouth, 0, 2)}";

    }
}
