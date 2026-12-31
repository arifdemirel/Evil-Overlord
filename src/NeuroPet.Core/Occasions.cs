namespace NeuroPet.Core;

// Days.special and Days.usual use local calendar time, independent of
// reminder scheduling and the user's sleep schedule.
public static class Occasions
{
    internal static IEnumerable<string> Special(DateTime time)
    {
        switch (time.Month * 100 + time.Day)
        {
            case 1224 or 1225: yield return "xmas"; break;
            case 1231 when time.Hour >= 18: yield return "newyear"; yield return "eve"; break;
            case 101: yield return "newyear"; break;
            case 1031: yield return "halloween"; break;
            case 214: yield return "valentine"; break;
        }
        if (Wardrobe.LunarHoliday(time)) yield return "lunar";
    }

    internal static IEnumerable<string> Usual(DateTime time)
    {
        int minute = time.Hour * 60 + time.Minute;
        if (minute is >= 1410 or < 300) { yield return "late"; yield break; }
        switch (time.DayOfWeek)
        {
            case DayOfWeek.Friday: yield return "friday"; break;
            case DayOfWeek.Monday: yield return "monday"; break;
            case DayOfWeek.Saturday or DayOfWeek.Sunday: yield return "weekend"; break;
        }
        if (minute is >= 690 and < 810) yield return "noon";
        else if (minute is >= 810 and < 1050) yield return "afternoon";
        else if (minute is >= 1110 and < 1320) yield return "evening";
    }

    public static string? Idle(DateTime local, string birthday, int affinity, double roll, Func<string, bool> available)
    {
        if (roll >= .26) return null;
        if (roll < .08 && affinity >= 70 && available("close")) return "close";
        if (PetEvents.IsBirthday(birthday, DateOnly.FromDateTime(local)) && available("when.birthday")) return "when.birthday";
        var special = Special(local).ToArray();
        if (special.Length > 1) Random.Shared.Shuffle(special);
        foreach (var topic in special) if (available("when." + topic)) return "when." + topic;
        if (roll >= .17) return null;
        var usual = Usual(local).ToArray();
        if (usual.Length > 1) Random.Shared.Shuffle(usual);
        foreach (var topic in usual) if (available("when." + topic)) return "when." + topic;
        return null;
    }

    public static IEnumerable<string> Chats(DateTime local, string birthday, string? desktop, Random rng)
    {
        if (PetEvents.IsBirthday(birthday, DateOnly.FromDateTime(local)) && rng.NextDouble() < .5)
            yield return "Chat.when.birthday";
        foreach (var topic in Special(local))
            if (rng.NextDouble() < .4) yield return "Chat.when." + topic;
        if (desktop?.StartsWith("desktop.", StringComparison.Ordinal) == true && rng.NextDouble() < .6)
            yield return "Chat." + desktop;
        foreach (var topic in Usual(local))
            if (rng.NextDouble() < .15) yield return "Chat.when." + topic;
        yield return "Chat";
    }
}
