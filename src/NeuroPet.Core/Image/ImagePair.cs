
// Ported from original ImagePair.java / ImagePairLoader.java (simplified):
// one picture per direction, loaded lazily. When no separate right-hand file
// exists, the right-hand picture is the left one mirrored; the anchor
// (centre) is mirrored accordingly, as in ImagePairLoader.make().
using System.Windows;
using System.Windows.Media.Imaging;

namespace NeuroPet.Core.Image;

/// <summary>A single sprite frame. Anchor = centre of the picture.</summary>
public sealed class MascotImage
{
    public required BitmapImage Source { get; init; }
    public int Width => (int)Source.PixelWidth;
    public int Height => (int)Source.PixelHeight;
    /// <summary>Anchor point (centre) for the left-facing picture.</summary>
    public Point Center => new(Width / 2.0, Height / 2.0);
    /// <summary>Anchor for a mirrored (right-facing) picture.</summary>
    public Point MirroredCenter => new(Width - Center.X, Center.Y);
}

public sealed class ImagePair
{
    private readonly Lazy<MascotImage> _left;
    private readonly Lazy<MascotImage> _right;
    private readonly bool _rightIsMirror;

    private static readonly Dictionary<string, WeakReference<ImagePair>> SharedPairs = new(StringComparer.OrdinalIgnoreCase);
    private static int _insertions;

    // Several instances of the same pet share one frozen decoded image and one
    // preloader. Weak values let unused art be collected when the pet is removed.
    public static ImagePair Shared(string leftPath, string? rightPath)
    {
        string left = System.IO.Path.GetFullPath(leftPath);
        string? right = rightPath == null ? null : System.IO.Path.GetFullPath(rightPath);
        string key = left + "\0" + right;
        lock (SharedPairs)
        {
            if (SharedPairs.TryGetValue(key, out var weak) && weak.TryGetTarget(out var existing)) return existing;
            if (++_insertions >= 256)
            {
                _insertions = 0;
                foreach (var stale in SharedPairs.Where(entry => !entry.Value.TryGetTarget(out _)).Select(entry => entry.Key).ToArray())
                    SharedPairs.Remove(stale);
            }
            var pair = new ImagePair(left, right);
            SharedPairs[key] = new(pair);
            return pair;
        }
    }

    public string Name { get; }
    public ImagePair(string leftPath, string? rightPath)
    {
        Name = System.IO.Path.GetFileNameWithoutExtension(leftPath);
        _left = new Lazy<MascotImage>(() => Load(leftPath));
        _rightIsMirror = rightPath == null;
        _right = new Lazy<MascotImage>(() => rightPath != null ? Load(rightPath) : _left.Value);
    }

    /// <summary>Returns the picture for the facing direction.</summary>
    public MascotImage Get(bool lookRight) => lookRight ? _right.Value : _left.Value;

    private TaskCompletionSource? _requested;

    internal void Preload()
    {
        RequestDecode(background: false);
    }

    private Task RequestDecode(bool background)
    {
        if (Volatile.Read(ref _requested) is { } existing) return existing.Task;
        var request = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (Interlocked.CompareExchange(ref _requested, request, null) is { } winner) return winner.Task;
        if (background) _ = Task.Run(Decode);
        else Decode();
        return request.Task;
    }

    private void Decode()
    {
        try
        {
            _ = _left.Value;
            if (!_rightIsMirror) _ = _right.Value;
        }
        catch (Exception ex) when (ex is System.IO.IOException or NotSupportedException or
            UnauthorizedAccessException or FormatException) { /* Skip invalid local artwork. */ }
        finally { _requested!.TrySetResult(); }
    }

    // Never wait on the preloader's Lazy lock or decode a cold PNG while
    // rendering. Keep the last frame until the new frozen bitmap is ready.
    public MascotImage? ReadyFrame(bool lookRight) => ReadyFrame(lookRight, out _);

    public MascotImage? ReadyFrame(bool lookRight, out Task? pending)
    {
        pending = null;
        var image = lookRight && !_rightIsMirror ? _right : _left;
        if (image.IsValueCreated) return image.Value;
        var decode = RequestDecode(background: true);
        if (decode.IsCompleted) return image.IsValueCreated ? image.Value : null;
        pending = decode;
        return null;
    }

    /// <summary>True when the right-hand picture must be drawn mirrored.</summary>
    public bool RightIsMirror => _rightIsMirror;

    private static MascotImage Load(string path)
    {
        var bmp = new BitmapImage();
        bmp.BeginInit();
        // ImageIO reads these sprites in their stored colour space. Applying a
        // PNG's embedded ICC profile here shifts some palette entries by one.
        bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.UriSource = new Uri(path);
        bmp.EndInit();
        bmp.Freeze();
        return new MascotImage { Source = bmp };
    }
}
