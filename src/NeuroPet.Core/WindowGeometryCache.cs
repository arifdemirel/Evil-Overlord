using System.Windows;

namespace NeuroPet.Core;

/// <summary>Share one short-lived, immutable geometry snapshot across pets.
/// Individual pets still translate it to their own monitor and DPI.</summary>
public sealed class WindowGeometryCache
{
    private readonly object _sync = new();
    private IReadOnlyList<Rect>? _snapshot;
    private long _sampled;
    public IReadOnlyList<Rect> Get(long nowMs, Func<IReadOnlyList<Rect>> sample)
    {
        lock (_sync)
        {
            if (_snapshot != null && nowMs >= _sampled && nowMs - _sampled < 1000) return _snapshot;
            _snapshot = Array.AsReadOnly(sample().ToArray());
            _sampled = nowMs;
            return _snapshot;
        }
    }
}