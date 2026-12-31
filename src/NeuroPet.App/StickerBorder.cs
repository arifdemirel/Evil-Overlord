using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NeuroPet.App;

// Work at the source pose resolution once, never at the background's resolution.
// A chamfer distance field gives the sticker a continuous rim and soft shadow.
internal static class StickerBorder
{
    public static BitmapSource Apply(BitmapSource source)
    {
        int w = source.PixelWidth, h = source.PixelHeight;
        double radius = Math.Max(2, h * .022);
        int pad = (int)Math.Ceiling(3 * radius);
        int width = w + 2 * pad, height = h + 2 * pad;
        var output = new byte[width * height * 4];
        var bitmap = source.Format == PixelFormats.Pbgra32 ? source :
            new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
        bitmap.CopyPixels(output, width * 4, (pad * width + pad) * 4);
        var distance = new float[width * height];
        Array.Fill(distance, float.PositiveInfinity);
        for (int y = 1; y < height - 1; y++)
        for (int i = y * width + 1; i < (y + 1) * width - 1; i++)
        {
            if (output[i * 4 + 3] >= 100) distance[i] = 0;
            else distance[i] = Math.Min(Math.Min(distance[i - 1], distance[i - width]) + 1,
                Math.Min(distance[i - width - 1], distance[i - width + 1]) + 1.414214f);
        }
        for (int y = height - 2; y > 0; y--)
        for (int i = (y + 1) * width - 2; i > y * width; i--)
            distance[i] = Math.Min(distance[i], Math.Min(Math.Min(distance[i + 1], distance[i + width]) + 1,
                Math.Min(distance[i + width - 1], distance[i + width + 1]) + 1.414214f));

        int shift = width * (int)Math.Round(radius * .58);
        for (int i = 0; i < distance.Length; i++)
        {
            int pixel = i * 4, remaining = 255 - output[pixel + 3];
            if (remaining == 0) continue;
            double rim = Math.Clamp(radius + .5 - distance[i], 0, 1);
            double shade = i < shift ? 0 : Math.Clamp(1.75 - distance[i - shift] / (radius * 1.5), 0, 1) * .36;
            int white = (int)Math.Round(remaining * rim);
            int shadow = (int)Math.Round((remaining - white) * shade);
            output[pixel] += (byte)(white + shadow * 64 / 255);
            output[pixel + 1] += (byte)(white + shadow * 22 / 255);
            output[pixel + 2] += (byte)(white + shadow * 43 / 255);
            output[pixel + 3] += (byte)(white + shadow);
        }
        var result = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, output, width * 4);
        result.Freeze();
        return result;
    }
}
