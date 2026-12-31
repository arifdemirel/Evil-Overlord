using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NeuroPet.Core;

public static class PetPhoto
{
    public static string Save(string root, string destination, IReadOnlyList<(string Character, char Pose)> group,
        Wardrobe? wardrobe = null, IReadOnlyList<string>? accessories = null) =>
        SavePng(destination, Render(root, group, wardrobe, accessories));

    public static BitmapSource Render(string root, IReadOnlyList<(string Character, char Pose)> group,
        Wardrobe? wardrobe = null, IReadOnlyList<string>? accessories = null)
    {
        if (group.Count == 0) throw new ArgumentException("No pets in photo.");
        int columns = Math.Min(6, group.Count);
        int rows = (group.Count + columns - 1) / columns;
        int side = Math.Min(640, 8192 / rows);
        if (side < 32) throw new ArgumentException("Too many pets in photo.");
        int extra = wardrobe != null && accessories?.Any(item => item != "none") == true ? side / 3 : 0;
        int width = columns * side + 56, height = rows * (side + extra) + 56;
        var visual = new DrawingVisual();
        using (var draw = visual.RenderOpen())
        {
            for (int i = 0; i < group.Count; i++)
            {
                var (character, pose) = group[i];
                string path = Path.Combine(root, "ui", "photo", $"{character}_{pose}.png");
                if (!File.Exists(path))
                {
                    var dir = Path.Combine(root, "img", character);
                    path = Path.Combine(dir, "shime1.png");
                    if (!File.Exists(path)) path = Directory.EnumerateFiles(dir, "*.png").First();
                }
                var image = new Image.ImagePair(path, null).Get(false);
                double scale = (double)side / Math.Max(image.Width, image.Height);
                double x = 28 + i % columns * side + (side - image.Width * scale) / 2;
                double y = 28 + (i / columns + 1) * (side + extra) - image.Height * scale;
                draw.DrawImage(image.Source, new Rect(x, y, image.Width * scale, image.Height * scale));
                if (accessories != null && i < accessories.Count &&
                    wardrobe?.Overlay(character, $"photo_{pose}06", accessories[i]) is { } overlay)
                {
                    var rect = overlay.Drawing.Bounds;
                    // Photo poses are four times the sprite resolution. Their canvas sizes differ by character.
                    rect.Scale(4 * scale, 4 * scale);
                    rect.Offset(x, y);
                    draw.DrawImage(overlay, rect);
                }
            }
        }
        var pixels = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        pixels.Render(visual);
        var cropped = Crop(pixels);
        cropped.Freeze();
        return cropped;
    }

    public record Model(string Character, char Pose, double X, bool Mirror, string Outfit);

    public static BitmapSource Compose(string root, IReadOnlyList<Model> cast)
    {
        if (cast.Count == 0) throw new ArgumentException("No pets in photo.");
        double first = cast.Min(p => p.X), span = cast.Max(p => p.X) - first;
        var clothes = new Wardrobe(root);
        // Very large groups get additional rows so every pet still fits.
        if (cast.Count > 12 || span > 1500)
            return Render(root, cast.Select(p => (p.Character, p.Pose)).ToArray(), clothes, cast.Select(p => p.Outfit).ToArray());
        var visual = new DrawingVisual();
        int width = (int)Math.Ceiling(span * 4) + 1400;
        const int height = 1120;
        using (var draw = visual.RenderOpen())
        {
            foreach (var model in cast.OrderBy(p => p.Character == "Tuteling"))
            {
                string who = model.Character;
                string path = Path.Combine(root, "ui", "photo", $"{who}_{model.Pose}.png");
                bool big = File.Exists(path);
                if (!big)
                {
                    var dir = Path.Combine(root, "img", who);
                    path = Path.Combine(dir, "shime1.png");
                    if (!File.Exists(path)) path = Directory.EnumerateFiles(dir, "*.png").First();
                }
                var picture = new Image.ImagePair(path, null).Get(false);
                double k = big ? 1 : 4;
                double center = 700 + (model.X - first) * 4;
                double x = center - picture.Width * k / 2, y = height - 48 - picture.Height * k;
                if (model.Mirror) draw.PushTransform(new ScaleTransform(-1, 1, center, 0));
                draw.DrawImage(picture.Source, new Rect(x, y, picture.Width * k, picture.Height * k));
                string placement = big ? $"photo_{model.Pose}06" : Path.GetFileNameWithoutExtension(path);
                if (clothes.Overlay(who, placement, model.Outfit) is { } overlay)
                {
                    var bounds = overlay.Drawing.Bounds;
                    bounds.Scale(4, 4);
                    bounds.Offset(x, y);
                    draw.DrawImage(overlay, bounds);
                }
                if (model.Mirror) draw.Pop();
            }
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var cropped = Crop(bitmap);
        cropped.Freeze();
        return cropped;
    }

    public static string SavePng(string destination, BitmapSource image) => SavePng(destination, image, "Pets");

    internal static string SavePng(string destination, BitmapSource image, string label)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        Directory.CreateDirectory(destination);
        string filename = Path.Combine(destination, $"{label}-{DateTime.Now:yyyyMMdd-HHmmss-fffffff}.png");
        using var stream = new FileStream(filename, FileMode.CreateNew, FileAccess.Write);
        encoder.Save(stream);
        return filename;
    }

    internal static BitmapSource Crop(BitmapSource image)
    {
        const int margin = 28;
        int width = image.PixelWidth, height = image.PixelHeight;
        int left = width, right = 0, top = height, bottom = 0;
        var row = new byte[width * 4];
        for (int y = 0; y < height; y++)
        {
            image.CopyPixels(new Int32Rect(0, y, width, 1), row, row.Length, 0);
            for (int x = 0; x < width; x++)
            {
                if (row[x * 4 + 3] <= 8) continue;
                left = Math.Min(left, x);
                right = Math.Max(right, x);
                top = Math.Min(top, y);
                bottom = y;
            }
        }
        if (left > right) return image;
        left = Math.Max(0, left - margin);
        top = Math.Max(0, top - margin);
        return new CroppedBitmap(image, new Int32Rect(left, top,
            Math.Min(width, right + margin + 1) - left, Math.Min(height, bottom + margin + 1) - top));
    }
}
