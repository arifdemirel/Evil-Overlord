using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NeuroPet.App;
using NeuroPet.Core;

static partial class Program
{
    static void RunConcertFixture(string root)
    {
        string name = $"Evil & Vedal - Lighting {Guid.NewGuid():N}";
        string track = Path.Combine(root, "songs", name);
        try
        {
            using (var writer = new BinaryWriter(File.Open(track + ".wav", FileMode.CreateNew)))
            {
                const int size = 16000 * 18;
                writer.Write("RIFF"u8); writer.Write(36 + size); writer.Write("WAVEfmt "u8);
                writer.Write(16); writer.Write((short)1); writer.Write((short)1);
                writer.Write(8000); writer.Write(16000); writer.Write((short)2); writer.Write((short)16);
                writer.Write("data"u8); writer.Write(size); writer.Write(new byte[size]);
            }
            File.WriteAllText(track + ".lrc", string.Concat(Enumerable.Range(0, 5).Select(i =>
                FormattableString.Invariant($"[00:{i*4:00}.00]Stage test\n[00:{i*4:00}.01](Backing)\n"))));
            File.WriteAllText(track + ".sing", $"big={new string('1', 32)}\nmouth={new string('1', 500)}\n");
            TestUi(null, name);
        }
        finally
        {
            foreach (string ext in new[] { ".wav", ".lrc", ".sing" }) File.Delete(track + ext);
        }
    }

