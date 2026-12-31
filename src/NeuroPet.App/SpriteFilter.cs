using System.Windows.Media.Imaging;
using NeuroPet.Core.Image;

namespace NeuroPet.App;

// Accessed only by the WPF dispatcher. Return the original frame until the
// worker has frozen its HQ2x copy. Bound cache size and outstanding work.
internal static class SpriteFilter
{
    private const int Limit = 32 * 1024 * 1024;
    private static readonly Dictionary<BitmapSource, Task<BitmapSource>> Frames = new();
    private static readonly Queue<(BitmapSource Key, int Bytes)> Order = new();
    private static int _bytes, _working;

    internal static BitmapSource Resolve(BitmapSource source, bool hqx, double scale)
    {
        if (!hqx || scale != 2 || !source.IsFrozen) return source;
        if (Frames.TryGetValue(source, out var job)) return job.IsCompletedSuccessfully ? job.Result : source;
        long bytes = (long)source.PixelWidth * source.PixelHeight * 20;
        if (bytes > Limit / 2 || Volatile.Read(ref _working) >= 2) return source;
        while (Order.Count > 0 && (_bytes + bytes > Limit || Order.Count >= 128))
        {
            var old = Order.Dequeue();
            Frames.Remove(old.Key);
            _bytes -= old.Bytes;
        }
        _bytes += (int)bytes;
        Order.Enqueue((source, (int)bytes));
        Interlocked.Increment(ref _working);
        Frames[source] = Task.Run(() =>
        {
            try { return Hq2x.Render(source); }
            catch (Exception) { return source; }
            finally { Interlocked.Decrement(ref _working); }
        });
        return source;
    }
}
