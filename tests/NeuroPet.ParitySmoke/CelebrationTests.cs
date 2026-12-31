using System.Windows;
using NeuroPet.Core;
using NeuroPet.App;
using Cue = NeuroPet.Core.BirthdayParty.Cue;
using Kind = NeuroPet.Core.NewYearShow.Kind;

static partial class Program
{
    private static void TestCelebrations(string root)
    {
        var memory = new Companion();
        string? Ask(string text) => memory.Interpret(text, DateTimeOffset.Now)?.Action;
        Check(Ask("Could you bring me a birthday cake?") == "cake" && Ask("Let's have a birthday party!") == "cake" &&
            Ask("practice the New Year's countdown") == "countdown" && Ask("set off some fireworks") == "fireworks",
            "English requests for cakes, parties, rehearsal and fireworks");
        Check(Ask("What is a birthday party?") != "cake" && Ask("Don't set off fireworks") != "fireworks" &&
            Ask("Yesterday we practiced the new year countdown") != "countdown" && Ask("sing Birthday Party") == "requestSong",
            "negative chat, questions, past events and song names do not start a celebration");
        Check(PetEvents.Birthday(" 2000. 2 . 29 ") == "2000-02-29" && PetEvents.Birthday("2001.2.29") == null,
            "spaced and dotted dates still require a real birthday");
        var zero = new DateTime(2027, 1, 1);
        Check(PetEvents.CloseToMidnight(zero.AddMinutes(-4)) && !PetEvents.CloseToMidnight(zero.AddSeconds(-241)) &&
            !PetEvents.CloseToMidnight(zero), "the final four minutes reserve the stage for midnight");
        TestBirthdaySequence();
        TestNewYearSequence();
        TestPartyGroup(root);
        TestFireworks();
    }

    private static void TestBirthdaySequence()
    {
        var cake = new BirthdayParty(0);
        Cue Tick(long t, bool ready = true, bool talking = false) => cake.Advance(t, ready, talking, false, false, true);
        Check(cake.Digits == "***" && Tick(0) == Cue.Cake && !cake.Blow(1, 50) && Tick(499) == Cue.None && cake.Flames == 0,
            "an unknown age starts with three unlit hearts and ignores early clicks");
        Tick(500, false);
        Tick(650, true, true);
        Check(cake.Flames == 0, "cake lighting waits for both the approach and the opening line");
        Tick(1000);
        Tick(1259);
        Check(cake.Flames == 1 && cake.Burning(0) && !cake.Blow(0, 1259), "the first candle lights without opening the wish early");
        Tick(1260);
        Check(cake.Flames == 2 && Tick(1520) == Cue.None && cake.Flames == 3, "candles ignite every 260 milliseconds");
        Check(Tick(1780) == Cue.Wish && cake.Ready && cake.Nearest(0, 50, false) == -1 &&
            cake.Nearest(0, 50, true) == 1 && cake.Nearest(-16, 22, false) == 0,
            "a party without a track goes straight to a wish and accepts cake or flame clicks");
        Check(!cake.Blow(-1, 1790) && cake.Blow(1, 1800) && !cake.Blow(1, 1850) && cake.Nearest(2, 0, true) == 2 &&
            !cake.Blow(3, 1900), "each click finds only the nearest remaining candle");
        Tick(2280);
        Tick(47279);
        Check(cake.Flames == 2 && Tick(47280) == Cue.None && cake.Flames == 1 && Tick(47459) == Cue.None && cake.Flames == 1,
            "a 45-second wish timeout starts an assisted blow without clearing every flame at once");
        Tick(47460);
        Check(cake.Wished && !cake.Ready && cake.Flames == 0 && Tick(47959) == Cue.None && Tick(47960) == Cue.Fireworks,
            "the last flame starts a half-second delay before the fireworks");
        Check(Tick(48460, talking: true) == Cue.None && Tick(49000) == Cue.SecondCheer && Tick(49500) == Cue.Lower &&
            Tick(50399) == Cue.None && Tick(50400) == Cue.Dance, "the two birthday cheers clear before lowering and dancing");
        Tick(72400);
        Check(cake.Opacity(72750) == .5 && Tick(73100) == Cue.Close && Tick(74000) == Cue.None,
            "the cake stays for 22 seconds, fades for 700 ms and closes only once");

        var digits = new BirthdayParty(109);
        Cue Track(long t, bool playing = false) => digits.Advance(t, false, false, true, playing, false);
        Track(0);
        Track(7999);
        Check(digits.Digits == "109" && digits.Offset(0) == -21 && digits.Flames == 0 && new BirthdayParty(24).Offset(1) == 11.5,
            "numeric candles use tighter spacing for three digits");
        Track(8000);
        Check(Track(8780) == Cue.Sing && Track(9280) == Cue.Play && Track(10280, true) == Cue.None &&
            Track(23480, true) == Cue.Wish, "slow guests and a long selected track cannot block the wish indefinitely");
        Check(digits.Blow(0, 23500) && digits.Blow(2, 23520) && digits.Blow(1, 23540) && Track(24040) == Cue.Fireworks &&
            Track(24540) == Cue.Lower, "one speaker gives a single cheer after three manual clicks");
    }

