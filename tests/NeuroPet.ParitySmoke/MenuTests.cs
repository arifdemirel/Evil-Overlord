using System.IO;
using System.Windows;
using System.Windows.Controls;
using NeuroPet.App;
using NeuroPet.Core;
using TrayItem = System.Windows.Forms.ToolStripMenuItem;

static partial class Program
{
    private static void TestMenus()
    {
        static MenuItem Item(ItemsControl menu, string label) =>
            menu.Items.OfType<MenuItem>().Single(i => (string)i.Header == label);
        static void Click(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        static void Open(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, item));

        // Exercise the real controls without registering a desktop icon or showing a window.
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var saved = File.Exists(PetSettings.DefaultPath) ? File.ReadAllBytes(PetSettings.DefaultPath) : null;
        var settings = new PetSettings { Character = "Eviling", Captions = true, MovingLights = false };
        var pet = new MainWindow(null, true, settings, attachDesktop: false);
        app.MainWindow = pet;
        using var tray = pet.BuildTrayMenu();
        try
        {
            TestDisplayScale(pet);
            var root = pet.ContextMenu;
            var top = root.Items.OfType<MenuItem>().Skip(1).Select(i => (string)i.Header).ToArray();
            Check(top.SequenceEqual(new[] { "Chat and commands", "Chat options", "Play", "Treats", "Sing",
                "Movement", "Pets", "Tools", "Controls", "Pause animation", "Settings...", "Hide pet", "Exit" }),
                "pet menu keeps the primary actions in four short groups");
            var shortcuts = tray.Items.OfType<TrayItem>().ToDictionary(i => i.Text!);
            Check(shortcuts.Count <= 12 && new[] { "Show pet", "Open pet menu", "Click through", "Mute",
                "Pause animation", "Settings...", "Exit" }.All(shortcuts.ContainsKey), "tray recovery commands stay at the top level");
            Check(root.Items.OfType<MenuItem>().All(i => i.Items.OfType<MenuItem>().Count() <= 12) &&
                shortcuts.Values.All(i => i.DropDownItems.Count <= 12), "first-level menu groups fit in twelve rows");
            var play = Item(root, "Play");
            var packs = Directory.GetDirectories(Path.Combine(AppContext.BaseDirectory, "assets", "NeuroPet", "img"))
                .Where(dir => Directory.EnumerateFiles(dir, "*.png").Any()).Select(dir => Path.GetFileName(dir))
                .Where(name => !string.Equals(name, "Vedaling", StringComparison.OrdinalIgnoreCase))
                .Order(StringComparer.OrdinalIgnoreCase).ToArray();
            foreach (string label in new[] { "Character", "Add pet" })
            {
                var choices = Item(Item(root, "Pets"), label).Items.OfType<MenuItem>()
                    .Select(item => (string)item.Header).Order(StringComparer.OrdinalIgnoreCase);
                Check(packs.Length > 0 && choices.SequenceEqual(packs),
                    $"{label} lists all {packs.Length} installed sprite packs");
            }
            Open(Item(play, "Character moves"));
            var moves = Item(play, "Character moves");
            var oldMove = moves.Items[0];
            Open(moves);
            Check(ReferenceEquals(moves.Items[0], oldMove), "reopening unchanged character moves reuses the command rows");
            settings.TransientEffects = !settings.TransientEffects;
            Open(moves);
            Check(!ReferenceEquals(moves.Items[0], oldMove), "changing effect availability rebuilds character moves");
            settings.TransientEffects = !settings.TransientEffects;
            Check(Item(play, "Character moves").HasItems && Item(Item(root, "Pets"), "Accessories").HasItems &&
                Item(Item(root, "Movement"), "Window tricks").HasItems && Item(Item(root, "Treats"), "Snacks").HasItems,
                "character, wardrobe, window and treat commands stay reachable");
            Click(Item(root, "Pause animation"));
            Check(shortcuts["Pause animation"].Text == "Resume animation", "pet pause updates the tray shortcut");
            shortcuts["Pause animation"].PerformClick();
            Check(Item(root, "Pause animation").IsEnabled, "tray resume updates the pet shortcut");

            var sing = Item(root, "Sing");
            Open(sing);
            var upcoming = Item(Item(sing, "Queue and playlists"), "Upcoming songs");
            var clear = Item(upcoming, "Clear queue");
            Open(sing);
            Check(ReferenceEquals(clear, Item(upcoming, "Clear queue")), "unchanged queue reuses menu commands");
            var options = Item(sing, "Playback options");
            var master = Item(sing, "Concert effects");
            Check(settings.ConcertEffects && Item(sing, "Karaoke requests...").IsEnabled &&
                Item(Item(sing, "Queue and playlists"), "Play queue").IsEnabled,
                "concert effects default on and karaoke requests remain separate from playlist playback");
            Click(master);
            Open(options);
            Check(!settings.ConcertEffects && !PetSettings.Load().ConcertEffects && !master.IsChecked &&
                !Item(options, "Stage lights").IsEnabled, "concert effects turn off and persist");
            Check(Item(options, "Show local LRC captions").IsChecked && settings.StageLights && !settings.MovingLights,
                "effects switch leaves captions and individual lighting choices intact");
            shortcuts["Sing"].DropDownItems.OfType<TrayItem>().Single(i => i.Text == "Concert effects").PerformClick();
            Open(options);
            Check(master.IsChecked && Item(options, "Stage lights").IsEnabled && PetSettings.Load().ConcertEffects,
                "tray restores concert effects for the pet menu");

            var displays = new[]
            {
                new MonitorLayout("DISPLAY2", new(-1600, 0, 1600, 900), false),
                new MonitorLayout("DISPLAY1", new(0, 0, 1920, 1080), true)
            };
            Check(MonitorLayout.Find("display2", displays) == 0 && MonitorLayout.Find("main", displays) == 1 &&
                MonitorLayout.Find("any", displays) == -1 && MonitorLayout.Find("", displays) == -1,
                "legacy Windows monitor names, primary and unrestricted pins resolve independently of screen order");
            Check(MonitorLayout.Find("-800,0,1600,900", displays) == 1 &&
                MonitorLayout.Find("-801,0,1600,900", displays) == 0 &&
                MonitorLayout.Find("-1600,0,1920,1080", displays) == 0,
                "monitor recovery needs matching origin or more than half of the smaller display");
            settings.StayOnMonitor = "missing-display";
            var preferences = new SettingsWindow(settings, ["Eviling"], _ => { });
            Check(preferences.ScreenBox.SelectedIndex == 1, "an unplugged screen pin is represented by the primary fallback");
            Check(preferences.ConcertEffectsBox.IsChecked == true && preferences.MovingLightsBox.IsChecked == false,
                "Music settings reflect the shared toggle and the saved movement preference");
            preferences.ConcertEffectsBox.IsChecked = false;
            preferences.SaveSettings.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(PetSettings.Load().StayOnMonitor == "missing-display", "saving music settings retains an unplugged screen preference");
            Open(options);
            Check(!master.IsChecked && !PetSettings.Load().ConcertEffects && settings.GlowSticks &&
                !settings.MovingLights && settings.Captions,
                "Music settings turn off concert effects without changing glow sticks, motion or captions");
        }
        finally
        {
            pet.Close();
            app.Shutdown();
            if (saved == null) File.Delete(PetSettings.DefaultPath);
            else File.WriteAllBytes(PetSettings.DefaultPath, saved);
        }
    }

