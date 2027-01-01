using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using NeuroPet.App;
using NeuroPet.Core;

static partial class Program
{
    // Run separately from functional tests so their rendered images and fixtures
    // do not inflate the desktop process's measured working set.
    private static void ProfileDesktop()
    {
        var saved = new[] { PetSettings.DefaultPath, Companion.DefaultPath }
            .ToDictionary(f => f, f => File.Exists(f) ? File.ReadAllBytes(f) : null);
        try
        {
            new PetSettings { AutoSkits = false, IdleChatter = false, AutoPlay = false, AwayGreetings = false,
                SocialChatter = false, NewsSeen = NewsWindow.Edition,
                Character = Environment.GetEnvironmentVariable("EVILPET_PROFILE_CHARACTER") ?? "Eviling Classic" }.Save();
            if (!new Companion().Save()) throw new IOException("Unable to set up the test profile.");
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var pet = new MainWindow();
            app.MainWindow = pet;
            pet.Show();
            using var process = Process.GetCurrentProcess();
            Exception? failure = null;
            static MenuItem Entry(ItemsControl menu, string name) =>
                menu.Items.OfType<MenuItem>().Single(i => (string)i.Header == name);
            void Choose(params string[] path)
            {
                ItemsControl current = pet.ContextMenu;
                foreach (string name in path) current = Entry(current, name);
                ((MenuItem)current).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            }
            async Task Measure(string label, bool moving = false, bool autonomous = false)
            {
                foreach (var p in app.Windows.OfType<MainWindow>())
                {
                    var a = p.Actor;
                    a.Anchor = new Point(a.WorkArea.Left + a.WorkArea.Width * .5, a.WorkArea.Bottom);
                    if (moving) a.Dance(20);
                    else if (!autonomous) a.WaitForSnack(a.WorkArea.Left);
                }
                await Task.Delay(750);
                var timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(50) };
                var watch = Stopwatch.StartNew();
                double last = 0, gap = 0;
                timer.Tick += (_, _) =>
                {
                    var tick = watch.Elapsed.TotalMilliseconds;
                    gap = Math.Max(gap, tick - last);
                    last = tick;
                };
                timer.Start();
                long bytes = GC.GetTotalAllocatedBytes(true);
                var start = process.TotalProcessorTime;
                await Task.Delay(autonomous ? 30000 : 6200);
                double seconds = watch.Elapsed.TotalSeconds;
                timer.Stop();
                process.Refresh();
                var cores = (process.TotalProcessorTime - start).TotalSeconds / seconds;
                const double mb = 1048576d;
                Console.WriteLine(FormattableString.Invariant($"PROFILE {label} cores={cores:F3} machine={100 * cores / Environment.ProcessorCount:F2}% WS={process.WorkingSet64/mb:F1}MiB private={process.PrivateMemorySize64/mb:F1}MiB managed={GC.GetTotalMemory(false)/mb:F1}MiB alloc={(GC.GetTotalAllocatedBytes(true)-bytes)/1024d/seconds:F0}KiB/s gap={gap:F0}ms"));
            }
            app.Dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    Console.WriteLine($"Logical processors: {Environment.ProcessorCount}");
                    await Task.Delay(5000);
                    if (Environment.GetEnvironmentVariable("EVILPET_PROFILE_AUTONOMOUS") == "1")
                    {
                        await Measure("autonomous", autonomous: true);
                        return;
                    }
                    await Measure("classic-idle");
                    await Measure("classic-dance", true);
                    Choose("Controls", "Performance mode");
                    await Measure("classic-economy", true);
                    Choose("Controls", "Performance mode");
                    Choose("Pets", "Add pet", "Neuron");
                    Choose("Pets", "Add pet", "Tuteling");
                    await Task.Delay(4500);
                    if (app.Windows.OfType<MainWindow>().Count() != 3) throw new Exception("Missing test pet");
                    await Measure("three-idle");
                    await Measure("three-dance", true);
                    await Measure("three-repeat", true);
                }
                catch (Exception ex) { failure = ex; }
                finally { app.Shutdown(); }
            });
            app.Run();
            if (failure != null) throw new Exception("Profile failed", failure);
        }
        finally
        {
            foreach (var (file, data) in saved)
                if (data == null) File.Delete(file); else File.WriteAllBytes(file, data);
        }
    }
}
