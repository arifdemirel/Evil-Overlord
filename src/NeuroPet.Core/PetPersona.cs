using System.Text.RegularExpressions;

namespace NeuroPet.Core;

public sealed record PetPersona(string Personality = "", string Examples = "")
{
    private static string Normalize(string text) => string.Concat(text.Where(char.IsLetterOrDigit)).ToLowerInvariant();
    private IEnumerable<(string Ask, string Answer)> Pairs()
    {
        foreach (string line in (Examples ?? "").Split('\n'))
        {
            var parts = line.Split("=>", 2, StringSplitOptions.TrimEntries);
            if (parts.Length == 2 && parts.All(t => t.Length > 0 && DialogueLibrary.IsEnglishLine(t)))
                yield return (parts[0], parts[1]);
        }
    }

    public string? Answer(string input)
    {
        string key = Normalize(input);
        return key.Length == 0 ? null : Pairs().FirstOrDefault(p => Normalize(p.Ask) == key).Answer;
    }

    public string Prompt(string role, string fallback, string? facts, string input)
    {
        string voice = !string.IsNullOrWhiteSpace(Personality) ? Personality :
            !string.IsNullOrWhiteSpace(fallback) ? fallback : role switch
            {
                "Eviling" => "Be witty, competitive and mischievous, with a soft spot for your sister Neuro.",
                "Tuteling" => "Be a calm little turtle. Speak in short, dry observations.",
                _ => "Be curious and playful. You love cookies and your sister Evil."
            };
        string prompt = $"You are {role}, a desktop pet. Reply briefly in English. {voice.Trim()}";
        if (facts == null) return prompt;
        var words = Regex.Matches(input.ToLowerInvariant(), "[a-z0-9]{3,}").Select(m => m.Value)
            .Except(new[] { "the", "and", "what", "how", "are", "you", "your", "with", "for", "can", "that" }).ToHashSet();
        int Score(string line) => Regex.Matches(line.ToLowerInvariant(), "[a-z0-9]{3,}").Select(m => m.Value).Intersect(words).Count();
        var relevant = facts.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(DialogueLibrary.IsEnglishLine).Select(f => (Fact: f, Weight: Score(f))).Where(p => p.Weight > 0)
            .OrderByDescending(p => p.Weight).Take(4).Select(p => p.Fact);
        foreach (var line in relevant) prompt += "\nBackground fact: " + line[..Math.Min(line.Length, 400)];
        foreach (var pair in Pairs().OrderByDescending(p => Score(p.Ask)).Take(3))
            prompt += $"\nExample request: {pair.Ask}\nExample reply: {pair.Answer}";
        return prompt;
    }
}
