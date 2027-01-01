using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using NeuroPet.Core;

static partial class Program
{
    private static void MeasurePlayback(string folder, bool staged)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var java = File.ReadAllLines(Path.Combine(folder, "java-times.txt"))
            .Select(line => line.Split(' ').Select(double.Parse).ToArray()).ToArray();
        Check(java.Length == 6 && java.All(r => r.Length == 4 && r.All(double.IsFinite)),
            "six Java MCI trials opened, played, paused, resumed and sought through silence");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            try
            {
                Console.WriteLine(staged ? "Pre-opened with a 480 ms entrance" : "Immediate playback");
                var native = await SamplePlayer(folder, staged, false);
                var fallback = await SamplePlayer(folder, staged, true);
                string[] metrics = [staged ? "play call" : "open and play call", "first progress", "resume progress", "seek progress"];
                for (int k = 0; k < metrics.Length; k++)
                {
                    string Summary(double[][] series)
                    {
                        var warm = series.Skip(1).Select(row => row[k]).Order().ToArray();
                        return $"first {series[0][k]:F1}, warm median {warm[2]:F1}, warm max {warm[4]:F1}";
                    }
                    Console.WriteLine($"{metrics[k]} (ms) | Java {Summary(java)} | C# {Summary(native)} | WMP {Summary(fallback)}");
                }
                foreach (var row in java) Console.WriteLine("Java ms " + string.Join(" ", row));
                foreach (var row in native) Console.WriteLine("C# ms " + string.Join(" ", row));
                foreach (var row in fallback) Console.WriteLine("WMP ms " + string.Join(" ", row));
                await CheckMediaSwitch(folder);
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); Environment.ExitCode = 1; }
            finally { app.Shutdown(); }
        };
        app.Run();
    }

    private static async Task<double[][]> SamplePlayer(string folder, bool staged, bool fallback)
    {
        Console.WriteLine(fallback ? "Windows Media Player fallback" : "Native MCI");
        var watch = Stopwatch.StartNew();
        object? instance = fallback ? Activator.CreateInstance(Type.GetTypeFromProgID("WMPlayer.OCX") ??
            throw new InvalidOperationException("Missing WMP")) : null;
        dynamic backend = instance!;
        try
        {
            using var player = fallback ? new SongPlayer(instance!) : new SongPlayer();
            player.Volume = 0;
            double Position() => player.Mp3?.Position ?? (double)backend.controls.currentPosition;
            string State() => player.Mp3?.Mode ?? backend.playState.ToString();
            string fixture = Path.Combine(folder, "silence.mp3");
            if (staged) player.LoadPlaylist(folder);
            var results = new List<double[]>();
            async Task<double> Progress(double threshold)
            {
                do
                {
                    if (player.PlaybackFinished()) throw new InvalidOperationException("Unexpected early stop");
                    if (player.ReportedPosition > threshold) return watch.Elapsed.TotalMilliseconds;
                    await Task.Delay(40);
                } while (watch.ElapsedMilliseconds < 5000);
                throw new TimeoutException($"Player stalled at {player.ReportedPosition}, state {State()}");
            }

            for (int i = 0; i < 6; i++)
            {
                if (i > 0) watch.Restart();
                if (staged)
                {
                    if (!player.PrepareAt(player.PositionOf(fixture)) || !player.OpenPrepared())
                        throw new InvalidOperationException("Player preparation failed");
                    await Task.Delay(480);
                    Check(!player.Playing && (fallback ? !(bool)backend.settings.autoStart && (int)backend.playState != 3 :
                        player.Mp3?.Mode == "stopped") && Position() == 0, $"trial {i+1} waits silently for the stage cue");
                    watch.Restart();
                    if (!player.StartPrepared()) throw new InvalidOperationException("Player start cue failed");
                }
                else player.Play(fixture);
                double call = watch.Elapsed.TotalMilliseconds;
                if (!player.Playing || (player.Mp3 == null) != fallback) throw new InvalidOperationException("Unexpected player selection");
                double first = await Progress(0);
                await Task.Delay(200);
                player.PlaybackFinished();
                if (!player.SetPaused(true)) throw new InvalidOperationException("Player pause failed");
                await Task.Delay(120);
                double paused = Position();
                double frozen = player.CaptionPosition;
                await Task.Delay(120);
                Check(paused > 0 && Math.Abs(Position() - paused) <= .02 &&
                    Math.Abs(frozen - .12 - paused) < .05 &&
                    player.CaptionPosition == frozen, $"trial {i+1} freezes both media and captions while paused");
                watch.Restart();
                if (!player.SetPaused(false)) throw new InvalidOperationException("Player resume failed");
                double resume = await Progress(paused);
                watch.Restart();
                // Backend-only seek probes clock recovery. Neither app exposes a scrubber here.
                if (fallback) backend.controls.currentPosition = 1.8;
                else if (!player.Mp3!.Seek(1800)) throw new InvalidOperationException("MCI seek failed");
                double seek = await Progress(1.8);
                Check(Math.Abs(player.CaptionPosition - .12 - player.ReportedPosition) < .05,
                    $"trial {i+1} resynchronizes the caption clock on the first post-seek sample");
                results.Add([call, first, resume, seek]);
                if (i == 5)
                {
                    double furthest = 0;
                    while (!player.PlaybackFinished() && watch.ElapsedMilliseconds < 5000)
                    {
                        furthest = Math.Max(furthest, player.ReportedPosition);
                        await Task.Delay(40);
                    }
                    Check(player.EndedNaturally, $"silent fixture ends naturally, state {State()}, " +
                        $"furthest {furthest:F3}, last {player.ReportedPosition:F3}, elapsed {watch.ElapsedMilliseconds} ms");
                }
                player.Stop();
            }
            return results.ToArray();
        }
        finally { if (instance != null) Marshal.FinalReleaseComObject(instance); }
    }

    private static async Task CheckMediaSwitch(string folder)
    {
        using var player = new SongPlayer { Volume = 0 };
        player.LoadPlaylist(folder);
        int index = player.PositionOf(Path.Combine(folder, "silence.mp3"));
        Check(player.PrepareAt(index) && player.OpenPrepared() && player.Mp3 != null,
            "local MP3 preparation selects MCI");
        var opened = player.Mp3!;
        player.Stop();
        Check(!player.StartPrepared() && !opened.Start() && player.Mp3 == null,
            "cancelling the entrance closes its alias and cannot start the track");
        player.Play(Path.Combine(folder, "silence.wav"));
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < 5000 && !player.PlaybackFinished() && player.ReportedPosition <= 0)
            await Task.Delay(40);
        Check(player.Mp3 == null && player.Playing && player.ReportedPosition > 0,
            "the same player falls back to WMP for a local WAV");
        player.PlayAt(index);
        Check(player.Mp3 != null && player.Playing && player.CurrentIndex == index,
            "switching back to MP3 preserves playlist selection");
    }
}
