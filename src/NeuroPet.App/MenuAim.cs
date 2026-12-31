using System.Windows;
using System.Windows.Controls;
using MenuItem = System.Windows.Controls.MenuItem;
using ContextMenu = System.Windows.Controls.ContextMenu;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;
using Point = System.Windows.Point;

namespace NeuroPet.App;

/// <summary>Keep an open submenu reachable while crossing adjacent rows.</summary>
internal sealed class MenuAim
{
    private readonly MenuItem _header;
    private readonly HwndSource _source;
    private readonly DispatcherTimer _rest = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private Point? _previous;
    private bool _holding;

    internal static void Attach(ContextMenu menu)
    {
        menu.AddHandler(MenuItem.SubmenuOpenedEvent, new RoutedEventHandler((sender, e) =>
        {
            if (e.OriginalSource is MenuItem { IsSubmenuOpen: true } item &&
                PresentationSource.FromVisual(item) is HwndSource source)
                _ = new MenuAim(item, source);
        }), true);
    }

    private MenuAim(MenuItem header, HwndSource source)
    {
        _header = header;
        _source = source;
        _previous = CursorPoint();
        _rest.Tick += Resume;
        header.SubmenuClosed += Closed;
        header.Unloaded += Closed;
        source.AddHook(Filter);
    }

    private void Closed(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource != _header) return;
        _rest.Stop();
        _header.SubmenuClosed -= Closed;
        _header.Unloaded -= Closed;
        if (!_source.IsDisposed) _source.RemoveHook(Filter);
    }

    private static Point CursorPoint()
    {
        var p = System.Windows.Forms.Cursor.Position;
        return new Point(p.X, p.Y);
    }

    private void Resume(object? sender, EventArgs e)
    {
        _rest.Stop();
        _holding = false;
        _previous = null;
        if (!_source.IsDisposed && _header.IsSubmenuOpen) System.Windows.Input.Mouse.Synchronize();
    }

    private static Rect Bounds(FrameworkElement element) =>
        new(element.PointToScreen(default), element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight)));

    internal static Rect SubmenuBounds(MenuItem header) =>
        header.Template?.FindName("PART_Popup", header) is Popup { Child: FrameworkElement { IsVisible: true } sub }
            ? Bounds(sub) : Rect.Empty;

    // Only filter unmodified moves in this popup. Buttons and keyboard input always go through.
    private nint Filter(nint hwnd, int message, nint keys, nint data, ref bool handled)
    {
        if (message != 0x0200 || keys != 0 || !_header.IsSubmenuOpen) return 0;
        try
        {
            var p = CursorPoint();
            if (p == _previous) { handled = _holding; return 0; }
            var from = _previous;
            _previous = p;
            _rest.Stop();
            _holding = false;
            if (from != null && _header.IsVisible && !Bounds(_header).Contains(p) &&
                _source.RootVisual is FrameworkElement parent && Bounds(parent).Contains(p) &&
                HeadsFor(from.Value, p, SubmenuBounds(_header)))
            {
                _rest.Start();
                handled = _holding = true;
            }
        }
        catch (InvalidOperationException) { _previous = null; } // Popup detached during layout.
        return 0;
    }

    internal static bool HeadsFor(Point from, Point p, Rect sub)
    {
        if (sub.IsEmpty || sub.Contains(p) || sub.Contains(from)) return false;
        bool right = sub.Left >= from.X;
        if (right ? p.X < from.X - 2 : p.X > from.X + 2) return false;
        double edge = right ? sub.Left : sub.Right, apex = from.X + (right ? -6 : 6);
        double fraction = (p.X - apex) / (edge - apex);
        return fraction is >= 0 and <= 1 &&
            p.Y >= from.Y + fraction * (sub.Top - 40 - from.Y) &&
            p.Y <= from.Y + fraction * (sub.Bottom + 40 - from.Y);
    }
}
