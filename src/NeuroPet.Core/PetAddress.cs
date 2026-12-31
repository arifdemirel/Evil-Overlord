using System.Text.RegularExpressions;

namespace NeuroPet.Core;

/// <summary>Recognize a direct address without changing names inside free-form messages or song titles.</summary>
public sealed record PetAddress(string Target, string Text)
{
    public bool All => Target == "Everyone";
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["evil"] = "Eviling", ["evil neuro"] = "Eviling", ["evil-sama"] = "Eviling", ["evil neuro-sama"] = "Eviling",
        ["eviling"] = "Eviling", ["neuro"] = "Neuron", ["neuro-sama"] = "Neuron", ["neuron"] = "Neuron",
        ["tutel"] = "Tuteling", ["turtle"] = "Tuteling", ["tuteling"] = "Tuteling", ["vedal"] = "Tuteling",
        ["weuron"] = "Weuron", ["vedaling"] = "Vedaling", ["neuroling"] = "Neuroling",
        ["evil neuroling"] = "Evil Neuroling", ["broken neuron"] = "Broken Neuron",
        ["evil classic"] = "Eviling Classic", ["eviling classic"] = "Eviling Classic",
        ["neuro classic"] = "Neuron Classic", ["neuron classic"] = "Neuron Classic", ["weuron classic"] = "Weuron Classic",
        ["you guys"] = "Everyone", ["you two"] = "Everyone", ["you both"] = "Everyone", ["you all"] = "Everyone",
        ["girls"] = "Everyone", ["sisters"] = "Everyone", ["y'all"] = "Everyone",
        ["everyone"] = "Everyone", ["everybody"] = "Everyone", ["both of you"] = "Everyone", ["all of you"] = "Everyone"
    };

    public static PetAddress? Parse(string input)
    {
        string trimmed = input.Trim();
        if (trimmed.Length is 0 or > 2048) return null;
        string line = Greeting.Replace(trimmed, "");
        if (ThirdPerson.Match(line) is { Success: true } question && Resolve(question.Groups["name"].Value) is { } subject)
            return new(subject, "what are you doing");
        if (GroupQuestion.IsMatch(line)) return new("Everyone", "what are you doing");

        // Try a full name before a short one, e.g. "Evil Classic" before "Evil".
        for (int i = Math.Min(20, line.Length - 1); i > 0; i--)
        {
            if (line[i] is not (' ' or ',' or ':' or '!')) continue;
            string? target = Resolve(line[..i].TrimEnd());
            if (target == null) continue;
            string text = line[i..].TrimStart(' ', ',', ':', '!');
            if (text.Length == 0) return null;
            if (line[i] is ',' or ':' || Direct.IsMatch(text)) return new(target, text);
        }
        int comma = line.LastIndexOf(',');
        if (comma <= 0) return null;
        var to = Resolve(line[(comma + 1)..].Trim().TrimEnd('!', '?', '.'));
        var request = line[..comma].TrimEnd();
        if (to == null || !Direct.IsMatch(request) || Payload.IsMatch(request)) return null;
        return new(to, request);
    }

    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly Regex Greeting = new(@"^(?:hey|yo|hi|okay|ok|oh|hello)[,! ]+", Options);
    private static readonly Regex Direct = new(
        @"^(?:can you|could you|will you|would you|would you mind|please|pls|hey|what|what's|whatcha|wyd|where|are you|how are you|come|sit|lie|lay|stand|dance|boogie|stop|follow|chase|sleep|nap|go to|wake|play|go (?:and )?play|sing|say cheese|smile|pose|snap|save|record|clip|hug|cuddle|give|wear|put on|take off|remove|use|tell|throw|hurl|toss|transform|clone|talk|chat|do|be|keep|stay|quiet|focus|set|remind|show|take|hide|jump|climb|good night|status|help)\b", Options);
    private static readonly Regex Payload = new(
        @"\b(?:sing|queue|called|named|remind|tell|set|call me|remember|i like|i love)\b", Options);
    private static readonly Regex ThirdPerson = new(
        @"^(?:(?:what's|what is|what are) (?<name>[a-z -]+?) (?:doing|up to|playing)|(?:where is|where's) (?<name>[a-z -]+?)|is (?<name>[a-z -]+?) (?:sleeping|asleep|awake|busy|resting|there))(?: right now| now)?[?!.]*$", Options);
    private static readonly Regex GroupQuestion = new(
        @"^(?:what are|where are) (?:you guys|you both|you two|both of you|you girls|you all)(?: doing| up to| playing)?(?: right now| now)?[?!.]*$", Options);
    private static string? Resolve(string name)
    {
        if (Names.TryGetValue(name, out var exact)) return exact;
        // Restrict corrections to common slips in the address, never touch the message.
        return name.ToLowerInvariant() switch
        {
            "neruo" or "nuero" or "neuroo" or "nueron" or "nwero" => "Neuron",
            "evli" or "eivl" or "evill" or "evl" or "evilng" => "Eviling",
            "tutle" or "tutell" or "turtel" or "tutelng" => "Tuteling",
            _ => null
        };
    }

    public int Pick(IReadOnlyList<string> characters, int preferred = -1)
    {
        if (All) return -1;
        var exact = Enumerable.Range(0, characters.Count).Where(i =>
            characters[i].Equals(Target, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (exact.Length > 0) return exact.Contains(preferred) ? preferred : exact[0];
        // Base-character mentions also work for the selected Classic art.
        // Exact variant names never silently fall back to a different one.
        if (Target is not ("Neuron" or "Eviling" or "Tuteling")) return -1;
        var variants = Enumerable.Range(0, characters.Count).Where(i =>
            PetResources.Speaker(characters[i]) == Target).ToArray();
        return variants.Contains(preferred) ? preferred : variants.Length > 0 ? variants[0] : -1;
    }
}