using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using NeuroPet.Core;
using NeuroPet.Core.Image;
using Point = System.Windows.Point;

namespace NeuroPet.App;

// Only a cookie in the user's hand needs its own HWND. All rain and resting
// pieces on the same monitor share a single transparent drawing surface.
internal sealed class CookieHeapWindow : Window
{
    internal CookieHeap Heap { get; }
    private readonly DispatcherTimer _clock = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(20) };
    private long _last;
    private readonly ImageSource[] _art;
    private readonly Surface _surface;

    private sealed class Surface(CookieHeapWindow owner) : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc)
        {
            foreach (var layer in owner.Pictures())
            {
                var box = layer.Box;
                box.Offset(-owner.Left, -owner.Top);
                dc.PushTransform(new RotateTransform(layer.Angle, box.X + box.Width / 2, box.Y + box.Height / 2));
                dc.DrawImage(layer.Source, box);
                dc.Pop();
            }
        }
    }

    internal IEnumerable<PetReplay.Layer> Pictures()
    {
        double size = Heap.Size;
        foreach (var p in Heap.Pieces.OrderBy(p => p.Center.Y))
            yield return new(_art[p.Bites], new Rect(p.Center.X - size / 2, p.Center.Y - size / 2, size, size), false, p.Angle);
    }

    internal CookieHeapWindow(string pack, Rect area, double scale, Action<Point, double, int> grab)
    {
        Heap = new CookieHeap(area, scale, Random.Shared);
        _art = Enumerable.Range(0, 4).Select(n => new ImagePair(Path.Combine(pack, "ui", $"cookie_{n}.png"), null).Get(false).Source).ToArray();
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = null;
        ShowInTaskbar = ShowActivated = false;
        Topmost = true;
        Left = area.Left;
        Width = area.Width;
        Height = Math.Min(area.Height, 460 * scale);
        Top = area.Bottom - Height;
        Content = _surface = new Surface(this);
        _clock.Tick += (_, _) =>
        {
            long now = Environment.TickCount64;
            Heap.Advance(Math.Min(.1, (now - _last) / 1000d));
            _last = now;
            _surface.InvalidateVisual();
            if (!Heap.Moving) _clock.Stop();
            if (Heap.Count == 0) Close();
        };
        Closed += (_, _) => _clock.Stop();
        MouseDown += (_, e) =>
        {
            var at = e.GetPosition(_surface);
            at.Offset(Left, Top);
            var p = Heap.Pieces.Where(p => (p.Center - at).Length <= .5 * Heap.Size).MaxBy(p => p.Center.Y);
            if (p == null) return;
            if (e.ChangedButton == System.Windows.Input.MouseButton.Left)
            {
                Take(p);
                grab(p.Center, Heap.Scale, p.Bites);
            }
            else if (e.ChangedButton == System.Windows.Input.MouseButton.Right) Take(p);
            e.Handled = true;
        };
    }

    internal void DropAt(Point center)
    {
        if (!Heap.DropAt(center)) return;
        if (center.Y < Top + Heap.Size)
        {
            Top = Math.Max(Heap.Area.Top, center.Y - Heap.Size);
            Height = Heap.Area.Bottom - Top;
        }
        Wake();
    }

    internal CookieHeap.Impact Land(Point center, Vector velocity, int bites, double angle)
    {
        var impact = Heap.Land(center, velocity, bites, angle);
        if (impact == CookieHeap.Impact.Joined) Wake();
        return impact;
    }

    private void Wake()
    {
        if (_clock.IsEnabled) return;
        _last = Environment.TickCount64;
        _clock.Start();
    }
    internal void Pour(double anchor, bool right, int amount)
    {
        Heap.Pour(anchor, right, amount);
        Wake();
    }
    internal void Take(CookieHeap.Piece p)
    {
        Heap.Remove(p);
        _surface.InvalidateVisual();
        Wake();
    }
    internal void Sweep() { Heap.Sweep(); Wake(); }
}
