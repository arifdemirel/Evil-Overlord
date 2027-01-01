using System.IO;
using System.Windows;
using NeuroPet.Core;
using NeuroPet.App;

static partial class Program
{
    private static void TestPetting(string root, PetResources resources)
    {
        var image = new Rect(0, 0, 128, 128);
        var origin = new Point(64, 34);
        var (head, stance) = resources.Head("Eviling Classic", "shime1");
        head.Intersect(image);
        Check(stance == 'S' && resources.Head("Eviling", "pat_h_12").Pose == 'T' &&
            resources.Head("Neuron", "pat_l_12").Pose == 'L', "pose metadata distinguishes standing, sitting and prone pats");
        var below = new Point(50, head.Bottom + 10);
        Check(!HeadStroke.Hit(head, below, false, false) && HeadStroke.Hit(head, below, true, false) &&
            !HeadStroke.Hit(head, below, true, true) && !HeadStroke.Hit(Rect.Empty, below, true, false),
            "repeated strokes expand the head target without taking over Tutel’s shell");
        var bounds = HeadStroke.ScaledBounds(new Rect(17, 5, 53, 28), 1.5);
        Check(bounds == new Rect(25, 7, 79, 42) && HeadStroke.Hit(bounds, bounds.TopLeft, false, false) &&
            !HeadStroke.Hit(bounds, bounds.TopRight, false, false) && !HeadStroke.Hit(bounds, bounds.BottomLeft, false, false),
            "scaled pat regions truncate once and exclude the lower and right edges");
        Check(HeadStroke.Hit(bounds, new Point(13, 8), true, false) &&
            !HeadStroke.Hit(bounds, new Point(12, 8), true, false),
            "the repeat-pat margin stays twelve desktop pixels at larger sizes");
        Check(HeartMotion.Origin(new Rect(17, 5, 53, 28), 192, 192, 1.5, true) == new Point(127, 24),
            "hearts follow the mirrored head and stay below the top eighth of the sprite");
        HeadStroke Start() => new(origin, image, Rect.Empty, 0);
        void Move(HeadStroke h, long ms, double x, double? local = null) =>
            h.Sample(ms, new Point(x, 34), new Point(local ?? x, 34), image, head, Rect.Empty);
        var hand = Start();
        Check(hand.Pose(false) == 12, "a pat starts at the centered, unpressed pose");
        for (int i = 1; i <= 6; i++) Move(hand, i * 40, 118);
        Check(hand.Pose(false) / 3 > 4 && hand.Pose(true) / 3 + hand.Pose(false) / 3 == 8 &&
            hand.Pose(true) % 3 == hand.Pose(false) % 3, "the head follows the pointer in both directions without reversing pressure");
        var missingHead = Start();
        for (int i = 1; i <= 15; i++)
            missingHead.Sample(40 * i, origin, origin, image, Rect.Empty, Rect.Empty);
        Check(missingHead.Pose(false) == 12, "frames without a head region do not invent a nuzzle");
        var poses = new HashSet<int>();
        for (int i = 7; i <= 60; i++) { Move(hand, i * 40, 118); poses.Add(hand.Pose(false)); }
        Check(poses.Count > 3 && poses.All(p => p is >= 0 and < 27) && !hand.Pulled, "a resting hand brings out the gentle nuzzle poses");
        int Hearts(bool moving)
        {
            var stroke = Start();
            var dice = new Random(7);
            int count = 0;
            for (int i = 1; i <= 100; i++)
            {
                Move(stroke, 40 * i, moving ? (i % 2 == 0 ? 36 : 92) : 64);
                if (stroke.EmitHeart(dice)) count++;
            }
            stroke.Release();
            for (int i = 0; i < 100; i++) if (stroke.EmitHeart(dice)) return -1;
            return count;
        }
        int still = Hearts(false), fast = Hearts(true);
        Check(still is >= 2 and <= 4 && fast > 3 * still, "heart frequency follows stroke speed and stops on release");
        var motion = HeartMotion.Create(new Random(2));
        var born = motion.At(0);
        var rising = motion.At(600);
        Check(born.Size < rising.Size && born.Y > rising.Y && rising.Opacity == 1 &&
            motion.At(960).Opacity is > .49 and < .51 && motion.At(1200).Opacity == 0,
            "hearts grow, rise, fade and expire after 30 steps");
        Check(HeartMotion.Art("Eviling").IsFrozen && HeartMotion.Art("Eviling") == HeartMotion.Art("Eviling") &&
            HeartMotion.Art("Tuteling") != HeartMotion.Art("Neuron"),
            "heart artwork is cached per character color");
        hand = Start();
        for (int i = 1; i <= 12; i++) Move(hand, i * 40, 300, 60);
        for (int i = 13; i <= 24; i++) Move(hand, i * 40, 60, 300);
        Check(!hand.Pulled, "movement of the pet alone cannot pick it up");
        hand = Start();
        for (int i = 1; i <= 8; i++) Move(hand, i * 40, 166);
        Move(hand, 360, 60);
        for (int i = 10; i <= 17; i++) Move(hand, i * 40, 166);
        Check(!hand.Pulled, "coming back during a broad stroke resets the pickup threshold");
        Move(hand, 720, 166);
        Check(hand.Pulled, "nine consecutive steps away from the body begin a deliberate drag");
        hand = Start();
        for (int i = 0; i < 500; i++) Move(hand, 1200, 260);
        Move(hand, 1240, 260);
        Check(!hand.Pulled, "a delayed render or burst of mouse events cannot simulate a sustained pull");
        Move(hand, 1280, 260);
        Check(hand.Pulled, "a long outward pull catches the pet sooner");
        Rect shell = resources.ShellBounds("shime1");
        var turtle = new HeadStroke(new Point(48, 108), image, shell, 0);
        for (int i = 1; i <= 4; i++) turtle.Sample(i * 40, new Point(110, 108), new Point(110, 108), image, head, shell);
        Check(turtle.Pulled, "Tutel uses the smaller shell outline and a shorter pickup delay");
        turtle = new HeadStroke(origin, image, shell, 0, peeking: true);
        Move(turtle, 160, 64);
        Check(!turtle.Pulled, "a short touch on a peeking turtle remains a pat");
        Move(turtle, 200, 64);
        Check(turtle.Pulled, "holding a peeking turtle catches it without movement");

        var pet = new Mascot(new Rect(0, 0, 1200, 800), Path.Combine(root, "img", "Eviling")) { ScanWindows = false };
        hand = Start();
        Check(pet.BeginStroke(hand, 'S') && pet.CurrentFramePair()?.Name == "pat_s_12", "standing pat selects the middle of the supplied pose grid");
        for (int i = 1; i <= 70; i++) { Move(hand, i * 40, 118); pet.Tick(.04); }
        Check(pet.Activity == "petted" && pet.CurrentFramePair()?.Name == $"pat_s_{hand.Pose(pet.LookRight):00}",
            "a sustained stroke holds its pose across normal action boundaries");
        hand.Release();
        for (int i = 0; i < 21; i++) pet.Tick(.04);
        Check(pet.Activity == "petted" && pet.CurrentFramePair()?.Name == "pat_s_12", "a released head settles gently and lingers");
        for (int i = 0; i < 4; i++) pet.Tick(.04);
        Check(pet.Activity == "stand", "the pet returns to standing after the linger interval");
        Check(pet.BeginStroke(Start(), 'T') && pet.CurrentFramePair()?.Name == "pat_t_12" &&
            pet.BeginStroke(Start(), 'L') && pet.CurrentFramePair()?.Name == "pat_l_12", "floor strokes respect sitting and lying artwork");
        pet.Hug();
        var hug = pet.CurrentFramePair();
        Check(!pet.BeginStroke(Start(), 'K') && pet.CurrentFramePair() == hug, "a busy pose keeps its action during petting");
        pet.Sit();
        pet.SetLedges([new Rect(300, 450, 500, 25)]);
        pet.Anchor = new Point(550, 450);
        Check(pet.BeginStroke(Start(), 'T') && pet.CurrentFramePair()?.Name == "pat_h_12", "elevated pats use the seated ledge artwork");
        pet.SetLedges([new Rect(307, 440, 500, 25)]);
        Check(pet.Anchor == new Point(557, 440), "a pat follows a moving ledge");
        pet.SetLedges(null);
        Check(pet.Activity == "falling", "removing the ledge interrupts the pat");
        pet.Anchor = new Point(100, 800);
        pet.Climb(false);
        for (int i = 0; i < 160 && pet.BorderPhase != "wall"; i++) pet.Tick(.04);
        hand = Start();
        var place = pet.Anchor;
        Check(pet.BeginStroke(hand, 'W'), "a stroke grips a wall without cancelling the climb");
        for (int i = 0; i < 30; i++) pet.Tick(.04);
        Check(pet.Anchor == place, "the pet stays in place under a hand on the wall");
        hand.Release();
        for (int i = 0; i < 16; i++) pet.Tick(.04);
        Check(pet.BorderPhase == "wall" && pet.Anchor == place, "the wall grip resumes with sixteen stationary pose ticks");
        pet.Tick(.04);
        Check(pet.BorderPhase == "wall" && Math.Abs(pet.Anchor.Y - place.Y + 1) < .001,
            "the first moving pose resumes the same climb one pixel above the grip");
        for (int i = 0; i < 75; i++) pet.Tick(.04);
        pet.Doze(45);
        Check(pet.GoingToSleep && !pet.IsAsleep && pet.Activity == "falling", "sleeping pets come down from the wall first");
        for (int i = 0; i < 160 && !pet.IsAsleep; i++) pet.Tick(.04);
        Check(pet.IsAsleep && pet.Anchor.X > 0 && pet.Anchor.Y == 800, "the nap begins after reaching safe ground");
        pet.Wake();
        pet.Anchor = new Point(450, 240);
        pet.Doze(45);
        pet.Wake();
        for (int i = 0; i < 50; i++) pet.Tick(.04);
        Check(!pet.IsAsleep && !pet.GoingToSleep && pet.CurrentOnGround, "waking during descent cancels the pending nap");
        pet.Anchor = new Point(600, 240);
        pet.Doze(45);
        pet.DragTo(new Point(400, 180));
        pet.Tick(.1);
        Check(!pet.GoingToSleep && pet.Activity == "dragged", "a pickup cancels a pending nap");
        pet.LoadCharacter(Path.Combine(root, "img", "Eviling Classic"));
        pet.Anchor = new Point(600, 800);
        Check(pet.BeginStroke(Start(), 'S') && pet.CurrentFramePair() != null, "Classic retains its available pat frames");
        pet.DragTo(new Point(400, 320));
        Check(!pet.BeginStroke(Start(), 'S') && pet.Activity == "dragged", "a held airborne sprite cannot start a ground pat");
    }
}
