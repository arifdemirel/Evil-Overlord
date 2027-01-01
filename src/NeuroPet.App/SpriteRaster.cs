using System.Windows.Media;
using System.Windows.Media.Imaging;
using NeuroPet.Core.Image;

namespace NeuroPet.App;

// Java's ImagePairLoader prepares RGB for the Windows layered window before
// filtering. Its ARGB_PRE intermediate rounds translucent channels a second time.
internal static class SpriteRaster
{
    internal enum Filter { Nearest, Smooth, Hqx }

    private static int ToWindowPixel(int argb)
    {
        int a = argb >>> 24;
        if (a == 255) return argb;
        if (a == 0) return 0;
        // WindowsNativeImage forwards getRGB directly to the layered window.
        // Bicubic highlights can be brighter than alpha after this conversion.
        int Channel(int c) => ((c & 255) * 255 + a / 2) / a;
        return a << 24 | Channel(argb >> 16) << 16 | Channel(argb >> 8) << 8 | Channel(argb);
    }

    internal static int Premultiply(int argb)
    {
        int a = argb >>> 24;
        if (a == 255) return argb;
        if (a == 0) return 0;
        int Channel(int c) => ((c & 255) * a + 127) / 255;
        return a << 24 | Channel(argb >> 16) << 16 | Channel(argb >> 8) << 8 | Channel(argb);
    }

    internal static BitmapSource Render(BitmapSource source, Filter filter, double scale)
    {
        int width = source.PixelWidth, height = source.PixelHeight;
        int w = (int)Math.Floor(width * scale + .5), h = (int)Math.Floor(height * scale + .5);
        var pixels = new int[checked(width * height)];
        new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, width * 4, 0);
        for (int i = 0; i < pixels.Length; i++) pixels[i] = Premultiply(pixels[i]);
        // The pinned Java app never calls RgbYuv.hqxInit. Its zero-filled
        // colour lookup leaves only the alpha comparison active for HQX.
        if (filter == Filter.Hqx) pixels = Hq2x.Scale(pixels, width, height, colorEdges: false);
        for (int i = 0; i < pixels.Length; i++) pixels[i] = Premultiply(pixels[i]);
        if (filter == Filter.Smooth)
            pixels = Bicubic(pixels, width, height, w, h);
        else if (filter == Filter.Nearest && (w != width || h != height))
        {
            var resized = new int[checked(w * h)];
            for (int y = 0; y < h; y++)
            {
                int row = ((2*y + 1) * height - 1) / (2*h) * width;
                for (int x = 0; x < w; x++)
                    resized[y*w + x] = pixels[row + ((2*x + 1) * width - 1) / (2*w)];
            }
            pixels = resized;
        }
        for (int i = 0; i < pixels.Length; i++) pixels[i] = ToWindowPixel(pixels[i]);
        var result = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, pixels, w*4);
        result.Freeze();
        return result;
    }

    private readonly record struct Tap(int Offset, int A, int B, int C, int D)
    {
        internal int this[int i] => i switch { 0 => A, 1 => B, 2 => C, _ => D };
    }

    private static Tap Weights(long pos)
    {
        int left = (int)(pos >> 32);
        double t = ((pos >> 24) & 255) / 256d;
        int a = (int)(-128 * t * (1-t) * (1-t));
        int b = (int)(256 * (1 - 2.5*t*t + 1.5*t*t*t));
        int c = (int)(256 * (.5*t + 2*t*t - 1.5*t*t*t));
        int d = (int)(-128 * (1-t) * t*t);
        if (t > .5) a = 256-b-c-d;
        else d = 256-a-b-c;
        return new(left-1, a,b,c,d);
    }

    internal static int Sample(int[] pixels, int width, int height, double x, double y) =>
        Sample(pixels, width, height, Weights((long)((x - .5) * 4294967296d)), Weights((long)((y - .5) * 4294967296d)));

    private static int Sample(int[] pixels, int width, int height, Tap tx, Tap ty)
    {
        int a = 32768, r = 32768, g = 32768, b = 32768;
        for (int j = 0; j < 4; j++)
        {
            int row = Math.Clamp(ty.Offset+j, 0, height-1) * width;
            for (int i = 0; i < 4; i++)
            {
                int p = pixels[row + Math.Clamp(tx.Offset+i, 0, width-1)];
                int weight = ty[j] * tx[i];
                a += weight * (p >>> 24);
                r += weight * (p >> 16 & 255);
                g += weight * (p >> 8 & 255);
                b += weight * (p & 255);
            }
        }
        a = Math.Clamp(a >> 16, 0, 255);
        return a << 24 | Math.Clamp(r >> 16, 0, a) << 16 |
            Math.Clamp(g >> 16, 0, a) << 8 | Math.Clamp(b >> 16, 0, a);
    }

    private static int[] Bicubic(int[] pixels, int width, int height, int w, int h)
    {
        static Tap[] Taps(int input, int output)
        {
            // AWT steps in 32.32 coordinates and selects one of 256 cubic
            // phases. Assign the rounding remainder to the farthest tap.
            var taps = new Tap[output];
            long step = ((long)input << 32) / output;
            for (int i = 0; i < output; i++)
            {
                long pos = (step >> 1) + i * step - (1L << 31);
                taps[i] = Weights(pos);
            }
            return taps;
        }
        var xs = Taps(width, w);
        var ys = Taps(height, h);
        var result = new int[checked(w*h)];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            result[y*w+x] = Sample(pixels, width, height, xs[x], ys[y]);
        }
        return result;
    }
}
