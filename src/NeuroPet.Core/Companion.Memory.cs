using System.Globalization;
using System.Text.RegularExpressions;

namespace NeuroPet.Core;

public sealed partial class Companion
{
    public List<string> Dislikes { get; set; } = new();
    public List<string> Notes { get; set; } = new();
    public bool RememberFacts { get; set; } = true;
    private DateTimeOffset _confirmClearUntil;

    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    private static readonly Regex PrivateText = new(
        @"\b(?:pin|pass(?:word|code|phrase)|private key|api[ _-]?key|secret key|access token|seed phrase|recovery phrase|credit card|card number|social security|ssn|verification code|one.time code)\b|(?:[0-9][ -]?){13,19}|[a-zA-Z0-9_-]{36,}",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Fact = new(
        @"^(?:(?:actually|by the way|also|well|oh|btw)[, ]+)?(?:" +
        @"(?<name>call me|my name is|my name's|my nickname is|i'm called|i am called|i go by|people call me)|" +
        @"(?<birthday>my (?:birthday|bday) is(?: on)?|i was born on)|" +
        @"(?<like>i (?:really |absolutely |also )?(?:like|love|enjoy|prefer)|my favou?rite(?: [a-z]+)? is)|" +
        @"(?<dislike>i (?:really |absolutely |also )?(?:hate|dislike|can't stand|don't like|do not like))" +
        @") +(?<value>.+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Note = new(
        @"^(?:remember|memorize|note|keep in mind|don't forget)(?: this| that| down)?[:, ]+(?<value>.+)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public void ClearFacts()
    {
        Nickname = "";
        Likes.Clear();
        Dislikes.Clear();
        Notes.Clear();
        _confirmClearUntil = default;
    }

    private static string? ParseBirthday(string text)
    {
        if (PetEvents.Birthday(text) is { Length: > 0 } simple) return simple;
        string date = Regex.Replace(text.Replace(",", ""), @"(?<=[0-9])(?:st|nd|rd|th)\b", "", RegexOptions.IgnoreCase);
        bool year = Regex.IsMatch(date, @"\b[0-9]{4}$");
        if (!DateOnly.TryParseExact(year ? date : date + " 2000",
            ["MMM d yyyy", "MMMM d yyyy", "d MMM yyyy", "d MMMM yyyy"], English, DateTimeStyles.AllowWhiteSpaces, out var day)
            || day.Year < 1900) return null;
        return day.ToString(year ? "yyyy-MM-dd" : "MM-dd", CultureInfo.InvariantCulture);
    }

    public static string BirthdayLabel(string birthday)
    {
        if (PetEvents.Birthday(birthday) is not { Length: > 0 } value) return "";
        var day = DateOnly.ParseExact(value.Length == 5 ? "2000-" + value : value, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        return day.ToString(value.Length == 5 ? "MMMM d" : "MMMM d, yyyy", English);
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private string? MemoryRequest(string text, DateTimeOffset now, PetSettings? settings)
    {
        string line = text.Replace('’', '\'');
        string key = line.ToLowerInvariant();
        if (_confirmClearUntil > now)
        {
            _confirmClearUntil = default;
            if (key is "yes" or "yes forget everything" or "yes, forget everything")
            {
                ClearFacts();
                if (settings != null) settings.Birthday = "";
                return "Cleared your personal memories and birthday.";
            }
            if (key is "no" or "cancel" or "never mind") return "I'll keep your memories.";
        }
        if (key is "forget everything" or "clear all memories" or "forget everything about me")
        {
            _confirmClearUntil = now.AddSeconds(45);
            return "Clear your name, preferences, notes and birthday? Reply yes or no within 45 seconds. Reminders and diary entries stay.";
        }
        if (key == "forget me") { ClearFacts(); return "Your name, preferences and notes are cleared."; }
        if (key is "forget my name" or "stop using my name" or "forget my nickname") { Nickname = ""; return "Name cleared."; }
        if (key is "forget my likes" or "forget what i like") { Likes.Clear(); return "Likes cleared."; }
        if (key is "forget my dislikes" or "forget what i dislike") { Dislikes.Clear(); return "Dislikes cleared."; }
        if (key is "forget my notes" or "clear my notes") { Notes.Clear(); return "Notes cleared."; }
        if (key == "forget my birthday" && settings != null) { settings.Birthday = ""; return "Birthday cleared."; }
        if (key is "turn off memory" or "disable memory") { RememberFacts = false; return "Personal memory paused. Saved facts are still available in Manage memories."; }
        if (key is "turn on memory" or "enable memory") { RememberFacts = true; return "Personal memory is on."; }
        if (key.StartsWith("forget ") && key.Length > 7)
        {
            string item = Regex.Replace(line[7..], @"^(?:that i (?:like|love|hate|dislike)|about|the note) +", "", RegexOptions.IgnoreCase);
            int removed = Likes.RemoveAll(x => Same(x, item)) + Dislikes.RemoveAll(x => Same(x, item)) + Notes.RemoveAll(x => Same(x, item));
            return removed == 0 ? "No matching memory. Check Manage memories for the exact wording." : "Memory removed.";
        }
        string? query = key switch
        {
            "what do you remember" or "what do you know about me" or "what do you remember about me" or "list memories" =>
                (Recall() + (settings?.Birthday.Length > 0 ? $" Your birthday is {BirthdayLabel(settings.Birthday)}." : "")).Trim(),
            "what's my name" or "what is my name" or "remember my name" or "who am i" or "do you remember my name" or "say my name" =>
                Nickname.Length > 0 ? $"I call you {Nickname}." : "",
            "when's my birthday" or "when is my birthday" or "remember my birthday" or "do you remember my birthday" =>
                settings?.Birthday.Length > 0 ? $"Your birthday is {BirthdayLabel(settings.Birthday)}." : "",
            "what do i like" or "what do i love" or "what are my likes" =>
                Likes.Count > 0 ? $"You like {string.Join(", ", Likes)}." : "",
            "what do i dislike" or "what do i hate" or "what are my dislikes" =>
                Dislikes.Count > 0 ? $"You dislike {string.Join(", ", Dislikes)}." : "",
            "my notes" or "list notes" or "what are my notes" or "what did i ask you to remember" => string.Join("\n", Notes),
            _ => null
        };
        if (query != null) return !RememberFacts ? "Personal memory is paused." :
            query.Length > 0 ? query : "I don't have that saved yet.";
        if (line.Length > 512) return null;
        var note = Note.Match(line);
        string content = note.Success ? note.Groups["value"].Value.Trim() : line;
        var fact = Fact.Match(content);
        if (!fact.Success && !note.Success) return null;
        if (!RememberFacts) return "Personal memory is paused.";
        if (PrivateText.IsMatch(line)) return "I won't save sensitive information in the local memory file.";
        string value = fact.Success ? fact.Groups["value"].Value.Trim() : content;
        if (string.IsNullOrWhiteSpace(value) || value.Length > 160) return "Use 1 to 160 characters for a memory.";
        if (fact.Groups["name"].Success)
        {
            if (Regex.IsMatch(value, @"^(?:back|later|at|in|when|tomorrow|tonight|today)\b", RegexOptions.IgnoreCase)) return null;
            if (value.Length > 40) return "Choose a name up to 40 characters.";
            Nickname = value;
            return $"Okay, {Nickname}!";
        }
        if (fact.Groups["birthday"].Success)
        {
            if (settings == null) return "Set your birthday in Settings.";
            if (ParseBirthday(value) is not { } birthday) return "Try “my birthday is March 5” or use YYYY-MM-DD.";
            settings.Birthday = birthday;
            return $"Your birthday is {BirthdayLabel(birthday)}.";
        }
        if (!fact.Success)
        {
            if (Regex.IsMatch(content, @"^(?:to|me|when|what|how|us|everything|anything|it|that|this|about)\b", RegexOptions.IgnoreCase))
                return null;
            if (Notes.Any(x => Same(x, value))) return "I already have that note.";
            if (Notes.Count >= 50) return "Delete a note first. You have 50 saved.";
            Notes.Add(value);
            return "Saved a local note.";
        }
        if (Regex.IsMatch(value, @"\b(?:you|your|yours|yourselves)\b|[,!;?]", RegexOptions.IgnoreCase)) return null;
        if (value.ToLowerInvariant() is "neuro" or "evil" or "tutel") return null;
        bool like = fact.Groups["like"].Success;
        var list = like ? Likes : Dislikes;
        if (value.Length > 100) return "Keep that preference under 101 characters.";
        if (list.Any(x => Same(x, value))) return "I already remember that.";
        if (list.Count >= 20) return "Remove a preference first. You have 20 saved in this list.";
        (like ? Dislikes : Likes).RemoveAll(x => Same(x, value));
        list.Add(value);
        return $"I'll remember you {(like ? "like" : "dislike")} {value}.";
    }
}