    private static void TestNewYearSequence()
    {
        var show = new NewYearShow(Kind.Midnight, 2027);
        NewYearShow.Cues At(double t, bool singing = false, bool talking = false, bool grouped = false) =>
            show.Advance(t, singing, talking, 2, grouped);
        Check(!At(-65).Minute && !At(-57, true).Minute && At(-55).Minute && !At(-54).Minute,
            "the minute announcement waits for singing and fires just once");
        Check(!At(-46).Gather && At(-45).Gather && !At(-43).Gather && At(-42).Gather &&
            !At(-39, grouped: true).Gather && !At(-36, talking: true).Gather && !At(-1.5, grouped: true).Gather,
            "the cast retries at three-second intervals and avoids speech and active formations");
        var practice = new NewYearShow(Kind.Practice, 2027);
        Check(practice.Advance(-17, false, true, 2, false).Gather && !practice.Annual && practice.Duration == 11,
            "a rehearsal can gather during its announcement without marking a calendar event");
        Check(practice.Advance(-10, false, false, 2, true).Number == 10 &&
            practice.Advance(-9.9, false, false, 2, true).Number == 0 &&
            practice.Advance(-8.2, true, false, 2, true).Number == 0 &&
            practice.Advance(-8.1, false, false, 2, true).Number == 0 &&
            practice.Advance(-5.1, false, false, 2, true).Number == 6,
            "skipped seconds and singing never cause duplicate or queued countdown lines");
        Check(At(-1).Number == 1 && At(0).Midnight && !At(.1).Midnight && At(9, talking: true).After == 0 &&
            At(10).After == 1 && At(17.9).After == 0 && At(18).After == 2 && At(35).After == 0,
            "the midnight finale happens once followed by one line per speaker");
        Check(At(42).Lower && !show.Ended && At(42.7).Lower && show.Ended,
            "the real countdown keeps the cast through the 42-second display and exit");
        var late = new NewYearShow(Kind.CatchUp, 2027);
        var fireworks = new NewYearShow(Kind.Fireworks, 2027);
        Check(late.Annual && !late.Counting && late.Duration == 16 && !fireworks.Annual && !fireworks.Counting &&
            fireworks.Duration == 12, "catch-up and standalone fireworks do not run a rehearsal");
        var shifted = new NewYearShow(Kind.Midnight, 2027);
        shifted.Advance(-8, false, false, 2, true);
        Check(shifted.Advance(-3608, false, false, 2, true) == default && shifted.Ended,
            "a backwards clock correction releases the countdown instead of holding the cast for an hour");
        var stale = new NewYearShow(Kind.Midnight, 2027);
        stale.Advance(-48, false, false, 2, false);
        Check(!stale.Advance(2600, false, false, 2, false).Midnight && stale.Ended,
            "resuming long after midnight skips the stale countdown");
    }

    private static void TestFireworks()
    {
        var display = new FireworkDisplay(42, true, false, new Random(7));
        display.Advance(-.01, 900, 520);
        Check(display.Shots.Count == 0, "rockets wait for the countdown");
        display.Advance(0, 900, 520);
        var first = display.Shots.Single();
        Check(first.Kind == FireworkDisplay.Shape.Heart && first.Origin.X == 450 && first.Stars.Length == 62,
            "a centred pink heart opens the display");
        var motion = first.Motion(1);
        Check(Math.Abs(motion.Travel - .927) < .000001 && motion.Drop > 0 &&
            first.Motion(2).Drop > 2 * motion.Drop && first.Motion(2).Travel < 2 * motion.Travel,
            "firework motion applies discrete drag and gravity without catch-up ticks");
        var shapes = new HashSet<FireworkDisplay.Shape>();
        int peak = 0;
        for (int frame = 0; frame < 1273; frame++)
        {
            double now = frame * .033;
            display.Advance(now, 900, 520);
            peak = Math.Max(peak, display.Shots.Count);
            foreach (var shot in display.Shots) shapes.Add(shot.Kind);
        }
        Check(shapes.Count == 4 && peak <= 8 && display.Launched > 40, "the grand finale includes four shapes and at most eight simultaneous shots");
        display.Advance(48, 900, 520);
        Check(display.Shots.Count == 0, "all shots expire after the show");
        var small = new FireworkDisplay(9, false, true, new Random(7));
        small.Advance(0, 240, 180);
        Check(small.Shots.Single().Stars.Length == 31 && small.Shots[0].Origin.X == 120,
            "economy mode halves the star budget and fits a small work area");
        var drawing = new System.Windows.Media.DrawingGroup();
        using (var dc = drawing.Open()) small.Draw(dc, 1.25);
        Check(!drawing.Bounds.IsEmpty && drawing.Bounds.Width > 20 && drawing.Bounds.Height > 20,
            "a birthday burst renders into an offscreen WPF drawing");
        small.Advance(7, 240, 180);
        Check(small.Launched == 2 && small.Shots.Count == 1, "a delayed render starts only one new rocket");
    }

