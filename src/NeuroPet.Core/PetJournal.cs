namespace NeuroPet.Core;

public sealed class PetJournal
{
    // Controlled by the shared settings, not saved separately in companion.json.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool RecordingEnabled { get; set; } = true;
    [System.Text.Json.Serialization.JsonIgnore]
    public bool BankEnabled { get; set; } = true;
    public DateOnly FirstDay { get; set; } = DateOnly.FromDateTime(DateTime.Today);
    public DateOnly LastGreeting { get; set; }
    public DateOnly LastBedtime { get; set; }
    public SortedDictionary<DateOnly, Dictionary<string, int>> Days { get; set; } = new();
    public Dictionary<string, int> Songs { get; set; } = new();
    public Dictionary<string, int> Balances { get; set; } = new()
        { ["Eviling"] = 0, ["Neuron"] = 0, ["Tuteling"] = 0, ["You"] = 0 };
    public int Debt { get; set; }
    public DateTimeOffset AskAfter { get; set; }

    public void Count(string activity, int amount = 1)
    {
        if (!RecordingEnabled) return;
        var today = DateOnly.FromDateTime(DateTime.Today);
        if (!Days.TryGetValue(today, out var counts)) Days[today] = counts = new();
        counts[activity] = counts.GetValueOrDefault(activity) + amount;
    }

    public sealed record SongWeight(double Score, DateTimeOffset Last);
    public Dictionary<string, SongWeight> SongWeights { get; set; } = new();

    private double Weight(string title, DateTimeOffset now) => SongWeights.TryGetValue(title, out var song)
        ? song.Score * Math.Pow(.5, Math.Max(0, (now - song.Last).TotalDays) / 60)
        : Songs.GetValueOrDefault(title); // Keep rankings from older profiles without dates.

    public void Played(string title)
    {
        Count("Songs");
        RecordChoice(title, 1, DateTimeOffset.UtcNow);
    }

    public bool RecordChoice(string title, double fraction, DateTimeOffset now)
    {
        if (!(fraction >= .6) || string.IsNullOrWhiteSpace(title)) return false;
        SongWeights[title] = new(Weight(title, now) + 1, now);
        Songs[title] = Songs.GetValueOrDefault(title) + 1;
        return true;
    }

    public IEnumerable<string> Favourites(DateTimeOffset? at = null)
    {
        var now = at ?? DateTimeOffset.UtcNow;
        return Songs.Keys.OrderByDescending(title => Weight(title, now))
            .ThenByDescending(title => SongWeights.GetValueOrDefault(title)?.Last).ThenBy(title => title);
    }

    public string? OfferSong(IEnumerable<string> available, DateTimeOffset now, Random random)
    {
        var candidates = available.Where(title => SongWeights.TryGetValue(title, out var song) &&
            now - song.Last > TimeSpan.FromHours(2) && Weight(title, now) >= 2.7).ToList();
        double draw = random.NextDouble() * candidates.Sum(title => SongWeights[title].Score);
        foreach (var title in candidates)
            if ((draw -= SongWeights[title].Score) <= 0) return title;
        return null;
    }

    public void ForgetSongs()
    {
        Songs.Clear();
        SongWeights.Clear();
    }
    public string Ranking() => string.Join("   ·   ", Balances.OrderByDescending(b => b.Value).Select(b => $"{b.Key}  {b.Value}"))
        + $"\nOwed to Evil  {Debt}";

    public void Transfer(string from, string to, int amount = 1)
    {
        if (!BankEnabled || from == to || amount <= 0) return;
        Balances[from] = Math.Clamp(Balances.GetValueOrDefault(from) - amount, -9999, 9999);
        Balances[to] = Math.Clamp(Balances.GetValueOrDefault(to) + amount, -9999, 9999);
    }

    public void Steal(string victim, DateTimeOffset now)
    {
        Count("Thefts");
        if (!BankEnabled) return;
        Transfer(victim, "You");
        if (victim != "Eviling") return;
        Debt++;
        if (AskAfter < now.AddMinutes(6)) AskAfter = now.AddMinutes(6);
    }

    public void ReturnCookie(string victim, string recipient)
    {
        if (!BankEnabled) return;
        Transfer("You", recipient);
        if (victim == "Eviling" && recipient == victim) ReclaimDebt();
    }

    public void ReclaimDebt()
    {
        if (BankEnabled) Debt = Math.Max(0, Debt - 1);
    }

