using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using NeuroPet.App;

static partial class Program
{
    [DllImport("user32.dll")] static extern int GetGuiResources(nint process, int flag);

    private static async Task TestMenuHover(MainWindow pet)
    {
        var menu = pet.ContextMenu;
        menu.StaysOpen = true;
        menu.Placement = PlacementMode.AbsolutePoint;
        menu.HorizontalOffset = 10;
        menu.VerticalOffset = 35;
        menu.IsOpen = true;
        await Task.Delay(250);
        var source = (System.Windows.Interop.HwndSource)System.Windows.PresentationSource.FromVisual(menu)!;
        var rows = menu.Items.OfType<MenuItem>().Where(r => r.HasItems && r.IsEnabled).ToArray();
        Check(rows.Length == 8, "all eight menu groups available for hover testing");
        var clock = Stopwatch.StartNew();
        var events = new List<MenuItem>();
        var delays = new List<long>();
        long lastMove = 0;
        foreach (var row in rows)
            row.SubmenuOpened += (_, args) =>
            {
                if (args.OriginalSource != row) return;
                events.Add(row);
                delays.Add(clock.ElapsedMilliseconds - lastMove);
                Console.WriteLine($"Opened {row.Header} at {clock.ElapsedMilliseconds} ms");
            };
        // Deliver only client-area moves to this test popup. No global cursor movement.
        void Hover(MenuItem row)
        {
            var pixel = source.CompositionTarget!.TransformToDevice.Transform(
                row.TranslatePoint(new System.Windows.Point(65, row.ActualHeight / 2), (System.Windows.UIElement)source.RootVisual!));
            lastMove = clock.ElapsedMilliseconds;
            SendMessage(source.Handle, 0x0200, 0, ((int)pixel.Y << 16) | (int)pixel.X);
            Console.WriteLine($"Hover {row.Header} at {clock.ElapsedMilliseconds} ms, over {row.IsMouseOver}");
        }
        Console.WriteLine($"System menu delay {System.Windows.SystemParameters.MenuShowDelay} ms");
        foreach (var row in rows)
        {
            events.Clear();
            Hover(row);
            await Task.Delay(320);
            Check(row.IsSubmenuOpen && events.Count == 1 && events[0] == row, $"{row.Header} opens once and stays open");
        }
        Check(delays.Max() < 350, $"slow hover delay range {delays.Min()}–{delays.Max()} ms");
        for (int i = 0; i < 3; i++)
        {
            var sweep = i % 2 == 0 ? rows : rows.Reverse().ToArray();
            Hover(sweep[0]);
            await Task.Delay(550);
            events.Clear();
            foreach (var row in sweep.Skip(1)) { Hover(row); await Task.Delay(32); }
            await Task.Delay(480);
            Check(sweep[^1].IsSubmenuOpen && events.LastOrDefault() == sweep[^1] && delays[^1] < 350,
                $"sweep {i+1} reached {sweep[^1].Header} in {delays[^1]} ms");
            if (System.Windows.SystemParameters.MenuShowDelay > 95)
                Check(events.Count == 1, "crossing intermediate rows did not open stale popups");
        }
        events.Clear();
        Hover(rows[1]);
        menu.IsOpen = false;
        await Task.Delay(500);
        Check(events.Count == 0 && !rows[1].IsSubmenuOpen, "closing cancels pending hover");
    }

