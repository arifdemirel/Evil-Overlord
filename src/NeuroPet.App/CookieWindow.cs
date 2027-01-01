using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using NeuroPet.Core;
using NeuroPet.Core.Image;
using Point = System.Windows.Point;
using Vector = System.Windows.Vector;
using Image = System.Windows.Controls.Image;

namespace NeuroPet.App;

/// <summary>One draggable snack. The pointer and flight use desktop coordinates in WPF units.</summary>
internal sealed class CookieWindow : Window
{
    private readonly Func<CookieWindow, bool> _feed;
    internal Point Center => _center;
    internal bool Flying => _flying;
    internal Treat Kind { get; init; }
    internal bool Discarded => Kind == Treat.Cork || Kind == Treat.BananaRum && Bites >= 2;
    private int Lifetime => Kind == Treat.Cork ? 6900 : Discarded ? 20900 : 360000;
    internal static double DiscardOpacity(long remaining) => Math.Clamp(remaining / 900d, 0, 1);
    internal void LaunchCork(bool right, double scale)
    {
        _velocity = new Vector((right ? -170 : 170) * scale, -750 * scale);
        StartFalling();
    }
    internal long Expires { get; private set; } = Environment.TickCount64 + 360000;
    internal void StartFalling()
    {
        _lastFrame = Environment.TickCount64;
        AvailableAfter = _lastFrame + 600;
        _flying = true;
        _flight.Start();
    }
    private MainWindow? _target;
    private long _until, _catchAfter;
    internal bool Shared { get; private set; }
    internal MainWindow? Recipient => _target is { IsLoaded: true } && Environment.TickCount64 < _until ? _target : null;
    internal bool Catchable => Environment.TickCount64 >= _catchAfter;
    internal void DropFrom(MainWindow source)
    {
        _target = source;
        _until = Environment.TickCount64 + 4000;
        _catchAfter = Environment.TickCount64 + 650;
        _velocity = new Vector(0, -100);
        StartFalling();
    }
    internal void PassTo(MainWindow recipient, Point mouth)
    {
        _target = recipient;
        _until = Environment.TickCount64 + 5000;
        Shared = true;
        _velocity = SnackPursuit.Pass(_center, mouth, _area.Top + _radius);
        StartFalling();
    }
    internal void Reclaim()
    {
        _held = false;
        _pour.Stop();
        if (IsMouseCaptured) ReleaseMouseCapture();
        Close();
    }
    internal bool Held => _held;
    internal double PursuitX => _flying ? SnackPursuit.LandingX(_area, _center, _velocity, _radius) : _center.X;
    internal long AvailableAfter { get; private set; }
    internal string? Victim { get; private set; }
    internal int Bites { get; private set; }
    internal bool Won { get; private set; }
    internal bool BankTracked { get; init; } = true;
    internal void Grab()
    {
        _grab = new Point(_radius, _radius);
        _lastMove = Environment.TickCount64;
        _held = CaptureMouse();
        if (!_held) StartFalling();
    }
    private readonly RotateTransform _spin = new();
    private readonly Image _image;
    private readonly string _pack;
    private Rect _area;
    private Point _center;
    private Vector _velocity;
    private Point _grab;
    private bool _held, _flying;
    private readonly System.Windows.Threading.DispatcherTimer _flight = new(
        System.Windows.Threading.DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(16) };
    private long _lastMove, _lastFrame;
    private double _radius, _scale;
    private bool _pouring;
    private readonly System.Windows.Threading.DispatcherTimer _pour = new(
        System.Windows.Threading.DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(85) };
    private readonly System.Windows.Threading.DispatcherTimer _fade = new(
        System.Windows.Threading.DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(33) };

    internal PetReplay.Layer? Picture => _image.Source is { IsFrozen: true } source
        ? new(source, new Rect(Left, Top, Width, Height), false, _spin.Angle) : null;

    public CookieWindow(string pack, Func<CookieWindow, bool> feed)
    {
        _pack = pack;
        _feed = feed;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = null;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        _image = new Image { Stretch = Stretch.Fill, RenderTransform = _spin, RenderTransformOrigin = new Point(0.5, 0.5) };
        Content = _image;
        Cursor = System.Windows.Input.Cursors.Hand;
        MouseLeftButtonDown += (_, e) =>
        {
            if (Kind == Treat.Cork) return;
            _fade.Stop(); Opacity = 1;
            _target = null;
            _catchAfter = 0;
            _grab = e.GetPosition(this);
            _velocity = new Vector();
            _lastMove = Environment.TickCount64;
            _held = CaptureMouse();
            _flight.Stop();
            _flying = false;
        };
        MouseMove += (_, e) =>
        {
            if (!_held) return;
            long now = Environment.TickCount64;
            var delta = e.GetPosition(this) - _grab;
            double seconds = Math.Max(0.008, (now - _lastMove) / 1000d);
            _velocity = 0.6 * _velocity + 0.4 * delta / seconds;
            if (_velocity.Length > 1600) _velocity *= 1600 / _velocity.Length;
            _lastMove = now;
            Place(_center + delta);
        };
        MouseLeftButtonUp += (_, _) => Release();
        LostMouseCapture += (_, _) => Release();
        MouseRightButtonDown += (_, e) =>
        {
            if (!_held || Kind != Treat.Cookie) return;
            _pouring = true;
            MainWindow.DropCookieAt(_area, _scale, _center);
            _pour.Start();
            e.Handled = true;
        };
        _pour.Tick += (_, _) =>
        {
            if (!_held || Mouse.RightButton != MouseButtonState.Pressed) _pour.Stop();
            else MainWindow.DropCookieAt(_area, _scale, _center);
        };
        MouseRightButtonUp += (_, _) =>
        {
            if (Kind == Treat.Cork) return;
            _pour.Stop();
            if (!_pouring && !_held) Close();
            _pouring = false;
        };
        _flight.Tick += Render;
        _fade.Tick += (_, _) =>
        {
            Opacity = DiscardOpacity(Expires - Environment.TickCount64);
            if (Opacity <= 0) Close();
        };
        Closed += (_, _) => { _pour.Stop(); _flight.Stop(); _fade.Stop(); };
    }

