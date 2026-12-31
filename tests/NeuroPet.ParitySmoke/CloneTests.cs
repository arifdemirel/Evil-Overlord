using System.IO;
using System.Windows;
using NeuroPet.Core;
using NeuroPet.App;

static partial class Program
{
    private static void TestClones(string root)
    {
        var now = DateTimeOffset.UnixEpoch;
        var visit = new CloneVisit(now, 60, true, true);
        Check(!visit.GreetingDue(now.AddSeconds(2)) && visit.GreetingDue(now.AddMilliseconds(2200)),
            "clone greeting waits for arrival");
        visit.Greeted();
        Check(!visit.GreetingDue(now.AddSeconds(4)) && visit.Expires == now.AddMinutes(1), "clone greeting only once");
        visit.Recall(now.AddSeconds(5));
        visit.Recall(now.AddSeconds(7));
        Check(visit.Expires == now.AddSeconds(5) && !new CloneVisit(now, 1, true, true).GreetingDue(now.AddSeconds(3)),
            "recalling twice cannot extend a visit and expired clones never greet");
        Check(visit.BeginExit(5000, true) && visit.Leaving && !visit.BeginExit(5001, true) &&
            !visit.FinishExit(6599, false, false) && visit.Opacity == 1 &&
            !visit.FinishExit(13999, false, true) && visit.Opacity == 1, "finish clone goodbye with a bounded speech wait");
        Check(!visit.FinishExit(14000, false, true) && !visit.FinishExit(14500, false, false) &&
            Math.Abs(visit.Opacity - .275) < .001, "clone flickers during one second fade");
        Check(!visit.FinishExit(15000, true, false) && visit.Opacity == 1 && !visit.Leaving &&
            !visit.BeginExit(16000, true) && visit.Leaving && visit.FinishExit(17000, false, false),
            "catching or opening menu cancels fade then allows silent departure without a second goodbye");
        var other = new CloneVisit(now, 20, true, true);
        Check(!other.GreetingDue(now.AddSeconds(13)) && !other.BeginExit(20000, false) &&
            other.FinishExit(21000, false, false), "busy conversation suppresses late clone greetings and simultaneous goodbyes");
        TestSplitActions(root);
        Mascot Make(string name) => new Mascot(new Rect(-1200, 0, 1200, 800), Path.Combine(root, "img", name))
            { ScanWindows = false, Anchor = new Point(-600, 800) };
        var evil = Make("Eviling");
        evil.LaunchClone(true, false, true, 1.5);
        Check(evil.Anchor == new Point(-576, 656) && evil.LookRight, "invasion spawn scales from parent on a secondary monitor");
        evil.Tick(.02);
        Check(evil.Anchor.X > -576 && evil.Anchor.Y < 656, "invasion uses divided trajectory");
        var n = Make("Neuron");
        n.LaunchClone(false, true, false, 1);
        Check(n.Anchor.X == -568 && !n.LookRight, "gym bag appears opposite the facing direction");
        n.Tick(.02);
        Check(n.Anchor.X > -568 && n.Anchor.Y < 790, "gym bag clone rises away from parent");
        var w = Make("Weuron");
        w.LaunchClone(false, true, false, 1);
        Check(w.Anchor.X == -632 && !w.LookRight, "potion mirrors the gym bag");
        w.Tick(.02);
        Check(w.Anchor.X < -632 && w.Anchor.Y < 790, "potion uses mirrored launch velocity");
        w.Anchor = new Point(-600, 800);
        w.LaunchClone(true, false, false, 1);
        Check(w.Anchor.X == -664, "witch split has its own wider offset");
        w.FinishSplit(false, 1);
        Check(w.Anchor.X == -648 && !w.LookRight && w.IsFree, "witch parent turns without an extra leap");
        foreach (var pet in new[] { evil, n })
        {
            for (int i = 0; i < 150 && pet.Anchor.Y < 800; i++) pet.Tick(.02);
            Check(pet.Anchor.Y == 800 && pet.WorkArea.Contains(pet.Anchor), pet.CharacterName + " split lands within its monitor");
        }
    }
}
