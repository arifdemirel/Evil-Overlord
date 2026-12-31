using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NeuroPet.Core;

public record PetCommand(string Action, string Argument = "")
{
    public bool HideTogether(bool addressed) => Action == "hideAll" || Action == "hide" && !addressed;
}

/// <summary>Shared across pets. Only explicit memories, timers and interaction counts are stored.</summary>
public sealed partial class Companion
{
    public string Nickname { get; set; } = "";
    public List<string> Likes { get; set; } = new();
    public List<Reminder> Reminders { get; set; } = new();
    public DateTimeOffset? FocusUntil { get; set; }
    public DateTimeOffset? FocusStarted { get; set; }
    public DateTimeOffset? BreakUntil { get; set; }
    public int LastFocusSeconds { get; set; } = 1500;
    public string FocusPrompt { get; set; } = "";
    public int FocusMinutesLogged { get; set; }
    public DateTimeOffset? QuietUntil { get; set; }
    public Dictionary<string, int> Affection { get; set; } = new();
    public PetJournal Journal { get; set; } = new();
    public int Cookies { get; set; }
    public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "companion.json");

    public static Companion Load(string? path = null)
    {
        try
        {
            var data = JsonSerializer.Deserialize<Companion>(File.ReadAllText(path ?? DefaultPath));
            if (data is { Nickname: not null, Likes: not null, Reminders: not null, Affection: not null })
            {
                if (data.Journal is not { Balances: not null, Days: not null, Songs: not null }) data.Journal = new();
                data.Dislikes ??= new();
                data.Notes ??= new();
                foreach (var list in new[] { data.Likes, data.Dislikes, data.Notes }) list.RemoveAll(string.IsNullOrWhiteSpace);
                data.Reminders.RemoveAll(r => r == null || string.IsNullOrWhiteSpace(r.Text));
                data.Reminders.Sort((a, b) => a.Due.CompareTo(b.Due));
                return data;
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        return new();
    }

    public bool Save(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(this));
            File.Move(path + ".tmp", path, true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public bool Silent(DateTimeOffset now) => FocusUntil > now || QuietUntil > now;

    public void SetDiaryRecording(bool enabled, DateTimeOffset now)
    {
        if (Journal.RecordingEnabled == enabled) return;
        // Account for elapsed work under the old preference; never backfill paused minutes.
        LogFocus(now);
        Journal.RecordingEnabled = enabled;
    }

    private void LogFocus(DateTimeOffset now)
    {
        if (FocusStarted is not { } start || FocusUntil is not { } end) return;
        int minutes = (int)((now < end ? now : end) - start).TotalMinutes;
        if (minutes <= FocusMinutesLogged) return;
        Journal.Count("Focus minutes", minutes - FocusMinutesLogged);
        FocusMinutesLogged = minutes;
    }

    private void StopFocus(DateTimeOffset now)
    {
        LogFocus(now);
        FocusStarted = FocusUntil = BreakUntil = null;
        FocusPrompt = "";
        FocusMinutesLogged = 0;
    }

    internal string? PendingTask;
    internal string PendingSpeaker = "";
    internal DateTimeOffset QuestionUntil;
    private Reminder? _lastAlert;
    private DateTimeOffset _lastAt;

    public void Dismiss(Reminder item) { if (ReferenceEquals(_lastAlert, item)) _lastAlert = null; }
    public event Action<Reminder>? Snoozed;
    internal bool CanSnooze(DateTimeOffset now) => _lastAlert != null && now - _lastAt < TimeSpan.FromMinutes(30);
    public string Snooze(DateTimeOffset now, int seconds, Reminder? alert = null)
    {
        if (alert == null && !CanSnooze(now)) return "No recent reminder to snooze.";
        var item = alert ?? _lastAlert!;
        if (seconds is < 1 or > 2678400) return "Choose a time between one second and 31 days.";
        var result = AddReminder(new(now.AddSeconds(seconds), item.Text, Speaker: item.Speaker));
        if (result.StartsWith("Scheduled"))
        {
            Dismiss(item);
            if (alert == null) Snoozed?.Invoke(item);
        }
        return result;
    }

    public string AddReminder(Reminder item)
    {
        if (Reminders.Count >= 200) return "You have 200 reminders. Cancel one first.";
        if (item.Text.Length > 200) return "Keep the reminder under 201 characters.";
        if (string.IsNullOrWhiteSpace(item.Text)) return "Give your reminder a name.";
        int index = Reminders.FindIndex(r => r.Due > item.Due);
        Reminders.Insert(index < 0 ? Reminders.Count : index, item);
        return "Scheduled " + item.Label();
    }

    public IEnumerable<string> TakeDue(DateTimeOffset now, Action<Reminder>? onReminder = null, uint? idleMs = null,
        bool remindersEnabled = true)
    {
        if (QuietUntil <= now) QuietUntil = null;
        if (FocusUntil <= now)
        {
            StopFocus(now);
            FocusPrompt = "work";
            Journal.Count("Focus rounds");
            Journal.Earn();
            yield return "Focus finished. Time for a break!";
        }
        else if (BreakUntil <= now)
        {
            BreakUntil = null;
            FocusPrompt = "break";
            yield return "Break finished. Ready for another round?";
        }
        else LogFocus(now);
        while (Reminders.Count > 0 && Reminders[0].Due <= now)
        {
            var alert = Reminders[0];
            Reminders.RemoveAt(0);
            if (alert.Next(now, TimeZoneInfo.Local) is { } next)
            {
                AddReminder(next);
                if (now - alert.Due > TimeSpan.FromMinutes(2) || alert.Repeat == "interval" && idleMs > 600000) continue;
            }
            if (!remindersEnabled) continue;
            _lastAlert = alert;
            _lastAt = now;
            onReminder?.Invoke(alert);
            yield return "Reminder: " + alert.Text;
        }
    }

    public void Pet(string character) => Affection[character] = Math.Min(100, Affection.GetValueOrDefault(character, 50) + 1);

    public string Address(string line, PetSettings? settings = null)
    {
        var style = settings?.AddressStyle ?? AddressStyle.RememberedName;
        if (style is AddressStyle.Original or AddressStyle.Human) return line;
        string? custom = style switch
        {
            AddressStyle.Custom => AddressPreferences.Clean(settings?.CustomAddress),
            AddressStyle.Swarm or AddressStyle.Boss => null,
            _ => RememberFacts ? Nickname : ""
        };
        if (custom != null && string.IsNullOrWhiteSpace(custom)) return line;
        return Regex.Replace(line, @"\b(?:our|the|my) human\b(?! (?:being|race|kind|body|hand|language|world|way|life|error|voice|brain|mind|form|side)\b)|(^|[,.!?…]\s*|\b(?:hey|okay|oh|hi|hello|morning|night|thanks|thank you|dear) )human(?=[,.!?…]|$| (?:is|has|can|will|was)\b)",
            m =>
            {
                string prefix = m.Groups[1].Value;
                if (custom != null) return prefix + custom;
                string word = style == AddressStyle.Swarm ? "swarm" : "boss";
                bool direct = m.Groups[1].Success;
                string matched = direct ? m.Value[prefix.Length..] : m.Value;
                string phrase = direct ? word : "the " + word;
                if (matched.Length > 0 && char.IsUpper(matched[0])) phrase = char.ToUpperInvariant(phrase[0]) + phrase[1..];
                return prefix + phrase;
            }, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    public string Recall() => !RememberFacts ? "" : string.Join(" ", new[] {
        Nickname.Length > 0 ? $"I call you {Nickname}." : "",
        Likes.Count > 0 ? $"You like {string.Join(", ", Likes)}." : "",
        Dislikes.Count > 0 ? $"You dislike {string.Join(", ", Dislikes)}." : "",
        Notes.Count > 0 ? $"Notes — {string.Join(" · ", Notes)}" : ""
    }.Where(s => s.Length > 0));

    private static readonly Regex Timer = new(
        @"^(?<kind>focus with me|focus|pomodoro|study with me|work with me|quiet|be quiet|stay quiet)(?: for)?\s+(?<span>.+)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // Exact English phrases for actions already supported by the native app.
    // Keep the matching narrow so statements and questions do not trigger actions.
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["cuddle"] = "hug", ["cuddle me"] = "hug", ["give me a hug"] = "hug", ["snuggle"] = "hug",
        ["come closer"] = "come here", ["come over"] = "come here", ["come to me"] = "come here", ["over here"] = "come here",
        ["get over here"] = "come here", ["c'mere"] = "come here",
        ["everybody dance"] = "dance together", ["both of you dance"] = "dance together", ["all of you dance"] = "dance together",
        ["talk to each other"] = "banter", ["chat with each other"] = "banter", ["talk to your sister"] = "banter",
        ["go back to normal"] = "change back", ["back to normal"] = "change back", ["be yourself again"] = "change back",
        ["detransform"] = "change back", ["shapeshift"] = "transform",
        ["no more singing"] = "stop singing", ["stop the song"] = "stop singing", ["stop the music"] = "stop singing",
        ["sing again"] = "encore", ["sing one more song"] = "encore", ["play my favorite song"] = "favourite song",
        ["show me the diary"] = "diary", ["show your diary"] = "diary", ["today's diary"] = "diary",
        ["show cookie ranking"] = "bank", ["clean up cookies"] = "sweep cookies", ["sweep the cookies"] = "sweep cookies",
        ["raining cookies"] = "cookie pile", ["make it rain cookies"] = "cookie pile",
        ["play rock, paper, scissors"] = "rps", ["rock, paper, scissors"] = "rps", ["play a game of rock paper scissors"] = "rps",
        ["play with each other"] = "play each other", ["play for a cookie"] = "play for cookies",
        ["take a picture"] = "photo", ["take a group picture"] = "group photo", ["save a replay"] = "save replay",
        ["stop following me"] = "stop following", ["come and sit"] = "sit", ["go to bed"] = "sleep",
        ["be quiet"] = "quiet", ["stay quiet"] = "quiet", ["start talking again"] = "unmute",
        ["do a magic trick"] = "magic trick", ["show me a magic trick"] = "magic trick",
        ["laugh for me"] = "laugh", ["send me hearts"] = "send hearts", ["throw tuteling"] = "throw turtle",
        ["ride tuteling"] = "carry turtle", ["hug your sister"] = "hug", ["recall your clones"] = "recall clones"
    };
    private static readonly HashSet<string> PoliteActions = new(Aliases.Values.Concat(new[]
    {
        "dance", "hug", "sit", "sleep", "sing", "climb", "follow me", "chase cursor", "stop following", "clone",
        "transform", "change back", "cookie", "give me a cookie", "toss cookie", "cookie pile", "sweep cookies",
        "rock", "paper", "scissors", "rps", "diary", "bank", "help", "photo", "photo studio", "save gif",
        "fake split", "taunt and fake split", "laugh and tumble", "surprise jump", "gym bag", "potion", "clone invasion", "pull up a clone",
        "status", "quiet", "unmute", "encore", "stop singing", "next song", "previous song"
    }), StringComparer.OrdinalIgnoreCase);
    private static readonly Regex PolitePrefix = new(@"^(?:(?:please|can you|could you|would you mind|would you|will you)[,\s]+)+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex CookieRain = new(
        @"^(?:(?:give(?: me| us)?|make|drop|pour|spawn|summon|conjure|create|rain|bring(?: me| us)?|make it rain|send(?: me| us)?) )?(?<count>[0-9]{1,4}|lots of|a lot of|a pile of|a stack of|a bunch of|a heap of|tons of|unlimited|infinite|more|many|some) cookies(?: please)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static string CommandText(string input)
    {
        string text = PolitePrefix.Replace(input.Trim().TrimEnd('.', '!', '?').Trim(), "").Trim();
        if (text.EndsWith(" please", StringComparison.OrdinalIgnoreCase))
        {
            string shortened = text[..^7].TrimEnd(' ', ',');
            if (Aliases.ContainsKey(shortened) || PoliteActions.Contains(shortened)) text = shortened;
        }
        if (Aliases.TryGetValue(text, out var alias)) return alias;
        return EnglishIntent.Normalize(text);
    }

    // Keep literal titles intact. Only remove conversational endings from
    // wrapped requests or after a closing quote.
    private static readonly Regex SongPreamble = new(@"^(?:(?:me|us)\s+)?(?:the song\s+)?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex SongEnding = new(@"(?:[,\s]+(?:for (?:me|us)|please|now))+$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private static PetCommand? TitleRequest(string text, string key)
    {
        bool play = key.StartsWith("play ", StringComparison.Ordinal);
        bool queue = key.StartsWith("queue ", StringComparison.Ordinal);
        string raw = text[(queue ? 6 : 5)..].Trim();
        if (raw.Length == 0) return null;
        if (play && (key is "play queue" or "play the queue" or "play my queue" or "play in order" or
                "play each other" or "play rock paper scissors" or "play hide and seek" ||
            key.StartsWith("play with ") || key.StartsWith("play for ") || key.StartsWith("play a game ") ||
            key.StartsWith("play playlist ") || key.StartsWith("play the playlist ") || key.StartsWith("play my playlist ")))
            return null;
        var prefix = SongPreamble.Match(raw);
        string title = raw[prefix.Length..].Trim();
        string unwrapped = SongEnding.Replace(title, "").Trim();
        if (unwrapped.Length >= 2 && (unwrapped[0], unwrapped[^1]) is ('"', '"') or ('“', '”'))
            title = unwrapped[1..^1].Trim();
        else
        {
            if (prefix.Length > 0 || play) title = unwrapped;
            if (!queue && title.ToLowerInvariant() is "a song" or "a little song" or "any song" or "a random song" or
                "some music" or "something" or "anything" or "music" or "a new song" or "any music" or "a favourite song")
                return new("sing");
        }
        if (title.Length == 0) return null;
        // Automatic online lookup consent covers only sing and queue.
        return new(queue ? "queueSong" : play ? "playLocal" : "requestSong", title);
    }

    private static PetCommand? SongCommand(string text, string key)
    {
        if (key is "sing it again" or "sing this again" or "sing that again" or "sing that song again" or
            "sing this song again" or "sing that one again" or "sing the same song again" or "play it again")
            return new("encore", "same");
        if (key is "sing one more" or "sing another" or "sing another song" or "one more time" or "another song")
            return new("encore");
        if (key == "karaoke" || key.StartsWith("karaoke "))
            return new("karaoke", text.Length > 8 ? text[8..].Trim() : "");
        if (key.StartsWith("sing ") || key.StartsWith("play "))
            return TitleRequest(text, key);
        if (key.StartsWith("queue ") && !key.StartsWith("queue playlist ") && !key.StartsWith("queue my playlist ") &&
            !key.StartsWith("queue the playlist ")) return TitleRequest(text, key);
        return key switch
        {
            "sing" => new("sing"),
            "stop singing" or "stop song" => new("stop"),
            "one more song" or "encore" => new("encore"),
            _ => null
        };
    }

    public static PetCommand? GroupAction(string text)
    {
        string request = CommandText(text);
        var key = request.ToLowerInvariant();
        if (SongCommand(request, key) is { } song) return song;
        return key switch
        {
            "clone" or "split" => new("clone"),
            "recall clones" or "remove clones" => new("recall"),
            "what are you doing" => new("doing"),
            "what am i doing" => new("look"),
            "what are you listening to" => new("listening"),
            "banter" or "talk" or "chat" or "gossip" => new("banter"),
            "squabble" => new("squabble"),
            "hug" => new("hug"),
            "throw turtle" or "throw tutel" => new("throw"),
            "throw evil" => new("hurl"),
            "play" => new("play"),
            "play with sister" => new("play", "sister"),
            "play with tutel" => new("play", "turtle"),
            "group photo" or "photo" or "take a photo" or "take a group photo" => new("photo"),
            "save gif" or "save replay" or "replay" => new("gif"),
            "wake up" => new("wake"),
            _ when key.StartsWith("wear ") && Wardrobe.Choices.Contains(key[5..]) => new("wear", key[5..]),
            "cookie" or "give cookie" or "have a cookie" or "eat a cookie" => new("cookie"),
            "lonely dance" => new("lonely"),
            "dance" or "dance together" or "everyone dance" => new("dance"),
            "sit" or "sit down" => new("sit"),
            "sleep" or "go to sleep" => new("sleep"),
            "lie down" => new("lie"),
            "follow" or "follow me" or "follow cursor" => new("follow"),
            "chase cursor" => new("chase"),
            "hide and seek" or "go hide" => new("hideAll"),
            "stop following" => new("unfollow"),
            "come" or "come here" => new("come"),
            _ => null
        };
    }

    // No service calls. The host executes only explicit commands from the user's input.
    public PetCommand? Interpret(string input, DateTimeOffset now, string speaker = "", PetSettings? profile = null)
    {
        string text = CommandText(input);
        if (text.ToLowerInvariant() is not ("yes" or "yes forget everything" or "yes, forget everything" or "no" or "cancel" or "never mind"))
            _confirmClearUntil = default;
        string key = text.ToLowerInvariant();
        if (key.Length <= 96 && CookieRain.Match(key) is { Success: true } rain)
        {
            if (!int.TryParse(rain.Groups["count"].Value, out int number)) return new("pile");
            if (number == 0) return null;
            return number == 1 ? new("cookie") : new("pile", Math.Min(CookieHeap.Limit, number).ToString());
        }
        PetCommand Reply(string message) => new("reply", message);
        try
        {
            if (ReminderSchedule.Handle(this, text, now, speaker, enabled: profile?.RemindersEnabled ?? true) is { } reminder) return Reply(reminder);
        }
        catch (RegexMatchTimeoutException) { return Reply("Try a shorter reminder."); }
        if (key is "start break" or "take a break" or "take a five minute break")
        {
            StopFocus(now);
            BreakUntil = now.AddMinutes(5);
            return Reply("Enjoy your five-minute break!");
        }
        if (key is "repeat focus" or "another focus round" || key == "another round" && FocusPrompt is "work" or "break")
            text = $"focus for {Math.Clamp(LastFocusSeconds, 1, 2678400)} seconds";
        if (key is "quiet" or "shut up") text = $"quiet for {Math.Clamp(profile?.QuietDefaultMinutes ?? 30, 1, 600)} minutes";
        if (key is "focus" or "pomodoro" or "work with me" or "study with me" or "focus mode")
            text = "focus for 25 minutes";
        if (key is "how much time is left" or "time left" or "focus time left" or "how much focus time is left" or "how long left" or "break time left")
            return Reply(FocusUntil is { } end && end > now ? $"Focus time left: {Math.Ceiling((end - now).TotalMinutes)} min." :
                BreakUntil is { } rest && rest > now ? $"Break time left: {Math.Ceiling((rest - now).TotalMinutes)} min." :
                "No active focus session.");
        var match = Timer.Match(text);
        if (match.Success)
        {
            int seconds = ReminderSchedule.Seconds(match.Groups["span"].Value);
            if (seconds < 1 || seconds > 31 * 86400) return Reply("Choose a time between 1 second and 31 days.");
            var due = now.AddSeconds(seconds);
            string when = due.ToLocalTime().ToString("g");
            string kind = match.Groups["kind"].Value.ToLowerInvariant();
            if (!kind.EndsWith("quiet"))
            {
                StopFocus(now);
                LastFocusSeconds = seconds;
                FocusStarted = now;
                FocusUntil = due;
                return Reply($"Let's focus until {when}. I'll remind you to take a break.");
            }
            QuietUntil = due;
            return Reply($"Quiet until {when}.");
        }
        if (MemoryRequest(text, now, profile) is { } answer) return new("memory", answer);
        var today = DateOnly.FromDateTime(now.DateTime);
        string DaysTogether() => $"It's day {Journal.DayNumber(today)} together, since {Journal.FirstDay:yyyy-MM-dd}.";
        if (key.StartsWith("we met on "))
        {
            if (!DateOnly.TryParseExact(text[10..].Trim(), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var met) || met > today)
                return Reply("Enter our meeting date as YYYY-MM-DD, no later than today.");
            Journal.FirstDay = met;
            return Reply(DaysTogether());
        }
        if (key is "how long have we been together" or "how many days have we been together" or "days together")
            return Reply(DaysTogether());
        if (SongCommand(text, key) is { } song) return song;
        if (key is "playlists" or "open playlists" or "show playlists" or "show my playlists" or "open my playlists")
            return new("playlists");
        if (key is "play queue" or "play the queue" or "play my queue") return new("playQueue");
        if (key is "mix queue" or "mix the queue" or "shuffle the queue") return new("mixQueue");
        if (key is "shuffle on" or "turn on shuffle") return new("shuffle", "on");
        if (key is "shuffle off" or "turn off shuffle" or "play in order") return new("shuffle", "off");
        if (text.Length <= 96 && Regex.Match(text,
            @"^(play|shuffle|queue) (?:(?:my|the) )?playlist (.+)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) is { Success: true } playlist)
            return new(playlist.Groups[1].Value.ToLowerInvariant() + "List", playlist.Groups[2].Value.Trim());

        if (key.StartsWith("wear ") && Wardrobe.Choices.Contains(key[5..])) return new("wear", key[5..]);

        switch (key)
        {
            case "hide and seek": case "play hide and seek": case "go hide": return new("hide");
            case "everyone hide": case "all hide": return new("hideAll");
            case "come out": case "stop hiding": return new("reveal");
            case "rehearse the countdown": case "new year countdown": case "countdown": return new("countdown");
            case "fireworks": case "show fireworks": return new("fireworks");
            case "birthday cake": case "bring a cake": return new("cake");
            case "stop celebration": return new("endParty");
            case "banana rum": case "rum": case "give banana rum": case "drop banana rum": return new("rum");
            case "ram": case "ram stick": case "stick of ram": case "give ram": case "drop ram": return new("ram");
            case "custom quote": case "say a quote": return new("quote");
            case "open umbrella": case "umbrella up": return new("umbrella");
            case "close umbrella": case "umbrella down": return new("fold");
            case "automatic umbrella": return new("autoUmbrella");
            case "weather": case "weather status": return new("weather");
            case "mute": case "mute sound": return new("muteSound");
            case "sound on": case "unmute sound": return new("soundOn");
            case "manage memories": case "edit memories": return new("manageMemories");
            case "hi": case "hello": case "hey": return Reply(profile?.AddressStyle is AddressStyle.Original or AddressStyle.Human or AddressStyle.Custom or AddressStyle.Swarm or AddressStyle.Boss
                ? Address("Hi, human!", profile) : $"Hi, {(RememberFacts && Nickname.Length > 0 ? Nickname : "friend")}!");
            case "cancel focus": case "stop focus": case "end focus": case "cancel break": case "end break": case "stop pomodoro": StopFocus(now); return Reply("Focus timer stopped.");
            case "unmute": case "talk again": case "stop quiet":
                QuietUntil = null;
                if (FocusUntil != null || BreakUntil != null) StopFocus(now);
                return Reply("I'm back!");
            case "diary": case "journal": return new("diary");
            case "diary card": case "show today's diary card": case "make a diary card": return new("diaryCard");
            case "anniversary card": case "days together card": case "show our anniversary": return new("dayCard");
            case "sober up": case "sober up tutel": case "sober up tuteling": return new("sober");
            case "bank": case "cookie ranking": return new("bank");
            case "pay my debt": case "pay debt": return new("pay");
            case "refuse": case "no cookies": return new("refuse");
            case "steal cookie": case "steal a cookie": return new("steal");
            case "clone": case "split": return new("clone");
            case "fake split": return new("skit", "NewClone");
            case "taunt and fake split": return new("skit", "FrickOffAndDisappear");
            case "laugh and tumble": return new("skit", "EvilRepeatedlyDiesALot");
            case "surprise jump": case "jumpscare": return new("skit", "Jumpscare");
            case "gym bag": return new("skit", "Gymbag");
            case "potion": return new("skit", "Potion");
            case "pull up a clone": return new("skit", "PullUpShimeji");
            case "clone invasion": return new("skit", "SacrificeForInvasion");
            case "recall clones": case "remove clones": return new("recall");
            case "transform": return new("transform");
            case "change back": case "transform back": return new("back");
            case "carry turtle": case "ride": return new("carry");
            case "hop down": case "get down": return new("down");
            case "throw turtle": case "throw tutel": return new("throw");
            case "favorite song": case "favourite song": return new("favourite");
            case "what am i doing": return new("look");
            case "what are you listening to": case "what music are you listening to": case "what is playing":
            case "what's playing": case "what song is playing": case "do you hear music": case "what's the tempo":
            case "can you hear music": case "what is the tempo": case "what's the bpm": return new("listening");
            case "dance": return new("dance");
            case "everyone dance": case "dance together": return new("groupDance");
            case "follow": case "follow me": case "follow cursor": return new("follow");
            case "chase cursor": return new("chase");
            case "stop following": return new("unfollow");
            case "climb": case "climb left": case "climb right": return new("climb", key);
            case "sit on a ledge": case "jump to ledge": case "find a ledge": return new("ledge");
            case "lie down": return new("lie");
            case "tell vedal": return new("tellVedal");
            case "lonely dance": return new("lonely");
            case "banter": return new("banter");
            case "squabble": case "have an argument": return new("squabble");
            case "make up": return new("makeup");
            case "come here": case "come": return new("come");
            case "magic trick": return new("move", "MagicTrickAction");
            case "laugh": return new("move", "LMAO");
            case "send hearts": return new("move", "HeartHeartHeartAction");
            case "toss evil": case "throw evil": return new("hurl");
            case "hug": case "hug me": return new("hug");
            case "sit": case "sit down": return new("sit");
            case "good night": case "goodnight": case "i'm going to bed": case "i'm going to sleep": return new("goodnight");
            case "stop nagging": case "stop nagging me": case "stop telling me to sleep": case "stop telling me to go to bed":
            case "i'm not tired yet": case "i'm not sleepy yet": case "skip bedtime": return new("skipBed");
            case "wake up": case "wake up now": return new("wake");
            case "sleep": case "go to sleep": return new("sleep");
            case "pat": case "pet": return new("pat");
            case "give you a cookie": case "give cookie": case "cookie":
            case "have a cookie": case "eat a cookie": case "here's a cookie": case "give you some cookies":
                return new("cookie");
            case "share cookie": case "share a cookie": case "share your cookie": case "share with your sister": return new("share");
            case "steal neuro's cookie": case "take neuro's cookie": case "steal from neuro": return new("rob");
            case "clear the cookies": case "clean up the cookies": case "remove the cookies":
            case "sweep up the cookies": case "get rid of the cookies": return new("sweep");
            case "cookie rain": case "cookie mountain": case "cookie heap": case "spawn cookies": case "pour cookies":
            case "create cookies": case "summon cookies": case "conjure cookies":
            case "cookie pile": case "pile of cookies": case "rain cookies": return new("pile");
            case "sweep cookies": case "clear pile": case "clear cookies": return new("sweep");
            case "say cheese": case "photo time": case "picture time": case "selfie time":
            case "take a selfie": case "take a pic": case "take another photo": case "take another picture":
            case "take our picture": case "one more photo": case "another picture": return new("photo");
            case "replay": case "record a gif": case "save a gif": case "save the last 10 seconds":
            case "save the last ten seconds": case "record the last 10 seconds": case "save replay": case "save gif": case "save that": case "record that": return new("gif");
            case "photo studio": case "selfie with my screenshot": case "photo with my screenshot": return new("studio");
            case "photo": case "take a photo": case "group photo": case "take a group photo": return new("photo");
            case "toss cookie": case "throw cookie": case "give me a cookie": return new("toss");
            case "bet": case "bet a cookie": return new("stake");
            case "bet rock": case "bet paper": case "bet scissors": return new("bet", key[4..]);
            case "rock": case "paper": case "scissors": return new("rps", key);
            case "rock paper scissors": case "play rock paper scissors": case "rps": return new("chooseSign");
            case "play for cookies": return new("duel", "wager");
            case "what are you doing": return new("doing");
            case "play": return new("play");
            case "play with sister": return new("play", "sister");
            case "play with tutel": return new("play", "turtle");
            case "play each other": return new("duel");

            case "previous song": return new("previous");
            case "next song": return new("next");
            case "shuffle": return new("shuffle");
            case "repeat one": return new("repeat", "1");
            case "repeat all": return new("repeat", "2");
            case "repeat off": return new("repeat", "0");
            case "status": return new("status");
            case "help": return Reply("Try “What am I doing?”, “What are you listening to?”, “Evil, what are you doing?”, “Neuro, play with Evil”, “wear a beanie”, “take off your hat”, “use automatic accessories”, “I’m in a meeting” or “you can talk again”.\nTry hide and seek, come out, birthday cake, fireworks, countdown, banana rum, RAM, custom quote, weather, open umbrella, photo studio, save gif, cookie pile, rain 60 cookies, sweep cookies, share your cookie, steal Neuro's cookie, diary, days together, bank, steal cookie, pay debt, clone, recall clones, transform, change back, carry turtle, hop down, throw turtle, favourite song.\nTry dance together, lonely dance, banter, make up, come here, chase my cursor, follow me, stop following, climb left, climb right, lie down, hug, sit, sleep, cookie, toss cookie, group photo, rock, bet paper, play each other, sing, encore, shuffle, repeat one/all/off or stop singing.\nCall me Alex · I like tea · I dislike coffee · Remember that my cat is named Bean · My birthday is March 5 · What do you remember? · Manage memories · Forget tea\nRemind me in 10 minutes to stretch · Remind me every weekday at noon to eat · Set a 5-minute timer · Snooze for 5 minutes · Reminders · Cancel reminder 1 · Focus for 25 minutes · Cancel focus · Quiet for 1 hour · Unmute · Status");
            default: return null;
        }
    }
}
