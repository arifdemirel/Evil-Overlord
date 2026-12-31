using System.Windows;
using NeuroPet.Core;

static partial class Program
{
    private static void TestRpsFinish(string root)
    {
        var memory = new Companion();
        PetCommand? Say(string text) => memory.Interpret(text, DateTimeOffset.Now);
        Check(Say("✊") == Say("rock") && Say("✌️") == Say("scissors") && Say("✋") == Say("paper") &&
            Say("I choose scissors") == new PetCommand("rps", "scissors") && Say("I don't choose rock")?.Action != "rps",
            "direct English sign choices and hand signs work without matching negative chat");
        var pet = new Dancer(root, "Eviling", 600).Pet;
        void Steps(int ticks)
        {
            for (int i = 0; i < ticks; i++) pet.Tick(.04);
        }
        string? Frame() => pet.CurrentFramePair()?.Name;
        pet.Rps(1);
        Steps(5);
        Check(Frame() == "rps_i05", "raising a sign takes six pack frames");
        Steps(12);
        Check(Frame() == "rps_s05", "smooth play shows every swing frame");
        pet.Frames = FrameMode.Original;
        Check(Frame() == "rps_s03", "original frame mode groups the swings in threes");
        Steps(31);
        Check(Frame() == "rps_ts00" && pet.RpsRevealReady, "scissors appear immediately after the third swing");
        Steps(12);
        Check(Frame() == "rps_ts06", "reduced motion keeps the first held sign");
        pet.Frames = FrameMode.Smooth;
        Check(Frame() == "rps_ts08", "smooth play cycles the held sign every 110 ms");
        pet.Rps(0, late: true);
        Steps(58);
        Check(Frame() == "rps_s03" && !pet.RpsRevealReady, "a late throw hesitates through five poses over 520 ms");
        Steps(3);
        pet.FinishRps(true);
        Steps(30);
        Check(Frame() == "rps_i05" && !pet.RpsReadyAgain, "a settled match starts lowering the hand in reverse");
        Steps(5);
        Check(Frame() == "rps_i00", "the final lower pose is the first raised frame");
        Steps(10);
        Check(!pet.IsRps && pet.Activity == "dance", "Evil celebrates a friendly win with the dance fallback");
        var sister = new Dancer(root, "Neuron", 490).Pet;
        sister.Rps(0);
        sister.Tick(2);
        sister.FinishRps(true);
        for (int i = 0; i < 45; i++) sister.Tick(.04);
        Check(sister.Performing == "HeartHeartHeartAction", "Neuro celebrates a friendly win with hearts");
        pet.Rps(2);
        Steps(48);
        pet.FinishRps(false, true);
        Steps(45);
        Check(pet.Activity == "sit", "a losing pet sits after the wager");
        pet.Rps(2);
        Steps(48);
        pet.FinishRps(true, true);
        Steps(45);
        Check(pet.IsFree, "a wager winner is free to collect the prize");
        pet.Rps(1);
        Steps(48);
        pet.FinishRps(true);
        pet.DragTo(new Point(240, 440));
        Steps(55);
        Check(pet.Activity == "dragged", "pickup cancels a pending victory without a delayed action");
        pet.BeginHiding();
        pet.Sit();
        Check(!pet.InHidingPose, "even a replacement sitting pose takes ownership away from hiding");
    }

    private static void TestRpsFormation(string root)
    {
        var left = new Dancer(root, "Eviling", 245).Pet;
        var right = new Dancer(root, "Neuron", 1025).Pet;
        var judge = new Dancer(root, "Tuteling", 570).Pet;
        TestRpsFinish(root);
        var formation = new RpsFormation(right, left, judge, 1, 0);
        Check(formation.Advance(0, true) == RpsFormation.State.Gathering && left.IsRps && judge.IsRps &&
            right.IsRps && !right.RpsRevealReady && !judge.IsFree, "wager reserves all participants without revealing a sign");
        RpsFormation.State Walk()
        {
            for (int i = 1; i < 500; i++)
            {
                foreach (var pet in new[] { left, right, judge }) if (pet.IsRps) pet.Tick(.04);
                var status = formation.Advance(i * 40, true);
                if (status != RpsFormation.State.Gathering) return status;
            }
            return RpsFormation.State.Gathering;
        }
        var gathered = Walk();
        Check(gathered == RpsFormation.State.Ready && left.Anchor.X == 543 && right.Anchor.X == 727 &&
            judge.Anchor.X == 635 && left.LookRight && !right.LookRight,
            "RPS preserves sides with two players facing each other around the referee");
        left.Rps(0, true);
        right.Rps(1, true);
        formation.Release();
        Check(judge.IsFree && left.IsRps && right.IsRps && !left.TakingStage,
            "releasing the gathering marks preserves the actual wager");
        left.StopRps();
        right.StopRps();
        right.Anchor = new Point(1195, 800);
        formation = new RpsFormation(right, null, judge, 1, 0);
        Check(Walk() == RpsFormation.State.Ready && right.Anchor.X == 1058 && !right.LookRight &&
            judge.Anchor.X == 966 && judge.LookRight, "user match respects edge margin and Tutel faces the player");
        formation.Release();
        formation = new RpsFormation(right, left, judge, 1, 0);
        judge.DragTo(new Point(712, 551));
        Check(Walk() == RpsFormation.State.Ready && !formation.HasReferee && judge.Anchor == new Point(712, 551),
            "interrupted referee leaves without blocking the two players");
        left.Dance();
        Check(formation.Advance(19000, false) == RpsFormation.State.Cancelled && left.Activity == "dance" && right.IsFree,
            "a player changing action tears down the wager before any settlement");
        formation = new RpsFormation(right, null, null, 1, 0);
        Check(formation.Advance(20000, false) == RpsFormation.State.Cancelled && right.IsFree, "RPS timeout frees the player");
        formation = new RpsFormation(right, left, null, 1, 0);
        right.WorkArea = new Rect(-1200, 0, 1200, 800);
        Check(formation.Advance(100, false) == RpsFormation.State.Cancelled && !left.IsRps && !right.IsRps,
            "changing monitors cancels an unfinished formation");
    }
}
