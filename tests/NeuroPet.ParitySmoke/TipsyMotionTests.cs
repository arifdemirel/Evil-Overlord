using System.IO;
using System.Windows;
using NeuroPet.Core;
using NeuroPet.Core.Actions;

static partial class Program
{
    private sealed class NoPauseRandom : Random
    {
        public override double NextDouble() => .9;
        public override int Next(int maxValue) => 0;
    }

    private static void TestTipsyMotion(string root)
    {
        var area = new Rect(0, 0, 1000, 400);
        Mascot NewPet() => new(area, Path.Combine(root, "img", "Tuteling")) { ScanWindows = false, LookRight = true };
        var a = NewPet(); var b = NewPet();
        var sample = NewPet();
        var reference = new TipsyAction(null, 1, () => true, () => { }, new NoPauseRandom());
        int[] positions = [501, 502, 503, 504, 506, 507, 508, 509, 510, 510, 510, 510];
        bool matches = true;
        foreach (int expected in positions) { reference.Tick(.04, sample, sample); matches &= sample.Anchor.X == expected; }
        Check(matches, "tipsy stride matches the reference action's first twelve steps");
        var framedPet = NewPet();
        var framed = new TipsyAction(null, 1, () => true, () => { }, new NoPauseRandom());
        bool framesMatch = framed.Pose == "drunk_w00";
        for (int i = 0; i < 72; i++)
        {
            framed.Tick(.04, framedPet, framedPet);
            framesMatch &= framed.Pose == $"drunk_w{i % 48:00}";
        }
        for (int i = 0; i < 20; i++)
        {
            framed.Tick(.04, framedPet, framedPet);
            framesMatch &= framed.Pose == $"drunk_h{i:00}";
        }
        framed.Tick(.04, framedPet, framedPet);
        framesMatch &= framed.Pose == "drunk_w00";
        Check(framesMatch, "tipsy walk and hiccup display every reference frame in order");
        var drinker = NewPet();
        var drinking = drinker.Taste(true, false);
        Check(!drinker.StartTipsy(1, () => true, () => { }, drinking), "tipsy walking cannot interrupt an unfinished drink");
        drinker.Tick(2.4);
        Check(drinking.Finished && drinker.StartTipsy(1, () => true, () => { }, drinking) && drinker.IsTipsyWalking,
            "a completed drink enters the tipsy walk immediately");
        var interrupted = NewPet();
        var oldDrink = interrupted.Taste(true, false);
        interrupted.Tick(2.4);
        interrupted.JumpTo(new Point(600, area.Bottom));
        Check(!interrupted.StartTipsy(1, () => true, () => { }, oldDrink),
            "a completed drink cannot overwrite a newer action");
        int hiccupsA = 0, hiccupsB = 0;
        var first = new TipsyAction(null, 1, () => true, () => hiccupsA++, new NoPauseRandom());
        var second = new TipsyAction(null, 1, () => true, () => hiccupsB++, new NoPauseRandom());
        for (int i = 0; i < 200; i++) first.Tick(.04, a, a);
        for (int i = 0; i < 800; i++) second.Tick(.01, b, b);
        Check(a.Anchor == b.Anchor && a.LookRight == b.LookRight && hiccupsA == hiccupsB && hiccupsA > 0,
            "tipsy steps and hiccups are independent of render frequency");
        var edge = NewPet(); edge.Anchor = new Point(966, area.Bottom);
        var turn = new TipsyAction(null, 1, () => true, () => { }, new NoPauseRandom());
        for (int i = 0; i < 10; i++) turn.Tick(.04, edge, edge);
        Check(!edge.LookRight && edge.Anchor.X < 966, "tipsy turtle turns back at the work-area edge");
        var sober = NewPet();
        var stopping = new TipsyAction(null, 1, () => false, () => { }, new NoPauseRandom());
        for (int i = 0; i < 23; i++) stopping.Tick(.04, sober, sober);
        Check(stopping.HasNext(.04), "sobering waits until an upright point in the wobble");
        stopping.Tick(.04, sober, sober);
        Check(!stopping.HasNext(.04), "sobering stops the walk at the next upright point");
        a.CancelPreloading(); b.CancelPreloading(); edge.CancelPreloading(); sober.CancelPreloading(); sample.CancelPreloading(); framedPet.CancelPreloading(); drinker.CancelPreloading(); interrupted.CancelPreloading();
    }
}
