using System.Globalization;
using System.Text.RegularExpressions;

namespace NeuroPet.Core;

public record Reminder(DateTimeOffset Due, string Text, string Repeat = "", int IntervalSeconds = 0,
    string Speaker = "", int LocalMinute = -1)
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    public string Label()
    {
        string pattern = Repeat switch
        {
            "daily" => "daily", "weekdays" => "weekdays", "weekly" => "weekly",
            "interval" => "every " + ReminderSchedule.SpanLabel(IntervalSeconds), _ => ""
        };
        return Due.ToLocalTime().ToString("ddd, MMM d, yyyy h:mm tt", English) +
            (pattern.Length == 0 ? "" : $" · {pattern}") + " · " + Text;
    }

    public Reminder? Next(DateTimeOffset now, TimeZoneInfo zone)
    {
        if (Due > now) return this;
        if (Repeat == "interval" && IntervalSeconds is >= 10 and <= 2678400)
        {
            long step = TimeSpan.TicksPerSecond * IntervalSeconds;
            long ticks = step - (now - Due).Ticks % step;
            if (DateTimeOffset.MaxValue.UtcTicks - now.UtcTicks < ticks) return null;
            return this with { Due = TimeZoneInfo.ConvertTime(now.ToUniversalTime().AddTicks(ticks), zone) };
        }
        if (Repeat is not ("weekly" or "weekdays" or "daily")) return null;
        var old = TimeZoneInfo.ConvertTime(Due, zone);
        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        int minute = LocalMinute is >= 0 and < 1440 ? LocalMinute : old.Hour * 60 + old.Minute;
        if (Repeat == "weekly") today = today.AddDays(-((today - old.Date).Days % 7));
        for (int n = 0; n <= 7 && today <= DateTime.MaxValue.Date; n++)
        {
            if ((Repeat != "weekly" || today.DayOfWeek == old.DayOfWeek) &&
                (Repeat != "weekdays" || today.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)))
            {
                var due = ReminderSchedule.LocalTime(today, minute, zone);
                if (due > now) return this with { Due = due, LocalMinute = minute };
            }
            if (today == DateTime.MaxValue.Date) break;
            today = today.AddDays(1);
        }
        return null;
    }
}

