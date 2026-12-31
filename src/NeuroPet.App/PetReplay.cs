using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using Image = System.Windows.Controls.Image;

namespace NeuroPet.App;

// Store references to frozen artwork. Never capture the screen or chat content.
internal sealed class PetReplay
{
    internal record Layer(ImageSource Source, Rect Box, bool Flip = false, double Angle = 0,
        Rect? Clip = null, double Opacity = 1, Matrix? Parent = null)
    {
        internal Rect Bounds
        {
            get
            {
                var box = Box;
                if (Angle != 0) box = new RotateTransform(Angle, Box.X + Box.Width / 2, Box.Y + Box.Height / 2).TransformBounds(box);
                if (Clip is { } clip) box.Intersect(clip);
                if (Parent is { } matrix && !box.IsEmpty) box.Transform(matrix);
                return box;
            }
        }
    }
    private record Sample(long Time, Layer[] Layers);
    private readonly Queue<Sample> _samples = new();
    private long _next;
    private Sample[]? _marked;
    private long _markedAt;

    internal void Mark(long now)
    {
        _markedAt = now;
        _marked = _samples.Where(s => s.Time >= now - 10000).ToArray();
    }

    internal void Clear()
    {
        _samples.Clear();
        _marked = null;
        _next = 0;
    }

    internal bool Due(long now) => now >= _next;
    internal void Record(long now, Layer[] layers)
    {
        if (now - _markedAt >= 60000) _marked = null;
        _next = now + 50;
        _samples.Enqueue(new(now, layers));
        while (_samples.Count > 200 || _samples.Peek().Time < now - 10000) _samples.Dequeue();
    }

    internal Task<string> Save(string folder, long? now = null, bool useMark = true)
    {
        long end = now ?? (_samples.Count > 0 ? _samples.Last().Time : 0);
        var samples = useMark && _marked != null && end - _markedAt is >= 0 and < 60000
            ? _marked : _samples.Where(s => s.Time >= end - 10000).ToArray();
        _marked = null;
        var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { result.SetResult(Encode(folder, samples)); }
            catch (Exception e) { result.SetException(e); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return result.Task;
    }

    private static string Encode(string folder, Sample[] samples)
    {
        var bounds = Rect.Empty;
        foreach (var sample in samples)
            foreach (var item in sample.Layers) if (item.Opacity > 0) bounds.Union(item.Bounds);
        if (bounds.IsEmpty || samples.Length < 2) throw new InvalidOperationException("Wait for the pets to move first.");
        bounds.Inflate(8, 8);
        double scale = Math.Min(2, Math.Min(660 / bounds.Width, 470 / bounds.Height));
        int width = (int)Math.Ceiling(bounds.Width * scale), height = (int)Math.Ceiling(bounds.Height * scale);
        var gif = new GifBitmapEncoder();
        var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        void Render(Sample sample)
        {
            var drawing = new DrawingVisual();
            using (var dc = drawing.RenderOpen())
            {
                dc.PushTransform(new ScaleTransform(scale, scale));
                dc.PushTransform(new TranslateTransform(-bounds.X, -bounds.Y));
                foreach (var item in sample.Layers)
                {
                    var r = item.Box;
                    double x = r.X + r.Width / 2, y = r.Y + r.Height / 2;
                    if (item.Opacity <= 0) continue;
                    if (item.Parent is { } parent) dc.PushTransform(new MatrixTransform(parent));
                    if (item.Clip is { } clip) dc.PushClip(new RectangleGeometry(clip));
                    if (item.Opacity < 1) dc.PushOpacity(item.Opacity);
                    if (item.Angle != 0) dc.PushTransform(new RotateTransform(item.Angle, x, y));
                    if (item.Flip) dc.PushTransform(new ScaleTransform(-1, 1, x, y));
                    dc.DrawImage(item.Source, r);
                    if (item.Flip) dc.Pop();
                    if (item.Angle != 0) dc.Pop();
                    if (item.Opacity < 1) dc.Pop();
                    if (item.Clip != null) dc.Pop();
                    if (item.Parent != null) dc.Pop();
                }
                dc.Pop(); dc.Pop();
            }
            target.Clear();
            target.Render(drawing);
        }
        // Sample across the clip, so outfits and guests appearing later share the same palette.
        var colors = new ReplayPalette();
        var rgba = new byte[width * height * 4];
        int count = Math.Min(20, samples.Length);
        for (int i = 0; i < count; i++)
        {
            Render(samples[i * (samples.Length - 1) / (count - 1)]);
            target.CopyPixels(rgba, width * 4, 0);
            colors.Add(rgba);
        }
        var palette = colors.Build();
        foreach (var sample in samples)
        {
            Render(sample);
            var converted = new FormatConvertedBitmap(target, PixelFormats.Indexed8, palette, 50);
            var pixels = new byte[width * height];
            converted.CopyPixels(pixels, width, 0);
            var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Indexed8, palette, pixels, width);
            gif.Frames.Add(BitmapFrame.Create(bitmap));
        }
        using var stream = new MemoryStream();
        gif.Save(stream);
        byte[] data = stream.ToArray();
        // WIC does not write application extensions. Insert the loop block after the global colour table.
        int first = 13 + ((data[10] & 128) == 0 ? 0 : 6 << (data[10] & 7));
        // WIC emits a transparency control block but ignores frame delay and disposal metadata.
        // Walk GIF records, skipping compressed sub-blocks without scanning through image bytes.
        int cursor = first, frame = 0;
        while (data[cursor] != 0x3b)
        {
            if (data[cursor] == 0x21)
            {
                if (data[cursor + 1] == 0xf9)
                {
                    long delay = frame + 1 < samples.Length ? samples[frame + 1].Time - samples[frame].Time : 50;
                    int ticks = (int)Math.Clamp((delay + 5) / 10, 2, 1000);
                    data[cursor + 3] = 9; // restore background, transparency
                    data[cursor + 4] = (byte)ticks;
                    data[cursor + 5] = (byte)(ticks >> 8);
                }
                cursor += 2;
            }
            else if (data[cursor] == 0x2c)
            {
                int packed = data[cursor + 9];
                cursor += 11 + ((packed & 128) == 0 ? 0 : 6 << (packed & 7));
                frame++;
            }
            else throw new InvalidDataException("Unexpected GIF block.");
            while (data[cursor] != 0) cursor += data[cursor] + 1;
            cursor++;
        }
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, $"Replay-{DateTime.Now:yyyyMMdd-HHmmss-fff}.gif");
        using var output = new FileStream(path, FileMode.CreateNew);
        output.Write(data.AsSpan(0, first));
        output.WriteByte(33);
        output.Write(new byte[] { 255, 11 });
        output.Write("NETSCAPE2.0"u8);
        output.Write(new byte[] { 3, 1, 0, 0, 0 });
        output.Write(data.AsSpan(first));
        return path;
    }
}