    // Exercise real popups on the test dispatcher without injecting input.
    // Separate collection checkpoints from the input-priority timing samples.
    private static async Task TestMenuStress(MainWindow pet)
    {
        var menu = pet.ContextMenu;
        var tray = pet.TrayMenu!;
        var rows = menu.Items.OfType<MenuItem>().Where(r => r.HasItems && r.IsEnabled).ToArray();
        var play = rows.Single(m => (string)m.Header == "Play");
        var watch = Stopwatch.StartNew();
        using var process = Process.GetCurrentProcess();
        var inputs = new List<double>();
        var opens = new List<double>();
        var trays = new List<double>();
        var closed = new List<WeakReference>();
        int outstanding = 0, measuring = 0, paints = 0;
        var dispatcher = pet.Dispatcher;
        using var pulse = new System.Threading.Timer(_ =>
        {
            if (Volatile.Read(ref measuring) == 0 || Interlocked.Exchange(ref outstanding, 1) != 0) return;
            long sent = Stopwatch.GetTimestamp();
            dispatcher.InvokeAsync(() =>
            {
                double ms = Stopwatch.GetElapsedTime(sent).TotalMilliseconds;
                if (Volatile.Read(ref measuring) != 0)
                {
                    inputs.Add(ms);
                    if (ms > 40) Console.WriteLine($"Input waited {ms:F1} ms at {watch.ElapsedMilliseconds} ms");
                }
                Volatile.Write(ref outstanding, 0);
            }, DispatcherPriority.Input);
        }, null, 0, 15);
        menu.Placement = PlacementMode.AbsolutePoint;
        menu.HorizontalOffset = 10;
        menu.VerticalOffset = 35;
        menu.StaysOpen = true;
        tray.AutoClose = false;
        tray.Paint += (_, _) => paints++;
        int opened = 0, submenus = 0;
        menu.Opened += (_, _) => opened++;
        foreach (var row in rows)
            row.SubmenuOpened += (_, e) => { if (e.OriginalSource == row) submenus++; };
        var dance = play.Items.OfType<MenuItem>().Single(m => (string)m.Header == "Dance");
        const int rounds = 9, cycles = 10;
        for (int round = 0; round < rounds; round++)
        {
            if (round % 3 == 0) dance.RaiseEvent(new System.Windows.RoutedEventArgs(MenuItem.ClickEvent));
            Volatile.Write(ref measuring, 1);
            for (int i = 0; i < cycles; i++)
            {
                long start = Stopwatch.GetTimestamp();
                menu.IsOpen = true;
                await Dispatcher.Yield(DispatcherPriority.Input);
                opens.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                await Task.Delay(80);
                var row = rows[(round * cycles + i) % rows.Length];
                row.IsSubmenuOpen = true;
                await Task.Delay(120);
                row.IsSubmenuOpen = false;
                menu.IsOpen = false;
                await Task.Delay(120);
                start = Stopwatch.GetTimestamp();
                tray.Show(new System.Drawing.Point(10, 35));
                await Dispatcher.Yield(DispatcherPriority.Input);
                trays.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                await Task.Delay(110);
                tray.Close();
                await Task.Delay(100);
            }
            Volatile.Write(ref measuring, 0);
            closed.Add(OpenAndCloseTestPet());
            await Task.Delay(400);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            await Task.Run(() =>
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            });
            process.Refresh();
            Console.WriteLine($"After {(round+1)*cycles} cycles at {watch.ElapsedMilliseconds} ms, " +
                $"managed {GC.GetTotalMemory(false)/1048576d:F2} MiB, private {process.PrivateMemorySize64/1048576d:F1} MiB, " +
                $"working {process.WorkingSet64/1048576d:F1} MiB, handles {process.HandleCount}, " +
                $"GDI {GetGuiResources(process.Handle,0)}, USER {GetGuiResources(process.Handle,1)}, " +
                $"retained pets {closed.Count(w => w.IsAlive)}/{closed.Count}");
        }
        static void Report(string name, List<double> data)
        {
            double first = data[0];
            data.Sort();
            double P(int percent) => data[(int)Math.Ceiling(data.Count*percent/100d)-1];
            Console.WriteLine($"{name} {data.Count} samples in ms, first {first:F2}, median {P(50):F2}, " +
                $"p95 {P(95):F2}, p99 {P(99):F2}, max {data[^1]:F2}, over 100 ms {data.Count(t => t > 100)}");
        }
        Report("Input queue", inputs);
        Report("Pet menu", opens);
        Report("Tray menu", trays);
        Check(opened == rounds*cycles && submenus == opened && paints >= opened,
            $"saw {opened} menus, {submenus} submenus and {paints} tray paints");
        Check(closed.Take(rounds-1).All(w => !w.IsAlive), "previously closed pets released");
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference OpenAndCloseTestPet()
    {
        var other = new MainWindow("Eviling", false) { ShowActivated = false };
        other.Show();
        other.Close();
        return new WeakReference(other);
    }
}