public static class ReminderSchedule
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    private const string Number = @"(?:[0-9]{1,7}(?:\.[0-9]{1,3})?|an?|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|thirteen|fourteen|fifteen|sixteen|seventeen|eighteen|nineteen|twenty|thirty|forty|fifty|sixty|ninety)";
    private const string Unit = @"(?:weeks?|days?|hours?|hrs?|minutes?|mins?|seconds?|secs?|[hms])";
    private const string Part = @"(?<n>" + Number + @")(?<half> and a half)?\s*-?\s*(?<unit>" + Unit + ")";
    private const string Span = @"(?:(?:half(?:[- ]an?)?[- ]hour|a quarter of an hour|a quarter hour)|" + Part + @"(?:\s*(?:and )?" + Part + @")?)";
    private const string Week = @"(?:mon(?:day)?|tue(?:sday)?|wed(?:nesday)?|thu(?:rsday)?|fri(?:day)?|sat(?:urday)?|sun(?:day)?)";
    private const string Month = @"(?:jan(?:uary)?|feb(?:ruary)?|mar(?:ch)?|apr(?:il)?|may|jun(?:e)?|jul(?:y)?|aug(?:ust)?|sep(?:tember)?|oct(?:ober)?|nov(?:ember)?|dec(?:ember)?)";
    private const string Day = @"(?:(?:the )?day after tomorrow|today|tonight|tomorrow|tmrw|tmr|(?:this |next )?" + Week +
        @"|[0-9]{4}-[0-9][0-9]?-[0-9][0-9]?|" + Month + @" [0-9]{1,2}(?:st|nd|rd|th)?(?:,? [0-9]{4})?|[0-9]{1,2}(?:st|nd|rd|th)? " + Month + @"(?: [0-9]{4})?)";
    private const string Period = @"(?:morning|afternoon|evening|night)";
    private const string Repeats = @"(?:(?:every|each) (?:day|weekday|workday|" + Period + @")|daily|everyday|weekdays|workdays|weekly|every " + Week + ")";
    private const string Clock = @"(?:midnight|noon|midday|(?:(?:half past|quarter past|quarter to) )?(?:[0-9]{1,2}|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve)(?::[0-9]{2})?(?: ?[ap]\.?m\.?| o'clock)?(?: in the (?:morning|afternoon|evening)| at night)?)";
    private static Regex Rx(string pattern) => new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(100));
    private static readonly Regex Duration = Rx("^" + Span + "$");
    private static readonly Regex Request = Rx(@"^(?<verb>remind me(?: again)?|wake me(?: up)?|(?:ping|tell|alert|nudge|notify|buzz|poke) me|(?:(?:set|start|create|add|make)(?: me)? (?:an? |the )?)?(?:(?<prefix>" + Span + @") )?(?:timer|alarm|reminder))\b[ ,:]*(?<tail>.*)$");
    private static readonly Regex Relative = Rx(@"\b(?<repeat>every|each) (?<step>" + Span + @"|hour|minute|half hour)\b|\b(?<prep>in|after|for|within) (?<delay>" + Span + @")\b|^(?<delay>" + Span + @")\b");
    private static readonly Regex MonthOffset = Rx(@"\b(?:in|after|within) (?<count>" + Number + @") months?\b");
    private static readonly Regex PeriodOfDay = Rx(@"\b(?:(?:in the|this|at) )?(?<period>" + Period + @")\b");
    private static readonly Regex Calendar = Rx(@"\b(?:on )?(?<day>" + Repeats + "|" + Day + @")\b");
    private static readonly Regex Time = Rx(@"\b(?:(?:at|for|by) )?(?<time>" + Clock + @")\b(?!:[0-9])");
    private static readonly Regex Cancel = Rx(@"^(?:cancel|delete|remove|stop|clear) (?:my |the )?(?:(?<all>all) )?(?:timers?|alarms?|reminders?)(?: (?:for |to |about |#)?(?<id>.+))?$");
    private static readonly Regex List = Rx(@"^(?:(?:what(?: are)?|which|show(?: me)?|list|any|do i have|how many|let me see) (?:my |the |any )?)?(?:timers|alarms|reminders|reminder list)(?: do i have| are set| left)?$");
    private static readonly Regex Again = Rx(@"^(?:snooze(?: it)?|remind me again|another|(?=\w+ more ))(?: (?:in |for )?)?(?<delay>.+)?$");
    private static readonly string[] Small = "zero one two three four five six seven eight nine ten eleven twelve thirteen fourteen fifteen sixteen seventeen eighteen nineteen twenty".Split(' ');

    private static double Value(string word) => word switch
    {
        "a" or "an" => 1, "thirty" => 30, "forty" => 40, "fifty" => 50, "sixty" => 60, "ninety" => 90,
        _ => double.TryParse(word, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double n) ? n : Array.IndexOf(Small, word)
    };

    public static int Seconds(string input)
    {
        string text = input.Trim().ToLowerInvariant();
        if (text.Length > 90) return 0;
        var match = Duration.Match(text);
        if (!match.Success) return 0;
        if (text.StartsWith("half")) return 1800;
        if (text.Contains("quarter")) return 900;
        double seconds = 0;
        for (int i = 0; i < match.Groups["n"].Captures.Count; i++)
        {
            var number = match.Groups["n"].Captures[i];
            var unit = match.Groups["unit"].Captures[i];
            double amount = Value(number.Value) + (text[number.Index..unit.Index].Contains("half") ? .5 : 0);
            seconds += amount * (unit.Value[0] switch { 'w' => 604800, 'd' => 86400, 'h' => 3600, 'm' => 60, _ => 1 });
        }
        return seconds is >= 1 and <= 2678400 ? (int)Math.Round(seconds) : 0;
    }

    public static string SpanLabel(int seconds)
    {
        var (amount, unit) = seconds % 86400 == 0 ? (seconds / 86400, "day") :
            seconds % 3600 == 0 ? (seconds / 3600, "hour") :
            seconds % 60 == 0 ? (seconds / 60, "minute") : (seconds, "second");
        return $"{amount} {unit}{(amount == 1 ? "" : "s")}";
    }

    internal static DateTimeOffset LocalTime(DateTime date, int minute, TimeZoneInfo zone)
    {
        var wall = DateTime.SpecifyKind(date.Date.AddMinutes(minute), DateTimeKind.Unspecified);
        // Skip the spring gap without changing the next day's requested clock time.
        for (int n = 0; n < 1440 && zone.IsInvalidTime(wall); n++) wall = wall.AddMinutes(1);
        var offset = zone.IsAmbiguousTime(wall) ? zone.GetAmbiguousTimeOffsets(wall).Max() : zone.GetUtcOffset(wall);
        return new DateTimeOffset(wall, offset);
    }

    private static int ClockMinute(string raw, bool tonight)
    {
        string s = raw.Replace(".", "");
        if (s is "noon" or "midday") return 720;
        if (s == "midnight") return 0;
        bool pm = s.Contains("pm") || s.Contains("afternoon") || s.Contains("evening") || s.Contains("night");
        bool am = s.Contains("am") || s.Contains("morning");
        int shift = s.StartsWith("half past") ? 30 : s.StartsWith("quarter past") ? 15 : s.StartsWith("quarter to") ? -15 : 0;
        var parts = Regex.Replace(s, @"^(half past|quarter (to|past)) ", "").Split(' ')[0]
            .Replace("am", "").Replace("pm", "").Split(':');
        int hour = (int)Value(parts[0]), minutes = parts.Length > 1 ? int.Parse(parts[1], CultureInfo.InvariantCulture) : 0;
        if (hour is < 0 or > 23 || minutes > 59 || (am || pm) && (hour is < 1 or > 12) || am && pm) return -1;
        if (am || pm) hour = hour % 12 + (pm ? 12 : 0);
        else if (tonight && hour is >= 1 and <= 11) hour += 12;
        return (hour * 60 + minutes + shift + 1440) % 1440;
    }

    private static DateTime? DateFor(string day, DateTime today, out string repeat)
    {
        repeat = "";
        if (day is "" or "today" or "tonight") return today;
        if (day is "tomorrow" or "tmrw" or "tmr") return today.AddDays(1);
        if (day.EndsWith("after tomorrow")) return today.AddDays(2);
        if (day is "daily" or "everyday" or "every day" or "each day" ||
            Regex.IsMatch(day, "^(every|each) " + Period + "$")) { repeat = "daily"; return today; }
        if (day is "weekdays" or "workdays" or "every weekday" or "every workday" or "each weekday" or "each workday")
        {
            repeat = "weekdays";
            return today.AddDays(today.DayOfWeek == DayOfWeek.Saturday ? 2 : today.DayOfWeek == DayOfWeek.Sunday ? 1 : 0);
        }
        if (day == "weekly") { repeat = "weekly"; return today; }
        string last = day.Split(' ')[^1];
        int weekday = Array.FindIndex(English.DateTimeFormat.DayNames, name => name.ToLowerInvariant() == last || name[..3].ToLowerInvariant() == last);
        if (weekday >= 0)
        {
            if (day.StartsWith("every ")) repeat = "weekly";
            int delta = (weekday + 7 - (int)today.DayOfWeek) % 7;
            if (day.StartsWith("next ") || day.StartsWith("this "))
                delta = (weekday + 6) % 7 - ((int)today.DayOfWeek + 6) % 7 + (day.StartsWith("next ") ? 7 : 0);
            return today.AddDays(delta);
        }
        string date = Regex.Replace(day, @"(?<=[0-9])(st|nd|rd|th)\b", "").Replace(",", "");
        bool year = Regex.IsMatch(date, @"\b[0-9]{4}\b");
        for (int i = 0; i <= (year ? 0 : 4); i++)
        {
            if (!DateTime.TryParseExact(year ? date : date + " " + (today.Year + i),
                ["yyyy-M-d", "MMM d yyyy", "MMMM d yyyy", "d MMM yyyy", "d MMMM yyyy"], English, DateTimeStyles.None, out var d)) continue;
            if (year || d >= today) return d;
        }
        return null;
    }

    private static string Clean(string task) =>
        Regex.Replace(task.Trim(' ', ',', ':', '-'), @"^(?:(?:to|about|for|that|called|named|labelled|labeled)(?:\s+|$))+", "", RegexOptions.IgnoreCase)
            .Trim(' ', ',', ':', '-');

    private static string Without(string s, Match m) => s[..m.Index].TrimEnd() + " " + s[(m.Index + m.Length)..].TrimStart();

    public static string? Handle(Companion memory, string input, DateTimeOffset now, string speaker, TimeZoneInfo? zone = null, bool enabled = true)
    {
        if (input.Length is 0 or > 512) return null;
        zone ??= TimeZoneInfo.Local;
        string text = Regex.Replace(input, @"\s+", " ").Trim();
        string key = text.ToLowerInvariant();
        if (List.IsMatch(key))
            return memory.Reminders.Count == 0 ? "No reminders scheduled." :
                string.Join("\n", memory.Reminders.Select((r, i) => $"{i+1}. {r.Label()}"));
        if (Cancel.Match(key) is { Success: true } cancel)
        {
            memory.PendingTask = null;
            string id = cancel.Groups["id"].Value;
            if (cancel.Groups["all"].Success && id.Length != 0)
                return "Cancel one reminder by number, or say “cancel all reminders”.";
            if (cancel.Groups["all"].Success && id.Length == 0)
            {
                memory.Reminders.Clear();
                return "All reminders cancelled.";
            }
            if (memory.Reminders.Count == 0) return "No reminders scheduled.";
            int index;
            if (int.TryParse(id, out int n)) index = n - 1;
            else if (id is "next" or "first") index = 0;
            else if (id == "last") index = memory.Reminders.Count - 1;
            else
            {
                var matches = memory.Reminders.Where(r => r.Text.Contains(id, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (matches.Length == 0) return "No matching reminder.";
                if (matches.Length > 1) return "Which one? Say “list reminders”, then “cancel reminder 2” with its number.";
                index = memory.Reminders.IndexOf(matches[0]);
            }
            if (index < 0 || index >= memory.Reminders.Count) return "No reminder with that number.";
            var removed = memory.Reminders[index];
            memory.Reminders.RemoveAt(index);
            return $"Cancelled {removed.Text}.";
        }
        if (!enabled) memory.PendingTask = null;
        if (Again.Match(key) is { Success: true } again && (key.StartsWith("snooze") || memory.CanSnooze(now)))
        {
            string delay = again.Groups["delay"].Value.Replace(" more", "");
            int seconds = delay.Length == 0 ? 300 : Seconds(delay);
            if (!enabled) return "Enable reminders in Settings first.";
            if (seconds > 0) return memory.Snooze(now, seconds);
            if (key.StartsWith("snooze")) return "Try “snooze for five minutes”.";
        }

        var request = Request.Match(text);
        bool followUp = !request.Success && memory.QuestionUntil > now && memory.PendingTask != null;
        if (!(request.Success || followUp)) return null;
        string verb = request.Groups["verb"].Value.ToLowerInvariant();
        if (verb == "tell me" && !Regex.IsMatch(key, @"^tell me (in |at |tomorrow |every )")) return null;
        string tail = followUp ? text : request.Groups["tail"].Value;
        if (followUp && Calendar.IsMatch(memory.PendingTask!) && !Calendar.IsMatch(text))
        {
            var remembered = Calendar.Match(memory.PendingTask!);
            tail = remembered.Value + " " + text;
        }
        if (tail.StartsWith("of ", StringComparison.OrdinalIgnoreCase)) return null;
        if (!enabled) return "Enable reminders in Settings first.";
        string fallback = verb.StartsWith("wake") || verb.EndsWith("alarm") ? "Wake up!" : "Time's up!";
        if (followUp) speaker = memory.PendingSpeaker;
        else memory.PendingTask = null;
        string task = tail;
        int secondsFromNow = 0, localMinute = -1;
        DateTimeOffset due;
        string repeat = "";
        var relative = Relative.Match(tail);
        bool prefix = request.Groups["prefix"].Success;
        var month = MonthOffset.Match(tail);
        if (month.Success && !relative.Success && !prefix)
        {
            var months = Value(month.Groups["count"].Value.ToLowerInvariant());
            if (months is < 1 or > 120 || months != Math.Floor(months)) return "Use a whole number of months from 1 to 120.";
            var here = TimeZoneInfo.ConvertTime(now, zone);
            var target = here.DateTime.AddMonths((int)months);
            due = LocalTime(target.Date, target.Hour * 60 + target.Minute, zone).AddTicks(target.Ticks % TimeSpan.TicksPerMinute);
            task = Without(tail, month);
        }
        else if (relative.Success || prefix)
        {
            string span = prefix ? request.Groups["prefix"].Value : relative.Groups["delay"].Value;
            if (!prefix && relative.Groups["repeat"].Success)
            {
                repeat = "interval";
                span = relative.Groups["step"].Value;
                if (span.ToLowerInvariant() is "hour" or "minute") span = "one " + span;
            }
            secondsFromNow = Seconds(span);
            if (secondsFromNow == 0) return "Choose a time between one second and 31 days.";
            if (repeat == "interval") secondsFromNow = Math.Max(10, secondsFromNow);
            due = now.AddSeconds(secondsFromNow);
            if (!prefix) task = Without(tail, relative);
        }
        else
        {
            var day = Calendar.Match(tail);
            string dateText = day.Groups["day"].Value.ToLowerInvariant();
            if (day.Success) task = Without(tail, day).Trim();
            var period = PeriodOfDay.Match(task);
            string part = dateText == "tonight" ? "evening" :
                PeriodOfDay.Match(dateText).Groups["period"].Value;
            if (period.Success && (period.Index == 0 || period.Value.Contains(' ') || period.Index + period.Length == task.Length))
            {
                part = period.Groups["period"].Value.ToLowerInvariant();
                if (dateText == "" && period.Value.StartsWith("this ", StringComparison.OrdinalIgnoreCase)) dateText = "today";
                task = Without(task, period).Trim();
            }
            var clocks = Time.Matches(task);
            var clock = clocks.FirstOrDefault(m => m.Value.StartsWith("at ", StringComparison.OrdinalIgnoreCase)) ??
                clocks.FirstOrDefault(m =>
                m.Value.Length > m.Groups["time"].Length || m.Value.Contains(':') ||
                Regex.IsMatch(m.Value, @"(?:[0-9]\s*[ap]\.?m|noon|midnight|midday|past |quarter |o'clock|in the (morning|evening|afternoon))", RegexOptions.IgnoreCase) ||
                day.Success && m.Index == 0 || m.Value.Length == task.Length);
            if (clock == null && part == "" && dateText is "" or "today")
            {
                if (followUp || verb is "tell me" or "ping me" && !day.Success) return null;
                memory.PendingTask = Clean(task).Length == 0 ? (day.Value + " " + fallback).Trim() : Clean(tail);
                memory.PendingSpeaker = speaker;
                memory.QuestionUntil = now.AddMinutes(2);
                return "When should I remind you? Try “in 20 minutes” or “tomorrow at 9 am”.";
            }
            var rawTime = clock?.Groups["time"].Value.ToLowerInvariant() ?? "";
            localMinute = clock == null ? part switch
            {
                "morning" => 480, "afternoon" => 900, "evening" or "night" => 1200, _ => 540
            } : ClockMinute(rawTime, part is "evening" or "afternoon" or "night");
            if (localMinute < 0) return "That time isn't valid. Try “at 3:30 pm”.";
            if (clock != null) task = Without(task, clock);
            var today = TimeZoneInfo.ConvertTime(now, zone).Date;
            var date = DateFor(dateText, today, out repeat);
            if (date == null) return "That date isn't valid.";
            due = LocalTime(date.Value, localMinute, zone);
            // Unqualified hours can mean the next afternoon. Keep wake-up times in the morning.
            if (clock != null && part == "" && localMinute is >= 60 and < 720 &&
                !Regex.IsMatch(rawTime, @"[ap]\.?m|^0|morning|evening|afternoon|night") &&
                !(fallback == "Wake up!" && localMinute >= 240))
            {
                if (dateText is "" or "today" ? due <= now : localMinute < 360)
                {
                    var alternative = LocalTime(date.Value, localMinute + 720, zone);
                    if (alternative > now || repeat != "")
                    {
                        localMinute += 720;
                        due = alternative;
                    }
                }
            }
            if (due <= now)
            {
                if (repeat.Length > 0)
                    due = new Reminder(due, "", repeat, LocalMinute: localMinute).Next(now, zone)!.Due;
                else if (dateText == "") due = LocalTime(today.AddDays(1), localMinute, zone);
                else if (Regex.IsMatch(dateText, "^" + Week + "$")) due = LocalTime(date.Value.AddDays(7), localMinute, zone);
                else return "That time has already passed. Choose a future time.";
            }
        }
        task = Clean(task);
        if (followUp)
        {
            if (task.Length != 0) return null;
            task = Clean(Calendar.Replace(memory.PendingTask!, "", 1));
        }
        memory.PendingTask = null;
        if (task.Length == 0) task = fallback;
        return memory.AddReminder(new(due, task, repeat, repeat == "interval" ? secondsFromNow : 0, speaker, localMinute));
    }
}