    static async Task TestLiveConcert(MainWindow singer, Application app, string name)
    {
        static MenuItem Item(ItemsControl menu, string name) =>
            menu.Items.OfType<MenuItem>().Single(i => (string)i.Header == name);
        static void Click(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        static async Task Wait(Func<bool> ready, string label, int attempts = 40)
        {
            for (int i = 0; i < attempts && !ready(); i++) await Task.Delay(60);
            Check(ready(), label);
        }
        var add = Item(Item(singer.ContextMenu, "Pets"), "Add pet");
        Click(Item(add, "Tuteling"));
        var turtle = app.Windows.OfType<MainWindow>().Single(w => w != singer);
        Click(Item(Item(Item(turtle.ContextMenu, "Pets"), "Accessories"), "Party hat"));
        Click(Item(add, "Neuron"));
        var audience = app.Windows.OfType<MainWindow>().Single(w => w != singer && w != turtle);
        var area = singer.Actor.WorkArea;
        foreach (var pet in new[] { singer, audience, turtle })
        {
            pet.Actor.WorkArea = area;
            pet.Actor.Anchor = new Point(area.Left + area.Width / 2 + (pet == singer ? 0 : pet == audience ? 140 : -140), area.Bottom);
            pet.Actor.WaitForSnack(singer.Actor.Anchor.X);
        }
        var music = Item(singer.ContextMenu, "Sing");
        music.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, music));
        var choices = Item(music, "Choose song");
        foreach (var page in choices.Items.OfType<MenuItem>().Where(item => item.HasItems))
            page.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, page));
        var track = choices.Items.OfType<MenuItem>().SelectMany(i => i.HasItems ? i.Items.OfType<MenuItem>() : new[] { i })
            .Single(i => (string)i.Header == name);
        Click(track);
        await Wait(() => app.Windows.OfType<StageWindow>().Any(s => s.IsVisible) &&
            ((Image)singer.FindName("Rider")).Source != null, "silent track starts with a live stage and rider", 200);
        var stage = app.Windows.OfType<StageWindow>().Single(s => s.IsVisible);
        var root = (Grid)stage.Content;
        var art = (FrameworkElement)root.Children[0];
        var lines = (StackPanel)((Canvas)root.Children[1]).Children[0];
        bool Captions() => lines.Children.OfType<StageLine>().Count(l => l.IsVisible && l.ActualWidth > 0 &&
            l.Label.Text is "Stage test" or "(Backing)") == 2;
        await Wait(Captions, "both local caption rows render above the stage artwork");
        var handle = new WindowInteropHelper(stage).Handle;
        bool BehindSinger()
        {
            var target = new WindowInteropHelper(singer).Handle;
            for (nint h = ReadNextWindow(handle, 3); h != 0; h = ReadNextWindow(h, 3))
                if (h == target) return true;
            return false;
        }
        Check((ReadTestWindowStyle(handle, -20) & 0x08000020) == 0x08000020 && !stage.IsActive &&
            !stage.IsHitTestVisible && BehindSinger(), "native stage is behind the singer, click-through and non-activating");
        // Render just our live visual, never the desktop or another application's content.
        (int Left, int Right, long Beam, int Lower, int Visible, int Below) Sample(bool full = false)
        {
            int divisor = full ? 1 : 3;
            int w = (int)art.ActualWidth / divisor, h = (int)stage.ActualHeight / divisor;
            var picture = new RenderTargetBitmap(w, h, 96/divisor, 96/divisor, PixelFormats.Pbgra32);
            picture.Render(art);
            var pixels = new uint[w*h];
            picture.CopyPixels(pixels, w*4, 0);
            int left = 0, right = 0, lower = 0, visible = 0, below = 0;
            long beam = 0;
            for (int i = 0; i < pixels.Length; i++)
            {
                int alpha = (int)(pixels[i] >> 24);
                if (alpha > 0) visible++;
                if (alpha > 0 && i/w*divisor >= art.ActualHeight) below++;
                if (i/w < 180/divisor && alpha > 180) { if (i%w < w/2) left++; else right++; }
                if (i/w >= 195/divisor && i/w < h*2/3) beam += alpha;
                if (i/w >= h/2 && alpha > 0) lower++;
            }
            return (left, right, beam, lower, visible, below);
        }
        await Task.Delay(950);
        Check(BeamCache.Bytes is > 0 and <= 32*1024*1024, "active concert uses the bounded beam cache");
        var first = Sample();
        Check(first.Left > 20 && first.Right > 20 && first.Beam > 100 && first.Lower > 50,
            $"two opaque fixtures, translucent shafts and lit floor on the live stage {first}");
        Check(first.Below > 0, "the live floor glow continues below the singer's feet");
        await Task.Delay(240);
        Check(Sample().Beam != first.Beam, "beam pixels change during playback");
        await Wait(() => audience.HasReachedAudienceSeat, "audience reaches a listening seat");
        Check(((Image)singer.FindName("Outfit")).Source != null && !((Canvas)turtle.FindName("Sprite")).IsVisible,
            "the equipped rider is composited once on the singer");
        var playback = Item(music, "Playback options");
        var effects = Item(music, "Concert effects");
        var captions = Item(playback, "Show local LRC captions");
        var lights = Item(playback, "Stage lights");
        Click(lights);
        await Task.Delay(160);
        await Wait(() => Sample() is (0, 0, _, > 0, _, _) && Captions(), "fireworks and captions continue with lamps off", 65);
        Click(effects);
        await Task.Delay(200);
        Check(Captions() && Sample(full: true).Visible == 0 && BeamCache.Bytes == 0 && singer.PollingSong && singer.Actor.IsSinging,
            "disabling concert effects clears artwork and preserves playback and captions");
        Click(captions);
        await Wait(() => !stage.IsVisible, "no empty overlay remains after captions are disabled");
        Click(lights);
        Click(effects);
        await Wait(() => stage.IsVisible && Sample() is (> 20, > 20, > 100, _, _, > 0) && !Captions(), "lights return independently of captions");
        Click(captions);
        await Wait(() => Captions() && BehindSinger(), "restored captions and stage stay behind the singer");
        Click(Item(music, "Stop song"));
        await Wait(() => !app.Windows.OfType<StageWindow>().Any() && !singer.PollingSong &&
            BeamCache.Bytes == 0 && !audience.HasAudienceRole && ((Canvas)turtle.FindName("Sprite")).IsVisible,
            "stop releases the stage, rider and audience");
        Click(track);
        await Wait(() => singer.PollingSong && app.Windows.OfType<StageWindow>().Any(s => s.IsVisible),
            "restart the chosen track for shutdown during playback", 200);
    }

    static void CompareLights(string folder)
    {
        using var reader = new BinaryReader(File.OpenRead(Path.Combine(folder, "beams.bin")));
        int beams = 0, pixels = 0, cues = 0;
        foreach (var (height, center, bare) in new[] { (480,425,false), (360,100,true), (900,815,false) })
        for (int lamp = 0; lamp < 2; lamp++)
        for (int step = 0; step < 15; step++)
        {
            var key = StageBeam.Place(850, height, center, lamp, 116 * step / 14, bare, !bare);
            var box = new Rect(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
            if (box != key.Bounds) throw new Exception($"Beam {key} bounds {key.Bounds} expected {box}");
            var image = key.Raster();
            var actual = new byte[image.PixelWidth * image.PixelHeight * 4];
            image.CopyPixels(actual, image.PixelWidth * 4, 0);
            if (!actual.AsSpan().SequenceEqual(reader.ReadBytes(actual.Length))) throw new Exception($"Beam {key} pixels differ");
            beams++;
            pixels += actual.Length / 4;
        }
        Check(beams == 90, $"Java light rasters match {beams}/90 including {pixels:N0} premultiplied pixels");
        for (int mask = 0; mask < 8; mask++)
        for (int frame = 0; frame <= 200; frame++)
        {
            var cue = StageLighting.At(frame / 100d, mask & 1, (mask & 2) != 0, (mask & 4) != 0, true);
            if (Math.Abs(reader.ReadDouble() - cue.Level) > 1e-12 || reader.ReadInt32() != cue.Travel ||
                reader.ReadInt32() / 5d != cue.Kick) throw new Exception($"Invalid lamp cue {mask} frame {frame}");
            cues++;
        }
        Check(cues == 1608 && reader.BaseStream.Position == reader.BaseStream.Length,
            $"Java light intensity, travel and kick match {cues}/1608");
    }
}