public partial class MainWindow
{
    private readonly PetReplay _replay = new();
    private bool _exporting;
    private bool RecordingReplay => _settings.ReplayEnabled && !_gameMode && !_locked && !_originalRunning && !_settings.PerformanceMode;
    private void MarkReplay()
    {
        if (RecordingReplay) _replay.Mark(Environment.TickCount64);
    }
    private void TrackReplay()
    {
        long now = Environment.TickCount64;
        if (!_isPrimary || !RecordingReplay || !_replay.Due(now)) return;
        var layers = new List<PetReplay.Layer>();
        foreach (var pet in Pets)
        {
            if (!pet.IsVisible || !pet.Sprite.IsVisible || pet.Sprite.Opacity <= 0) continue;
            double x = pet.Left + Canvas.GetLeft(pet.Sprite);
            double y = pet.Top + Canvas.GetTop(pet.Sprite) + (pet.Bubble.IsVisible ? pet.CaptionHeight : 0);
            if (!double.IsFinite(x + y)) continue;
            Matrix? transform = null;
            if (pet.Sprite.RenderTransform is { } spriteTransform && !spriteTransform.Value.IsIdentity)
            {
                double cx = x + pet.Sprite.Width / 2, cy = y + pet.Sprite.Height / 2;
                var matrix = Matrix.Identity;
                matrix.Translate(-cx, -cy);
                matrix.Append(spriteTransform.Value);
                matrix.Translate(cx, cy);
                transform = matrix;
            }
            Rect? crop = null;
            if (pet.Sprite.Clip is RectangleGeometry geometry)
            {
                var visible = geometry.Rect;
                visible.Offset(x, y);
                crop = visible;
            }
            foreach (Image image in pet.Sprite.Children.OfType<Image>())
            {
                if (!image.IsVisible || image.Source is not { IsFrozen: true } source || !(image.Width > 0 && image.Height > 0)) continue;
                double dx = Canvas.GetLeft(image), dy = Canvas.GetTop(image);
                if (double.IsNaN(dx)) dx = 0;
                if (double.IsNaN(dy)) dy = 0;
                var box = new Rect(x + dx, y + dy, image.Width, image.Height);
                double angle = (image.RenderTransform as RotateTransform)?.Angle ?? 0;
                layers.Add(new(source, box, Angle: angle, Clip: crop, Opacity: pet.Sprite.Opacity * image.Opacity, Parent: transform));
            }
        }
        foreach (var cookie in System.Windows.Application.Current.Windows.OfType<CookieWindow>())
            if (cookie.IsVisible && cookie.Picture is { } picture) layers.Add(picture);
        foreach (var pile in Piles)
            if (pile.IsVisible) layers.AddRange(pile.Pictures());
        _replay.Record(now, layers.ToArray());
    }

    private string? ReplayWarning() => _exporting ? "A replay is already being saved." :
        !_settings.ReplayEnabled ? "Enable GIF replay in Settings first." :
        !RecordingReplay ? "Replay is paused during game mode, performance mode or screen lock." : null;

    private string ExportReplayCommand()
    {
        if (ReplayWarning() is { } warning) return warning;
        ExportReplay(false);
        return "Saving the last ten seconds.";
    }

    private async void ExportReplay(bool useMark = true)
    {
        if (ReplayWarning() is { } warning) { ShowBubble(warning); return; }
        _exporting = true;
        try
        {
            ShowBubble("Saving replay…");
            string path = await _replay.Save(Photos, Environment.TickCount64, useMark);
            Journal.Count("Replays");
            SaveMemory();
            if (IsVisible) ShowBubble($"Saved to photos\\{Path.GetFileName(path)}");
        }
        catch (Exception e) { if (IsVisible) ShowBubble(e.Message); }
        finally { _exporting = false; }
    }
}
