using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NeuroPet.App;
using NeuroPet.Core;

static partial class Program
{
    private static void TestPartnerFall(string root)
    {
        var area = new Rect(-1000, 0, 1000, 800);
        var runner = new Mascot(area, Path.Combine(root, "img", "Neuron")) { ScanWindows = false };
        var guest = new Mascot(area, Path.Combine(root, "img", "Eviling")) { ScanWindows = false };
        foreach (bool runnerFalls in new[] { true, false })
        {
            var edge = new Rect(-960, 430, 850, 220);
            runner.Anchor = new Point(-910, edge.Top);
            guest.Anchor = new Point(-150, edge.Top);
            runner.SetLedges([edge]);
            guest.SetLedges([edge]);
            runner.Meet(guest.Anchor.X, false);
            guest.Meet(0, true);
            bool left = false, right = false, reached = false;
            for (int i = 0; i < 900; i++)
            {
                if (i == 100) (runnerFalls ? runner : guest).SetLedges([]);
                runner.TrackPartner(guest);
                guest.TrackPartner(runner);
                runner.Tick(.02);
                guest.Tick(.02);
                left |= !runner.CurrentOnGround;
                right |= !guest.CurrentOnGround;
                if (runner.ReadyToMeet && guest.ReadyToMeet && Math.Abs(runner.Anchor.X - guest.Anchor.X) <= 1 &&
                    Math.Abs(runner.Anchor.Y - area.Bottom) <= 1 && Math.Abs(guest.Anchor.Y - area.Bottom) <= 1)
                { reached = true; break; }
            }
            Check(left && right && reached && runner.Meeting && guest.Meeting, runnerFalls ?
                "waiting partner follows the runner down after a ledge disappears" :
                "runner follows a fallen partner and completes the approach");
            runner.EndMeeting();
            guest.EndMeeting();
        }
        runner.Meet(guest.Anchor.X, false);
        runner.DragTo(new Point(-222, 120));
        runner.EndMeeting();
        Check(!runner.Meeting && runner.Activity == "dragged", "cancelling a meeting preserves a fresh drag");
    }

    private static void TestDrop(Mascot pet)
    {
        pet.ScanWindows = false;
        pet.Anchor = new Point(245, 355);
        pet.GatherForPhoto(712);
        Check(pet.PosingForPhoto && pet.TakingStage && pet.Anchor == new Point(245, 355), "photograph starts with a real approach");
        for (int i = 0; i < 400 && pet.TakingStage; i++) pet.Tick(.02);
        Check(pet.PosingForPhoto && !pet.IsSinging && Math.Abs(pet.Anchor.X - 712) <= 1 && pet.CurrentOnGround, "photo gathering reaches its floor mark");
        pet.Photo('c');
        pet.Tick(.5);
        Check(pet.CurrentFramePair()?.Name == "photo_c06", "photo reaches the requested pose");
        pet.Photo('c', true);
        Check(pet.CurrentFramePair()?.Name == "photo_c05", "photo exit skips the last held frame");
        pet.Tick(.16);
        Check(pet.CurrentFramePair()?.Name == "photo_c01", "leaving a group photo reverses the pose");
        pet.Tick(.09);
        Check(pet.CurrentFramePair()?.Name.StartsWith("photo_") == false, "photo exit returns to standing after six 40 ms frames");
        pet.Dance();
        pet.EndPhoto();
        Check(pet.Activity == "dance", "ending a group pose preserves an interrupting user action");
        pet.SetLedges(new List<Rect>());
        Mascot.DropResult Drop(double gap, double vx, double vy)
        {
            pet.DragTo(new Point(500, pet.WorkArea.Bottom - gap));
            pet.PutDown(vx, vy);
            for (int step = 0; step < 180; step++)
            {
                pet.Tick(.02);
                var result = pet.CheckLanding();
                if (result != Mascot.DropResult.Pending) return result;
            }
            throw new Exception("Unresolved drop");
        }
        Check(Drop(44, 0, 0) == Mascot.DropResult.Gentle && pet.IsFree && pet.CurrentOnGround,
            "short drop stands directly without a bounce");
        Check(Drop(90, 0, 0) == Mascot.DropResult.Gentle && !pet.IsFree && pet.CurrentOnGround,
            "gentle drop up to ninety pixels can bounce");
        Check(Drop(95, 0, 0) == Mascot.DropResult.Thrown && pet.CheckLanding() == Mascot.DropResult.Pending,
            "high release counts as a throw exactly once even with a stationary hand");
        Check(Drop(1, 0, 600) == Mascot.DropResult.Gentle, "a quick motion stopped immediately by the floor is harmless");
        Check(Drop(50, 225, -225) == Mascot.DropResult.Thrown, "fast diagonal fling counts after actual displacement");
        pet.PutDown(500, -500);
        pet.Tick(.02);
        pet.DragTo(new Point(300, 480));
        Check(pet.CheckLanding() == Mascot.DropResult.Pending && pet.Activity == "dragged", "recatching a pet cancels the throw decision");
        pet.SetLedges([new Rect(400, 500, 200, 160)]);
        Check(Drop(335, 0, 0) == Mascot.DropResult.Gentle && pet.Anchor.Y == 500, "a nearby ledge counts as a soft landing");
        pet.SetLedges(null);
        pet.Anchor = new Point(500, pet.WorkArea.Bottom);
    }

