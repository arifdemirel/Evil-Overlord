using System.Windows.Media;
using System.Windows.Media.Imaging;
using NeuroPet.App;
using NeuroPet.Core.Image;

static partial class Program
{
    private static void TestHq2x()
    {
        int black = unchecked((int)0xff000000);
        int[] palette = [255, 0xff0000, 0xffff00, 0x00ff00, 0, 0x00ffff, 0xff00ff, 0xffffff, 255];
        uint signature = 2166136261;
        for (int pass = 0; pass < 2; pass++)
        for (int mask = 0; mask < 256; mask++)
        {
            var pixels = new int[9];
            for (int i = 0; i < 9; i++)
                pixels[i] = i == 4 || (mask & (1 << (i < 4 ? i : i-1))) == 0 ? black :
                    pass == 0 ? -1 : black | palette[i];
            var result = Hq2x.Scale(pixels, 3, 3);
            foreach (int index in new[] { 14, 15, 20, 21 })
                signature = unchecked((signature ^ (uint)result[index]) * 16777619);
        }
        // Reference calculated directly from all cases of Hqx_2x.java at 72de5b6,
        // using both identical and distinct colors around a black center.
        Check(signature == 646240685u, $"HQX matches both sets of 256 reference neighborhoods ({signature})");
        Check(Hq2x.Scale([0x12345678], 1, 1).All(p => p == 0x12345678), "HQX clamps sprite borders without changing flat transparency");
        var input = BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null, new[] { black, -1 }, 8);
        input.Freeze();
        var output = SpriteFilter.Resolve(input, true, 2, false, out var pending);
        Check(output == input && pending != null && pending.Wait(3000),
            "a cold filter exposes completion while displaying the source");
        output = SpriteFilter.Resolve(input, true, 2, false, out pending);
        Check(output != input && pending == null
            && output.IsFrozen && output.PixelHeight == 2 && output.PixelWidth == 4,
            "HQX serves original pixels immediately and caches a frozen worker result");
        Check(SpinWait.SpinUntil(() => SpriteFilter.Resolve(input, false, 2) != input, 3000) &&
            SpriteFilter.Resolve(input, false, 2).PixelWidth == 2 &&
            SpriteFilter.Resolve(input, true, 2) == output,
            "integer sharp zoom reuses source dimensions and keeps the HQX cache independent");
        Check(SpinWait.SpinUntil(() => SpriteFilter.Resolve(input, true, 1.5).PixelWidth == 3, 3000) &&
            SpriteFilter.Resolve(input, true, 1.5).PixelHeight == 2,
            "fractional HQX falls back to sharp scaling with half pixels rounded up");
        var path = System.IO.Path.Combine(AppContext.BaseDirectory, "assets", "NeuroPet", "img", "Eviling", "dance_a00.png");
        var pair = new ImagePair(path, null);
        var first = pair.ReadyFrame(false, out var decoding);
        Check(first != null || decoding != null && decoding.Wait(3000),
            "a cold sprite completes without UI polling");
        Check(pair.ReadyFrame(true, out var again) is { Source.IsFrozen: true } right && again == null &&
            ReferenceEquals(right, pair.ReadyFrame(false)), "both directions share the finished frozen sprite");
        var missing = new ImagePair(path + ".missing", null);
        _ = missing.ReadyFrame(false, out var failed);
        Check((failed == null || failed.Wait(3000)) && missing.ReadyFrame(false, out var retry) == null && retry == null,
            "a failed decode ends its refresh request without rescheduling");
    }
}
