using System.IO;
using System.Windows;
using NeuroPet.App;
using NeuroPet.Core;
using NeuroPet.Core.Image;

static partial class Program
{
    private static void TestActivityLevels(string root)
    {
        const ActivityLevel calm = ActivityLevel.Calm, normal = ActivityLevel.Normal, active = ActivityLevel.Active;
        Check(new PetSettings().ActivityLevel == normal && calm.StayTicks(501) == 752 &&
            active.StayTicks(501) == 251 && normal.StayTicks(501) == 501, "activity presets scale rests in 40 ms ticks");
        Check(active.StayTicks(1) == 1 && calm.StayTicks(0) == 0 && active.StayTicks(int.MaxValue) == int.MaxValue,
            "one-tick and open-ended stays survive activity changes");
        Check(calm.Weight("SitDown", 100, null) == 160 && active.Weight("HoldOntoWall", 100, null) == 50 &&
            calm.Weight("SprawlBlush", 100, null) == 160 && active.Weight("RunAlongIECeiling", 100, null) == 100,
            "activity levels bias sitting, holds and blushes independently of running");
        Check(normal.Weight("SitAndFaceMouse", 33, null) == 8 && normal.Weight("SitDown", 100, "SitDown") == 40 &&
            normal.Weight("LieDown", 100, "SitDown") == 70 && active.Weight("StandUp", 100, "StandUp") == 17.5 &&
            calm.Weight("WalkAlongIECeiling", 100, "WalkAlongIECeiling") == 60, "repeated poses and related sitting behaviors have separate penalties");
        Check(calm.Weight("HugNeuro", 1000, null) == 30 && normal.Weight("HugEvil", 1000, null) == 60 &&
            active.Weight("HugEvil", 1000, null) == 100 && active.Weight("HugEvil", 0, null, true) == 0,
            "available hugs use activity weights without enabling disabled behaviors");
        Check(normal.Weight("HugNeuro", 1000, null, true) == 2500 && normal.Weight("HurlEvil", 10, null, true) == 600 &&
            active.Weight("ThrowTutel", 50, null, true) == 400 && calm.Weight("AskToBeThrown", 50, null) == 20,
            "invitations are favored over unprompted approaches");
        Check(!ActivityRules.CanChangeBack(44999) && ActivityRules.CanChangeBack(45000) &&
            normal.Weight("TransformIntoNeuro", 1, null) == 70, "automatic transformation has a minimum form age");
        var file = Path.GetTempFileName();
        try
        {
            new PetSettings { ActivityLevel = active, OriginalDurations = true, Speed = .5 }.Save(file);
            var settings = PetSettings.Load(file);
            Check(settings.ActivityLevel == active && settings.OriginalDurations && settings.Speed == .5,
                "activity, animation speed and long rests save independently");
            File.WriteAllText(file, "{}");
            Check(PetSettings.Load(file).ActivityLevel == normal, "older settings use normal activity");
        }
        finally { File.Delete(file); }
        var runner = new Dancer(root, "Neuron", 150).Pet;
        var guest = new Dancer(root, "Eviling", 850).Pet;
        var turtle = new Dancer(root, "Tuteling", 800).Pet;
        Check(guest.OfferPlay("AskForHugs") && guest.Invitation == "AskForHugs" &&
            guest.Activity == "askhug" && !guest.Meeting && runner.IsFree, "asking for a hug does not seize another pet");
        guest.Tick(.5);
        guest.DragTo(new Point(50, 200));
        Check(guest.Invitation == null && guest.Activity == "dragged", "drag cancels the invitation");
        turtle.Level = active;
        Check(turtle.OfferPlay("AskToBeThrown") && !runner.OfferPlay("AskToBeThrown"), "only Tutel offers a turtle toss");
        for (int i = 0; i < 205; i++) turtle.Tick(.04);
        Check(turtle.Invitation == null, "unanswered active turtle invitation expires after eight seconds");
        var ledge = new Rect(10, 430, 1100, 120);
        runner.SetLedges([ledge]);
        runner.Anchor = new Point(550, 430);
        Check(runner.OfferPlay("AskForHugs"), "open arms are available on a ledge");
        runner.SetLedges([]);
        runner.Tick(.02);
        Check(runner.Invitation == null && !runner.CurrentOnGround, "a falling pet temporarily withdraws its invitation");
        for (int i = 0; i < 150 && runner.Invitation == null; i++) runner.Tick(.02);
        Check(runner.Invitation == "AskForHugs" && runner.Anchor.Y == 800, "open arms return after landing and a short rest");
        runner.SetLedges([ledge]);
        runner.Anchor = new Point(520, 430);
        Check(runner.StartSharedPose("HugAction") && runner.ActingTogether, "paired pose owns the combined sprite");
        runner.SetLedges([]);
        runner.Tick(.02);
        Check(runner.ActingTogether && !runner.IsOnGround(runner.Anchor), "support loss is visible to the shared pose owner");
        runner.LeaveSharedPose();
        Check(!runner.ActingTogether && runner.Activity == "falling", "unpaired actor resumes normal gravity");
        runner.Anchor = new Point(200, 800);
        runner.StartSharedPose("HurlAction");
        runner.Dance();
        runner.LeaveSharedPose();
        Check(runner.Activity == "dance", "ending a shared pose preserves a newer action");
        var xml = FrameSet.LoadActions(Path.Combine(root, "img", "Eviling"), "RunToThrowTutel")["RunToThrowTutel"];
        Check(xml.Travel(.48, 0) == 480 && xml.Travel(.8, 0) == 800 && xml.CatchPose?.Frames[0].Name == "prep1",
            "sprint loops while the target moves and uses an independent stationary clip");
        runner.Meet(400, false, "NoticeFallingTutel");
        for (int i = 0; i < 150 && runner.Anchor.X != 400; i++) runner.Tick(.02);
        Check(runner.Anchor.X == 400 && runner.ApproachingPartner && runner.CurrentFramePair()?.Name == "prep1",
            "catcher prepares directly below the target");
        runner.TrackPartner(250);
        runner.Tick(.04);
        Check(runner.Anchor.X == 380 && runner.CurrentFramePair()?.Name.StartsWith("sprint") == true,
            "catcher resumes running after the turtle moves");
        runner.Level = calm;
        runner.LoadCharacter(Path.Combine(root, "img", "Weuron"));
        Check(runner.Level == calm && !runner.CanChangeBackAutomatically, "transforming keeps the activity level and resets time in the new form");
    }
}
