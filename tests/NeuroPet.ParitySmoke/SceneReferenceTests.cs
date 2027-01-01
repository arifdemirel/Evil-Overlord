using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NeuroPet.App;
using NeuroPet.Core;
using NeuroPet.Core.Actions;

static partial class Program
{
    private static void CompareScenes(string folder)
    {
        const int width = 544, height = 192, floor = 176;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var cast = new List<MainWindow>();
        var stage = new Canvas();
        using var input = new GZipStream(File.OpenRead(Path.Combine(folder, "scenes.gz")), CompressionMode.Decompress);
        var expected = new int[width * height];
        var actual = new int[width * height];
        var stats = new FrameComparison();
        static Canvas Layer(MainWindow w) => (Canvas)w.FindName("Sprite");
        MainWindow NewPet(string name)
        {
            var profile = new PetSettings { Character = name, Accessory = "none", Scale = 1, Frames = FrameMode.Smooth,
                Muted = true, LifeEnabled = false, AutoPlay = false, WeatherEnabled = false };
            var window = new MainWindow(null, true, profile, attachDesktop: false);
            cast.Add(window);
            window.Actor.WorkArea = new Rect(0, 0, width, floor);
            window.Actor.ScanWindows = false;
            var layer = Layer(window);
            ((Canvas)layer.Parent).Children.Remove(layer);
            return window;
        }

        void Film(string name, int ticks, MainWindow[] actors, Action<int> step)
        {
            long before = stats.ExactFrames;
            stage.Children.Clear();
            foreach (var w in actors) stage.Children.Add(Layer(w));
            for (int tick = 0; tick < ticks; tick++)
            {
                step(tick);
                foreach (var w in actors)
                {
                    var pair = w.Actor.CurrentFramePair() ?? throw new InvalidOperationException(name);
                    var source = pair.Get(w.Actor.LookRight).Source;
                    if (!SpinWait.SpinUntil(() => SpriteFilter.Resolve(source, false, 1) != source, 3000))
                        throw new TimeoutException(pair.Name);
                    w.RenderSprite(pair);
                    var layer = Layer(w);
                    // Preserve the app's placement inside each window, then translate
                    // to desktop coordinates instead of centring the selected PNG.
                    Canvas.SetLeft(layer, w.Left + Canvas.GetLeft(layer));
                    Canvas.SetTop(layer, w.Top + Canvas.GetTop(layer));
                    foreach (UIElement child in layer.Children) child.InvalidateVisual();
                    layer.InvalidateMeasure();
                }
                stage.InvalidateMeasure();
                stage.Measure(new Size(width,height));
                stage.Arrange(new Rect(0,0,width,height));
                stage.UpdateLayout();
                var frame = new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
                frame.Render(stage);
                frame.CopyPixels(actual, width*4, 0);
                input.ReadExactly(MemoryMarshal.AsBytes(expected.AsSpan()));
                if (stats.ExactFrames == before + tick && !actual.SequenceEqual(expected))
                    Console.WriteLine($"{name} first difference at tick {tick}, " +
                        string.Join(", ", actors.Select(w => $"{w.Actor.CurrentFramePair()?.Name} at {w.Actor.Anchor}")));
                stats.Compare(actual, expected);
            }
            Console.WriteLine($"{name} {stats.ExactFrames-before}/{ticks} frames");
        }

        try
        {
            var evil = NewPet("Eviling");
            app.MainWindow = evil;
            var neuro = NewPet("Neuron");
            var turtle = NewPet("Tuteling");
            foreach (bool right in new[] { false, true })
            {
                string face = right ? "right" : "left";
                double beat = -1.25;
                var clock = new DanceClock(() => beat);
                for (int i = 0; i < cast.Count; i++)
                {
                    var actor = cast[i].Actor;
                    actor.Anchor = new Point(96 + 176*i, floor);
                    actor.LookRight = i == 1 ? !right : right;
                    actor.DanceTo(clock, 16, false);
                }
                Film($"trio dance {face}", 229, [evil, neuro, turtle], tick =>
                {
                    beat = -1.25 + tick * .08;
                    foreach (var w in cast) w.Actor.Tick(.04);
                });
                evil.Actor.Anchor = new Point(right ? 88 : 456, floor);
                neuro.Actor.Anchor = new Point(right ? 264 : 280, floor);
                MainWindow[] duo = [evil, neuro];
                Film($"run, walk, yawn and rest {face}", 128, duo, tick =>
                {
                    foreach (var w in duo)
                    {
                        var actor = w.Actor;
                        if (tick is 0 or 20) actor.TravelTo(right ? width-1 : 1, tick == 0);
                        if (tick == 48) actor.Yawn();
                        else if (tick == 120) actor.Perform("stay");
                        else actor.Tick(.04);
                    }
                });
                foreach (var w in duo)
                {
                    var actor = w.Actor;
                    actor.Anchor = new Point(272, floor);
                    actor.LookRight = right;
                    if (!actor.StartSharedPose("HugAction")) throw new InvalidOperationException("Hug did not start");
                    int duration = w == evil ? 93 : 103;
                    Film($"{actor.CharacterName} hug and release {face}", duration+8, [w], tick =>
                    {
                        if (tick > 0) actor.Tick(.04);
                        if (actor.ActingTogether != (tick < duration))
                            throw new InvalidOperationException($"Unexpected shared pose at tick {tick} for {actor.CharacterName}");
                    });
                }
            }
            Check(input.ReadByte() == -1 && stats.Frames == 1138, "all eight scene timelines completed");
            Check(stats.Frames == stats.ExactFrames, $"full scene frames {stats.ExactFrames}/{stats.Frames}, " +
                $"visible pixels {stats.Exact}/{stats.Visible}");
        }
        finally
        {
            foreach (var w in cast) w.Close();
            app.Shutdown();
        }
    }
}
