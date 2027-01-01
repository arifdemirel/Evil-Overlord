using System.IO;
using System.Windows;
using NeuroPet.Core;
using NeuroPet.Core.Actions;
using NeuroPet.Core.Image;

static partial class Program
{
    private static void TestPackMotion(string root)
    {
        var screen = new Rect(-1600, -200, 1600, 1000);
        var edge = new Rect(-1200, 350, 780, 220);
        Mascot Pet(string name, double x, double y = 800) => new(screen, Path.Combine(root, "img", name))
            { ScanWindows = false, Anchor = new Point(x, y) };
        var rng = new Random(54);
        Check(LedgeExit.Plan(screen, edge, -850, -230, rng) is { Direction: 1, X: > -460 and < -440, Vx: >= 5 and < 7, Vy: >= -25 and <= -20 },
            "lower partner changes the choice of exit on a negative-coordinate screen");
        Check(LedgeExit.Plan(screen, edge, -850, -1450, rng) is { Direction: -1, Vx: < 0 } &&
            LedgeExit.Plan(screen, new Rect(-1600, 350, 800, 200), -1590, -1550, rng) is { Direction: 1 } &&
            LedgeExit.Plan(screen, new Rect(-1600, 350, 1600, 200), -800, -800, rng) == null,
            "partner exit avoids blocked monitor edges and handles full-width shelves");
        foreach (bool moving in new[] { false, true })
        {
            var first = Pet("Neuron", -840, 350);
            var second = Pet("Eviling", -230);
            first.SetLedges([edge]);
            first.Meet(second.Anchor.X, false);
            second.Meet(first.Anchor.X, true);
            bool ran = false, jumped = false, complete = false;
            double launch = 0;
            for (int i = 0; i < 700; i++)
            {
                first.TrackPartner(second);
                second.TrackPartner(first);
                first.Tick(.02);
                second.Tick(.02);
                if (first.HeadingToPartnerEdge && !ran)
                {
                    ran = true;
                    Check(!first.ReadyToMeet && !first.ApproachingPartner, "exit dash is separate from a shared contact");
                    if (moving)
                    {
                        var moved = edge;
                        moved.Offset(55, 0);
                        first.SetLedges([moved]);
                    }
                }
                if (!jumped && first.Anchor.Y < edge.Top) { jumped = true; launch = first.Anchor.X; }
                if (first.ReadyToMeet && second.ReadyToMeet && first.Anchor.Y == screen.Bottom &&
                    Math.Abs(first.Anchor.X - second.Anchor.X) < 1) { complete = true; break; }
            }
            Check(ran && jumped && complete && first.Meeting && second.Meeting,
                "a partner dashes outward, jumps, lands and resumes the original request");
            Check(launch > edge.Right - 41 + (moving ? 55 : 0) && launch < edge.Right - 12 + (moving ? 55 : 0),
                moving ? "moving ledge shifts the launch point" : "partner launches from the XML inset");
        }

        var runner = Pet("Neuron", -840, 350);
        runner.SetLedges([edge]);
        runner.Meet(-220, true);
        runner.TrackPartner(Pet("Eviling", -220));
        // A target must have its own active ground role.
        runner.Tick(.04);
        Check(!runner.HeadingToPartnerEdge, "wait for a partner to finish a fall before following");
        var waiting = Pet("Eviling", -200);
        waiting.Meet(-840, false);
        runner.TrackPartner(waiting);
        runner.Tick(.04);
        Check(runner.HeadingToPartnerEdge, "waiting partner can also leave a ledge");
        runner.DragTo(new Point(-650, 90));
        runner.EndMeeting();
        runner.Tick(.1);
        Check(!runner.Meeting && runner.Anchor == new Point(-650, 90), "drag cancels the pending edge jump");

        foreach (var mode in new[] { FrameMode.Smooth, FrameMode.Original, FrameMode.WalkingOnly })
        {
            var clips = FrameSet.LoadActions(Path.Combine(root, "img", "Neuron"), mode, "HurlKnockback", "Falling");
            var kick = clips["HurlKnockback"];
            Check(kick.OffsetAt(.04) == new Vector(20,-20) && kick.OffsetAt(.08) == new Vector(40,-30) &&
                kick.OffsetAt(4) == new Vector(60,-35), mode + " XML kick integrates all three signed displacements only once");
        }
        var host = Pet("Neuron", -770);
        host.LookRight = true;
        bool started = host.StartSharedPose("HurlAction");
        for (int i = 0; i < 500 && host.ActingTogether; i++) host.Tick(.04);
        Check(started && !host.ActingTogether && host.IsFree && host.LookRight && host.Anchor == new Point(-770,800),
            "a shared throw finishes facing the guest without picking an unrelated action");
        var followUp = new PackFall(null, 50, 0);
        followUp.Tick(.04, host, host);
        Check(!followUp.HasNext(0) && host.Anchor == new Point(-770,800),
            "a follow-up fall at rest does not skid beyond the landing point");
        var witch = Pet("Weuron", -800);
        witch.LookRight = true;
        witch.FinishSplit(true, 1.5);
        witch.Tick(.12);
        Check(witch.Anchor == new Point(-890, 747.5), "potion parent moves left while facing right at 150 percent scale");
        var girl = Pet("Neuron", -800);
        girl.LookRight = true;
        girl.FinishSplit(true, 1.5);
        for (int i = 0; i < 6; i++) girl.Tick(.02);
        Check((girl.Anchor - new Point(-710, 747.5)).Length < .001, "gym bag parent mirrors potion movement at 50 frames per second");
        girl.Anchor = new Point(-800,800);
        girl.Recoil(-1, false);
        girl.Tick(.12);
        Check(girl.Anchor == new Point(-860,765), "thrower moves back and up through three recoil poses");
        var evil = Pet("Eviling", -800);
        evil.Recoil(1, true);
        evil.Tick(.04);
        Check(evil.Anchor == new Point(-750,750), "hurled sister starts with her own signed XML launch");
        var turtle = Pet("Tuteling", -800);
        turtle.LaunchTurtle(-1, .5);
        turtle.Tick(.04);
        Check(turtle.Anchor == new Point(-825,775), "turtle mirrors its release before entering the first arc");
        turtle.Tick(.04);
        Check(turtle.Anchor == new Point(-848,753), "turtle flight moves by whole pixels and retains fractional velocity");
        turtle.Tick(.04);
        Check(turtle.Anchor == new Point(-871,731), "turtle flight carries subpixel motion across ticks with one percent vertical resistance");
        var from = new Point(-900, 230);
        Point Simulate(string name, double dt, int count)
        {
            var pet = Pet(name, from.X, from.Y);
            var falling = FrameSet.LoadActions(Path.Combine(root, "img", name), "Falling")["Falling"];
            var flight = new PackFall(falling, 10, -12);
            for (int i = 0; i < count; i++) flight.Tick(dt, pet, pet);
            return pet.Anchor;
        }
        var normal = Simulate("Neuron", .04, 5);
        var dropped = Pet("Neuron", from.X, from.Y);
        dropped.PutDown(250, -300);
        for (int i = 0; i < 12; i++) dropped.Tick(1d / 60);
        Check((dropped.Anchor - normal).Length < .00001 && dropped.LookRight,
            "a pointer throw uses the same signed displacement and facing as a character pack launch");
        Check((normal - Simulate("Neuron", 1d/60, 12)).Length < .00001, "pack physics is independent of display refresh");
        Check(Simulate("Weuron", .04, 5).Y > normal.Y, "Weuron's stronger vertical resistance comes from her own XML");
        var fast = Pet("Eviling", -1100, 290);
        fast.SetLedges([new Rect(-1062, 300, 22, 80)]);
        var crossed = new PackFall(null, 95, 28);
        crossed.Tick(.04, fast, fast);
        Check(fast.Anchor.Y == 300 && fast.IsOnGround(fast.Anchor) && !crossed.HasNext(0),
            "a fast diagonal fall cannot skip a narrow ledge between screen updates");
        fast.DragTo(new Point(-1100, 290));
        fast.PutDown(2375, 700);
        fast.Tick(.04);
        Check(fast.CurrentOnGround && fast.Anchor.Y == 300 && !fast.CanBump,
            "pointer releases also stop on narrow ledges before the next render");
    }
}
