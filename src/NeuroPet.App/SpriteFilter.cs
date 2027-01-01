using System.Windows.Media.Imaging;
using Filter = NeuroPet.App.SpriteRaster.Filter;

namespace NeuroPet.App;

// Accessed only by the WPF dispatcher. Return the original frame until the
// worker has frozen its filtered copy. Bound cache size and outstanding work.
internal static class SpriteFilter
{
    private const int Limit = 32 * 1024 * 1024;
    private readonly record struct Key(BitmapSource Source, Filter Filter, double Scale);
    private static readonly Dictionary<Key, Task<BitmapSource>> Frames = new();
    private static readonly Queue<(Key Key, int Bytes)> Order = new();
    private static int _bytes, _working;

    internal static BitmapSource Resolve(BitmapSource source, bool hqx, double scale, bool smooth = false)
        => Resolve(source, hqx, scale, smooth, out _);

    internal static BitmapSource Resolve(BitmapSource source, bool hqx, double scale, bool smooth, out Task? pending)
    {
        pending = null;
        if (!source.IsFrozen || !double.IsFinite(scale) || scale <= 0 || scale > 8) return source;
        var filter = hqx && scale == 2 ? Filter.Hqx : smooth && scale != 1 ? Filter.Smooth : Filter.Nearest;
        // Integer nearest-neighbour zoom can reuse the original-size raster.
        if (filter == Filter.Nearest && scale == Math.Truncate(scale)) scale = 1;
        var key = new Key(source, filter, scale);
        if (Frames.TryGetValue(key, out var job))
        {
            if (job.IsCompletedSuccessfully) return job.Result;
            pending = job;
            return source;
        }
        long w = (long)Math.Floor(source.PixelWidth * scale + .5), h = (long)Math.Floor(source.PixelHeight * scale + .5);
        if (w < 1 || h < 1 || w > Limit / 4 || h > Limit / 4) return source;
        long bytes = ((long)source.PixelWidth * source.PixelHeight + w*h) * 4;
        if (bytes > Limit / 2 || Volatile.Read(ref _working) >= 2) return source;
        while (Order.Count > 0 && (_bytes + bytes > Limit || Order.Count >= 128))
        {
            var old = Order.Dequeue();
            Frames.Remove(old.Key);
            _bytes -= old.Bytes;
        }
        _bytes += (int)bytes;
        Order.Enqueue((key, (int)bytes));
        Interlocked.Increment(ref _working);
        pending = Frames[key] = Task.Run(() =>
        {
            try { return SpriteRaster.Render(source, filter, scale); }
            catch (Exception) { return source; }
            finally { Interlocked.Decrement(ref _working); }
        });
        return source;
    }
}
