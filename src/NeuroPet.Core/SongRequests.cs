using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace NeuroPet.Core;

// Use catalog metadata only for ranking. Only the caller's indexed paths can be returned.
public static class SongRequests
{
    private static readonly Regex Annotation = new(@"\([^)]*\)", RegexOptions.NonBacktracking);
    private static readonly Regex Words = new(@"[^\p{L}\p{N}]+", RegexOptions.NonBacktracking);

    private static readonly Regex Version = new(@"\b(?:instrumental|karaoke|live|concert|remix|acoustic|sped up|slowed|cover|piano|nightcore|unplugged|medley|stream audio)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    internal static string Plain(string value)
    {
        try
        {
            return Words.Replace(Annotation.Replace(value.Normalize(NormalizationForm.FormKC).ToLowerInvariant(), " "), " ").Trim();
        }
        catch (ArgumentException) { return ""; }
    }

    private static readonly Regex Ending = new(@"ing\b", RegexOptions.NonBacktracking);
    private static readonly Regex OriginalArtist = new(@"\b(?:neuro|evil|vedal)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private static string Singer(string name) => Plain(name) switch
    {
        "neuro" or "neuro sama" or "neurosama" or "neuron" or "weuron" => "neuro",
        "evil" or "evil neuro" or "evil neuro sama" or "evil sama" or "eviling" => "evil",
        "vedal" or "tuteling" or "tutel" => "vedal",
        var other => other
    };

    private static string[] Voices(string names) => names.Split(['&', ',', '+'], StringSplitOptions.TrimEntries |
        StringSplitOptions.RemoveEmptyEntries).Select(Singer).Distinct().Order(StringComparer.Ordinal).ToArray();

    public static bool By(string names, string? account) =>
        !string.IsNullOrEmpty(account) && Voices(names).Contains(Singer(account));

    private static int TitleScore(string title, string query)
    {
        if (query.Length == 0) return 0;
        if (title == query) return 10;
        return query.Length >= 4 && (" " + title + " ").Contains(" " + query + " ", StringComparison.Ordinal) ? 5 : 0;
    }

    public static KaraokeEntry? Best(IEnumerable<KaraokeEntry> results, string query, string? account)
    {
        string words = Plain(query);
        string version = Version.Match(query).Value;
        int best = 0;
        KaraokeEntry? choice = null;
        foreach (var hit in results)
        {
            if (!string.Equals(Version.Match(hit.Title).Value, version, StringComparison.OrdinalIgnoreCase)) continue;
            int rank = TitleScore(Plain(hit.Title), words);
            if (rank == 0) continue;
            if (By(hit.Singers, account)) rank += 3;
            if (rank <= best) continue;
            best = rank;
            choice = hit;
        }
        return choice;
    }

    public sealed record Recording(string Path, string Title, string Singers, string? Id)
    {
        public string Label => System.IO.Path.GetFileNameWithoutExtension(Path);
        public string Details => System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(Path)) ?? "";
    }

    public static Recording Describe(string file)
    {
        string name = Path.GetFileNameWithoutExtension(file);
        if (name.EndsWith(" (Vocals)", StringComparison.OrdinalIgnoreCase)) name = name[..^9];
        int dash = name.IndexOf(" - ", StringComparison.Ordinal);
        string? folder = Path.GetFileName(Path.GetDirectoryName(file));
        string? id = folder?.StartsWith("request-", StringComparison.Ordinal) == true && folder.LastIndexOf('_') > 8
            ? folder[8..folder.LastIndexOf('_')] : null;
        return new(file, dash < 1 ? name : name[(dash + 3)..], dash < 1 ? "" : name[..dash], id);
    }

    public static string? Match(KaraokeEntry entry, IEnumerable<string> files,
        Func<string, double?>? seconds = null, CancellationToken token = default)
    {
        string title = Ending.Replace(Plain(entry.Title), "in");
        string variant = Version.Match(entry.Title).Value;
        bool original = OriginalArtist.IsMatch(entry.Artists) ||
            variant.ToLowerInvariant() is "live" or "concert" or "stream audio";
        string[] performers = Voices(entry.Singers);
        string? exact = null, unlabelled = null, partial = null;
        bool multiple = false;
        foreach (var path in files)
        {
            token.ThrowIfCancellationRequested();
            var song = Describe(path);
            if (song.Id == entry.Id) return path;
            if (song.Id is not (null or "personal") || title.Length == 0 ||
                !title.Equals(Ending.Replace(Plain(song.Title), "in"), StringComparison.Ordinal) ||
                !string.Equals(Version.Match(song.Title).Value, variant, StringComparison.OrdinalIgnoreCase)) continue;
            var voices = Voices(song.Singers);
            double? duration = entry.Seconds > 0 ? seconds?.Invoke(path) : null;
            double difference = duration.HasValue ? Math.Abs(duration.Value - entry.Seconds) : double.PositiveInfinity;
            if (!original && duration.HasValue && difference > 12) continue;
            if (performers.SequenceEqual(voices) && voices.Length > 0) exact ??= path;
            else if (original && difference <= 2 && voices.Any(v => (v is "neuro" or "evil") && performers.Contains(v)))
                partial ??= path;
            else if (song.Singers.Length == 0)
            {
                multiple |= unlabelled != null;
                unlabelled = path;
            }
        }
        return exact ?? partial ?? (multiple ? null : unlabelled);
    }

    public static IReadOnlyList<Recording> Rank(IEnumerable<string> paths, string query, string? account, int limit = 100)
    {
        var words = Plain(query);
        var variant = Version.Match(query).Value;
        int Score(Recording song)
        {
            if (string.IsNullOrWhiteSpace(query)) return 1;
            if (words.Length == 0) return 0;
            string title = Plain(song.Title);
            int score = TitleScore(title, words);
            if (score == 0 && Plain(song.Label) == words) score = 10;
            if (score == 0 && (title.Contains(words) || Plain(song.Label).Contains(words))) score = 1;
            if (score == 0) return 0;
            int version = string.Equals(Version.Match(song.Title).Value, variant, StringComparison.OrdinalIgnoreCase) ? 0 : -5;
            return Math.Max(1, score + version + (By(song.Singers, account) ? 3 : 0));
        }
        return paths.Select(Describe).Select(song => (song, score: Score(song)))
            .Where(p => p.score > 0).OrderByDescending(p => p.score).ThenBy(p => p.song.Title.Length)
            .ThenBy(p => p.song.Label, StringComparer.OrdinalIgnoreCase).Take(limit).Select(p => p.song).ToArray();
    }

    public static string? Any(IReadOnlyList<string> files, string? account)
    {
        if (files.Count == 0) return null;
        int seen = 0;
        string? choice = null;
        if (account != null)
            foreach (var path in files)
                if (By(Describe(path).Singers, account) && Random.Shared.Next(++seen) == 0) choice = path;
        return choice ?? files[Random.Shared.Next(files.Count)];
    }

    public static string? Choose(IReadOnlyList<Recording> rows, string query)
    {
        if (rows.Count == 0) return null;
        if (!string.Equals(Version.Match(rows[0].Title).Value, Version.Match(query).Value, StringComparison.OrdinalIgnoreCase))
            return null;
        if (rows.Count == 1 || Plain(rows[0].Title) == Plain(query) || Plain(rows[0].Label) == Plain(query))
            return rows[0].Path;
        return null;
    }

    public static bool CanSend(string query) => query.Trim().Length is >= 2 and <= 60 &&
        !query.Any(char.IsControl) && !query.Contains("://") && query.IndexOfAny(['@', '\\']) < 0 && Plain(query).Length > 0;
}
