using System.IO;
using System.Windows;
using NeuroPet.Core;
using NeuroPet.App;

static partial class Program
{
    private static void TestVoiceVolume()
    {
        var settings = new PetSettings { NeoTtsVoiceNeuron = " neuro-custom ", NeoTtsVoiceEviling = "evil-custom", VoiceVolume = 35 };
        Check(settings.VoiceName("Eviling Classic", false) == "evil-custom" &&
            settings.VoiceName("Weuron", false) == "neuro-custom" &&
            settings.VoiceName("Eviling", true) == "evil" && settings.VoiceName("Neuron", true) == "neuro",
            "NeoTTS names follow character roles while CPU voices remain fixed");
        settings.NeoTtsVoiceEviling = " ";
        Check(settings.VoiceName("Eviling", false) == "evil", "blank custom voice restores default");
        var roundtrip = System.Text.Json.JsonSerializer.Deserialize<PetSettings>(System.Text.Json.JsonSerializer.Serialize(settings))!;
        Check(roundtrip.VoiceVolume == 35 && roundtrip.VoiceName("Neuron", false) == "neuro-custom", "dialogue volume and names roundtrip in settings");

        byte[] Wave(int bits, byte[] frames)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write("RIFF"u8); writer.Write(36 + frames.Length + (frames.Length & 1)); writer.Write("WAVE"u8);
            writer.Write("fmt "u8); writer.Write(16); writer.Write((short)1); writer.Write((short)1);
            writer.Write(16000); writer.Write(16000 * bits / 8); writer.Write((short)(bits / 8)); writer.Write((short)bits);
            writer.Write("data"u8); writer.Write(frames.Length); writer.Write(frames);
            if ((frames.Length & 1) != 0) writer.Write((byte)0);
            return stream.ToArray();
        }
        var stereo = Wave(16, new byte[64000]);
        stereo[22] = 2;
        stereo[32] = 4;
        BitConverter.GetBytes(64000).CopyTo(stereo, 28);
        stereo[44] = 37;
        var original = stereo.ToArray();
        Check(WaveVolume.Scale(stereo, 100) == 1 && stereo.SequenceEqual(original),
            "full-volume duration uses complete stereo frames without changing audio");
        Array.Clear(stereo, 24, 4);
        bool invalidRate = false;
        try { WaveVolume.Scale(stereo, 100); } catch (InvalidDataException) { invalidRate = true; }
        Check(invalidRate, "a zero sample rate is rejected even at full volume");
        var pcm8 = Wave(8, [0,128,254]);
        Check(WaveVolume.Scale(pcm8, 50) == 3d / 16000, "voice duration excludes WAV padding");
        Check(pcm8.AsSpan(44,3).SequenceEqual(new byte[] {64,128,191}), "unsigned PCM volume preserves its silence midpoint");
        var pcm16 = Wave(16, [0,128,0,64]); WaveVolume.Scale(pcm16, 50);
        Check(pcm16.AsSpan(44,4).SequenceEqual(new byte[] {0,192,0,32}), "signed PCM16 volume scales both polarities");
        var pcm24 = Wave(24, [0,0,128,0,0,64]); WaveVolume.Scale(pcm24, 50);
        Check(pcm24.AsSpan(44,6).SequenceEqual(new byte[] {0,0,192,0,0,32}), "PCM24 volume preserves signed values");
        var pcm32 = Wave(32, [0,0,0,128,0,0,0,64]); WaveVolume.Scale(pcm32, 50);
        Check(pcm32.AsSpan(44,8).SequenceEqual(new byte[] {0,0,0,192,0,0,0,32}), "PCM32 volume does not overflow");
        WaveVolume.Scale(pcm16, 0);
        Check(pcm16.AsSpan(44,4).SequenceEqual(new byte[4]), "zero volume produces silent signed PCM");
        bool rejected = false;
        try { WaveVolume.Scale(Wave(16, [1,2])[..^1], 50); }
        catch (InvalidDataException) { rejected = true; }
        Check(rejected, "truncated service WAV rejected before playback");
        var chirp = PetVoiceEffects.TurtleSqueak(2, new Random(1));
        Check(chirp.Length == 44 + (2205 * 2 + 1323) * 2 && chirp.AsSpan(8,4).SequenceEqual("WAVE"u8) &&
            chirp.AsSpan(44 + 2205 * 2, 1323 * 2).IndexOfAnyExcept((byte)0) < 0 && chirp.AsSpan(44, 2205 * 2).IndexOfAnyExcept((byte)0) >= 0,
            "Tutel squeaks contain two separated PCM effects generated locally");
        WaveVolume.Scale(chirp, 0);
        Check(chirp.AsSpan(44).IndexOfAnyExcept((byte)0) < 0, "Tutel squeaks respect dialogue volume");
        var folder = Directory.CreateTempSubdirectory("pet-sound-");
        string[] clips = ["one.WAV", "two.mp3", "three.M4A", "ignore.mp3.txt"];
        var paths = clips.Select(name => Path.Combine(folder.FullName, name)).ToArray();
        try
        {
            string[] Choices() => TutelSounds.Candidates(folder.FullName, paths[0], new Random(8), CancellationToken.None);
            Check(Choices().Length == 0, "an empty Tutel folder requests local squeaks");
            File.WriteAllBytes(paths[0], []);
            Check(Choices().SequenceEqual(paths.Take(1)), "a single Tutel clip can repeat");
            foreach (string path in paths.Skip(1)) File.WriteAllBytes(path, []);
            var order = Choices();
            Check(order.Length == 3 && order.ToHashSet().SetEquals(paths.Take(3)) && order[^1] == paths[0],
                "Tutel tries all supported clips before repeating the previous one");
            bool cancelled = false;
            try { TutelSounds.Candidates(folder.FullName, null, Random.Shared, new CancellationToken(true)); }
            catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled, "hushing Tutel cancels sound discovery");
        }
        finally
        {
            foreach (var path in paths) File.Delete(path);
            folder.Delete();
        }
    }

    private static void TestSongOptions()
    {
        var now = DateTimeOffset.UtcNow;
        var journal = new PetJournal();
        Check(!journal.RecordChoice("Test", .59, now) && journal.Songs.Count == 0, "short skips stay out of favourites");
        for (int i = 0; i < 3; i++) journal.RecordChoice("Test", .60, now);
        Check(journal.OfferSong(["Test"], now.AddHours(1), new Random(1)) == null &&
            journal.OfferSong(["Test"], now.AddHours(3), new Random(1)) == "Test" &&
            journal.OfferSong(["Test"], now.AddMonths(3), new Random(1)) == null,
            "three chosen plays qualify after a rest and old offers expire");
        journal.RecordChoice("New", 1, now.AddDays(61));
        journal.RecordChoice("New", 1, now.AddDays(61));
        Check(journal.Favourites(now.AddDays(61)).First() == "New" && journal.Songs["Test"] == 3,
            "recent requests outweigh older favourites while raw totals are retained");
        journal.ForgetSongs();
        Check(journal.Songs.Count == 0 && journal.SongWeights.Count == 0, "forget clears titles and dated song weights");
        var a = StageLighting.At(.12, 0, true, true, true);
        var b = StageLighting.At(.12, 1, true, true, true);
        var c = StageLighting.At(1.12, 0, true, true, true);
        Check(a.Level > b.Level && Math.Abs(c.Level - b.Level) < 1e-6 && a.Kick > b.Kick && a.Travel != b.Travel,
            "two lamps alternate their sweep and bright kick each beat");
        var still = StageLighting.At(.12, 0, true, false, false);
        Check(still.Travel == 0 && still.Kick == 0 && Math.Abs(still.Level / a.Level - .45) < 1e-6,
            "stationary lights still dim during the other singer's part");
        var score = SingScore.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".wav"));
        Check(score.FrameName(.5, "Neuron", sway: false).StartsWith("sing_a00_") &&
            score.FrameName(.5, "Neuron", sway: true) != score.FrameName(.5, "Neuron", sway: false),
            "stationary singing keeps the mouth cue without swaying");
    }

    private static void TestShell(string root)
    {
        var body = new PetResources(root).ShellBounds("shime1");
        Check(body.Contains(new Point(50, 105)), "shell contact uses the character body rectangle");
        ShellFlick Swipe() => new(new Point(50, 105), body, 0);
        Check(Swipe().Push(new Point(86, 105), 40, true) > 19 && Swipe().Push(new Point(10, 105), 40, false) < -21,
            "fast sideways release and continued push in the opposite direction");
        var rub = Swipe();
        rub.Push(new Point(66, 105), 20, false);
        Check(rub.Push(new Point(15, 105), 46, true) == 0 && Swipe().Push(new Point(94, 68), 32, true) == 0 &&
            Swipe().Push(new Point(90, 105), 135, true) == 0, "rubbing, lifting and slow pats are not shell flicks");
        var floor = new Rect(-1000, 0, 1000, 600);
        var turtle = new Mascot(floor, Path.Combine(root, "img", "Tuteling")) { ScanWindows = false };
        double Run(double interval)
        {
            turtle.Anchor = new Point(-970, 600);
            Check(turtle.PushShell(-300, 1), "Tuteling accepts a grounded shell push");
            turtle.Tick(.04);
            Check(turtle.Anchor.X == -968 && turtle.CurrentFramePair()?.Name == "slide_r03",
                "shell clamps at monitor margin and rebounds into a spin");
            for (int i = 0; i < 500 && turtle.Sliding; i++) turtle.Tick(interval);
            Check(!turtle.Sliding && turtle.CurrentOnGround && turtle.Anchor.X > -900, "shell loses speed and comes to rest");
            return turtle.Anchor.X;
        }
        Check(Math.Abs(Run(.016) - Run(.04)) < .001, "shell travel is independent of frame rate");
        turtle.Anchor = new Point(-900, 290);
        Check(!turtle.PushShell(16, 1), "cannot start a shell slide in midair");
        turtle.SetLedges([new Rect(-950, 290, 70, 100)]);
        turtle.PushShell(20, 1);
        turtle.Tick(.04);
        turtle.Tick(.04);
        Check(!turtle.Sliding && turtle.Anchor.X > -870 && turtle.Anchor.Y > 290, "shell carries speed off a window ledge");
        turtle.Anchor = new Point(-700, 600);
        turtle.PushShell(9, 1, (_, speed) => speed * .1);
        turtle.Tick(.04);
        Check(turtle.CurrentFramePair()?.Name == "slide_e00", "slow shell impact shows the first tipping pose");
        turtle.DragTo(new Point(-500, 420));
        Check(!turtle.Sliding && turtle.Activity == "dragged", "catching a spinning shell stops it");
        turtle.CancelPreloading();
    }
}
