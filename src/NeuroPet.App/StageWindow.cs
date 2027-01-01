using System.Windows.Controls;
using NeuroPet.Core;
using Size = System.Windows.Size;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Point = System.Windows.Point;

namespace NeuroPet.App;

internal readonly record struct StageWords(SongPlayer Player, PetSettings Settings, string Lead, string? Partner,
    bool Rider, TimedCaptions.Line? Front, TimedCaptions.Line? Back);

// Keep the measured text separate from the lamps, which repaint every beat.
internal sealed class StageLine : Border
{
    internal readonly PetCaption Label = new();
    private (TimedCaptions.Line? Line, string Lead, string? Partner, bool Rider) _last;
    internal StageLine()
    {
        Child = Label;
        CornerRadius = new CornerRadius(9);
        HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
        Visibility = Visibility.Collapsed;
    }

    internal void Reset() => _last = default;

    internal void Update(StageWords words, bool backing)
    {
        var cue = backing ? words.Back : words.Front;
        if (cue == null) { Visibility = Visibility.Collapsed; Reset(); return; }
        if (!ReferenceEquals(cue, _last.Line) || _last.Lead != words.Lead ||
            _last.Partner != words.Partner || _last.Rider != words.Rider)
        {
            var (first, second) = words.Player.Speakers(cue, words.Lead, words.Partner, words.Rider);
            Label.Configure(this, words.Settings, first, second, backing);
            Label.MaxWidth = 460;
            Margin = new Thickness(0);
            Label.Text = cue.Text;
            _last = (cue, words.Lead, words.Partner, words.Rider);
        }
        Label.Reveal(words.Settings.Typewriter ? cue.Progress(words.Player.CaptionPosition) : 1);
        Visibility = Visibility.Visible;
    }
}

