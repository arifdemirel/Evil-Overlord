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

    private static async Task TestLiveDesktop(MainWindow window, PetSettings profile)
    {
        var screens = Screen.AllScreens.OrderByDescending(s => s.Primary).ToArray();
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
        through.PerformClick();
        Check((ReadTestWindowStyle(handle, -20) & 0x20) != 0 && PetSettings.Load().ClickThrough,
            "click through enables the native transparent input style");
        through.PerformClick();
        Check((ReadTestWindowStyle(handle, -20) & 0x20) == 0 && !PetSettings.Load().ClickThrough,
            "tray restores mouse input and saves the choice");
        if (screens.Length < 2)
        {
            Console.WriteLine("SKIP cross-display checks require two connected screens");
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
        Pin(MonitorLayout.From(second).Key);
        Pin("missing-display");
        Check(actor.WorkArea == Area(first), "missing monitor falls back to primary");
        Pin("");
        actor.Anchor = new Point(actor.WorkArea.Left + actor.WorkArea.Width / 2, actor.WorkArea.Bottom);
        actor.Sit();
    }
}
