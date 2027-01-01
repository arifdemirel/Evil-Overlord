using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using NeuroPet.App;
using NeuroPet.Core;
using Screen = System.Windows.Forms.Screen;

static partial class Program
{
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);

    // This observer never changes display settings or injects display messages.
    // A separate operator controls the scale or output while the window is live.
    static async Task TestPhysicalDisplays(MainWindow window, PetSettings profile, string mode)
    {
        var screens = Screen.AllScreens;
        Check(screens.Length == 2, "two active displays at the start");
        var first = screens.Single(s => s.Primary);
        var second = screens.Single(s => !s.Primary);
        string key = MonitorLayout.From(second).Key;
        var actor = window.Actor;
        var image = (Image)window.FindName("PetImage");
        var hwnd = new WindowInteropHelper(window).Handle;
        var events = new List<double>();
        window.DpiChanged += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, window)) events.Add(e.NewDpi.PixelsPerInchX);
        };
        void Pin(string monitor)
        {
            profile.StayOnMonitor = monitor;
            window.UpdateScreen();
            actor.Sit();
        }
        Point Feet() => image.PointToScreen(new Point(image.ActualWidth / 2, image.ActualHeight));
        async Task Observe(string label, string target, int dpi, int count, double fraction, int maxMs = 12000)
        {
            var timer = Stopwatch.StartNew();
            int stable = 0;
            string details = "";
            while (timer.ElapsedMilliseconds < maxMs)
            {
                await Task.Delay(60);
                var all = Screen.AllScreens;
                var screen = Screen.FromHandle(hwnd);
                var work = screen.WorkingArea;
                var wpf = VisualTreeHelper.GetDpi(window);
                var os = GetDpiForWindow(hwnd);
                var feet = Feet();
                details = $"{all.Length} displays, {screen.DeviceName}, OS {os}, WPF {wpf.PixelsPerInchX}, feet {feet}, work {work}, actor {actor.WorkArea}";
                bool good = all.Length == count && MonitorLayout.From(screen).Key == target &&
                    os == dpi && Math.Abs(wpf.PixelsPerInchX - dpi) < .01 &&
                    MainWindow.ScreenArea(screen, wpf) == actor.WorkArea &&
                    Math.Abs(feet.Y - work.Bottom) <= 2 && Math.Abs(feet.X - (work.Left + work.Width * fraction)) <= 2;
                stable = good ? stable + 1 : 0;
                if (stable < 5) continue;
                Check(true, $"{label} after {timer.ElapsedMilliseconds} ms including stability wait, {details}");
                window.SavePositions();
                var saved = PetSettings.Load().Places.Single();
                Check(saved.Monitor == target && Math.Abs(saved.X - fraction) < .002 && Math.Abs(saved.Y - 1) < .002,
                    $"{label} preserves the saved screen and relative position");
                return;
            }
            throw new TimeoutException($"{label} expected {target} at {dpi} DPI, last observation {details}");
        }

        const double x = .62;
        Pin(key);
        actor.Anchor = new Point(actor.WorkArea.Left + actor.WorkArea.Width * x, actor.WorkArea.Bottom);
        await Observe("initial secondary", key, 96, 2, x);
        if (mode == "--display-scale")
        {
            Console.WriteLine("READY secondary 125%");
            await Observe("secondary rescaled in place", key, 120, 2, x);
            Pin(MonitorLayout.From(first).Key);
            await Observe("move to primary", "main", 96, 2, x);
            Pin(key);
            await Observe("move back to secondary", key, 120, 2, x);
            Pin("");
            profile.Multiscreen = true;
            foreach (var destination in new[] { first, second })
            {
                var work = Screen.AllScreens.Single(s => s.DeviceName == destination.DeviceName).WorkingArea;
                var point = new Point(work.Left + work.Width*x, work.Bottom - 1);
                var dpi = VisualTreeHelper.GetDpi(window);
                window.DragAcrossDisplays(point, dpi, new Point(point.X / dpi.DpiScaleX, work.Bottom / dpi.DpiScaleY));
                actor.Sit();
                await Observe("unrestricted drag", MonitorLayout.From(destination).Key, destination.Primary ? 96 : 120, 2, x);
            }
            Check(events.Contains(96) && events.Count(v => v == 120) >= 2, "Windows notified WPF of scale changes in both directions");
            Pin(key);
            Console.WriteLine("READY secondary 100%");
            await Observe("secondary scale restored", key, 96, 2, x);
            return;
        }
        bool pinned = mode == "--display-output";
        if (!pinned) Pin("");
        Console.WriteLine("READY disconnect secondary");
        await Observe("automatic fallback", "main", 96, 1, x);
        Check(profile.StayOnMonitor == (pinned ? key : ""), "removal preserves the monitor preference");
        Console.WriteLine("READY reconnect secondary");
        await Observe("automatic reconnection", pinned ? key : "main", 96, 2, x);
    }
}
