using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace NeuroPet.Core;

// Keep the handle paired with its creating process and thread. Never resize,
// activate, reorder or send synchronous requests to the other application.
public sealed class PlayWindow
{
    private readonly uint _pid, _thread;
    private readonly nint _handle;
    private readonly Rect _original;
    private Rect _last, _prior;
    private long _queued;
    public nint Handle => _handle;
    public string Label { get; }

    private PlayWindow(nint handle, uint pid, uint thread, Rect bounds, string label)
    {
        _handle = handle;
        _pid = pid;
        _thread = thread;
        _original = _last = _prior = bounds;
        Label = label;
    }

    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint h, out uint pid);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint h);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint h);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint h);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(nint h);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint h, uint cmd);
    [DllImport("user32.dll")] private static extern int GetWindowLong(nint h, int index);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint h, out Bounds r);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern int GetWindowText(nint h, StringBuilder title, int size);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int height, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint h, int attribute, out int value, int size);
    [StructLayout(LayoutKind.Sequential)] private struct Bounds { public int Left, Top, Right, Bottom; }

    private static bool Read(nint h, out Rect rect, out uint pid, out uint thread)
    {
        rect = default;
        thread = GetWindowThreadProcessId(h, out pid);
        const int caption = 0x00C00000, toolOrTopmost = 0x88;
        if (thread == 0 || pid == Environment.ProcessId || !IsWindowVisible(h) || !IsWindowEnabled(h) ||
            IsIconic(h) || IsZoomed(h) || GetWindow(h, 4) != 0 ||
            (GetWindowLong(h, -16) & caption) != caption || (GetWindowLong(h, -20) & toolOrTopmost) != 0 ||
            DwmGetWindowAttribute(h, 14, out int cloaked, sizeof(int)) != 0 || cloaked != 0 ||
            !GetWindowRect(h, out var r) || r.Right - r.Left < 200 || r.Bottom - r.Top < 100) return false;
        rect = new Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
        return true;
    }

    public static PlayWindow? Capture(nint handle)
    {
        if (handle == 0 || !Read(handle, out var rect, out uint pid, out uint thread)) return null;
        var title = new StringBuilder(512);
        int n = GetWindowText(handle, title, title.Capacity);
        if (n <= 0 || n == title.Capacity - 1 || !LedgeDetector.EligibleTitle(title.ToString())) return null;
        return new(handle, pid, thread, rect, title.ToString());
    }

    public Rect Original(double dx, double dy) =>
        new(_original.X / dx, _original.Y / dy, _original.Width / dx, _original.Height / dy);

    public bool Unchanged() => Read(_handle, out var rect, out var pid, out var thread) &&
        pid == _pid && thread == _thread && (rect == _last || rect == _prior && Environment.TickCount64 - _queued < 150);

    public bool Move(Point position, double dx, double dy)
    {
        if (!Unchanged()) return false;
        var dest = new Rect(Math.Round(position.X * dx), Math.Round(position.Y * dy), _original.Width, _original.Height);
        if (dest == _last) return true;
        const uint asyncNoResizeNoOrderNoFocus = 0x4000 | 0x01 | 0x04 | 0x10 | 0x200;
        if (!SetWindowPos(_handle, 0, (int)dest.Left, (int)dest.Top, 0, 0, asyncNoResizeNoOrderNoFocus)) return false;
        _queued = Environment.TickCount64;
        _prior = _last;
        _last = dest;
        return true;
    }

    public bool Restore() => Move(_original.TopLeft, 1, 1);
}

// One XML tick is 40 ms. The toss follows the original initial velocities
// and gravity, stopping at the monitor's work area so the window stays usable.
public sealed class WindowToss
{
    public readonly record struct Frame(string Pose, Point Feet, Point Window, bool Finished);
    private readonly Rect _area, _window;
    private readonly Point _from, _grip;
    private readonly double _scale, _fall, _walk, _travel, _floor;
    private readonly int _direction;
    private readonly bool _run;
    public bool Right => _direction == 1;
    public static bool Fits(Rect area, Rect window, double scale) =>
        area.Contains(window) && window.Bottom + 65 * scale <= area.Bottom && area.Width - window.Width >= 90 * scale;

    public WindowToss(Rect area, Rect window, Point feet, double scale, bool run)
    {
        if (!Fits(area, window, scale) || scale <= 0) throw new ArgumentException("Not enough space.");
        _area = area;
        _window = window;
        _scale = scale;
        _from = feet;
        _run = run;
        _direction = feet.X <= window.Left ? 1 : feet.X >= window.Right ? -1 :
            window.Left - area.Left < area.Right - window.Right ? 1 : -1;
        _floor = area.Bottom - 65 * scale - window.Height;
        _grip = new Point(Math.Clamp(Right ? window.Left - scale : window.Right + scale, area.Left, area.Right),
            window.Bottom + 65 * scale);
        _fall = Math.Sqrt(Math.Max(0, 2 * (_floor - window.Top) / (1500 * scale)));
        double room = Right ? area.Right - window.Right : window.Left - area.Left;
        _travel = Math.Min(Math.Max(0, room * .5), 420 * scale);
        _walk = _travel / ((run ? 8 : 6) * 25 * scale);
    }

    public Frame At(double seconds)
    {
        double t = Math.Max(0, seconds);
        if (t < .7)
        {
            double p = t / .7;
            var feet = _from + (_grip - _from) * p;
            feet.Y = Math.Max(_area.Top, feet.Y - 100 * _scale * Math.Sin(Math.PI * p));
            return new("jump", feet, _window.TopLeft, false);
        }
        t -= .7;
        if (t < _fall)
        {
            double drop = 750 * _scale * t * t;
            return new("FallWithIe", new(_grip.X, _grip.Y + drop), new(_window.X, _window.Y + drop), false);
        }
        t -= _fall;
        double carried = _direction * _travel * (_walk <= 0 ? 1 : Math.Min(1, t / _walk));
        var pet = new Point(_grip.X + carried, _area.Bottom);
        if (t < _walk) return new(_run ? "RunWithIe" : "WalkWithIe", pet, new(_window.Left + carried, _floor), false);
        double ticks = Math.Clamp((t - _walk) * 25, 0, 40);
        double x = Math.Clamp(_window.Left + carried + _direction * 32 * ticks * _scale, _area.Left, _area.Right - _window.Width);
        double y = Math.Clamp(_floor + (-10 * ticks + .25 * ticks * ticks) * _scale, _area.Top, _floor);
        return new("ThrowIe", pet, new(x,y), ticks >= 40);
    }
}
