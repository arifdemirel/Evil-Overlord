using NeuroPet.Core;

static partial class Program
{
    // One English entry point for each distinct Java Brain request family.
    // These checks cover routing. Scenario tests exercise the resulting behaviors.
    private static void TestJavaRequests()
    {
        var now = DateTimeOffset.Now;
        (string family, string phrase, string expected)[] requests =
        [
            ("bank", "bank", "bank"),
            ("bed", "skip bedtime", "skipBed"),
            ("chat", "hello", "reply"),
            ("clone", "clone", "clone"),
            ("come", "come here", "come"),
            ("cookie", "cookie", "cookie"),
            ("dance", "dance", "dance"),
            ("diary", "diary", "diary"),
            ("doing", "what are you doing", "doing"),
            ("focus", "focus for 25 minutes", "reply"),
            ("headhop", "carry turtle", "carry"),
            ("hide", "play hide and seek", "hide"),
            ("hug", "hug", "hug"),
            ("lonely", "lonely dance", "lonely"),
            ("look", "what am I doing", "look"),
            ("memo", "remember that my cat is named Bean", "memory"),
            ("newyear", "countdown", "countdown"),
            ("party", "birthday cake", "cake"),
            ("photo", "group photo", "photo"),
            ("play", "play", "play"),
            ("prop", "give RAM", "ram"),
            ("quiet", "quiet for 10 minutes", "reply"),
            ("remind", "remind me in 10 minutes to stretch", "reply"),
            ("replay", "save gif", "gif"),
            ("rps", "rock", "rps"),
            ("sing", "sing", "sing"),
            ("sit", "sit", "sit"),
            ("sleep", "sleep", "sleep"),
            ("snap", "photo studio", "studio"),
            ("talk", "banter", "banter"),
            ("throw", "throw turtle", "throw"),
            ("transform", "transform", "transform"),
            ("unclone", "recall clones", "recall"),
            ("unquiet", "you can talk again", "reply"),
            ("unsing", "stop singing", "stop"),
            ("untransform", "change back", "back"),
            ("wear", "wear a beanie", "wear"),
        ];
        foreach (var (family, phrase, expected) in requests)
        {
            var memory = new Companion();
            if (family == "unquiet") memory.QuietUntil = now.AddMinutes(10);
            var action = memory.Interpret(phrase, now, "Eviling", new PetSettings());
            bool result = family switch
            {
                "focus" => memory.FocusUntil == now.AddMinutes(25),
                "quiet" => memory.QuietUntil == now.AddMinutes(10),
                "unquiet" => !memory.Silent(now),
                "remind" => memory.Reminders.SingleOrDefault()?.Due == now.AddMinutes(10),
                "memo" => memory.Interpret("what do you remember", now)?.Argument.Contains("Bean") == true,
                _ => true
            };
            Check(result && action?.Action == expected, $"Java request {family} routes '{phrase}' to {expected} (got {action?.Action})");
        }
    }
}
