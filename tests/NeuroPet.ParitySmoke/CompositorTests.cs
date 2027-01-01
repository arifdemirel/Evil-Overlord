using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NeuroPet.App;
using NeuroPet.Core;
using NeuroPet.Core.Actions;
using Screen = System.Windows.Forms.Screen;

static partial class Program
{
    // DWM_TIMING_INFO uses one-byte packing in dwmapi.h. Use QPC times, as
    // frame counters can increment once per query on some Windows builds.
    [StructLayout(LayoutKind.Explicit, Size = 292)]
    private struct CompositionInfo
    {
        [FieldOffset(0)] public uint Size;
        [FieldOffset(12)] public long Period;
        [FieldOffset(28)] public long VBlank;
        [FieldOffset(48)] public long Compose;
    }

    [DllImport("dwmapi.dll")] static extern int DwmGetCompositionTimingInfo(nint hwnd, ref CompositionInfo info);
    [DllImport("user32.dll")] static extern nint WindowFromPoint(System.Drawing.Point point);
    [DllImport("user32.dll")] static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("gdi32.dll")] static extern int GetPixel(nint dc, int x, int y);
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);

    private static CompositionInfo DesktopClock()
    {
        var info = new CompositionInfo { Size = (uint)Marshal.SizeOf<CompositionInfo>() };
        Marshal.ThrowExceptionForHR(DwmGetCompositionTimingInfo(0, ref info));
        return info;
    }

    private static long ObserveMarker(nint handle, int x, int y, Color expected)
    {
        // Observe only an opaque test marker while its own HWND is on top.
        // No screenshot, other window content or pixel values are logged.
        var point = new System.Drawing.Point(x + 3, y + 3);
        long started = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(started).TotalMilliseconds < 900)
        {
            if (WindowFromPoint(point) != handle) { Thread.Sleep(1); continue; }
            nint dc = GetDC(0);
            if (dc == 0) throw new IOException("Cannot sample the test marker");
            int rgb;
            try { rgb = GetPixel(dc, point.X, point.Y); }
            finally { ReleaseDC(0, dc); }
            long observed = Stopwatch.GetTimestamp();
            if (rgb != -1 && Math.Abs((rgb & 255) - expected.R) <= 3 &&
                Math.Abs(((rgb >> 8) & 255) - expected.G) <= 3 && Math.Abs(((rgb >> 16) & 255) - expected.B) <= 3)
                return observed;
            Thread.Sleep(1);
        }
        throw new TimeoutException("The test marker was obscured or did not reach the desktop.");
    }

    private static void CompareCompositor(string java, string root)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            // Bound the observer's 1 ms polling delay. Do not change the
            // application's normal timer policy or leave this request active.
            bool timer = timeBeginPeriod(1) == 0;
            try
            {
                if (!timer) throw new IOException("Cannot set the timer resolution for the desktop observer");
                var area = Screen.PrimaryScreen!.WorkingArea;
                int x = area.Left + area.Width/4, y = area.Bottom - 212;
                var info = DesktopClock();
                Check(info.Period > 0, $"DWM refresh period {info.Period * 1000d / Stopwatch.Frequency:F3} ms");

                static Color Marker(int i) => Color.FromRgb((byte)(84 + 12*(i%10)), (byte)(70 + 12*(i/10)), 132);
                // Use the same 40 ms timeline. Both applications timestamp just
                // before updating their layer. Observation includes readback.
                async Task Measure(string label, nint hwnd, Func<int, Color, long, Task<(long Start, long End)>> submit)
                {
                    var delays = new List<double>();
                    var calls = new List<double>();
                    long next = Stopwatch.GetTimestamp(), previous = 0;
                    var intervals = new List<double>();
                    var misses = new List<double>();
                    CompositionInfo before = default;
                    const int warmup = 6, count = 100;
                    for (int i = 0; i < warmup + count; i++)
                    {
                        if (i == warmup)
                        {
                            before = DesktopClock();
                            next = before.VBlank + before.Period;
                            while (next < Stopwatch.GetTimestamp() + before.Period) next += before.Period;
                        }
                        // Send Java the same absolute QPC deadline as C#. Otherwise
                        // pipe latency changes which refresh catches the update.
                        double wait = (next - Stopwatch.GetTimestamp()) * 1000d / Stopwatch.Frequency - 3;
                        if (wait > 1) await Task.Delay(TimeSpan.FromMilliseconds(wait));
                        var color = Marker(i);
                        var (start, end) = await submit(i, color, next);
                        if (i >= warmup) misses.Add(Stopwatch.GetElapsedTime(next, start).TotalMilliseconds);
                        next += Stopwatch.Frequency * 40 / 1000;
                        long shown = await Task.Run(() => ObserveMarker(hwnd, x, y, color));
                        if (i >= warmup)
                        {
                            delays.Add(Stopwatch.GetElapsedTime(start, shown).TotalMilliseconds);
                            calls.Add(Stopwatch.GetElapsedTime(start, end).TotalMilliseconds);
                            if (previous != 0) intervals.Add(Stopwatch.GetElapsedTime(previous, shown).TotalMilliseconds);
                            previous = shown;
                        }
                    }
                    var after = DesktopClock();
                    delays.Sort();
                    intervals.Sort();
                    calls.Sort();
                    Check(after.Compose > before.Compose && after.VBlank > before.VBlank && delays.Count == count && delays[0] >= 0,
                        $"{label} {count}/{count} desktop markers, composition and vertical blank timestamps advanced");
                    Console.WriteLine($"{label} submission to desktop observation in ms, median {(delays[49]+delays[50])/2:F2}, " +
                        $"p95 {delays[94]:F2}, maximum {delays[^1]:F2}, {delays.Count(d => d > 40)} over 40 ms");
                    Console.WriteLine($"{label} observed spacing in ms, average {intervals.Average():F2}, " +
                        $"p95 {intervals[94]:F2}, maximum {intervals[^1]:F2}");
                    Console.WriteLine($"{label} {misses.Count(d => d <= .25)}/{count} submissions within 0.25 ms of target, " +
                        $"mean observed latency {delays.Average():F2} ms");
                    Console.WriteLine($"{label} submission call in ms, median {(calls[49]+calls[50])/2:F3}, p95 {calls[94]:F3}");
                }

                var settings = new PetSettings { Character = "Eviling", Accessory = "none", Scale = 1, Frames = FrameMode.Smooth,
                    Muted = true, LifeEnabled = false, AutoPlay = false, WeatherEnabled = false, VoiceEnabled = false };
                var pet = new MainWindow(null, true, settings, attachDesktop: false);
                app.MainWindow = pet;
                var layer = (Canvas)pet.FindName("Sprite");
                var panel = new Image();
                var host = new Window { Width = 224, Height = 192, Left = x, Top = y, WindowStyle = WindowStyle.None,
                    AllowsTransparency = true, Background = null, ShowActivated = false, ShowInTaskbar = false,
                    Topmost = true, ResizeMode = ResizeMode.NoResize, Content = panel };
                try
                {
                    host.Show();
                    var hwnd = new WindowInteropHelper(host).Handle;
                    Check(GetDpiForWindow(hwnd) == 96, "timing target uses 100% scaling");
                    pet.Actor.ScanWindows = false;
                    pet.Actor.WorkArea = new Rect(0,0,224,176);
                    pet.Actor.Anchor = new Point(112,176);
                    pet.Actor.LookRight = false;
                    double beat = -1.25;
                    pet.Actor.DanceTo(new DanceClock(() => beat),16,false);
                    var frames = new List<BitmapSource>();
                    for (int i = 0; i < 106; i++)
                    {
                        beat = -1.25 + i * .08;
                        pet.Actor.Tick(.04);
                        var pair = pet.Actor.CurrentFramePair() ?? throw new IOException("Missing dance pose");
                        var source = pair.Get(pet.Actor.LookRight).Source;
                        if (!SpinWait.SpinUntil(() => SpriteFilter.Resolve(source, false, 1) != source, 3000))
                            throw new TimeoutException(pair.Name);
                        pet.RenderSprite(pair);
                        int left = (int)(pet.Left + Canvas.GetLeft(layer)), top = (int)(pet.Top + Canvas.GetTop(layer));
                        var raster = (BitmapSource)((Image)pet.FindName("PetImage")).Source;
                        var pixels = new int[224 * 192];
                        raster.CopyPixels(Int32Rect.Empty, pixels, 224 * 4, top * 224 + left);
                        var c = Marker(i);
                        for (int row = 0; row < 6; row++)
                            Array.Fill(pixels, -16777216 | c.R << 16 | c.G << 8 | c.B, row * 224, 6);
                        var frame = BitmapSource.Create(224, 192, 96, 96, PixelFormats.Pbgra32, null, pixels, 224 * 4);
                        frame.Freeze();
                        frames.Add(frame);
                    }
                    await Measure("C# WPF", hwnd, (tick, _, deadline) =>
                    {
                        while (Stopwatch.GetTimestamp() < deadline) Thread.SpinWait(8);
                        long start = Stopwatch.GetTimestamp();
                        panel.Source = frames[tick];
                        return Task.FromResult((start, Stopwatch.GetTimestamp()));
                    });
                    // Keep the controller visible for the same Windows timer
                    // policy throughout. Leave the Java test location clear.
                    host.Left = x + 240;
                    await MeasureJava();
                }
                finally { host.Close(); pet.Close(); }

                async Task MeasureJava()
                {
                    var config = new ProcessStartInfo(java) { UseShellExecute = false, CreateNoWindow = true,
                        RedirectStandardInput = true, RedirectStandardOutput = true };
                    foreach (string arg in new[] { "-Djava.awt.headless=true", "-cp", ".;source/lib/jna.jar",
                        "DesktopReference", "compositor", root, x.ToString(), y.ToString() }) config.ArgumentList.Add(arg);
                    using var child = Process.Start(config)!;
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
                    async Task<long> Read() => long.Parse(await child.StandardOutput.ReadLineAsync(timeout.Token)
                        ?? throw new IOException("Java presenter stopped unexpectedly"));
                    try
                    {
                        nint target = (nint)await Read();
                        await Measure("Java SmoothWindow", target, async (tick, color, deadline) =>
                        {
                            await child.StandardInput.WriteLineAsync($"{tick} {color.R << 16 | color.G << 8 | color.B} {deadline}");
                            return (await Read(), await Read());
                        });
                        child.StandardInput.Close();
                        await child.WaitForExitAsync(timeout.Token);
                        Check(child.ExitCode == 0, "Java presenter released the test layer");
                    }
                    finally { if (!child.HasExited) child.Kill(); }
                }
            }
            catch (Exception e) { Console.Error.WriteLine(e); Environment.ExitCode = 1; }
            finally
            {
                if (timer) timeEndPeriod(1);
                app.Shutdown();
            }
        };
        app.Run();
    }
}