    public void Earn(int amount = 1)
    {
        if (BankEnabled && amount > 0) Balances["You"] = Math.Min(9999, Balances.GetValueOrDefault("You") + amount);
    }

    public int Settle(bool pay, DateTimeOffset now)
    {
        if (!BankEnabled || Debt == 0) return 0;
        AskAfter = now.AddMinutes(25);
        if (!pay) { Debt = Math.Min(99, Debt + 1); return 0; }
        int owed = Debt;
        Transfer("You", "Eviling", owed);
        Debt = 0;
        return owed;
    }

    public int DayNumber(DateOnly day) => Math.Max(1, day.DayNumber - FirstDay.DayNumber + 1);

    public static bool IsMilestone(int day) => day is 7 or 30 or 50 or 100 or 200 or 300 or 500
        || day > 0 && (day % 365 == 0 || day % 1000 == 0);

    public static bool ActiveIdle(uint? idleMilliseconds) => idleMilliseconds is < 300000;

    public string Topic(DateOnly day)
    {
        int Total(string activity) => Days.GetValueOrDefault(day)?.GetValueOrDefault(activity) ?? 0;
        int games = Total("User wins") + Total("Pet wins");
        if (Total("Focus minutes") >= 25) return "focus";
        if (Total("Thefts") >= 2) return "steal";
        if (games >= 3) return "rps";
        if (Total("Songs") >= 3) return "song";
        if (Total("Cookies") >= 4) return "cookie";
        if (Total("Pats") >= 8) return "pat";
        if (Total("Chats") >= 8) return "talk";
        if (Total("Minutes") >= 360) return "long";
        return games + Total("Songs") + Total("Cookies") + Total("Pats") + Total("Chats") == 0 ? "quiet" : "plain";
    }

    public static string Anniversary(int day) => day switch
    {
        7 => "week", 30 => "month", 100 => "hundred", 365 => "year", _ => "any"
    };

    public IReadOnlyList<(string Label, string Value)> CardRows(DateOnly day)
    {
        var rows = DayRows(day).ToDictionary(p => p.Label, p => p.Value);
        var result = new List<(string, string)>();
        foreach (string label in new[] { "Active time", "Focus minutes", "Pats", "Cookies", "Thefts", "Games", "Chats", "Songs", "Photos", "File drops" })
        {
            if (label == "Games")
            {
                if (rows.ContainsKey("User wins") || rows.ContainsKey("Pet wins"))
                    result.Add(("Rock, paper, scissors", $"{rows.GetValueOrDefault("User wins", "0")}W   {rows.GetValueOrDefault("Pet wins", "0")}L"));
            }
            else if (rows.TryGetValue(label, out var value))
                result.Add((label switch { "Focus minutes" => "Focus time", "Pats" => "Head pats",
                    "Cookies" => "Cookies eaten", "Thefts" => "Cookies stolen", _ => label }, value));
        }
        return result.Count == 0 ? DayRows(day).Take(6).ToList() : result.Take(6).ToList();
    }

    public IReadOnlyList<(string Label, string Value)> DayRows(DateOnly day)
    {
        if (!Days.TryGetValue(day, out var counts)) return [];
        return counts.Where(c => c.Value > 0).OrderBy(c => c.Key == "Minutes" ? 0 : 1).ThenBy(c => c.Key)
            .Select(c => (c.Key == "Minutes" ? "Active time" : c.Key,
                c.Key is "Minutes" or "Focus minutes" ? (c.Value < 60 ? $"{c.Value} min" : $"{c.Value / 60}h {c.Value % 60}m") : c.Value.ToString()))
            .ToArray();
    }

    public string? Greeting(DateOnly day, string birthday)
    {
        if (LastGreeting == day) return null;
        LastGreeting = day;
        int n = DayNumber(day);
        if (PetEvents.IsBirthday(birthday, day)) return "Happy birthday! I saved you a cookie.";
        if (RecordingEnabled && IsMilestone(n)) return $"We've spent {n} days together!";
        return (day.Month, day.Day) switch
        {
            (1, 1) => "Happy New Year!", (10, 31) => "Trick or treat!",
            (12, 25) => "Merry Christmas!", (12, 19) => "It's Neuro's birthday!",
            (3, 25) => "It's Evil's birthday!", _ => null
        };
    }
}
