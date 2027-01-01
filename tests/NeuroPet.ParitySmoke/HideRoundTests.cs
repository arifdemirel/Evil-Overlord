using System.Windows;
using System.IO;
using NeuroPet.App;
using NeuroPet.Core;

static partial class Program
{
    private static void TestHideRounds(string root)
    {
        Check(HideRound.OpeningDelay(0, false) == 600 && HideRound.OpeningDelay(599, true) == 1 &&
            HideRound.OpeningDelay(600, false) == 0, "hiding allows at least 600 ms for the opening line");
        Check(HideRound.OpeningDelay(600, true) == 80 && HideRound.OpeningDelay(680, false) == 0 &&
            HideRound.OpeningDelay(9599, true) == 1 && HideRound.OpeningDelay(9600, true) == 0,
            "hiding waits for speech to finish but a stalled voice cannot block the round");
        var caption = new HideOpening(10);
        var voice = new HideOpening(100);
        Check(caption.Delay(1239, false) > 0 && caption.Delay(1240, false) == 0 &&
            new HideOpening(100).Delay(3500, false) == 0, "English caption-only opening time follows the weighted line length and cap");
        Check(voice.Delay(600, true) > 0 && voice.Delay(1000, false) > 0 && voice.Delay(1299, false) > 0 &&
            voice.Delay(1300, false) == 0, "the last spoken syllable replaces the caption estimate and leaves a 300 ms pause");
        var memory = new Companion();
        string? Request(string text) => memory.Interpret(text, DateTimeOffset.Now)?.Action;
        Check(Request("Let's play hide-and-seek!") == "hide" && Request("hide&seek") == "hide" &&
            Request("hide n seek") == "hide" && Companion.GroupAction("go hide")?.Action == "hideAll",
            "English hide-and-seek variants work for individuals and groups");
        Check(Request("Don't play hide and seek") != "hide" && Request("Yesterday we played hide-and-seek") != "hide" &&
            Request("sing Hide and Seek") == "requestSong", "negations, anecdotes and song titles do not start a game");

        var round = new HideRound(600, 2000, 0);
        Check(HideRound.Seed(0) == 0 && HideRound.Seed(.5) == 4.5 && HideRound.Seed(1) < 9 &&
            !new HideRound(0, 0, HideRound.Seed(.5)).LookRight(0) &&
            new HideRound(0, 0, HideRound.Seed(.5001)).LookRight(0) &&
            new HideRound(0, 0, 0).LookRight(1) && !new HideRound(0, 0, 9).LookRight(-1),
            "hiding sway seed and top-facing choice follow the original range");
        Check(round.Down(0) == 0 && round.Down(860) == 33 && round.Down(1120) == 132 &&
            !round.BeginSearch(3119) && !round.CanFind(1120), "the pet sinks over 520 ms and cannot be found while away");
        Check(round.BeginSearch(3120) && !round.BeginSearch(3121) && !round.CanFind(6000) && !round.Won(90000),
            "window lookup runs once and takes no time from the round");
        const long peek = 92000;
        round.FinishSearch(peek, true);
        Check(round.CanFind(peek) && !round.CanFind(peek - 1) && !round.BeginSearch(peek + 1) &&
            round.Reveal(peek, true, false) == 0 && round.Reveal(peek + 450, true, false) is > 16 and < 28,
            "peeking opens the click window and uses a smooth 900 ms rise");
        Check(Enumerable.Range(0, 100).All(i =>
        {
            long t = peek + 900 + i * 500;
            return round.Reveal(t, true, true) is >= 11 and <= 19 && round.Reveal(t, false, true) is >= 24 and <= 36 &&
                round.Reveal(t, true, false) is >= 36 and <= 58 && round.Reveal(t, false, false) is >= 20 and <= 33;
        }), "Tuteling and the taller pets peek different amounts above and beside windows");
        Check(!round.Hint(peek + 24999) && round.Hint(peek + 25000) && !round.Hint(peek + 25001) &&
            round.Hint(peek + 50000) && !round.Hint(peek + 75000) && !round.Won(peek + 74999) &&
            round.Won(peek + 75000) && !round.CanFind(peek + 75000), "two spaced hints precede the 75-second win cutoff");
        var back = new HideRound(0, 1560, 1);
        back.BeginSearch(2080);
        back.FinishSearch(2100, false);
        Check(!back.CanFind(2350) && !back.BeginSearch(2440) && back.Down(2360) == 99 && back.Down(2620) == 0,
            "a missing window brings the pet back at the original position without a find");
        var returning = new Mascot(new Rect(0, 0, 1000, 400), Path.Combine(root, "img", "Eviling")) { ScanWindows = false };
        returning.Anchor = new Point(500, 400);
        returning.BeginHiding();
        returning.FinishHiding(false);
        Check(returning.IsFree && returning.Activity != "falling", "returning from a missing hiding place resumes on the ground without a fall");
        returning.BeginHiding();
        returning.FinishHiding(true);
        Check(returning.Activity == "falling", "being found still starts the falling animation");
        returning.Anchor = new Point(500, 200);
        returning.BeginHiding();
        returning.FinishHiding(false);
        Check(returning.Activity == "falling", "a missing original support still lets the returning pet fall");
        returning.CancelPreloading();
        Rect desktop = new(-1200, 0, 1200, 800), window = new(-900, 100, 500, 600);
        var side = new HidingPlace(23, window, 1, 599, Rect.Empty);
        var top = side with { Side = 0, Along = 420 };
        var resized = new Rect(-960, 170, 300, 240);
        var moved = side.Follow(resized, desktop, 1);
        Check(moved?.Offset(1) == 240 && moved.Visible.Left == resized.Right + 1 &&
            moved.Follow(window, desktop, 1)?.Offset(1) == 599 && top.Follow(resized, desktop, 1)?.Offset(1) == 260,
            "window shrink clamps the peek position and expansion restores it");
        Check(side.Follow(Rect.Empty, desktop, 1) == null && side.Follow(new Rect(-800, 100, 59, 300), desktop, 1) == null &&
            side.Follow(new Rect(-200, 100, 200, 300), desktop, 1) == null, "missing, too thin and offscreen edges end hiding");
        var bottom = HidingPlace.Choose([(31, new Rect(-1200, 0, 500, 1000))], desktop, 1, [], new Random(1));
        Check(bottom is { Side: 1, Along: 800 } && desktop.Contains(bottom.Visible),
            "a partly offscreen window can still offer a visible corner");
    }
}
