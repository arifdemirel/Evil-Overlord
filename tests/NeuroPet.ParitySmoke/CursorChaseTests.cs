using System.IO;
using System.Windows;
using NeuroPet.Core;
using NeuroPet.Core.Actions;
using NeuroPet.Core.Image;

static partial class Program
{
    private sealed class ChaseRoll(double value) : Random
    {
        public override double NextDouble() => value;
    }

    private static void TestCursorChase(string root)
    {
        var memory = new Companion();
        var now = DateTimeOffset.Now;
        Check(memory.Interpret("could you chase my cursor once?", now)?.Action == "chase" &&
            Companion.GroupAction("chase the mouse")?.Action == "chase" &&
            memory.Interpret("follow my cursor", now)?.Action == "follow" &&
            memory.Interpret("stop chasing", now)?.Action == "unfollow",
            "one-time chase, continuous follow and stopping have distinct English commands");
        string folder = Path.Combine(root, "img", "Eviling");
        var clips = FrameSet.LoadActions(folder, "Walk", "Run", "Dash", "Creep", "Tripping", "Falling", "Bouncing");
        var dash = clips["Dash"];
        var crawl = clips["Creep"];
        Check(dash.Travel(.02, 0) == 4 && dash.Travel(2, 0) == 400 && clips["Walk"].Travel(1, 0) == 50 &&
            clips["Run"].Travel(1, 0) == 150, "XML gait speeds are integrated over partial and repeated cycles");
        var turtleDash = FrameSet.LoadActions(Path.Combine(root, "img", "Tuteling"), "Dash")["Dash"];
        Check(turtleDash.Travel(1, 0) == 50, "the turtle uses its own shorter stride");
        double stride = crawl.Travel(crawl.Seconds, 0);
        Check(stride > 0 && Math.Abs(crawl.Travel(3 * crawl.Seconds, 0) - 3 * stride) < .0001 &&
            Enumerable.Range(0, crawl.Frames.Count).Any(i => Math.Abs(crawl.Travel(i * .04, 0) - crawl.Travel((i + 1) * .04, 0)) < .0001),
            "crawling includes the stationary frames between pushes");

        var work = new Rect(-1500, -100, 1400, 900);
        var pet = new Mascot(work, folder) { ScanWindows = false, Anchor = new Point(-1200, work.Bottom) };
        pet.FacePoint(new Point(-400, 120));
        var frames = new Dictionary<string, FrameSet?>
        {
            ["dash"] = dash, ["Tripping"] = clips["Tripping"], ["fall"] = clips["Falling"], ["land"] = clips["Bouncing"]
        };
        var path = new CursorChaseAction(pet, frames, new ChaseRoll(.5));
        for (int i = 0; i < 300 && path.Phase == "approach"; i++) path.Tick(.02, pet, pet);
        Check(path.Phase == "chase" && Math.Abs(pet.Anchor.X + 700) < .01,
            "the first two dashes cover separate fractions of the distance");
        pet.FacePoint(new Point(-250, 210));
        for (int i = 0; i < 300 && path.HasNext(.02); i++) path.Tick(.02, pet, pet);
        Check(path.Phase == "done" && Math.Abs(pet.Anchor.X + 350) < .01,
            "the final dash follows a moving target while preserving its chosen gap");
        pet.Anchor = new Point(-1200, work.Bottom);
        var slow = new MoveAction(crawl, -300) { UsePoseSpeed = true };
        for (int i = 0; i < 240; i++) slow.Tick(1d / 60, pet, pet);
        double after60Hz = pet.Anchor.X;
        pet.Anchor = new Point(-1200, work.Bottom);
        var quick = new MoveAction(crawl, -300) { UsePoseSpeed = true };
        for (int i = 0; i < 100; i++) quick.Tick(.04, pet, pet);
        Check(Math.Abs(after60Hz - pet.Anchor.X) < .001, "XML motion covers the same distance at 25 and 60 frames per second");
        pet.Anchor = new Point(-1200, work.Bottom);
        path = new CursorChaseAction(pet, frames, new ChaseRoll(.025));
        int trips = 0;
        for (int i = 0; i < 650 && path.HasNext(.02); i++)
        {
            string before = path.Phase;
            path.Tick(.02, pet, pet);
            if (before != "trip" && path.Phase == "trip" && path.Frames == clips["Tripping"]) trips++;
        }
        Check(trips == 2 && path.Phase == "done", "the optional stumble after each approach resumes the chase");
        var ledge = new Rect(-1100, 420, 500, 150);
        pet.SetLedges([ledge]);
        pet.Anchor = new Point(-720, ledge.Top);
        Check(pet.ChaseCursor(true) && pet.Activity == "mouse", "chasing can start on a window top");
        bool jumped = false;
        for (int i = 0; i < 1000 && pet.ChasingCursor; i++)
        {
            pet.Tick(.02);
            jumped |= pet.Anchor.Y < ledge.Top && pet.Anchor.X > -720;
        }
        Check(jumped && pet.Anchor.Y == work.Bottom && !pet.ChasingCursor && pet.Activity == "sit" &&
            Math.Abs(pet.Anchor.X + 250) <= 200, "the nearer edge leads to an outward jump, landing and seated look");
        pet.Anchor = new Point(-1050, ledge.Top);
        pet.ChaseCursor(true);
        pet.SetLedges([]);
        for (int i = 0; i < 800 && pet.ChasingCursor; i++) pet.Tick(.02);
        Check(!pet.ChasingCursor && pet.Anchor.Y == work.Bottom && Math.Abs(pet.Anchor.X + 250) <= 200,
            "a disappearing launch ledge causes a fall and the chase resumes");
        pet.Anchor = new Point(-1400, work.Bottom);
        pet.Climb(false);
        for (int i = 0; i < 300 && pet.Anchor.Y >= 580; i++) pet.Tick(.04);
        Check(pet.BorderPhase == "wall" && pet.ChaseCursor(true), "a wall-bound pet can leave the wall to chase the cursor");
        for (int i = 0; i < 1000 && pet.ChasingCursor; i++) pet.Tick(.02);
        Check(!pet.ChasingCursor && pet.Anchor.Y == work.Bottom && pet.Activity == "sit",
            "wall chase lands before approaching the pointer");
        TestSummonRoutes(pet, work, frames);
        pet.Focusing = true;
        Check(!pet.ChaseCursor(true), "focus suppresses a requested cursor chase");
        pet.Focusing = false;
        pet.FacePoint(new Point(300, 200));
        Check(!pet.ChaseCursor(true), "a cursor on a different monitor cannot redirect this pet");
        pet.FacePoint(new Point(-1200, 300));
        pet.ChaseCursor(true);
        pet.DragTo(new Point(-720, 320));
        pet.Tick(.1);
        Check(!pet.ChasingCursor && pet.Activity == "dragged" && pet.Anchor == new Point(-720, 320),
            "manual pickup cancels every remaining chase leg");
    }
}
