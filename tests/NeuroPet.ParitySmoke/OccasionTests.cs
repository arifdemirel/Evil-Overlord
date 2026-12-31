using NeuroPet.Core;

static partial class Program
{
    private static void TestOccasions(DialogueLibrary lines)
    {
        DateTime eve = new(2026, 12, 31, 18, 0, 0);
        Check(!Occasions.Special(eve.AddMinutes(-1)).Any() &&
            Occasions.Special(eve).SequenceEqual(["newyear", "eve"]) &&
            Occasions.Special(eve.AddHours(6)).SequenceEqual(["newyear"]), "New Year's Eve chatter starts at six and changes at midnight");
        DateTime lunar = new(2027, 2, 6);
        Check(!Occasions.Special(lunar.AddHours(-8).AddMinutes(-1)).Any() &&
            Occasions.Special(lunar.AddHours(-8)).Contains("lunar") &&
            Occasions.Special(lunar.AddDays(5).AddMinutes(-1)).Contains("lunar") && !Occasions.Special(lunar.AddDays(5)).Any(),
            "lantern dialogue shares the accessory window from the previous afternoon through day five");
        Check(Occasions.Special(new(2026, 12, 24)).Single() == "xmas" &&
            Occasions.Special(new(2026, 12, 25)).Single() == "xmas" &&
            Occasions.Special(new(2026, 10, 31)).Single() == "halloween" &&
            Occasions.Special(new(2026, 2, 14)).Single() == "valentine", "holiday categories use their local dates");
        DateTime fri = new(2027, 1, 8);
        Check(Occasions.Usual(fri.AddHours(4)).SequenceEqual(["late"]) &&
            Occasions.Usual(fri.AddHours(5)).SequenceEqual(["friday"]) &&
            Occasions.Usual(fri.AddHours(23.5)).SequenceEqual(["late"]),
            "late-night topics replace weekday chatter until five");
        Check(Occasions.Usual(fri.AddHours(11.5)).SequenceEqual(["friday", "noon"]) &&
            Occasions.Usual(fri.AddHours(13.5)).SequenceEqual(["friday", "afternoon"]) &&
            Occasions.Usual(fri.AddHours(17.5)).SequenceEqual(["friday"]) &&
            Occasions.Usual(fri.AddDays(1).AddHours(18.5)).SequenceEqual(["weekend", "evening"]) &&
            Occasions.Usual(fri.AddDays(3).AddHours(22)).SequenceEqual(["monday"]),
            "weekday, weekend and time-of-day categories follow the half-hour boundaries");
        string? Topic(double roll, int affinity = 50) => Occasions.Idle(eve, "12-31", affinity, roll, _ => true);
        Check(Topic(.07, 70) == "close" && Topic(.08, 70) == "when.birthday" && Topic(.259) == "when.birthday" &&
            Topic(.26) == null, "a shared occasion roll gives high affection and birthdays their priority");
        Check(Occasions.Idle(fri.AddHours(13), "", 50, .169, k => k == "when.noon") == "when.noon" &&
            Occasions.Idle(fri.AddHours(13), "", 50, .17, _ => true) == null &&
            Occasions.Idle(eve, "", 0, .16, _ => false) == null, "missing character lines and ordinary-day rates fall through to idle");
        var topics = Occasions.Chats(new DateTime(2026, 12, 25, 12, 0, 0), "12-25", "desktop.coding", new ChaseRoll(.1)).ToArray();
        Check(topics.SequenceEqual(["Chat.when.birthday", "Chat.when.xmas", "Chat.desktop.coding", "Chat.when.friday", "Chat.when.noon", "Chat"]),
            "English group dialogue tries birthday, holiday, enabled desktop context, routine and general scripts in order");
        Check(Occasions.Chats(eve, "12-31", "desktop.coding", new ChaseRoll(.99)).SequenceEqual(["Chat"]),
            "a general conversation is always available when topic rolls miss");
        Check(topics.All(section =>
        {
            var turns = lines.Script(section);
            return turns.Any(p => p.Speaker == "Neuron") && turns.Any(p => p.Speaker == "Eviling") &&
                turns.All(p => p.Speaker != "Tuteling" && DialogueLibrary.IsEnglishLine(p.Text));
        }), "the bundled English categories have whole two-pet conversations");
        bool turtle = false;
        for (int i = 0; i < 100; i++)
            if (lines.Script("Chat", true).Any(p => p.Speaker == "Tuteling")) { turtle = true; break; }
        Check(turtle, "the turtle's reply can join a friendly conversation when present");
        var memory = new Companion();
        Check(memory.Interpret("talk to each other", DateTimeOffset.Now)?.Action == "banter" &&
            memory.Interpret("squabble", DateTimeOffset.Now)?.Action == "squabble" &&
            Companion.GroupAction("squabble")?.Action == "squabble",
            "friendly banter and a squabble are separate requests");
    }
}