    private static void TestSticker()
    {
        var data = new byte[32 * 32 * 4];
        for (int y = 6; y < 26; y++)
            for (int x = 6; x < 26; x++) data[(32 * y + x) * 4 + 3] = 255;
        var sticker = StickerBorder.Apply(BitmapSource.Create(32, 32, 96, 96, PixelFormats.Pbgra32, null, data, 128));
        var pixels = new byte[sticker.PixelWidth * sticker.PixelHeight * 4];
        sticker.CopyPixels(pixels, sticker.PixelWidth * 4, 0);
        int At(int y) => (sticker.PixelWidth * y + sticker.PixelWidth / 2) * 4;
        Check(sticker.IsFrozen && pixels[3] == 0 && pixels[At(22)] == 0 && pixels[At(11)] == 255 &&
            pixels[At(35) + 3] is > 0 and < 255, "sticker rim and shadow retain the original opaque center and transparent margins");
    }

    private static void TestReplayMark()
    {
        var replay = new PetReplay();
        var color = new byte[] { 47, 93, 187, 255 };
        var chip = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Pbgra32, null, color, 4);
        chip.Freeze();
        var flip = new Matrix(-1, 0, 0, 1, -100, 0);
        var peek = new PetReplay.Layer(chip, new Rect(-100, 0, 100, 50), Clip: new Rect(-100, 0, 8, 12), Parent: flip);
        Check(peek.Bounds == new Rect(-8, 0, 8, 12), "replay crops a mirrored hiding pose on a negative-coordinate screen");
        replay.Record(100, [peek]);
        replay.Record(150, [peek]);
        replay.Mark(155);
        for (int i = 0; i < 4; i++) replay.Record(12100 + i * 50, [new(chip, new Rect(0, 0, 70, 50))]);
        GifBitmapDecoder ReadClip(long end, bool menu)
        {
            string clip = replay.Save(Path.GetTempPath(), end, menu).GetAwaiter().GetResult();
            try
            {
                using var file = File.OpenRead(clip);
                return new GifBitmapDecoder(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            }
            finally { File.Delete(clip); }
        }
        var saved = ReadClip(12300, true);
        Check(saved.Frames.Count == 2 && saved.Frames[0].PixelWidth == 48 && saved.Frames[0].PixelHeight == 56,
            "saving after twelve seconds in a menu preserves the pre-menu replay and cropped bounds");
        var image = new FormatConvertedBitmap(saved.Frames[0], PixelFormats.Bgra32, null, 0);
        var center = new byte[4];
        image.CopyPixels(new Int32Rect(24, 28, 1, 1), center, 4, 0);
        Check(center.SequenceEqual(color), "adaptive GIF palette preserves a costume color exactly");
        Check(ReadClip(12300, true).Frames.Count == 4, "a replay mark is consumed once");
        replay.Mark(12300);
        replay.Record(12350, [peek]);
        Check(ReadClip(12360, false).Frames.Count == 5, "chat replay includes action after the last menu opened");
        replay.Mark(12370);
        replay.Clear();
        bool rejected = false;
        try { ReadClip(12400, true); } catch (InvalidOperationException) { rejected = true; }
        Check(rejected, "clearing replay removes active and marked animation history");
    }
}
