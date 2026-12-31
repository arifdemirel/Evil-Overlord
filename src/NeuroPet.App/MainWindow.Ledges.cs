using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using NeuroPet.Core;
using Screen = System.Windows.Forms.Screen;

namespace NeuroPet.App;

public partial class MainWindow
{
    private sealed record LedgeSample(nint Handle, Rectangle ScreenBounds, bool Windowed, IReadOnlyList<LedgeTrack> Edges);
    private LedgeSample? _previousLedges;
    private bool _sampling;
    private long _nextFollow;
    private LedgeTrack[] _stable = [];
    private int[]? _samplePixels;
    private int _generation;

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint handle, out RectangleEdges box);
    [StructLayout(LayoutKind.Sequential)] private struct RectangleEdges { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint handle, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint handle, StringBuilder text, int n);
    [DllImport("user32.dll")] private static extern nint GetShellWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint handle, StringBuilder name, int capacity);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint handle, int attribute, out RectangleEdges box, int bytes);

    private static bool Eligible(nint h, out string caption)
    {
        caption = "";
        if (h == 0 || h == GetShellWindow() || GetForegroundWindow() != h) return false;
        GetWindowThreadProcessId(h, out uint pid);
        if (pid == Environment.ProcessId) return false;
        var title = new StringBuilder(1024);
        int length = GetWindowText(h, title, title.Capacity);
        caption = title.ToString();
        return length > 0 && length < title.Capacity - 1 && LedgeDetector.EligibleTitle(caption);
    }

    private static Rectangle? CaptureBounds(nint handle, bool includeSmall, bool games, string excluded, out bool windowed)
    {
        windowed = false;
        if (!Eligible(handle, out var caption) || DialogueLibrary.PrivateTitle(caption, excluded) || !GetWindowRect(handle, out var box)) return null;
        var work = Screen.FromHandle(handle).WorkingArea;
        if (box.Left <= work.Left && box.Top <= work.Top && box.Right >= work.Right && box.Bottom >= work.Bottom)
            return work;

        // GetWindowRect includes invisible resize borders. Only sample the visible frame.
        if (!includeSmall || DwmGetWindowAttribute(handle, 9, out box, Marshal.SizeOf<RectangleEdges>()) != 0 ||
            box.Right <= box.Left || box.Bottom <= box.Top) return null;
        var name = new StringBuilder(256);
        if (GetClassName(handle, name, name.Capacity) <= 0) return null;
        var frame = Rectangle.FromLTRB(box.Left, box.Top, box.Right, box.Bottom);
        static Rect ToRect(Rectangle r) => new(r.X, r.Y, r.Width, r.Height);
        if (!LedgeDetector.EligibleSmallWindow(caption, name.ToString(), ToRect(frame), ToRect(work), Dialogue.WindowTopic(caption), games)) return null;
        windowed = true;
        return frame;
    }

    private LedgeSample? SampleLedges(Rect[] pets, bool includeSmall, bool games, string excluded)
    {
        nint handle = GetForegroundWindow();
        if (CaptureBounds(handle, includeSmall, games, excluded, out bool windowed) is not Rectangle bounds ||
            (long)bounds.Width * bounds.Height > 10000000) return null;
        bool StillCurrent() => CaptureBounds(handle, includeSmall, games, excluded, out var small) == bounds && small == windowed;
        var mask = pets.Select(p => new Rect(p.X - bounds.X, p.Y - bounds.Y, p.Width, p.Height)).ToArray();
        using var bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppRgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            if (!StillCurrent()) return null;
            graphics.CopyFromScreen(bounds.Location, System.Drawing.Point.Empty, bounds.Size, CopyPixelOperation.SourceCopy);
        }
        if (!StillCurrent()) return null;
        int count = bounds.Width * bounds.Height;
        var data = Interlocked.Exchange(ref _samplePixels, null);
        if (data?.Length != count) data = new int[count];
        try
        {
            var bits = bitmap.LockBits(new Rectangle(System.Drawing.Point.Empty, bounds.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            try { Marshal.Copy(bits.Scan0, data, 0, data.Length); }
            finally { bitmap.UnlockBits(bits); }
            if (!Eligible(handle, out var caption) || DialogueLibrary.PrivateTitle(caption, excluded)) return null;
            string? topic = Dialogue.WindowTopic(caption);
            var cls = new StringBuilder(256);
            GetClassName(handle, cls, cls.Capacity);
            bool game = LedgeDetector.IsGame(topic, cls.ToString());
            int top = windowed ? (topic == "desktop.browser" ? 135 : 80) : 100;
            var edges = LedgeDetector.Find(data, bounds.Width, bounds.Height, mask, top, game);
            return new LedgeSample(handle, bounds, windowed, edges.Select(edge =>
                LedgeTrack.Describe(edge, data, bounds.Width, mask)).ToArray());
        }
        finally
        {
            Array.Clear(data);
            Interlocked.Exchange(ref _samplePixels, data);
        }
    }

    private string TryLedge()
    {
        if (!Primary._settings.SitOnUi) return "Enable sitting on edges in Settings first.";
        if (!Primary.CanSample || _paused || _mascot.IsSinging) return "I'm busy right now.";
        return _mascot.JumpToLedge() ? "Up we go!" : "I need a steady edge in an eligible window.";
    }

    private bool CanSample => !_settings.PerformanceMode && !Resting && _settings.SitOnUi && !_gameMode && !_busy && !_originalRunning &&
        !Memory.Silent(DateTimeOffset.Now) && IsVisible && !_paused;

    private void ResetLedges()
    {
        _generation++;
        _previousLedges = null;
        _stable = [];
        Interlocked.Exchange(ref _samplePixels, null);
        foreach (var pet in Pets) pet._mascot.SetLedges(null);
    }

    private async void UpdateLedges()
    {
        if (!CanSample) { if (_previousLedges != null || _sampling) ResetLedges(); return; }
        if (_sampling) return;
        GetWindowThreadProcessId(GetForegroundWindow(), out uint foreground);
        if (foreground == Environment.ProcessId) return;
        int generation = _generation;
        var masks = Pets.Where(p => p.IsVisible).Select(p => new Rect(p.Left * p._mascot.DpiX, p.Top * p._mascot.DpiY,
            p.ActualWidth * p._mascot.DpiX, p.ActualHeight * p._mascot.DpiY)).ToArray();
        bool includeSmall = _settings.SitInWindows;
        bool games = _settings.SitInGames;
        var excluded = _settings.ExcludedTitles;
        _sampling = true;
        LedgeSample? sample;
        try { sample = await Task.Run(() => SampleLedges(masks, includeSmall, games, excluded)); }
        catch (Exception ex) when (ex is ExternalException or ArgumentException or InvalidOperationException) { sample = null; }
        finally
        {
            _sampling = false;
            if (!CanSample) Interlocked.Exchange(ref _samplePixels, null);
        }
        if (generation != _generation || !IsLoaded) return;
        if (sample == null && _previousLedges is { Windowed: true } last && CanSample &&
            CaptureBounds(last.Handle, includeSmall, games, excluded, out var moved) is Rectangle active &&
            moved && active.Size == last.ScreenBounds.Size && active.Location != last.ScreenBounds.Location)
        { FollowWindow(); return; }
        if (!CanSample || sample == null || sample.Windowed && !_settings.SitInWindows ||
            GetForegroundWindow() != sample.Handle) { ResetLedges(); return; }
        var previous = _previousLedges;
        _previousLedges = sample;
        var b = sample.ScreenBounds;
        bool same = previous != null && previous.Handle == sample.Handle && previous.Windowed == sample.Windowed &&
            previous.ScreenBounds.Size == b.Size;
        var delta = same ? new Vector(b.X - previous!.ScreenBounds.X, b.Y - previous.ScreenBounds.Y) : default;
        var feet = Pets.Where(p => same && p._mascot.IsOnLedge).Select(p => new System.Windows.Point(
            p._mascot.Anchor.X * p._mascot.DpiX - previous!.ScreenBounds.X,
            p._mascot.Anchor.Y * p._mascot.DpiY - previous.ScreenBounds.Y)).ToArray();
        _stable = LedgeTrack.Advance(same ? previous!.Edges : [], same ? _stable : [], sample.Edges, feet, out var movement);
        PlaceLedges(b, delta, movement);
    }

    // Follow the existing frame between pixel samples. No additional screen copies.
    private void FollowWindow()
    {
        if (_previousLedges is not { Windowed: true } last || _stable.Length == 0 ||
            Environment.TickCount64 < _nextFollow || !CanSample) return;
        _nextFollow = Environment.TickCount64 + 50;
        if (GetForegroundWindow() != last.Handle ||
            DwmGetWindowAttribute(last.Handle, 9, out var box, Marshal.SizeOf<RectangleEdges>()) != 0) return;
        var b = Rectangle.FromLTRB(box.Left, box.Top, box.Right, box.Bottom);
        if (b == last.ScreenBounds || b.Size != last.ScreenBounds.Size || !Screen.FromHandle(last.Handle).WorkingArea.Contains(b)) return;
        _previousLedges = last with { ScreenBounds = b };
        PlaceLedges(b, new Vector(b.X - last.ScreenBounds.X, b.Y - last.ScreenBounds.Y));
    }

    private void PlaceLedges(Rectangle b, Vector delta, Dictionary<Rect, Rect>? movement = null)
    {
        foreach (var pet in Pets)
        {
            var m = pet._mascot;
            var area = m.WorkArea;
            bool here = area.Contains((b.X + b.Width / 2d) / m.DpiX, (b.Y + b.Height / 2d) / m.DpiY);
            Rect Map(Rect r, double x, double y) => new((r.X + x) / m.DpiX, (r.Y + y) / m.DpiY,
                r.Width / m.DpiX, r.Height / m.DpiY);
            var tracks = here && movement?.Count > 0 ? movement.ToDictionary(
                pair => Map(pair.Key, b.X - delta.X, b.Y - delta.Y), pair => Map(pair.Value, b.X, b.Y)) : null;
            m.SetLedges(here ? _stable.Select(s => Map(s.Bounds, b.X, b.Y))
                .Where(r => r.Top >= area.Top + 48 && r.Width >= 60).ToList() : null,
                new Vector(delta.X / m.DpiX, delta.Y / m.DpiY), tracks);
        }
    }
}