    private static void TestPartyGroup(string root)
    {
        var neuro = new Dancer(root, "Neuron", 840).Pet;
        var evil = new Dancer(root, "Eviling", 360).Pet;
        var tutel = new Dancer(root, "Tuteling", 600).Pet;
        var cast = new[] { neuro, evil, tutel };
        var area = neuro.WorkArea;
        long Gather(CelebrationFormation team)
        {
            for (int i = 0; i < 700; i++)
            {
                foreach (var member in cast) member.Tick(.04);
                team.Advance(i * 40);
                if (team.Ready) return i * 40;
            }
            throw new Exception("Celebration group could not reach the floor.");
        }
        var team = new CelebrationFormation(area, cast, 1, true, 0);
        Check(team.Count == 3 && team.Center == 600 && cast.All(p => p.IsCelebrating && !p.IsSinging && !p.PosingForPhoto),
            "birthday roles own their placements without claiming a song or a photo");
        long ready = Gather(team);
        Check(neuro.Anchor.X == 682 && evil.Anchor.X == 518 && tutel.Anchor.X == 740 && !neuro.LookRight && evil.LookRight,
            "the sisters preserve their sides and face the cake with Tuteling beside them");
        Check(neuro.CurrentFramePair()?.Name == "glow_i00" && evil.CurrentFramePair()?.Name != "glow_i00",
            "the first speaker raises the light sticks before the second");
        team.Advance(ready + 70);
        Check(evil.CurrentFramePair()?.Name == "glow_i00", "the other speaker raises 70 ms later");
        team.Advance(ready + 140);
        Check(tutel.CurrentFramePair()?.Name == "dance_i00", "Tuteling joins with the pack's short intro");
        team.Advance(ready + 980);
        Check(neuro.CurrentFramePair()?.Name == "glow_w06" && tutel.CurrentFramePair()?.Name == "dance_a12",
            "the two-second light-stick cycle and one-second turtle cycle share a monotonic clock");
        evil.Frames = FrameMode.Original;
        team.Advance(ready + 1440);
        Check(evil.CurrentFramePair()?.Name == "glow_w06", "reduced motion samples every sixth wave pose");
        team.Lower(ready + 1500);
        team.Advance(ready + 1500);
        Check(neuro.CurrentFramePair()?.Name == "glow_i11" && tutel.CurrentFramePair()?.Name == "dance_i07",
            "all guests reverse their own entry poses together");
        team.Advance(ready + 2040);
        Check(cast.All(p => !p.IsCelebrating && p.IsFree), "lowering releases all three roles");
        team = new CelebrationFormation(area, cast, 1, false, 0);
        ready = Gather(team);
        Check(team.Center == 646 && neuro.Anchor.X == 702 && tutel.Anchor.X == 646 && evil.Anchor.X == 590 && neuro.LookRight && !evil.LookRight,
            "the countdown has outward-facing speakers with the turtle in the middle");
        evil.DragTo(new Point(300, 400));
        team.Advance(ready + 100);
        Check(team.Count == 2 && neuro.IsCelebrating && !evil.IsCelebrating, "a picked-up participant leaves the show immediately");
        team.Release();
        Check(evil.Activity == "dragged" && !neuro.IsCelebrating && tutel.IsFree, "ending the show leaves the interrupting action intact");
        team = new CelebrationFormation(area, [neuro, tutel], 1, false, 0);
        neuro.StopCelebrating();
        team.Advance(250);
        Check(!neuro.IsCelebrating && team.Count == 1 && tutel.IsCelebrating,
            "a paused guest immediately releases only its own countdown role");
        team.Release();
        var other = new Dancer(root, "Neuron Classic", 40).Pet;
        other.WorkArea = new Rect(-240, 0, 240, 800);
        other.Anchor = new Point(-233, 260);
        other.ReleaseDrag();
        other.Sit();
        team = new CelebrationFormation(other.WorkArea, [other, neuro], 2, true, 0);
        Check(team.Count == 1 && team.Center == -120 && other.WorkArea.Contains(other.StagePosition) &&
            !neuro.IsCelebrating, "narrow screens clamp the cake and exclude pets on another monitor");
        team.Advance(20000);
        Check(team.Count == 0 && !other.IsCelebrating && other.Activity == "falling", "a timed-out approach releases a falling guest safely");
    }
}
