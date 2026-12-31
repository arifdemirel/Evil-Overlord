using System.Windows;
using NeuroPet.Core;
using NeuroPet.App;

static partial class Program
{
    private static void TestDesktopReactions(DialogueLibrary dialogue)
    {
        Check(new[] { "Visual Studio - InPrivate", "Minecraft - Incognito", "YouTube - Bitwarden", "Google Search - banking" }
            .All(title => dialogue.WindowTopic(title) == null) &&
            dialogue.WindowTopic("Minecraft", "private project, MINE") == null, "sensitive and excluded window titles suppress local reactions");
        var recent = new RecentWindowTopic();
        recent.Observe("desktop.coding", false, 100);
        recent.Observe(null, true, 500);
        Check(recent.Read(1000) == "desktop.coding" && recent.Read(30100) == null,
            "chat retains only the previous topic for thirty seconds");
        recent.Observe("desktop.music", false, 40000);
        recent.Observe(null, false, 41000);
        Check(recent.Read(42000) == null, "private and unknown windows invalidate a previous topic");
        var commands = new Companion();
        string? Intent(string text) => commands.Interpret(text, DateTimeOffset.Now)?.Action;
        Check(Intent("What am I doing?") == "look" && Intent("Guess what I'm watching") == "look" &&
            Intent("Can you see my screen?") == "look" && Intent("Do not look at my desktop") == null &&
            Intent("What are you doing?") == "doing", "English activity questions distinguish the user and the pet");
        Check(Intent("Please carry Vedal on your head") == "carry" && Intent("Put the turtle down") == "down" &&
            Intent("What's the tempo right now?") == "listening", "English ride and listening requests");
        var changes = new TopicChanges();
        bool Seen(string topic, long at, bool talking = false) => changes.Observe(topic, at, true, talking);
        Check(!Seen("a", 0) && !Seen("a", 4000) && !Seen("b", 4100) && !Seen("b", 7050) &&
            !Seen("c", 7350) && !Seen("c", 10900, true) && Seen("c", 11800), "window changes ignore startup and quick switches, then wait for dialogue");
        Check(!Seen("d", 12000) && !Seen("d", 16000) && !Seen("c", 60000) && !Seen("c", 64000) &&
            !Seen("b", 65000) && Seen("b", 69000), "application and topic cooldowns are independent");
        for (int i = 0; i < 25; i++) changes.Commented();
        Check(Math.Abs(changes.Chance(50) - .15) < .001 && !Seen("d", 1000000) && Seen("d", 1004000) &&
            changes.Chance(50) == .5, "topic fatigue has a floor and resets on change");
        var hover = new HoverReaction();
        Check(!hover.Notice(default, true, true, 0) && !hover.Notice(default, true, true, 2999) &&
            hover.Notice(default, true, true, 3000) && !hover.Notice(default, true, true, 97000) &&
            !hover.Notice(new Point(7, 8), true, true, 98000) && hover.Notice(new Point(7, 8), true, true, 101000),
            "one reaction per resting pointer until the pointer moves again");
        var life = new PetLife();
        var now = DateTimeOffset.UtcNow;
        Check(life.Poke(now) == "poke" && life.Poke(now.AddSeconds(2), 2) == "poke.annoyed" &&
            life.Poke(now.AddSeconds(4), 2) == "poke.angry" && life.Sulking(now.AddSeconds(28)) && !life.Sulking(now.AddSeconds(30)),
            "five body pokes in six seconds trigger a 25-second sulk");
        Check(life.Poke(now.AddSeconds(32), 2) == "poke" && life.Poke(now.AddSeconds(39)) == "poke", "old pokes expire");
    }

    private static async Task TestTapBursts(MainWindow pet, Application app)
    {
        var p = pet.PointToScreen(new Point(6, 8));
        for (int i = 0; i < 3; i++) pet.HandleClick(p);
        await Task.Delay(450);
        Check(!app.Windows.OfType<OfflineChatWindow>().Any(), "triple click reacts without opening chat");
        pet.HandleClick(p);
        pet.HandleClick(p);
        await Task.Delay(450);
        var chat = app.Windows.OfType<OfflineChatWindow>().Single();
        Check(chat.IsVisible, "two clicks open one chat after the click burst");
        chat.Close();
    }
}
