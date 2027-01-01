using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;

namespace NeuroPet.App;

// Lights.java at 72de5b6. Each of the 15 swing positions has a fixed beam.
// A kick stretches the lamp artwork without rebuilding the shaft or floor glow.
internal readonly record struct StageBeam(int Floor, int Lamp, int Target, int Side, bool Bare, Color Hue)
{
    internal const int BelowFloor = 8;
    internal const double PivotX = 537 * .2257, PivotY = 881 * .2257;
    private const double GlassX = 397 * .2257, GlassY = 1169 * .2257;
    internal int Top => Bare ? -142 : 0;
    internal double Turn => Math.Clamp(Math.Atan2(Floor - Top - PivotY / 2, Side * (Target - Lamp)) -
        Math.Atan2(GlassY - PivotY, GlassX - PivotX), -.75, .75);
    internal Point Glass
    {
        get
        {
            double dx = GlassX - PivotX, dy = GlassY - PivotY;
            var (sin, cos) = Math.SinCos(Turn);
            return new Point(Lamp + (dx*cos - dy*sin) / 2 * Side, Top + (PivotY + dx*sin + dy*cos) / 2);
        }
    }

    internal static Color Tint(bool evil, int index) =>
        evil ? (index == 0 ? Color.FromRgb(255, 38, 48) : Color.FromRgb(206, 16, 52))
             : (index == 0 ? Color.FromRgb(255, 92, 158) : Color.FromRgb(255, 158, 214));

    internal static StageBeam Place(int width, int height, int center, int index, double travel, bool bare, bool evil)
    {
        int distance = Math.Min(330, (int)(height * .42));
        int x = Math.Clamp(center + (index == 0 ? -distance : distance), 95, width - 95);
        int side = x >= center ? 1 : -1;
        return new(height, x, center + side * (int)travel, side, bare, Tint(evil, index));
    }

    internal Rect Bounds
    {
        get
        {
            var g = Glass;
            double x = Math.Floor(Math.Min(g.X - 24, Target - 112));
            double y = Math.Floor(g.Y - 22);
            return new Rect(x,y,Math.Ceiling(Math.Max(g.X + 24, Target + 112)) - x,Floor + BelowFloor - y);
        }
    }

    internal BitmapSource Raster()
    {
        var g = Glass;
        var box = Bounds;
        int w = (int)box.Width, h = (int)box.Height;
        var pixels = new int[checked(w*h)];
        double aim = Floor - 6, length = double.Hypot(Target - g.X, aim - g.Y);
        double ux = (Target - g.X) / length, uy = (aim - g.Y) / length;
        // Same fixed-seed dither sequence as java.util.Random(5).
        ulong state = 5 ^ 0x5deece66dUL;
        ulong Next(int bits)
        {
            state = unchecked(state * 0x5deece66dUL + 11) & 0xffffffffffffUL;
            return state >> (48 - bits);
        }
        static int Shade(int channel, int white, int alpha) => (channel*255+(255-channel)*white)*alpha/65025;
        for (int j=0; j<h; j++)
        {
            double y = j + box.Y + .5 - g.Y;
            double down = Math.Clamp((aim+7-j-box.Y)/14,0,1);
            for (int i=0; i<w; i++)
            {
                double x = i + box.X + .5 - g.X;
                double d = Math.Abs(x*uy-y*ux);
                if (d > 86*1.4 && j < h-40) continue;
                double s = x*ux+y*uy, alpha=0, white=0;
                if (s > 0)
                {
                    double q = d / (11+72*Math.Min(1.1,s/length));
                    if (q < 1.25)
                    {
                        double e = q < .72 ? 1 : Math.Max(0,1-(q-.72)/.53);
                        e = e*e*(3-2*e);
                        alpha = .40*e*(1-.42*Math.Min(1,s/length))*down*Math.Min(1,s/10);
                        white = .32*Math.Max(0,1-q*1.6)*(1-s/length);
                    }
                }
                if (j + box.Y > Floor-26)
                {
                    double u = (i+box.X+.5-Target)/86, v = (j+box.Y+.5-(Floor-5))/13;
                    double pool = Math.Sqrt(u*u+v*v);
                    if (pool < 1.12)
                    {
                        double e = Math.Clamp((1.12-pool)/.5,0,1);
                        alpha += (1-alpha)*.34*e*e*(3-2*e);
                    }
                }
                double glow = Math.Sqrt(x*x+y*y)/21;
                if (glow < 1)
                {
                    double e = (1-glow)*(1-glow);
                    alpha += (1-alpha)*.8*e;
                    white = Math.Max(white,.7*e);
                }
                if (alpha <= .002) continue;
                double noise = ((Next(26)<<27)+Next(27))/9007199254740992d;
                int a = (int)Math.Min(255,alpha*255+noise), b = (int)(Math.Clamp(white,0,1)*255);
                pixels[j*w+i] = a<<24 | Shade(Hue.R,b,a)<<16 | Shade(Hue.G,b,a)<<8 | Shade(Hue.B,b,a);
            }
        }
        var image = BitmapSource.Create(w,h,96,96,PixelFormats.Pbgra32,null,pixels,w*4);
        image.Freeze();
        return image;
    }
}

// All lookups run on the dispatcher. Build at most two frozen images at once,
// and share a single memory budget across all performers.
internal static class BeamCache
{
    private const int Limit = 32 * 1024 * 1024;
    private static readonly Dictionary<StagePicture,Task<BitmapSource>> Images = new();
    private static readonly Queue<(StagePicture Key, int Size)> Order = new();
    private static readonly SemaphoreSlim Workers = new(2);
    private static int _working, _bytes, _users;
    internal static int Bytes => _bytes;
    internal static void Attach() => _users++;
    internal static void Detach()
    {
        if (--_users != 0) return;
        Images.Clear();
        Order.Clear();
        _bytes = 0;
    }

    internal static BitmapSource? Get(StagePicture key)
    {
        if (Images.TryGetValue(key, out var task)) return task.IsCompletedSuccessfully ? task.Result : null;
        if (Volatile.Read(ref _working) >= 6) return null;
        var box = key.Fixture == null ? key.Beam.Bounds : new Rect(0, 0, StageFixture.Width, StageFixture.Height);
        if (box.Width*box.Height > Limit/8) return null;
        int bytes = (int)(box.Width*box.Height)*4;
        while (_bytes+bytes > Limit || Order.Count >= 96)
        {
            var old = Order.Dequeue();
            Images.Remove(old.Key);
            _bytes -= old.Size;
        }
        Order.Enqueue((key,bytes));
        _bytes += bytes;
        Interlocked.Increment(ref _working);
        Images[key] = Task.Run(async () =>
        {
            await Workers.WaitAsync().ConfigureAwait(false);
            try { return key.Raster(); }
            finally { Workers.Release(); Interlocked.Decrement(ref _working); }
        });
        return null;
    }
}