    private static void TestDisplayScale(MainWindow window)
    {
        var actor = window.Actor;
        var saved = (actor.WorkArea, actor.Anchor, actor.DpiX, actor.DpiY);
        try
        {
            foreach (var pixels in new[] { new System.Drawing.Rectangle(-2560, -370, 2560, 1393),
                new System.Drawing.Rectangle(1973, 40, 1801, 997) })
            {
                var dpi = new DpiScale(1, 1);
                actor.WorkArea = MainWindow.ScreenArea(pixels, dpi);
                var anchor = actor.Anchor = new Point(pixels.Left + 673.5, pixels.Bottom);
                foreach (double scale in new[] { 1.25, 1.5, 2, 1.25, 1 })
                {
                    var next = new DpiScale(scale, scale);
                    window.ApplyDisplayScale(dpi, next);
                    Check(actor.WorkArea == MainWindow.ScreenArea(pixels, next) &&
                        Math.Abs(actor.Anchor.X * scale - anchor.X) < 1e-8 &&
                        Math.Abs(actor.Anchor.Y * scale - anchor.Y) < 1e-8 &&
                        actor.DpiX == scale && actor.DpiY == scale,
                        $"simulated DPI {dpi.DpiScaleX} to {scale} keeps pixel position on {pixels}");
                    dpi = next;
                }
            }
        }
        finally { (actor.WorkArea, actor.Anchor, actor.DpiX, actor.DpiY) = saved; }
    }
}
