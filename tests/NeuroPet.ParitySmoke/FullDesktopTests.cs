using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NeuroPet.App;
using NeuroPet.Core;
using NeuroPet.Core.Actions;
using Screen = System.Windows.Forms.Screen;

static partial class Program
{
    // Synchronized virtual-desktop overlays. The transparent desktop excludes
    // unrelated windows and makes clipping and alpha errors directly observable.
    static void CompareDesktop(string java, string pack)
    {
        var screens = Screen.AllScreens.OrderByDescending(s => s.Primary).ToArray();
        var bounds = System.Windows.Forms.SystemInformation.VirtualScreen;
        int width = bounds.Width, height = bounds.Height;
        if ((long)width * height > 20_000_000) throw new InvalidOperationException("Desktop exceeds test buffer limit");
        Console.WriteLine($"Virtual desktop {bounds}, {screens.Length} display(s)");
        var config = new ProcessStartInfo(java) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardInput = true };
        foreach (var arg in new[] { "-Djava.awt.headless=true", "-cp", ".;source/lib/jna.jar", "DesktopReference",
            "desktop", pack, width.ToString(), height.ToString() }) config.ArgumentList.Add(arg);
        using var child = Process.Start(config)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var actual = new int[width*height];
        var expected = new int[width*height];
        var raw = new byte[width*height*4];
        var sequence = new byte[4];
        int serial = 0;
        long exact = 0, visible = 0, identical = 0, large = 0, outside = 0;
        int worst = 0;
        try
        {
            for (int scene = 0; scene < 2; scene++)
            {
                Rect Area(int i)
                {
                    var r = screens[i % screens.Length].WorkingArea;
                    return new Rect(r.X - bounds.Left, r.Y - bounds.Top, r.Width, r.Height);
                }
                var area = Area(scene);
                var other = Area(1 - scene);
                var feet = new Point(area.Left + Math.Floor(area.Width/2), area.Bottom);
                int partner = (int)(other.Left + other.Width / 2) + (area == other ? 220 : 0);
                int turtle = (int)feet.X + (scene == 0 ? 72 : -72);
                child.StandardInput.WriteLine(FormattableString.Invariant(
                    $"{area.Left} {area.Top} {area.Width} {area.Height} {partner} {turtle} {other.Bottom}"));
                var canvas = new Canvas();
                var layout = StageWindow.StageBounds(area, feet, true);
                var art = new StageWindow.StageArt(pack, scene == 0, key => key.Raster())
                    { Width = layout.Width, Height = layout.Height };
                Canvas.SetLeft(art, layout.Left);
                Canvas.SetTop(art, layout.Top);
                canvas.Children.Add(art);
                var cast = new List<(MainWindow Window, Canvas Layer)>();
                var stats = new FrameComparison[] { new(), new(), new(), new() };
                double beat = -1.25;
                var clock = new DanceClock(() => beat);
                void Add(string actor, Rect work, double x, bool right)
                {
                    var profile = new PetSettings { Character = actor, Accessory = "none", Scale = 1,
                        Frames = FrameMode.Smooth, Muted = true, LifeEnabled = false, AutoPlay = false, WeatherEnabled = false };
                    var w = new MainWindow(null, true, profile, attachDesktop: false);
                    var layer = (Canvas)w.FindName("Sprite");
                    ((Canvas)layer.Parent).Children.Remove(layer);
                    canvas.Children.Add(layer);
                    cast.Add((w, layer));
                    w.Actor.WorkArea = work;
                    w.Actor.ScanWindows = false;
                    w.Actor.Anchor = new Point(x, work.Bottom);
                    w.Actor.LookRight = right;
                    w.Actor.DanceTo(clock, 16, false);
                }
                try
                {
                    Add("Eviling", area, feet.X, scene == 1);
                    Add("Neuron", other, partner, scene == 0);
                    Add("Tuteling", area, turtle, scene == 1);
                    var picture = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                    var stream = child.StandardOutput.BaseStream;
                    for (int tick = 0; tick < 52; tick++, serial++)
                    {
                        child.StandardInput.WriteLine(serial);
                        child.StandardInput.Flush();
                        beat = -1.25 + tick * .08;
                        art.Update(feet.X - layout.Left, 1, beat, tick < 44, tick < 34, true,
                            tick < 29, tick < 38, default, tick*40);
                        foreach (var (w, layer) in cast)
                        {
                            w.Actor.Tick(.04);
                            var pair = w.Actor.CurrentFramePair() ?? throw new IOException("Missing frame");
                            var source = pair.Get(w.Actor.LookRight).Source;
                            if (!SpinWait.SpinUntil(() => SpriteFilter.Resolve(source, false, 1) != source, 3000))
                                throw new TimeoutException(pair.Name);
                            w.RenderSprite(pair);
                            Canvas.SetLeft(layer, w.Left + Canvas.GetLeft(layer));
                            Canvas.SetTop(layer, w.Top + Canvas.GetTop(layer));
                            foreach (UIElement item in layer.Children) item.InvalidateVisual();
                            layer.InvalidateMeasure();
                        }
                        canvas.InvalidateMeasure();
                        canvas.Measure(new Size(width,height));
                        canvas.Arrange(new Rect(0,0,width,height));
                        canvas.UpdateLayout();
                        picture.Clear();
                        picture.Render(canvas);
                        picture.CopyPixels(actual,width*4,0);
                        stream.ReadExactlyAsync(sequence,timeout.Token).AsTask().GetAwaiter().GetResult();
                        if (BitConverter.ToInt32(sequence) != serial) throw new IOException("Java desktop tick mismatch");
                        stream.ReadExactlyAsync(raw,timeout.Token).AsTask().GetAwaiter().GetResult();
                        Buffer.BlockCopy(raw,0,expected,0,raw.Length);
                        var group = stats[tick < 17 ? 0 : tick < 34 ? 1 : tick < 44 ? 2 : 3];
                        group.Compare(actual,expected);
                        // Any differences outside the two fixture rectangles are
                        // regressions, regardless of the percentage of empty space.
                        int distance = Math.Min(330, (int)(area.Height*.42));
                        for (int i = 0; i < actual.Length; i++)
                        {
                            if (actual[i] == expected[i]) continue;
                            int row = i/width - (int)area.Top;
                            int dx = Math.Abs(i%width - (int)feet.X);
                            if (tick >= 34 || row < 0 || row >= 200 || Math.Abs(dx-distance) > 95) outside++;
                        }
                    }
                    Console.WriteLine($"Scene {scene+1} stage {area}, partner {other}");
                    int phase = 0;
                    foreach (var s in stats)
                    {
                        exact += s.Exact;
                        visible += s.Visible;
                        identical += s.ExactFrames;
                        large += s.LargeErrors;
                        worst = Math.Max(worst, s.Worst);
                        string label = new[] { "descent", "lit", "bare", "off" }[phase++];
                        Console.WriteLine($"{label}: exact {s.ExactFrames}/{s.Frames} frames, {s.Exact}/{s.Visible} visible pixels, " +
                            $"errors >8 {s.LargeErrors}, MAE {(double)s.TotalError/(4*s.Visible):F3}, max {s.Worst}");
                    }
                }
                finally
                {
                    art.StopLights();
                    foreach (var pet in cast) pet.Window.Close();
                }
            }
            child.StandardInput.Close();
            Check(child.WaitForExit(5000) && child.ExitCode == 0 && serial == 104, "104 desktop frames synchronized");
            Console.WriteLine($"Exact frames {identical}/{serial}, exact visible pixels {exact}/{visible} ({(double)exact/visible:P5}), >8 {large}, maximum {worst}");
            Check(outside == 0, $"differences outside lamp bodies {outside}");
            Check(visible > 0 && exact >= visible * .999 && worst <= 16, "desktop fixture comparison within tolerance");
        }
        finally
        {
            if (!child.HasExited) child.Kill();
            app.Shutdown();
        }
    }
}
