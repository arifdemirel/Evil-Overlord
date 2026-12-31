using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace NeuroPet.Core;

/// <summary>Reads a local LRC sidecar next to the selected track.</summary>
public sealed class TimedCaptions
{
    private static readonly Regex Stamp = new(@"\[(\d{1,4}):([0-5]\d(?:\.\d{1,3})?)\]");
    private static readonly Regex Behind = new(@"^(?:\([^()]*\)[\s,.!?~…]*)+$", RegexOptions.NonBacktracking);
    public sealed record Line(double Start, double End, double RevealSeconds, string Text)
    {
        public double Progress(double position) => Math.Clamp((position - Start) / RevealSeconds, 0, 1);
    }
    private Line[] _lead = [], _back = [];
    public static TimedCaptions Load(string track)
    {
        var captions = new TimedCaptions();
        try
        {
            var file = new FileInfo(SongPlayer.Sidecar(track, ".lrc"));
            if (!file.Exists || file.Length > 2_000_000) return captions;
            int offset = 0;
            var rows = File.ReadAllLines(file.FullName);
            var entries = new List<(double At, string Text)>();
            foreach (string row in rows)
                if (row.StartsWith("[offset:", StringComparison.OrdinalIgnoreCase) && row.EndsWith(']'))
                    int.TryParse(row[8..^1], out offset);
            foreach (string row in rows)
            {
                var stamps = Stamp.Matches(row);
                if (stamps.Count == 0) continue;
                string line = row[(stamps[^1].Index + stamps[^1].Length)..].Trim();
                foreach (Match stamp in stamps)
                {
                    double time = int.Parse(stamp.Groups[1].Value, CultureInfo.InvariantCulture) * 60 +
                        double.Parse(stamp.Groups[2].Value, CultureInfo.InvariantCulture) - offset / 1000d;
                    entries.Add((time, line));
                }
            }
            captions.Build(entries);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException) { }
        return captions;
    }

    private void Build(List<(double At, string Text)> entries)
    {
        var ordered = entries.OrderBy(e => e.At).ToArray();
        var back = ordered.Where(e => Behind.IsMatch(e.Text)).ToArray();
        // If most entries use brackets, the file uses them for the main part.
        if (back.Length * 2 > ordered.Count(e => e.Text.Length != 0)) back = [];
        var lead = back.Length == 0 ? ordered : ordered.Where(e => !Behind.IsMatch(e.Text)).ToArray();
        _lead = new Line[lead.Length];
        _back = new Line[back.Length];
        int j = 0;
        for (int i = 0; i < lead.Length; i++)
        {
            var (start, text) = lead[i];
            double end = i + 1 < lead.Length ? Math.Min(lead[i + 1].At, start + 10) : start + 6;
            while (j < back.Length && back[j].At <= start + .8) j++;
            double sung = j < back.Length ? Math.Min(end, back[j].At) : end;
            _lead[i] = new(start, end, Math.Clamp(.7 * (sung - start), .2, 4), text);
        }
        int next = 0, clear = 0;
        for (int i = 0; i < back.Length; i++)
        {
            var (start, text) = back[i];
            while (next < lead.Length && lead[next].At <= start) next++;
            clear = Math.Max(clear, next);
            while (clear < lead.Length && lead[clear].Text.Length > 0) clear++;
            double end = next < lead.Length ? Math.Min(start + 6, lead[next].At) : start + 6;
            end = Math.Max(end, start + Math.Clamp(text.Length * .085, 2, 6));
            if (clear < lead.Length) end = Math.Min(end, lead[clear].At);
            if (i + 1 < back.Length) end = Math.Min(end, back[i + 1].At);
            _back[i] = new(start, end, Math.Clamp(.7 * (end - start), .2, 4), text);
        }
    }

    public Line? Cue(double seconds, bool backing = false)
    {
        var lines = backing ? _back : _lead;
        int lo = 0, hi = lines.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (lines[mid].Start <= seconds) lo = mid + 1;
            else hi = mid;
        }
        if (lo == 0) return null;
        var line = lines[lo - 1];
        return line.Text.Length == 0 || seconds >= line.End ? null : line;
    }

    public string At(double seconds) => Cue(seconds)?.Text ?? "";
}
