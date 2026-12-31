using System.Windows;
using NeuroPet.Core;
using NeuroPet.Core.Actions;
using NeuroPet.Core.Image;

static partial class Program
{
    private static void TestSummonRoutes(Mascot pet, Rect work, Dictionary<string, FrameSet?> frames)
    {
        var below = new Rect(work.Left, 500, work.Width, 140);
        var above = new Rect(work.Left, 230, work.Width, 100);
        pet.SetLedges([above, below]);
        pet.Anchor = new Point(-1250, above.Top);
        var path = new CursorChaseAction(pet, frames, new ChaseRoll(.5));
        int landings = 0;
        for (int i = 0; i < 1100 && path.HasNext(.02); i++)
        {
            string phase = path.Phase;
            path.Tick(.02, pet, pet);
            if (phase == "fall" && path.Phase == "land") landings++;
        }
        Check(landings == 2 && pet.Anchor.Y == work.Bottom && path.Phase == "done",
            "a cursor chase descends through two full-width ledges before starting its approach");
        var recovery = new LandingRecovery(frames["land"], frames["dash"]);
        pet.Speed = .5;
        recovery.Tick(frames["land"]!.Seconds * 2, pet, pet);
        Check(recovery.Standing && recovery.Frames == frames["dash"] && recovery.PoseTime < 1e-6,
            "the shared landing pause starts after the entire bounce, even at half speed");
        for (int i = 0; i < 7; i++) recovery.Tick(.08, pet, pet);
        bool stillStanding = recovery.HasNext(.08);
        recovery.Tick(.08, pet, pet);
        Check(stillStanding && !recovery.HasNext(.08), "an interrupted errand waits eight pack ticks before resuming");
        pet.Speed = 1;
        var pinned = new Rect(work.Left, 360, 280, 150);
        pet.SetLedges([pinned]);
        pet.Anchor = new Point(work.Left + 10, pinned.Top);
        path = new CursorChaseAction(pet, frames, new ChaseRoll(.5));
        for (int i = 0; i < 180 && path.Phase == "edge"; i++) path.Tick(.02, pet, pet);
        Check(path.Phase == "fall" && pet.Anchor.X == pinned.Right - 30 && pet.LookRight,
            "a window against the left screen border uses its open right edge");

        double Arrive(Rect area, int index, int count, double pointer)
        {
            pet.Anchor = new Point(pet.WorkArea.Left + 60, pet.WorkArea.Bottom);
            pet.Follow(true);
            if (!pet.Summon(area, new Point(area.Left + 120, area.Top + 50), index, count)) return double.NaN;
            pet.FacePoint(new Point(pointer, area.Top + 60));
            for (int i = 0; i < 1500 && pet.ChasingCursor; i++) pet.Tick(.02);
            return !pet.ChasingCursor && !pet.IsFollowing && pet.Anchor.Y == area.Bottom ? pet.Anchor.X : double.NaN;
        }
        var other = new Rect(0, -50, 900, 650);
        Check(Arrive(other, 1, 3, 660) == 660 && pet.WorkArea == other, "summoning across screens replaces follow and tracks a moving target");
        pet.Anchor = new Point(616.995, other.Bottom);
        var lastStep = new MoveAction(frames["dash"], 621, 200) { UsePoseSpeed = true };
        lastStep.Tick(.02, pet, pet);
        Check(!lastStep.HasNext(.02) && pet.Anchor.X == 621, "a fractional final dash snaps to the exact group slot");
        var right = Enumerable.Range(0, 3).Select(i => Arrive(other, i, 3, 1500)).ToArray();
        Check(right.SequenceEqual(new double[] { 621, 731, 841 }), "a pinned screen keeps all three arrivals distinct at the right edge");
        var tiny = new Rect(-390, -30, 248, 540);
        Check(Arrive(tiny, 0, 3, -500) == -346 && Arrive(tiny, 2, 3, -500) == -186,
            "group spacing compresses on a narrow negative-coordinate screen");
        Check(double.IsFinite(Arrive(work, 0, 1, -530)) && Math.Abs(pet.Anchor.X + 530) <= 200,
            "a solo summon retains the pack's variable cursor gap");
        pet.PutDown(320, -300, false);
        Check(!pet.Summon(other, new Point(400, 300), 0, 1) && pet.WorkArea == work,
            "a summon cannot interrupt a pointer throw even with collisions off");
        pet.ReleaseDrag();
        pet.Tick(.04);
        pet.SetLedges([]);
    }
}