// Separate layered window so the beams never intercept desktop clicks or stretch the pet's hit area.
internal sealed class StageWindow : Window
{
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr handle, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr handle, int index, int value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after,
        int x, int y, int width, int height, uint flags);

    private readonly StageArt _art;
    private readonly StageLine _front = new(), _back = new();
    private readonly StackPanel _lines = new() { VerticalAlignment = VerticalAlignment.Bottom,
        HorizontalAlignment = System.Windows.HorizontalAlignment.Left };

    internal void RefreshWords() { _front.Reset(); _back.Reset(); }
    private readonly Window _singer;
    private long _refreshOrder;
    public StageWindow(Window singer, string pack, bool evil)
    {
        _singer = singer;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = null;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        IsHitTestVisible = false;
        _art = new StageArt(pack, evil);
        IsVisibleChanged += (_, _) => { if (!IsVisible) _art.StopLights(); };
        Closed += (_, _) => _art.StopLights();
        _lines.Children.Add(_back);
        _lines.Children.Add(_front);
        Content = new Grid { Children = { _art, new Canvas { Children = { _lines } } } };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var h = new WindowInteropHelper(this).Handle;
        const int style = -20, transparent = 0x20, noActivate = 0x08000000;
        SetWindowLong(h, style, GetWindowLong(h, style) | transparent | noActivate);
        if ((GetWindowLong(h, style) & transparent) == 0) throw new InvalidOperationException("Click-through unavailable.");
    }

    internal static Rect StageBounds(Rect area, Point feet, bool lights)
    {
        double width = Math.Min(lights ? 850 : 640, area.Width);
        double left = Math.Clamp(feet.X - width / 2, area.Left, Math.Max(area.Left, area.Right - width));
        return new Rect(left, area.Top, width, Math.Clamp(feet.Y - area.Top, 1, area.Height));
    }

    public void Present(Rect area, Point feet, double scale, double beat, bool lights, StageWords words,
        bool fixtures = true, bool moving = true, bool loud = false, bool singing = true, StagePyrotechnics pyro = default)
    {
        var bounds = StageBounds(area, feet, lights);
        Width = bounds.Width;
        // The Java pool continues eight pixels below the feet. Keep the floor
        // and caption origins fixed while allowing room for the tail of the glow.
        double below = lights ? StageBeam.BelowFloor : 0;
        Height = bounds.Height + below;
        _art.Height = bounds.Height;
        _art.VerticalAlignment = VerticalAlignment.Top;
        Top = bounds.Top;
        Left = bounds.Left;
        _art.Update(feet.X - Left, scale, beat, lights, fixtures, moving, loud, singing, pyro, Environment.TickCount64);
        _front.Update(words, false);
        _back.Update(words, true);
        if (words.Front != null || words.Back != null)
        {
            _lines.MaxWidth = Math.Max(1, Width - 16);
            _lines.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double w = Math.Max(_front.DesiredSize.Width, _back.DesiredSize.Width);
            double h = _front.DesiredSize.Height + _back.DesiredSize.Height;
            double x = Math.Clamp(feet.X - Left - w / 2, 0, Math.Max(0, Width - w));
            double y = Math.Clamp(184 * scale + words.Settings.BubbleGap, 0, Math.Max(0, bounds.Height - h));
            Canvas.SetLeft(_lines, x);
            Canvas.SetBottom(_lines, y + below);
        }
        // Other topmost windows can separate the singer from its lights mid-song.
        long now = Environment.TickCount64;
        if (IsVisible && now < _refreshOrder) return;
        _refreshOrder = now + 1000;
        if (!IsVisible) Show();
        const uint noMoveSizeOrActivate = 0x13;
        SetWindowPos(new WindowInteropHelper(this).Handle, new WindowInteropHelper(_singer).Handle,
            0, 0, 0, 0, noMoveSizeOrActivate);
    }

    internal sealed class StageArt : FrameworkElement
    {
        private readonly StageFixture _fixture;
        private readonly BitmapSource?[] _bodies = new BitmapSource?[2];
        private readonly StagePicture?[] _pending = new StagePicture?[2];
        private readonly (StageBeam Beam, BitmapSource? Image)[] _last = new (StageBeam, BitmapSource?)[2];
        private readonly double[] _level = new double[2];
        private readonly Func<StagePicture, BitmapSource?> _resolve;
        private long _entrance, _now;
        private double _center, _scale, _beat;
        private bool _lights, _fixtures, _moving, _loud, _singing;
        private readonly bool _evil;
        private StagePyrotechnics _pyro;

        public StageArt(string root, bool evil, Func<StagePicture, BitmapSource?>? resolve = null)
        {
            _resolve = resolve ?? BeamCache.Get;
            _evil = evil;
            _fixture = new StageFixture(root, evil);
        }

        public void StopLights()
        {
            if (!_lights) return;
            _lights = false;
            Array.Clear(_last);
            Array.Clear(_bodies);
            Array.Clear(_pending);
            Array.Clear(_level);
            BeamCache.Detach();
            InvalidateVisual();
        }

        public void Update(double center, double scale, double beat, bool lights,
            bool fixtures, bool moving, bool loud, bool singing, StagePyrotechnics pyro, long now)
        {
            if (!_evil) pyro = default;
            if (!lights && !_lights && !pyro.Active && !_pyro.Active && _scale == scale && _center == center) return;
            _pyro = pyro;
            _fixtures = fixtures;
            _moving = moving;
            _loud = loud;
            _singing = singing;
            _center = center;
            _scale = scale;
            _beat = beat;
            _now = now;
            if (!lights) StopLights();
            else if (!_lights)
            {
                BeamCache.Attach();
                _entrance = now;
                _lights = true;
            }
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (_lights && ActualHeight > 280 && ActualWidth >= 200)
            {
                dc.PushClip(new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight + StageBeam.BelowFloor)));
                // Java lowers the fixtures by 0.055 per 40 ms tick and enables
                // the beams once the descent is 95% complete.
                double seen = Math.Min(1, .055 * (1 + (_now - _entrance) / 40));
                int offset = (int)Math.Floor(.5 - 200 * Math.Pow(1 - seen, 3));
                Lamp(dc, 0, offset, seen > .95);
                Lamp(dc, 1, offset, seen > .95);
                for (int i = 0; i < 2; i++)
                {
                    var (beam, image) = _last[i];
                    if (image == null || seen <= .95) continue;
                    dc.PushOpacity(Math.Floor(_level[i] * 255 + .5) / 255);
                    dc.DrawImage(image, beam.Bounds);
                    dc.Pop();
                }
                dc.Pop();
            }
            StagePyroRenderer.Draw(dc, ActualWidth, ActualHeight, _center, _scale, _pyro);
        }

        private void Lamp(DrawingContext dc, int index, int offset, bool lit)
        {
            var cue = StageLighting.At(_beat, index, _loud, _singing, _moving);
            if (lit) _level[index] = Math.Clamp(cue.Level, _level[index] - .16, _level[index] + .5);
            var key = StageBeam.Place((int)ActualWidth, (int)ActualHeight, (int)Math.Round(_center),
                index, cue.Travel, !_fixtures, _evil);
            bool Fits(StageBeam other) => other.Floor == key.Floor && other.Lamp == key.Lamp && other.Bare == key.Bare;
            if (!Fits(_last[index].Beam))
            {
                _last[index] = default;
                _bodies[index] = null;
            }
            bool PresentPose(StagePicture pose)
            {
                var shaft = _resolve(new StagePicture(pose.Beam));
                var body = _fixtures ? _resolve(pose) : null;
                if (shaft == null || (_fixtures && body == null)) return false;
                _last[index] = (pose.Beam, shaft);
                _bodies[index] = body;
                return true;
            }
            // A sweep can change on every tick. Consume the last requested pair
            // when the current one is cold instead of skipping every new angle.
            var next = new StagePicture(key, _fixture, cue.Kick);
            if (PresentPose(next)) _pending[index] = null;
            else if (_pending[index] is not { } pending || !Fits(pending.Beam) || PresentPose(pending))
                _pending[index] = next;
            if (_fixtures && _bodies[index] is { } lamp)
                dc.DrawImage(lamp, new Rect(key.Lamp - StageFixture.Width / 2, offset, StageFixture.Width, StageFixture.Height));
        }
    }
}
