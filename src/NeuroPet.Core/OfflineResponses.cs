using System.IO;

namespace NeuroPet.Core;

/// <summary>Exact phrase lookup using the pack's authored chat pairs and bilingual aliases.</summary>
public sealed class OfflineResponses
{
    private readonly Dictionary<(string Speaker, string Prompt), string> _answers = new();

    private static string Key(string text) => string.Concat(text.Where(char.IsLetterOrDigit)).ToLowerInvariant();

    public OfflineResponses(string directory)
    {
        string examples = Path.Combine(directory, "neuro_examples.txt");
        string translations = Path.Combine(directory, "neuro_more.tsv");
        if (!File.Exists(examples)) return;
        var english = new Dictionary<(string, string), string>();
        if (File.Exists(translations))
            foreach (string line in File.ReadLines(translations))
            {
                var columns = line.Split('\t');
                if (columns.Length >= 3 && !line.StartsWith('#')) english[(columns[0], columns[1])] = columns[2];
            }

        string section = "";
        foreach (var raw in File.ReadLines(examples))
        {
            string line = raw.Trim();
            if (line.StartsWith('[') && line.EndsWith(']')) { section = line[1..^1]; continue; }
            if (line.StartsWith('#')) continue;
            string[] pair = line.Split(" => ", 2);
            if (pair.Length != 2) continue;
            if (section == "ask.en")
            {
                foreach (string who in new[] { "Neuron", "Eviling" })
                    if (_answers.TryGetValue((who, Key(pair[0])), out var chinese) &&
                        english.TryGetValue((who, chinese), out var answer))
                        Add(who, pair[1], answer);
            }
            else if (section is "Neuron.chat" or "Eviling.chat" or "Neuron.more" or "Eviling.more"
                or "Neuron.chat.en" or "Eviling.chat.en")
                Add(section.Split('.')[0], pair[0], pair[1]);
        }
        // The source pairs are lookup keys for English aliases only.
        foreach (var pair in _answers.Where(a => !DialogueLibrary.IsEnglishLine(a.Key.Prompt) ||
            !DialogueLibrary.IsEnglishLine(a.Value)).ToArray()) _answers.Remove(pair.Key);
    }

    internal IEnumerable<string> EnglishExamples()
    {
        foreach (var group in _answers.GroupBy(kv => kv.Key.Speaker))
        {
            yield return $"[{group.Key}.chat.en]";
            foreach (var pair in group) yield return $"{pair.Key.Prompt} => {pair.Value}";
        }
    }

    private void Add(string who, string questions, string answer)
    {
        foreach (var question in questions.Split(" / "))
        {
            string key = Key(question);
            if (key.Length > 0) _answers.TryAdd((who, key), answer.Trim());
        }
    }

    public string? Reply(string character, string text) =>
        _answers.GetValueOrDefault((PetResources.Speaker(character), Key(text)));
}
