using System.IO;
using System.Windows;
using NeuroPet.App;
using NeuroPet.Core;
using NeuroPet.Core.Actions;
using NeuroPet.Core.Image;

static partial class Program
{
    private static void TestRhythm()
    {
        Check(PlaybackSource.Identify("Spotify.EXE", true) == PlaybackKind.Player &&
            PlaybackSource.Identify("Chrome", true) == PlaybackKind.Browser &&
            PlaybackSource.Identify("MyMusic", false) == PlaybackKind.Player, "player and browser session detection");
        Check(PlaybackSource.Identify("Discord", false) == PlaybackKind.Ignore &&
            PlaybackSource.Identify("zoom.exe", false) == PlaybackKind.Ignore &&
            PlaybackSource.Identify("Game", true) == PlaybackKind.Ignore &&
            PlaybackSource.Identify("vlc", true) == PlaybackKind.Other, "calls and foreground games excluded from desktop dance");
        Check(PlaybackSource.Hint("Study playlist", "") == 1 && PlaybackSource.Hint("Twitch gameplay", "") == -1 &&
            PlaybackSource.Hint("Study playlist", "study") == 0 && PlaybackSource.Hint("password playlist", "") == 0,
            "English title hints honor exclusions and private titles");
        var rhythm = new DesktopRhythm();
        static void Fill(DesktopRhythm sample, int start, int end, int period)
        {
            for (int i = start; i < end; i++)
            {
                if (i % 43 == 30) continue;
                sample.Read(i / 60d + .002 * Math.Sin(i), i % period < 3 ? .24f : .12f);
                if (i % 90 == 0) sample.Evaluate(PlaybackKind.Browser, 0);
            }
        }
        Fill(rhythm, 0, 120, 30);
        Check(!rhythm.Playing && rhythm.Pulse == null, "short alerts do not trigger dance");
        Fill(rhythm, 120, 660, 30);
        Check(rhythm.Playing && rhythm.Pulse is { Bpm: > 119 and < 121, Confidence: > .7 } &&
            rhythm.Duration == 8, "bounded volume history detects a steady 120 BPM through jitter");
        rhythm.Read(15, 0);
        Check(!rhythm.Playing && rhythm.Pulse == null && rhythm.Duration < .1, "meter gaps clear stale beat history");
        var slower = new DesktopRhythm();
        Fill(slower, 0, 720, 40);
        Check(slower.Playing && slower.Pulse is { Bpm: > 89 and < 91 }, "slower 90 BPM pulse detection");
        foreach (float peak in new[] { 0f, .19f })
        {
            var steady = new DesktopRhythm();
            for (int i = 0; i < 900; i++)
            {
                steady.Read(i / 60d, peak);
                if (i % 90 == 0) steady.Evaluate(PlaybackKind.Browser, 0);
            }
            Check(!steady.Playing, $"no dance for flat browser volume {peak}");
        }
        var clock = new DanceClock();
        Check(clock.Follow(new(.6, 10, .8), 10, true) && Math.Abs(clock.At(10) - 20) < .001 &&
            !clock.Follow(new(.4, 11, .9), 11, false), "dance clock rejects a sudden tempo change");
        double was = clock.At(13);
        Check(clock.Follow(new(.6, 13.06, .8), 13, false) && Math.Abs(clock.At(13) - was) < .001 &&
            Math.Abs(clock.At(16) - (was + 4.9)) < .001, "small phase corrections settle without jumping");
        var memory = new Companion();
        Check(memory.Interpret("What are you listening to?", DateTimeOffset.Now)?.Action == "listening" &&
            memory.Interpret("What's the BPM?", DateTimeOffset.Now)?.Action == "listening", "local playback and tempo questions");
    }

    private static void TestDanceTiming(string root)
    {
        foreach (string character in new[] { "Eviling", "Neuron", "Weuron", "Tuteling" })
        {
            string dir = Path.Combine(root, "img", character);
            var clip = FrameSet.LoadActions(dir, "DanceAction")["DanceAction"];
            Check(clip.Dance is { Intro: 12, Outro: 12, Body: 192, FramesPerBeat: 12 } timing &&
                timing.Door(4.01) == 8 && timing.Door(13) == 16 && timing.Door(18) == 18,
                character + " reads XML dance transitions across cycle boundaries");
            Check(clip.Dance!.PoseTick(-4, -5, -4, 12, true) == 156 &&
                clip.Dance.PoseTick(-.01, -5, -4, 12, false) == 198,
                character + " wraps pre-roll beats into the dance loop in both frame modes");
        }
        var actor = new Mascot(new Rect(0, 0, 900, 600), Path.Combine(root, "img", "Eviling")) { ScanWindows = false };
        actor.DanceTo(new DanceClock(), 24, true);
        Check(actor.DancingToDesktop && actor.CurrentFramePair() != null && actor.Activity == "dance",
            "automatic dance starts with a valid frame");
        actor.Dance();
        actor.EndDesktopDance();
        Check(!actor.DancingToDesktop && actor.Activity == "dance", "a desktop stop leaves manual dance alone");
        actor.Anchor = new Point(200, 200);
        actor.Tick(.04);
        Check(actor.Activity == "falling", "dancing ends when its supporting window disappears");
    }

    private static void TestLiveDance(MainWindow window)
    {
        double now = DanceClock.Seconds;
        var source = new DesktopActivity.Playback("Test player", PlaybackKind.Player, 0, new(.5, now, .8), 6);
        window.UpdateDesktopDance(source, now);
        Check(window.Actor.DancingToDesktop, "desktop pulse starts an eligible WPF pet");
        window.Actor.Sit();
        window.UpdateDesktopDance(source, now + 1);
        Check(!window.Actor.DancingToDesktop, "interrupted dance respects the cooldown");
        window.UpdateDesktopDance(null, now + 2);
    }
}
