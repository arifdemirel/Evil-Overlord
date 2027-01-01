using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using NeuroPet.App;
using NeuroPet.Core;
using Screen = System.Windows.Forms.Screen;
using Pixel = System.Drawing.Point;

static partial class Program
{
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int ReadTestWindowStyle(nint handle, int index);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindow")]
    private static extern nint ReadNextWindow(nint handle, uint command);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetForegroundWindow")]
    private static extern nint ReadForegroundWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint NotifyDpi(nint handle, int message, nint dpi, ref DpiBounds bounds);

    private struct DpiBounds { public int Left, Top, Right, Bottom; }

    private static async Task TestLiveDpi(MainWindow window, Screen screen)
    {
        var handle = new WindowInteropHelper(window).Handle;
        var actor = window.Actor;
        var original = VisualTreeHelper.GetDpi(window);
        int initial = (int)Math.Round(original.PixelsPerInchX);
        var work = screen.WorkingArea;
        var image = (Image)window.FindName("PetImage");
        var start = actor.Anchor;
        double fraction = (start.X * original.DpiScaleX - work.Left) / work.Width;
        void Change(int dpi)
        {
            // Send WM_DPICHANGED to this test HWND only. Windows settings stay intact.
            double scale = dpi / 96d;
            int width = (int)Math.Round(window.ActualWidth * scale);
            int height = (int)Math.Round(window.ActualHeight * scale);
            int x = (int)Math.Round(start.X * original.DpiScaleX) - width / 2;
            var rect = new DpiBounds { Left = x, Right = x + width, Top = work.Bottom - height, Bottom = work.Bottom };
            NotifyDpi(handle, 0x02E0, dpi | (dpi << 16), ref rect);
        }
        try
        {
            foreach (int dpi in new[] { 120, 144, 192, initial })
            {
                Change(dpi);
                await Task.Delay(180);
                var actual = VisualTreeHelper.GetDpi(window);
                var feet = image.PointToScreen(new Point(image.ActualWidth / 2, image.ActualHeight));
                Check(Math.Abs(actual.PixelsPerInchX - dpi) < .01 &&
                    actor.WorkArea == MainWindow.ScreenArea(screen, actual) &&
                    Math.Abs(feet.X - start.X * original.DpiScaleX) < 2 && Math.Abs(feet.Y - work.Bottom) < 2,
                    $"simulated {dpi} DPI, WPF reports {actual.PixelsPerInchX}, feet at {feet} on {screen.DeviceName}, anchor {actor.Anchor}, area {actor.WorkArea}");
                window.SavePositions();
                var saved = PetSettings.Load().Places.Single();
                Check(saved.Monitor == MonitorLayout.From(screen).Key && Math.Abs(saved.X - fraction) < .001 &&
                    Math.Abs(saved.Y - 1) < .001, $"simulated {dpi} DPI preserves the saved display and relative position");
            }
        }
        finally
        {
            if (VisualTreeHelper.GetDpi(window).PixelsPerInchX != initial) Change(initial);
        }
    }

    private static void TestWindowLayering(Window pet, Window stage)
    {
        var otherPet = new Window { Width = 40, Height = 40, Topmost = true, ShowInTaskbar = false, ShowActivated = false };
        var foreground = new Window { Width = 80, Height = 80, Topmost = true, ShowInTaskbar = false };
        try
        {
            otherPet.Show();
            foreground.Show();
            foreground.Activate();
            nint before = ReadForegroundWindow();
            WindowLayering.Raise([stage], [pet, otherPet]);
            nint target = new WindowInteropHelper(foreground).Handle;
            bool Above(Window window)
            {
                nint wanted = new WindowInteropHelper(window).Handle;
                for (nint current = ReadNextWindow(target, 3); current != 0; current = ReadNextWindow(current, 3))
                    if (current == wanted) return true;
                return false;
            }
            Check(Above(stage) && Above(pet) && Above(otherPet) && ReadForegroundWindow() == before,
                "all pets and stage lights stay above a foreground topmost window without taking focus");
        }
        finally { foreground.Close(); otherPet.Close(); }
    }

