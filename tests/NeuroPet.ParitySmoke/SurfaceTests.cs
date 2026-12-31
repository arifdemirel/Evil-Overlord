using System.IO;
using System.Windows;
using NeuroPet.Core;
using NeuroPet.Core.Image;
using NeuroPet.Core.Actions;

static partial class Program
{
    private static void TestSurfaceSequences(string root)
    {
        var area = new Rect(-1300, -120, 1200, 800);
        var pet = new Mascot(area, Path.Combine(root, "img", "Eviling")) { ScanWindows = false };
        void AdvanceUntil(Func<bool> condition)
        {
            for (int i = 0; i < 1200 && !condition(); i++) pet.Tick(.02);
        }
        foreach (bool right in new[] { false, true })
        {
            pet.Anchor = new Point(-700, area.Bottom);
            string name = right ? "WalkRightAlongFloorAndSit" : "WalkLeftAndSit";
            Check(pet.StartSurfaceRoutine(name, area) && pet.Activity == "walk", "begin " + name);
            pet.Tick(.02);
            Check(pet.LookRight == right && Math.Abs(pet.Anchor.X + 700) == (right ? 1 : 3), name + " uses the XML stride");
            AdvanceUntil(() => pet.Activity == "stand");
            Check(pet.LookRight == right && (right ? area.Right - pet.Anchor.X : pet.Anchor.X - area.Left) is >= 100 and <= 400,
                name + " pauses before turning");
            AdvanceUntil(() => pet.Activity == "sit");
            Check(pet.Activity == "sit" && pet.LookRight != right, name + " faces inward before sitting");
        }
        pet.FacePoint(new Point(-1200, 200));
        pet.StartSurfaceRoutine("SitAndFaceMouse", area);
        pet.Tick(.02);
        pet.FacePoint(new Point(-110, 200));
        Check(!pet.LookRight, "sitting pet holds its gaze until the next look");
        AdvanceUntil(() => pet.LookRight);
        Check(pet.LookRight && pet.Activity == "sit", "seated pet turns toward the new cursor position");
        pet.StartSurfaceRoutine("SitWhileDanglingLegs", area);
        Check(!pet.IsDangling && pet.CurrentFramePair() != null, "legs-up pose precedes dangling");
        AdvanceUntil(() => pet.IsDangling);
        Check(pet.IsDangling, "dangling loop begins after the transition");
        AdvanceUntil(() => !pet.IsDangling);
        Check(pet.Activity == "sit", "legs settle after dangling");

        var ledge = new Rect(-925, 230, 90, 12);
        pet.SetLedges([ledge]);
        pet.Anchor = new Point(-880, ledge.Top);
        pet.Sit();
        Check(pet.IsDangling && pet.CurrentFramePair()?.Name == "tw_legs_32_001", "a seated pet lets its legs hang over the ledge");
        pet.LieDown();
        Check(pet.IsDangling && pet.CurrentFramePair()?.Name == "tw_legs_32_001", "a floor-cut lying pose is substituted on a ledge");
        pet.Anchor = new Point(-880, area.Bottom);
        Check(!pet.IsDangling && pet.Activity == "lie", "floor art is restored without changing the underlying action");
        var clips = FrameSet.LoadActions(Path.Combine(root, "img", "Eviling"), "Bouncing", "ClimbWall", "ClimbCeiling",
            "Walk", "Sit", "Stand");
        var landing = clips["Bouncing"].ElevatedLanding;
        Check(landing != null && landing.Seconds >= .4 && landing.Frames.Count < clips["Bouncing"].Frames.Count &&
            landing.Frames.All(p => !p.Name.Contains("_18_") && !p.Name.Contains("_19_") &&
                p.Name is not "shime18" and not "shime19"), "window landings skip floor-only frames and hold the recovery pose");
        var up = clips["ClimbWall"];
        Check(up.Descending is { } down && down.Frames.Count > 0 && down.Travel(down.Seconds, 0) > 0 &&
            up.Travel(up.Seconds, 0) > 0 && clips["ClimbCeiling"].Travel(clips["ClimbCeiling"].Seconds, 0) > 0,
            "wall directions and ceiling travel come from their own XML motion");
        var catalog = new Dictionary<string, FrameSet?>
        {
            ["wall"] = up, ["ceiling"] = clips["ClimbCeiling"], ["sit"] = clips["Sit"],
            ["walk"] = clips["Walk"], ["stay"] = clips["Stand"]
        };
        Rect window = new(-1050, 120, 550, 310);
        var weights = BehaviorWeights.Load(Path.Combine(root, "img", "Eviling"));
        foreach (bool right in new[] { true, false })
        {
            pet.Anchor = new Point(right ? -360 : -1200, 440);
            var climb = new WindowClimbAction(catalog, pet.Anchor, window,
                right ? "JumpOnIERightWall" : "JumpOnIELeftWall", weights, new Random(18));
            int seated = 0, upright = 0;
            bool inward = false;
            for (int i = 0; i < 2500 && climb.HasNext(.04); i++)
            {
                if (climb.Phase == "sit") seated++;
                if (climb.Phase == "stand") upright++;
                if (climb.Phase == "walk" && pet.LookRight != right) inward = true;
                climb.Tick(.04, pet, pet);
            }
            Check(climb.Phase == "done" && seated == 5 && upright is >= 10 and <= 20 && inward &&
                pet.Anchor.Y == window.Top && (right ? window.Right - pet.Anchor.X : pet.Anchor.X - window.Left) is >= 4 and <= 100,
                $"window climb from the {(right ? "right" : "left")} sits, stands and walks inward");
        }
        foreach (string action in new[] { "JumpFromLeftEdgeOfIE", "WalkRightAlongIEAndJump" })
        {
            pet.SetLedges([ledge]);
            pet.Anchor = new Point(-880, ledge.Top);
            Check(pet.StartSurfaceRoutine(action, ledge), action + " starts on a narrow ledge");
            AdvanceUntil(() => pet.Activity == "falling");
            double x = pet.Anchor.X;
            pet.Tick(.02);
            Check(pet.Anchor.Y < ledge.Top && (action.Contains("Right") ? pet.Anchor.X > x : pet.Anchor.X < x),
                action + " launches up and outward");
            AdvanceUntil(() => pet.Anchor.Y == area.Bottom);
            Check(pet.Anchor.Y == area.Bottom && pet.CurrentOnGround, action + " lands on the desktop");
        }
        pet.Anchor = new Point(-880, ledge.Top);
        pet.StartSurfaceRoutine("WalkLeftAlongIEAndSit", ledge);
        pet.SetLedges([]);
        Check(pet.Activity == "falling", "removing a ledge interrupts an approach before the sit");
        pet.Anchor = new Point(-700, area.Bottom);
        pet.StartSurfaceRoutine("WalkLeftAndSit", area);
        pet.DragTo(new Point(-750, 60));
        for (int i = 0; i < 100; i++) pet.Tick(.1);
        Check(pet.Activity == "dragged" && pet.Anchor == new Point(-750, 60), "drag cancels all pending surface steps");
    }
}
