using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NeuroPet.App;
using NeuroPet.Core;
using NeuroPet.Core.Image;

static partial class Program
{
    private static string ImageFolder => Path.Combine(AppContext.BaseDirectory, "assets", "NeuroPet", "img");

    private static void SelectVisualSamples(string folder)
    {
        var poses = new List<string>();
        foreach (string character in Directory.GetDirectories(ImageFolder)
            .Where(dir => !NeuroPet.Core.Deployment.AssetPack.IsExcludedCharacter(Path.GetFileName(dir))).Order(StringComparer.Ordinal))
        foreach (string name in new[] { "shime1", "shime4", "shime12", "dance_a00", "sing_a00_0" })
        {
            var file = Path.Combine(character, name + ".png");
            if (!File.Exists(file)) continue;
            foreach (string zoom in new[] { "0.75", "1", "1.5", "2" })
            foreach (string filter in new[] { "NEAREST_NEIGHBOUR", "HQX", "BICUBIC" })
            foreach (string direction in new[] { "L", "R" })
                poses.Add($"{Path.GetRelativePath(ImageFolder, file)}\t{zoom}\t{filter}\t{direction}");
        }
        Check(poses.Count == 888, "37 poses, four sizes, three scaling modes and two directions");
        File.WriteAllLines(Path.Combine(folder, "poses.txt"), poses);
    }

    private sealed class FrameComparison
    {
        internal long Frames, ExactFrames, Visible, Exact, AlphaErrors, TotalError, LargeErrors;
        internal int Worst;
        internal void Compare(int[] actual, int[] expected)
        {
            long before = Visible - Exact;
            for (int i = 0; i < expected.Length; i++)
            {
                int a = actual[i], b = expected[i];
                if ((a | b) >>> 24 == 0) continue;
                Visible++;
                if (a == b) { Exact++; continue; }
                if ((a >>> 24) != (b >>> 24)) AlphaErrors++;
                int error = 0;
                for (int shift = 0; shift <= 24; shift += 8)
                {
                    int diff = Math.Abs(((a >> shift) & 255) - ((b >> shift) & 255));
                    TotalError += diff;
                    error = Math.Max(error, diff);
                }
                if (error > 8) LargeErrors++;
                Worst = Math.Max(Worst, error);
            }
            Frames++;
            if (Visible - Exact == before) ExactFrames++;
        }
    }

    private static void CompareVisualSamples(string folder)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        using var stream = File.OpenRead(Path.Combine(folder, "frames.bin"));
        using var reader = new BinaryReader(stream);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var groups = new Dictionary<string, (MainWindow Pet, Canvas Layer, FrameComparison Stats)>();
        try
        {
            foreach (var line in File.ReadLines(Path.Combine(folder, "poses.txt")))
            {
                var cells = line.Split('\t');
                string mode = cells[1] + "x " + cells[2];
                bool hqx = cells[2] == "HQX";
                if (!groups.TryGetValue(mode, out var group))
                {
                    var settings = new PetSettings { Character = "Eviling", Scale = double.Parse(cells[1]),
                        SmoothScaling = cells[2] == "BICUBIC", HqxScaling = hqx, Accessory = "none",
                        Muted = true, LifeEnabled = false, WeatherEnabled = false };
                    var pet = new MainWindow(null, true, settings, attachDesktop: false);
                    var layer = (Canvas)pet.FindName("Sprite");
                    ((Canvas)layer.Parent).Children.Remove(layer);
                    var host = new Canvas();
                    host.Children.Add(layer);
                    groups.Add(mode, group = (pet, host, new FrameComparison()));
                }
                var (window, hostLayer, stats) = group;
                app.MainWindow = window;
                var pair = ImagePair.Shared(Path.Combine(ImageFolder, cells[0]), null);
                var source = pair.Get(false).Source;
                double scale = double.Parse(cells[1]);
                if (!SpinWait.SpinUntil(() => SpriteFilter.Resolve(source, hqx, scale, cells[2] == "BICUBIC") != source, 3000))
                    throw new TimeoutException("Raster preparation failed for " + line);
                window.Actor.LookRight = cells[3] == "R";
                window.RenderSprite(pair);
                var sprite = (Canvas)hostLayer.Children[0];
                int w = reader.ReadInt32(), h = reader.ReadInt32();
                if (w != sprite.Width || h != sprite.Height || w <= 0 || h <= 0)
                    throw new InvalidDataException($"Different dimensions for {line}: {w}x{h} vs {sprite.Width}x{sprite.Height}");
                Canvas.SetTop(sprite, 0);
                Canvas.SetLeft(sprite, 0);
                // An offscreen canvas has no dispatcher render pass between samples.
                foreach (UIElement child in sprite.Children) child.InvalidateVisual();
                sprite.InvalidateMeasure();
                hostLayer.InvalidateMeasure();
                hostLayer.Measure(new Size(w,h));
                hostLayer.Arrange(new Rect(0,0,w,h));
                hostLayer.UpdateLayout();
                var frame = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                frame.Render(hostLayer);
                int[] actual = new int[w*h], expected = new int[w*h];
                frame.CopyPixels(actual, w*4, 0);
                stream.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(expected.AsSpan()));
                if (stats.Frames == stats.ExactFrames && !actual.SequenceEqual(expected))
                    Console.WriteLine("First pixel mismatch in " + line);
                stats.Compare(actual, expected);
            }
            foreach (var (mode, (_, _, s)) in groups)
                Console.WriteLine($"{mode}: exact frames {s.ExactFrames}/{s.Frames}, visible pixels {s.Exact}/{s.Visible} " +
                    $"({100d*s.Exact/s.Visible:F4}%), alpha differences {s.AlphaErrors}, >8 {s.LargeErrors}, " +
                    $"maximum {s.Worst}, mean absolute channel error {s.TotalError/(4d*s.Visible):F4}");
            Check(stream.Position == stream.Length && groups.Count == 12 &&
                groups.Values.All(g => g.Stats.Frames == 74 && g.Stats.Visible > 0),
                "all 888 rendered WPF sprites have the expected Java dimensions");
            Check(groups.Values.All(g => g.Stats.Frames == g.Stats.ExactFrames),
                "all 888 filtered sprites match the Java Windows pixel buffers");
        }
        finally
        {
            foreach (var group in groups.Values) group.Pet.Close();
            app.Shutdown();
        }
    }
}