    private static async Task TestColdSprites()
    {
        // No animation timer. A cold pose must load and finish filtering
        // without polling RenderSprite a second time.
        string folder = System.IO.Path.Combine(AppContext.BaseDirectory, "assets", "NeuroPet", "img", "Eviling");
        NeuroPet.Core.Image.ImagePair NewPose(int i) => new(System.IO.Path.Combine(folder, $"dance_a0{i % 2}.png"), null);
        var pet = new MainWindow(null, false, new PetSettings { Accessory = "none", Muted = true }, attachDesktop: false)
        {
            ShowActivated = false, Width = 128, Height = 128, Left = 50, Top = 50
        };
        var image = (Image)pet.FindName("PetImage");
        var property = System.ComponentModel.DependencyPropertyDescriptor.FromProperty(Image.SourceProperty, typeof(Image))!;
        var times = new List<double>();
        try
        {
            pet.Show();
            pet.Actor.LookRight = false;
            for (int i = 0; i < 31; i++)
            {
                var pair = NewPose(i);
                var ready = new TaskCompletionSource<double>(TaskCreationOptions.RunContinuationsAsynchronously);
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                void Changed(object? sender, EventArgs args)
                {
                    if (pair.ReadyFrame(false) is { } raw && image.Source != raw.Source)
                        ready.TrySetResult(System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                }
                property.AddValueChanged(image, Changed);
                try
                {
                    pet.RenderSprite(pair);
                    var elapsed = await ready.Task.WaitAsync(TimeSpan.FromSeconds(3));
                    if (i > 0) times.Add(elapsed);
                    if (image.Source != SpriteFilter.Resolve(pair.Get(false).Source, false, 1))
                        throw new InvalidOperationException("The requested pose was replaced");
                }
                finally { property.RemoveValueChanged(image, Changed); }
            }
            times.Sort();
            Check(times.Count == 30, $"30 cold sprites decoded and filtered without another tick, median {(times[14]+times[15])/2:F2} ms, p95 {times[28]:F2} ms, {times.Count(t => t < 16)} under 16 ms");
            var late = NewPose(0);
            var current = NewPose(1);
            pet.RenderSprite(late);
            pet.RenderSprite(current);
            await Task.Delay(400);
            Check(image.Source == SpriteFilter.Resolve(current.Get(false).Source, false, 1),
                "late completion cannot overwrite the new pose");
            var previous = image.Source;
            pet.RenderSprite(new NeuroPet.Core.Image.ImagePair(System.IO.Path.Combine(folder, "missing-test-frame.png"), null));
            await Task.Delay(150);
            Check(image.Source == previous, "bad art keeps the last frame without a decode loop");
            pet.RenderSprite(NewPose(0));
        }
        finally { pet.Close(); }
    }

    private static async Task TestLiveDesktop(MainWindow window, PetSettings profile)
    {
        var screens = Screen.AllScreens.OrderByDescending(s => s.Primary).ToArray();
        await TestColdSprites();
        var actor = window.Actor;
        var tray = window.TrayMenu!;
        var play = window.ContextMenu.Items.OfType<MenuItem>().Single(m => (string)m.Header == "Play");
        var handle = new WindowInteropHelper(window).Handle;
        var image = (Image)window.FindName("PetImage");
        static Pixel Middle(Screen s) => new(s.WorkingArea.Left + s.WorkingArea.Width / 2,
            s.WorkingArea.Top + s.WorkingArea.Height / 2);
        Rect Area(Screen s) => MainWindow.ScreenArea(s, VisualTreeHelper.GetDpi(window));
        void Pin(string key)
        {
            profile.StayOnMonitor = key;
            window.UpdateScreen();
        }

        async Task OnDisplay(Screen screen, string action)
        {
            await Task.Delay(220);
            var pixel = image.PointToScreen(new Point(image.ActualWidth / 2, image.ActualHeight / 2));
            var actual = Screen.FromHandle(handle);
            var dpi = VisualTreeHelper.GetDpi(window);
            Check(actual.DeviceName == screen.DeviceName && screen.WorkingArea.Contains((int)pixel.X, (int)pixel.Y) &&
                actor.WorkArea == Area(screen),
                $"{action} on {screen.DeviceName}, sprite at {pixel}, window on {actual.DeviceName}, DPI scale {dpi.DpiScaleX}");
        }

        int paints = 0;
        tray.Paint += (_, _) => paints++;
        foreach (var screen in screens)
        {
            string key = MonitorLayout.From(screen).Key;
            Console.WriteLine($"Display {screen.DeviceName} {screen.Bounds} work area {screen.WorkingArea}");
            Pin(key);
            var area = Area(screen);
            actor.Anchor = new Point(area.Left + area.Width * .62, area.Bottom);
            actor.Sit();
            await OnDisplay(screen, "pinned pet renders inside the work area");
            window.SavePositions();
            var saved = PetSettings.Load().Places.Single();
            Check(saved.Monitor == key && Math.Abs(saved.X - .62) < .001 && Math.Abs(saved.Y - 1) < .001,
                "position saves the screen and relative coordinates");
            actor.WorkArea = Area(screens[0]);
            actor.Anchor = new Point(actor.WorkArea.Left + 40, actor.WorkArea.Bottom);
            window.RestorePlaces();
            Check(Math.Abs(actor.Anchor.X - (area.Left + area.Width * .62)) < 1, "position restores across the screen boundary");
            await OnDisplay(screen, "restored pet renders");
            await TestLiveDpi(window, screen);
            await TestAnimatedMenu(window, play);
            int before = paints;
            var point = Middle(screen);
            tray.Show(point);
            await Task.Delay(200);
            Check(tray.Visible && paints > before && Screen.FromHandle(tray.Handle).DeviceName == screen.DeviceName,
                $"tray menu paints on {screen.DeviceName}");
            tray.Close();
            await Task.Delay(100);
        }
        var through = tray.Items.OfType<System.Windows.Forms.ToolStripMenuItem>().Single(m => m.Text == "Click through");
        // Invoke the item on an open dropdown, as a user would. Performing a
        // click on a closed strip can leave ItemClicked pending for its next show.
        tray.Show(Middle(screens[0]));
        through.PerformClick();
        await Task.Delay(100);
        Check((ReadTestWindowStyle(handle, -20) & 0x20) != 0 && PetSettings.Load().ClickThrough,
            "click through enables the native transparent input style");
        tray.Show(Middle(screens[0]));
        through.PerformClick();
        await Task.Delay(100);
        Check((ReadTestWindowStyle(handle, -20) & 0x20) == 0 && !PetSettings.Load().ClickThrough,
            "tray restores mouse input and saves the choice");
        if (screens.Length < 2)
        {
            Console.WriteLine("SKIP cross-display checks require two connected screens");
            Pin("");
            await TestLiveCollisions(window, profile);
            return;
        }

        var first = screens[0];
        var second = screens[1];
        void Drag(Screen target)
        {
            var dpi = VisualTreeHelper.GetDpi(window);
            var p = Middle(target);
            window.DragAcrossDisplays(new Point(p.X, p.Y), dpi, new Point(p.X / dpi.DpiScaleX, p.Y / dpi.DpiScaleY));
        }
        Pin(MonitorLayout.From(second).Key);
        Drag(first);
        Check(actor.WorkArea == Area(second) && actor.WorkArea.Contains(actor.Anchor), "explicit pin takes precedence over cross-display drag");
        Pin("");
        profile.Multiscreen = false;
        Drag(first);
        Check(actor.WorkArea == Area(second) && actor.WorkArea.Contains(actor.Anchor), "local-only drag clamps to the current screen");
        actor.Anchor = new Point(actor.WorkArea.Left + actor.WorkArea.Width / 2, actor.WorkArea.Bottom);
        actor.Sit();
        Check(window.SummonAt(Middle(first)) == 0 && actor.WorkArea == Area(second), "local-only summon leaves the pet on its screen");
        profile.Multiscreen = true;
        Check(window.SummonAt(Middle(first)) == 1, "unrestricted summon crosses to the primary screen");
        await OnDisplay(first, "summoned pet renders");
        Drag(second);
        await OnDisplay(second, "drag to the secondary display");
        Drag(first);
        await OnDisplay(first, "drag back to the primary display");
        string requested = MonitorLayout.From(second).Key;
        Pin(requested);
        window.UpdateScreen([]);
        Check(actor.WorkArea == Area(second), "transient empty display list preserves placement");
        window.UpdateScreen([first]);
        await OnDisplay(first, "simulated removal relocates the pinned pet");
        Check(profile.StayOnMonitor == requested, "disconnection preserves the requested monitor");
        window.UpdateScreen(screens);
        await OnDisplay(second, "simulated reconnection restores the pin");
        Pin("");
        window.UpdateScreen([first]);
        await OnDisplay(first, "simulated removal rescues the unpinned pet");
        window.UpdateScreen(screens);
        await OnDisplay(first, "reconnection leaves a free pet on its current screen");
        Pin(requested);
        Pin("missing-display");
        Check(actor.WorkArea == Area(first), "missing monitor falls back to primary");
        Pin("");
        actor.Anchor = new Point(actor.WorkArea.Left + actor.WorkArea.Width / 2, actor.WorkArea.Bottom);
        actor.Sit();
        await TestLiveCollisions(window, profile);
    }
}
