using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using NeuroPet.App;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NeuroPet.Core;

static partial class Program
{
    // Exercise the actual controls and PNG encoder without showing a window.
    private static void TestStudioControls(BitmapSource image)
    {
        var prior = SynchronizationContext.Current;
        string folder = Directory.CreateTempSubdirectory("pet-studio-").FullName;
        PhotoStudio? studio = null;
        try
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            var frame = new DispatcherFrame();
            string? result = null;
            int saves = 0;
            studio = new PhotoStudio(folder, ["Eviling", "Neuron", "Tuteling"], (_, _) => image, 1,
                (path, _) => { result = path; saves++; frame.Continue = false; });
            var pane = (DockPanel)studio.Content;
            var tools = pane.Children.OfType<WrapPanel>().Last();
            var scene = (Canvas)((Viewbox)pane.Children.OfType<Border>().Single().Child).Child;
            void Click(string label) => pane.Children.OfType<WrapPanel>().SelectMany(p => p.Children.OfType<Button>())
                .Single(b => (string)b.Content == label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var pets = tools.Children.OfType<ComboBox>().First();
            Check(pets.Items.Count == 3 && scene.Children.Count == 2 && !studio.IsVisible,
                "studio offers inactive stickers without adding them to the starting layout");
            pets.SelectedIndex = 2;
            Click("Add pet");
            Check(scene.Children.Count == 3, "an absent turtle can join the photo studio canvas");
            Click("Remove");
            Check(scene.Children.Count == 2, "remove affects only the selected sticker");
            studio.BackgroundImage(image);
            pane.Measure(new Size(800, 600));
            pane.Arrange(new Rect(0, 0, 800, 600));
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            timer.Tick += (_, _) => frame.Continue = false;
            timer.Start();
            try
            {
                Click("Save PNG");
                Click("Save PNG");
                Dispatcher.PushFrame(frame);
            }
            finally { timer.Stop(); }
            Check(saves == 1 && File.Exists(result) && Directory.GetFiles(folder, "*.png").Length == 1,
                "studio saves one PNG while the first export is pending");
            using var source = File.OpenRead(result!);
            var output = BitmapFrame.Create(source, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            Check(output.PixelWidth == image.PixelWidth && output.PixelHeight == image.PixelHeight,
                "exporting from the WPF studio preserves the source dimensions");
        }
        finally
        {
            studio?.Close();
            SynchronizationContext.SetSynchronizationContext(prior);
            foreach (string file in Directory.GetFiles(folder, "*.png")) File.Delete(file);
            Directory.Delete(folder);
        }
    }

    private static void TestPhotoFormation()
    {
        var chat = new Companion();
        string? Ask(string text) => chat.Interpret(text, DateTimeOffset.Now)?.Action;
        Check(Ask("Take a picture with my screenshot") == "studio" && Ask("pose in this game") == "studio" &&
            Ask("Selfie on a screenshot") == "studio", "English photo studio requests cover games and screenshots");
        Check(Ask("Don't pose in my game") != "studio" && Ask("sing picture with my screenshot") != "studio",
            "negative requests and song titles cannot open the studio");
        var left = PhotoFormation.Sticker("Neuron", 600, 1500);
        var right = PhotoFormation.Sticker("Eviling", 600, 1500);
        Check(Math.Abs(left.Height - 204) < .001 && Math.Abs(left.X + right.X - 600) < .001 &&
            left.Bottom == right.Bottom && left.Bottom < 1500, "portrait images keep both corner stickers visible");
        var middle = PhotoFormation.Sticker("Tuteling", 1600, 900);
        Check(middle.X == 800 && middle.Height == 414 && middle.Bottom == 879.3, "landscape layout leaves a lower margin for the center sticker");
        var screen = new Rect(-1800, -100, 1800, 1000);
        var trio = PhotoFormation.Arrange(screen, [("Eviling", -900), ("Tuteling", -1200), ("Neuron", -600)], 1);
        Check(trio.Finder == new Rect(-1030, 725, 260, 175), "three-pet viewfinder follows the average and uses the monitor floor");
        Check(trio.Slots[0] == new PhotoFormation.Slot(2, -857, true) &&
            trio.Slots[1] == new PhotoFormation.Slot(0, -943, false) &&
            trio.Slots[2] == new PhotoFormation.Slot(1, -900, false), "Neuro poses first, right sister mirrors and turtle stands in front");
        var pair = PhotoFormation.Arrange(screen, [("Tuteling", -1780), ("Neuron", -1760)], 2);
        Check(pair.Finder.Left == screen.Left && pair.Finder.Size == new Size(520,350) &&
            pair.Slots[1].X - pair.Slots[0].X == 172 && !pair.Slots.Any(s => s.Mirror),
            "two-person pose keeps a right-hand turtle unmirrored and scales at the left edge");
        var single = PhotoFormation.Arrange(screen, [("Eviling", -10)], 1);
        Check(single.Slots.Single().X == -130 && single.Finder.Width == 150 && single.Finder.Height == 175,
            "solo photo uses a narrower frame with the same edge clearance");
        var narrow = new Rect(200, 300, 175, 154);
        var full = PhotoFormation.Arrange(narrow, [("Eviling", 275), ("Neuron", 350), ("Tuteling", 220), ("Neuron", 245)], 1);
        Check(full.Finder == narrow && full.Slots.Select(s => s.X).Distinct().Count() == 4,
            "extended group fits inside a small secondary screen");
        var dots = new byte[100 * 90 * 4];
        dots[3] = 8;
        dots[(40 * 100 + 40) * 4 + 3] = 9;
        dots[(42 * 100 + 50) * 4 + 3] = 255;
        var photo = BitmapSource.Create(100, 90, 96, 96, PixelFormats.Pbgra32, null, dots, 400);
        TestStudioControls(photo);
        var crop = PetPhoto.Crop(photo);
        Check(crop.PixelWidth == 67 && crop.PixelHeight == 59, "photo keeps alpha above eight with 28 pixels of padding");
    }
}
