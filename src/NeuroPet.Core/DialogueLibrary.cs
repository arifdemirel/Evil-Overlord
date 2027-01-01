using System.IO;
// Parses the original dialogue file (assets/data/neuro_lines.txt):
// sections like [Neuron.idle], one line per utterance. Picks a random line
// from a category without repeating until the category is exhausted.
namespace NeuroPet.Core;

public sealed class DialogueLibrary
{
    private readonly Dictionary<string, List<string>> _lines = new();
    private readonly Dictionary<string, Queue<string>> _shuffled = new();
    private readonly Dictionary<(string, string), string> _english = new();
    private readonly Random _rng = new();

    public DialogueLibrary(string path, string? translationsPath = null, bool events = false)
    {
        if (translationsPath != null && File.Exists(translationsPath))
        {
            foreach (var raw in File.ReadLines(translationsPath))
            {
                var cols = raw.Split('\t');
                if (cols.Length >= 3 && !raw.StartsWith('#') && cols[1].Length > 0 && cols[2].Length > 0)
                    _english[(cols[0], cols[1].Trim())] = cols[2].Trim();
            }
        }
        IEnumerable<string> lines = File.Exists(path) ? File.ReadLines(path) : [];
        if (events && typeof(DialogueLibrary).Assembly.GetManifestResourceStream("NeuroPet.events.txt") is { } stream)
        {
            using var reader = new StreamReader(stream);
            lines = lines.Concat(reader.ReadToEnd().Split('\n'));
        }
        if (events && Path.GetDirectoryName(path) is { } directory &&
            File.Exists(Path.Combine(directory, "events.txt")) &&
            !typeof(DialogueLibrary).Assembly.GetManifestResourceNames().Contains("NeuroPet.events.txt"))
            lines = lines.Concat(File.ReadLines(Path.Combine(directory, "events.txt")));
        string? section = null;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (line.StartsWith('[') && line.EndsWith(']'))
            { section = line[1..^1]; continue; }
            if (section != null && !string.IsNullOrWhiteSpace(line))
            {
                if (!_lines.TryGetValue(section, out var list)) _lines[section] = list = new();
                list.Add(line);
            }
        }
        if (!_lines.TryGetValue("Topics", out var topics)) return;
        foreach (var topic in topics)
        {
            int i = topic.IndexOf('=');
            if (i < 1) continue;
            foreach (string key in topic[(i+1)..].Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                if (key.StartsWith('@')) continue;
                bool exact = key.StartsWith('=');
                if (key != "=") _topics.Add((exact ? key[1..] : key, exact, "desktop." + topic[..i].Trim()));
            }
        }
    }

    private readonly List<(string Word, bool Exact, string Category)> _topics = new();
    private static readonly string[] PrivateTitles = ["incognito", "inprivate", "private browsing", "private window",
        "password", "proton pass", "bitwarden", "keepass", "online banking", "bank account", "banking", "lastpass"];
    public bool HasCategory(string key) => _lines.ContainsKey(key);
    public string? WindowTopic(string title, string exclusions = "")
    {
        if (PrivateTitle(title, exclusions)) return null;
        foreach (var rule in _topics)
            if (rule.Exact ? title.Equals(rule.Word, StringComparison.OrdinalIgnoreCase) :
                title.Contains(rule.Word, StringComparison.OrdinalIgnoreCase)) return rule.Category;
        return null;
    }

    public static bool PrivateTitle(string title, string exclusions) =>
        string.IsNullOrWhiteSpace(title) ||
        PrivateTitles.Any(word => title.Contains(word, StringComparison.OrdinalIgnoreCase)) ||
        !string.IsNullOrWhiteSpace(exclusions) && exclusions.Split([',', '\n'],
            StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Any(word => title.Contains(word, StringComparison.OrdinalIgnoreCase));

    public static string DropTopic(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return "drop.other";
        if (paths.Count >= 4) return "drop.many";
        string name = Path.GetFileName(paths[0]).ToLowerInvariant();
        if (Path.EndsInDirectorySeparator(paths[0])) return "drop.folder";
        if (name.Contains("neuro") || name.Contains("evil")) return "drop.us";
        string topic = Path.GetExtension(name) switch
        {
            ".jpg" or ".jpeg" or ".png" or ".gif" or ".webp" or ".svg" or ".bmp" or ".psd" or ".avif" or ".ico" or ".heic" or ".tif" or ".tiff" or ".clip" or ".kra" => "picture",
            ".mp3" or ".wav" or ".flac" or ".m4a" or ".ogg" or ".aac" or ".wma" or ".mid" or ".opus" or ".mp2" or ".ape" => "music",
            ".mp4" or ".mov" or ".mkv" or ".avi" or ".webm" or ".wmv" or ".flv" or ".m4v" => "video",
            ".xlsx" or ".xls" or ".csv" or ".ods" or ".numbers" => "sheet",
            ".ppt" or ".pptx" or ".odp" or ".key" => "slides",
            ".py" or ".cs" or ".java" or ".cpp" or ".ts" or ".js" or ".c" or ".html" or ".json" or ".xml" or ".ps1" or ".css" or ".go" or ".rs" or ".lua" or
                ".jsx" or ".tsx" or ".h" or ".hpp" or ".rb" or ".php" or ".sh" or ".bat" or ".htm" or ".yaml" or ".yml" or
                ".sql" or ".ipynb" or ".kt" or ".swift" or ".toml" or ".ini" => "code",
            ".zip" or ".rar" or ".7z" or ".gz" or ".tar" or ".iso" or ".xz" => "zip",
            ".exe" or ".dll" or ".msi" or ".jar" or ".apk" => "program",
            ".lnk" or ".url" => "link",
            ".doc" or ".docx" or ".txt" or ".md" or ".pdf" or ".epub" or ".rtf" or ".odt" or ".hwp" or ".pages" or ".tex" => "text",
            _ => "other"
        };
        if (topic is not ("program" or "link" or "zip" or "music" or "video") &&
            System.Text.RegularExpressions.Regex.IsMatch(name, @"final|_v[0-9]{1,2}\b|\([123]\)")) return "drop.final";
        return "drop." + topic;
    }

    public string? Next(string category) => Draw(category) is { } line ? English(category.Split('.')[0], line) : null;

    private string? Draw(string category)
    {
        if (!_lines.TryGetValue(category, out var lines) || lines.Count == 0) return null;
        if (!_shuffled.TryGetValue(category, out var queue) || queue.Count == 0)
        {
            var copy = lines.OrderBy(_ => _rng.Next()).ToList();
            queue = new Queue<string>(copy);
            _shuffled[category] = queue;
        }
        return queue.Dequeue();
    }

    public IReadOnlyList<(string Speaker, string Text)> Script(string section, bool turtle = false)
    {
        if (!_lines.TryGetValue(section, out var options)) return [];
        for (int i = 0; i < options.Count; i++)
        {
            if (Draw(section) is not string script) break;
            var lines = new List<(string Speaker, string Text)>();
            foreach (string part in script.Split('|'))
            {
                string line = part.Trim();
                if (line.Length <= 2 || line[1] != ':') continue;
                string? speaker = line[0] switch { 'N' => "Neuron", 'E' => "Eviling", 'T' when turtle => "Tuteling", _ => null };
                if (speaker == null || English(speaker, line[2..].Trim()) is not { Length: > 0 } text)
                {
                    // Never play half of a script when a voice or translation is missing.
                    lines.Clear();
                    break;
                }
                lines.Add((speaker, text));
            }
            if (lines.Count != 0) return lines;
        }
        return [];
    }

    // Script guard for imported text. Keep punctuation, emoji and accented
    // Latin names. This cannot identify a language from Latin spelling alone.
    public static bool IsEnglishLine(string text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value <= 0x024f || !System.Text.Rune.IsLetter(rune)) continue;
            if (rune.Value is >= 0x1e00 and <= 0x1eff or >= 0xfb00 and <= 0xfb06) continue;
            return false;
        }
        return true;
    }

    private string? English(string speaker, string line)
    {
        var text = _english.GetValueOrDefault((speaker, line), line);
        return IsEnglishLine(text) ? text : null;
    }
}
