using System.IO;
using System.Windows;
using NeuroPet.Core;
using Cue = NeuroPet.Core.StagePlayback.Cue;

static partial class Program
{
    private static void TestStagePlayback(string root)
    {
        var show = new StagePlayback(100);
        Check(show.Update(499, true, true, true, false) == Cue.Wait && !show.Started &&
              show.Update(500, true, true, true, false) == Cue.Start && show.Running,
              "local playback waits at least 400 ms for the stage");
        Check(show.Update(760, false, false, true, false) == Cue.Wait && show.Running,
            "a short click on a performer does not pause playback");
        Check(show.Update(761, false, false, true, false) == Cue.Pause && !show.Running &&
              show.Update(900, false, false, true, false) == Cue.Wait,
              "absence pauses playback once after 260 ms");
        Check(show.Update(920, true, false, false, true) == Cue.Resume && show.Running &&
              show.Update(950, true, true, true, false) == Cue.Wait, "return resumes once without replaying the introduction");
        Check(show.Update(20951, false, false, true, false) == Cue.Stop,
            "20 seconds without a performer ends the song");
        var duet = new StagePlayback(0);
        Check(duet.Update(600, true, false, true, false) == Cue.Wait &&
            duet.Update(8999, true, false, true, false) == Cue.Wait &&
            duet.Update(9000, true, false, true, false) == Cue.Start, "duet waits up to nine seconds for the partner");
        var pair = new StagePlayback(0);
        Check(pair.Update(700, true, false, true, false) == Cue.Wait &&
            pair.Update(790, true, true, true, false) == Cue.Start, "duet starts as soon as both are ready");
        var riderWait = new StagePlayback(0);
        Check(riderWait.Update(3500, true, true, false, false) == Cue.Wait &&
            riderWait.Update(10999, true, true, false, false) == Cue.Wait &&
            riderWait.Update(11000, true, true, false, false) == Cue.Start, "rider wait begins when the first performer arrives");
        var reply = new StagePlayback(0);
        Check(reply.Update(1500, true, true, true, true) == Cue.Wait &&
            reply.Update(7000, true, true, true, true) == Cue.Start, "a spoken reply gets up to seven seconds");
        var empty = new StagePlayback(0);
        Check(empty.Update(15000, false, false, true, false) == Cue.Wait &&
            empty.Update(30001, false, false, true, false) == Cue.Stop, "missing cast times out before playback");
        double level = 100;
        for (int i = 0; i < 12; i++) level = StagePlayback.Mix(level, 100, true, false);
        Check(level == 30 && StagePlayback.Mix(level, 100, false, false) == 34, "speech ducks to 30 percent and releases gradually");
        Check(StagePlayback.Mix(100, 100, true, true) == 70 && StagePlayback.Mix(-1, 50, false, true) == 6 &&
            StagePlayback.Mix(75, 0, false, false) == 0, "dictation has priority, mute is immediate");

        var singer = new Dancer(root, "Eviling", 580).Pet;
        singer.TakeStage(0, 1);
        Check(singer.TakingStage && singer.CurrentFramePair()?.Name == "sing_i00",
            "the singer picks up the microphone before the first cue");
        singer.Tick(.45);
        Check(singer.CurrentFramePair()?.Name == "sing_i11" && singer.TakingStage,
            "all twelve entrance poses play before the stage becomes ready");
        singer.Tick(.04);
        Check(!singer.TakingStage && singer.CurrentFramePair()?.Name == "sing_a00_0",
            "a ready singer waits quietly until everyone joins");
        singer.StopSinging();
        Check(!singer.IsSinging && singer.CurrentFramePair()?.Name == "sing_i11",
            "microphone release begins in reverse and immediately frees the performance");
        singer.Tick(.46);
        Check(singer.CurrentFramePair()?.Name == "sing_i00", "release reaches the first microphone pose");
        singer.TakeStage(0, 1);
        singer.DragTo(new Point(620, 580));
        Check(singer.StageInterrupted && !singer.RejoinStage(0, 1), "a held singer cannot be pulled back to the stage");
        singer.PutDown(0,0);
        Check(!singer.RejoinStage(0, 1), "a falling singer keeps falling");
        for (int i = 0; i < 100 && !singer.IsSinging; i++)
        {
            singer.Tick(.04);
            singer.CheckLanding();
            singer.RejoinStage(0, 1);
        }
        Check(singer.IsSinging, "a singer rejoins after landing");
        singer.Doze();
        Check(!singer.RejoinStage(0, 1) && singer.IsAsleep, "an intentional action replaces a stage role");
        singer.StopSinging();
        Check(singer.IsAsleep, "stage cleanup preserves the new action");

        var seat = new Point(650, 700);
        var ride = new HeadRide(new Point(370,800), seat, 0);
        HeadRide.Pose At(long t) => ride.ForStage(t, seat, true, FrameMode.Smooth);
        Check(At(0).Rider == "ride_j00" && At(240).Rider == "ride_f00",
            "stage rider begins with a crouch after microphone pickup");
        Check(At(ride.LandingMs - 320).Carrier == "sing_l00" && At(ride.SeatedMs - 321).Carrier == "sing_l11" &&
            At(ride.SeatedMs - 320).Carrier == "sing_a00_0", "stage rider lands before the music cue");
        Check(HeadRide.RiderPhase("sing_a03_1", 2) == "a03_2" && HeadRide.RiderPhase("sing_l04", 1) == "l04",
            "rider can speak independently while landing frames stay unchanged");
        string dir = Directory.CreateTempSubdirectory("pet-cue-").FullName;
        string file = Path.Combine(dir, "placeholder.wav");
        string cues = Path.ChangeExtension(file, ".sing");
        try
        {
            File.WriteAllBytes(file, []);
            File.WriteAllText(cues, "him=0210x");
            var score = SingScore.Load(file);
            Check(score.RiderMouth(0) == 2 && score.RiderMouth(.04) == 1 && score.RiderMouth(.09) == 0 &&
                score.RiderMouth(10) == 0, "rider cues use the local sidecar and stay closed beyond it");
            Check(score.FrameName(.31, "Eviling", smooth: false)[6..8] == "06", "original frame mode reduces concert in-betweens");
            using var player = new SongPlayer();
            player.LoadPlaylist(dir);
            Check(player.PrepareAt(0) && player.CurrentTitle == "placeholder" && !player.Playing &&
                !player.PlaybackFinished() && player.FractionHeard == 0, "prepared selection cannot play or count as heard");
            player.Stop();
            Check(!player.StartPrepared() && player.CurrentTitle == null && !player.Playing,
                "stopping a pending entrance cancels its media request");
            // Exercise the same late-bound media calls without opening a device or a window.
            dynamic media = new System.Dynamic.ExpandoObject();
            media.settings = new System.Dynamic.ExpandoObject();
            media.controls = new System.Dynamic.ExpandoObject();
            media.currentMedia = new System.Dynamic.ExpandoObject();
            media.currentMedia.duration = 20d;
            media.controls.currentPosition = 0d;
            int plays = 0;
            media.controls.play = (Action)(() => { plays++; media.playState = 3; });
            media.controls.pause = (Action)(() => media.playState = 2);
            media.controls.stop = (Action)(() => media.playState = 1);
            using var test = new SongPlayer((object)media) { Volume = 80 };
            test.LoadPlaylist(dir);
            Check(test.PrepareAt(0) && plays == 0, "preparation does not touch the play control");
            test.Mix(true, false);
            Check(test.StartPrepared() && test.Playing && plays == 1 && (string)media.URL == file &&
                !(bool)media.settings.autoStart && (int)media.settings.volume == 24, "one explicit start honors speech volume");
            media.controls.currentPosition = 13d;
            Check(!test.PlaybackFinished() && test.FractionHeard == .65 && !test.NearEnd,
                "playback reports the fraction actually heard");
            Check(test.SetPaused(true) && (int)media.playState == 2 && !test.Playing && !test.PlaybackFinished(),
                "temporary pause never counts as track completion");
            Check(test.SetPaused(false) && test.SetPaused(false) && plays == 2 && test.Playing && test.FractionHeard == .65,
                "resuming does not restart the track or its statistics");
            test.Mix(false, false);
            Check((int)media.settings.volume == 28, "media volume rises by four per poll after speech");
            test.Volume = 0;
            Check((int)media.settings.volume == 0, "muting bypasses the volume ramp");
            media.controls.currentPosition = 15d;
            Check(!test.PlaybackFinished() && test.NearEnd, "late spectators skip the final six seconds");
            media.playState = 8;
            Check(test.PlaybackFinished() && test.EndedNaturally && test.FractionHeard == 1, "media completion triggers normal queue handling");
            test.PrepareAt(0);
            File.Delete(file);
            Check(!test.StartPrepared() && test.CurrentTitle == null && plays == 2,
                "removing a selected track during the walk-in cancels playback");
            Check(!player.PrepareAt(0) && player.CurrentIndex == -1, "missing local media cancels safely");
        }
        finally { File.Delete(file); File.Delete(cues); Directory.Delete(dir); }
    }
}
