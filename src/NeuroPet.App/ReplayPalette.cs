using System.Windows.Media.Imaging;
using Color = System.Windows.Media.Color;

namespace NeuroPet.App;

// A 5-bit histogram bounds the working set independently of clip length.
// Run on the encoder thread only. Reserve one GIF index for transparency.
internal sealed class ReplayPalette
{
    private readonly int[] _counts = new int[32768];
    private readonly long[] _r = new long[32768], _g = new long[32768], _b = new long[32768];

    public void Add(ReadOnlySpan<byte> bgra)
    {
        for (int i = 0; i < bgra.Length; i += 4)
        {
            int alpha = bgra[i + 3];
            if (alpha < 128) continue;
            int r = bgra[i + 2] * 255 / alpha, g = bgra[i + 1] * 255 / alpha, b = bgra[i] * 255 / alpha;
            int key = (r >> 3) << 10 | (g >> 3) << 5 | (b >> 3);
            _counts[key]++;
            _r[key] += r;
            _g[key] += g;
            _b[key] += b;
        }
    }

    private static int Component(int key, int shift) => (key >> shift) & 31;

    public BitmapPalette Build()
    {
        var colors = new List<Color>(256) { Color.FromArgb(0, 0, 0, 0) };
        var pending = new PriorityQueue<(int[] Keys, int Axis, int Count), double>();
        void Queue(int[] keys)
        {
            int count = keys.Sum(i => _counts[i]);
            int axis = 0, range = 0;
            foreach (int shift in new[] { 5, 10, 0 })
            {
                int span = keys.Max(i => Component(i, shift)) - keys.Min(i => Component(i, shift));
                if (span > range) { range = span; axis = shift; }
            }
            pending.Enqueue((keys, axis, count), -range * Math.Sqrt(count));
        }

        var used = Enumerable.Range(0, _counts.Length).Where(i => _counts[i] > 0).ToArray();
        if (used.Length > 0) Queue(used);
        while (pending.Count < 255 && pending.TryPeek(out var group, out _) && group.Keys.Length > 1)
        {
            pending.Dequeue();
            int[] keys = group.Keys;
            Array.Sort(keys, (a, b) => Component(a, group.Axis).CompareTo(Component(b, group.Axis)));
            int split = 0, sum = 0;
            while (split < keys.Length - 1 && sum * 2 < group.Count) sum += _counts[keys[split++]];
            Queue(keys[..split]);
            Queue(keys[split..]);
        }
        while (pending.TryDequeue(out var group, out _))
        {
            byte Mean(long[] sums) => (byte)((group.Keys.Sum(i => sums[i]) + group.Count / 2) / group.Count);
            colors.Add(Color.FromRgb(Mean(_r), Mean(_g), Mean(_b)));
        }
        while (colors.Count < 256) colors.Add(Color.FromRgb(0, 0, 0));
        return new BitmapPalette(colors);
    }
}
