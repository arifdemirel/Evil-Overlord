using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NeuroPet.Core.Image;

namespace NeuroPet.App;

// The original lights rotate only the head. Draw all three layers into the
// same 190 x 200 surface so a WPF transform cannot resample their edges again.
internal sealed class StageFixture
{
    internal const int Width = 190, Height = 200;
    private const int W = 202, H = 348;
    private readonly bool _evil;
    private readonly Lazy<int[][]> _layers;

    internal StageFixture(string pack, bool evil)
    {
        _evil = evil;
        _layers = new(() => new[] { "back", "head", "front" }.Select(part =>
        {
            var path = Path.Combine(pack, "ui", $"lamp_{(evil ? "e" : "n")}_{part}.png");
            var pixels = new int[W*H];
            try
            {
                var source = ImagePair.Shared(path, null).Get(false).Source;
                if (source.PixelWidth != W || source.PixelHeight != H) return pixels;
                new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, W*4, 0);
                for (int i = 0; i < pixels.Length; i++) pixels[i] = SpriteRaster.Premultiply(pixels[i]);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or NotSupportedException)
            {
                // A missing optional layer must not prevent either beam from appearing.
                Array.Clear(pixels);
            }
            return pixels;
        }).ToArray());
    }

    private static int Over(int top, int bottom)
    {
        if (top == 0) return bottom;
        int inverse = 255 - (top >>> 24);
        if (inverse == 0 || bottom == 0) return top;
        int Channel(int c) => ((c & 255) * inverse + 127) / 255;
        return top + (Channel(bottom >> 24) << 24 | Channel(bottom >> 16) << 16 |
            Channel(bottom >> 8) << 8 | Channel(bottom));
    }

    internal BitmapSource Render(StageBeam beam, double kick)
    {
        var parts = _layers.Value;
        var pixels = new int[Width*Height];
        const double px = StageBeam.PivotX, py = StageBeam.PivotY;
        double sx = beam.Side * .5 * (1 - .05*kick), sy = .5 * (1 + .07*kick);
        var (sin, cos) = Math.SinCos(beam.Turn);
        var glass = beam.Glass;
        float gx = (float)(95 + (glass.X - beam.Lamp) * (1 - .05*kick));
        float gy = (float)(glass.Y * (1 + .07*kick)), radius = (float)(20 + 14*kick);
        var hue = StageBeam.Tint(_evil, 0);
        for (int y = 0; y < Height; y++)
        for (int x = 0; x < Width; x++)
        {
            double u = (x+.5-95)/sx, v = (y+.5)/sy - py;
            double bx = px + u, by = py + v;
            double hx = px + u*cos + v*sin, hy = py + v*cos - u*sin;
            bool inside = bx >= 0 && bx < W && by >= 0 && by < H;
            int c = inside ? SpriteRaster.Sample(parts[0], W, H, bx, by) : 0;
            if (hx >= 0 && hx < W && hy >= 0 && hy < H)
                c = Over(SpriteRaster.Sample(parts[1], W, H, hx, hy), c);
            if (kick > 0 && Math.Abs(x-gx) < radius && Math.Abs(y-gy) < radius)
            {
                float dx = x - gx, dy = y - gy;
                float distance = (dx*dx + dy*dy) / (radius*radius);
                if (distance < 1 && (dx+.5)*(dx+.5) + (dy+.5)*(dy+.5) < radius*radius)
                {
                    // AWT quantizes the two radial intervals (0..45%, 45..100%)
                    // to 255 and 311 entries and interpolates a 2048-step root.
                    float phase = distance * 2048;
                    int i = (int)phase;
                    float from = MathF.Sqrt(i/2048f), to = MathF.Sqrt((i+1)/2048f);
                    int n = (int)((from + (to-from)*(phase-i))*566);
                    int Blend(int a, int b, int d) => (int)(.5 + (n < 255
                        ? a + n*(b-a)*(1f/255) : b + (n-255)*(d-b)*(1f/311)));
                    int alpha = Blend((int)(235*kick), (int)(150*kick), 0);
                    int Tint(int channel) => Blend(255, (channel+255)/2, channel);
                    c = Over(SpriteRaster.Premultiply(alpha << 24 | 255 << 16 | Tint(hue.G) << 8 | Tint(hue.B)), c);
                }
            }
            pixels[y*Width+x] = inside ? Over(SpriteRaster.Sample(parts[2], W, H, bx, by), c) : c;
        }
        var frame = BitmapSource.Create(Width,Height,96,96,PixelFormats.Pbgra32,null,pixels,Width*4);
        frame.Freeze();
        return frame;
    }
}

internal readonly record struct StagePicture(StageBeam Beam, StageFixture? Fixture = null, double Kick = 0)
{
    internal BitmapSource Raster() => Fixture?.Render(Beam, Kick) ?? Beam.Raster();
}