    public void Offer(Rect area, Point center, double scale, string? victim = null, int bites = 0, bool won = false, bool small = false)
    {
        _target = null;
        _catchAfter = 0;
        Shared = false;
        Victim = victim;
        Bites = Math.Clamp(bites, 0, 3);
        Won = won;
        AvailableAfter = Environment.TickCount64 + (victim == null ? 4000 : 1900);
        _area = area;
        _scale = scale;
        Expires = Environment.TickCount64 + Lifetime;
        Opacity = 1;
        Cursor = Kind == Treat.Cork ? System.Windows.Input.Cursors.Arrow : System.Windows.Input.Cursors.Hand;
        _radius = (Kind == Treat.Cork ? 6 : Kind != Treat.Cookie ? 25 : small ? 11 : 21) * scale;
        Width = Height = 2 * _radius;
        _image.Source = Kind != Treat.Cookie ? TreatArt.Draw(Kind, Bites) : new ImagePair(Path.Combine(_pack, "ui", $"cookie_{Bites}.png"), null).Get(false).Source;
        _velocity = new Vector();
        _flight.Stop();
        _flying = false;
        Place(center);
        Show();
    }

    private void Release()
    {
        if (!_held) return;
        _held = false;
        _pour.Stop();
        Expires = Environment.TickCount64 + Lifetime;
        AvailableAfter = Environment.TickCount64 + 1000;
        ReleaseMouseCapture();
        if (Environment.TickCount64 - _lastMove > 120) _velocity = new Vector();
        if (_feed(this)) { Close(); return; }
        if (Kind == Treat.Cookie && !Won && MainWindow.AimCookie(this, _area, _velocity, _scale) is { } aim)
        {
            _target = aim.Pet;
            _velocity = aim.Velocity;
            _until = Environment.TickCount64 + 2600;
        }
        _lastFrame = Environment.TickCount64;
        _flying = true;
        _flight.Start();
    }

    private void Place(Point point)
    {
        _center = new Point(Math.Clamp(point.X, _area.Left + _radius, _area.Right - _radius),
            Math.Clamp(point.Y, _area.Top + _radius, _area.Bottom - _radius));
        Left = _center.X - _radius;
        Top = _center.Y - _radius;
    }

    private void Render(object? sender, EventArgs e)
    {
        if (!_flying) return;
        long now = Environment.TickCount64;
        double remaining = Math.Min(0.08, (now - _lastFrame) / 1000d);
        _lastFrame = now;
        var pile = Kind == Treat.Cookie && !Won && Victim == null && Recipient == null && !Shared
            ? MainWindow.LandingPile(_area) : null;
        while (remaining > 0)
        {
            double dt = Math.Min(remaining, 1d / 120);
            remaining -= dt;
            _velocity.Y += SnackPursuit.FlightGravity * dt;
            var next = _center + _velocity * dt;
            if (next.X < _area.Left + _radius || next.X > _area.Right - _radius) _velocity.X *= -SnackPursuit.WallBounce;
            if (next.Y < _area.Top + _radius) _velocity.Y = Math.Abs(_velocity.Y) * 0.35;
            if (pile != null && next.Y >= pile.Top)
            {
                // Loose cookies have a larger pointer target than a pile piece.
                var foot = new Point(next.X, next.Y + _radius - pile.Heap.Size / 2);
                switch (pile.Land(foot, _velocity, Bites, _spin.Angle))
                {
                    case CookieHeap.Impact.Joined: Close(); return;
                    case CookieHeap.Impact.Bounce:
                        next.X -= _velocity.X * dt * 1.2;
                        _velocity.X *= -.35;
                        break;
                }
            }
            if (next.Y > _area.Bottom - _radius)
            {
                _velocity.Y *= Kind == Treat.Cork ? -.5 : -.34;
                _velocity.X *= 0.7;
                if (Math.Abs(_velocity.Y) < 36 && Math.Abs(_velocity.X) < 32) _flying = false;
            }
            Place(next);
            _spin.Angle += _velocity.X * dt * 0.6;
            if (!Discarded && Catchable && _feed(this)) { Close(); return; }
            if (!_flying)
            {
                if (Discarded) { Expires = now + Lifetime; _fade.Start(); }
                if (Kind != Treat.Cookie && Kind != Treat.Cork) _spin.Angle = 0;
                _flight.Stop();
                break;
            }
        }
    }
}
