using System.Windows.Controls;
using NeuroPet.Core;
using Size = System.Windows.Size;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using NeuroPet.Core.Image;
using Color = System.Windows.Media.Color;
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

    public void Present(Rect area, Point feet, double scale, double beat, bool lights, StageWords words,
        bool fixtures = true, bool moving = true, bool loud = false, bool singing = true, StagePyrotechnics pyro = default)
    {
        Width = Math.Min(640, area.Width);
        Height = Math.Clamp(feet.Y - area.Top, 1, area.Height);
        Top = area.Top;
        Left = Math.Clamp(feet.X - Width / 2, area.Left, Math.Max(area.Left, area.Right - Width));
        _art.Update(feet.X - Left, scale, beat, lights, fixtures, moving, loud, singing, pyro);
        _front.Update(words, false);
        _back.Update(words, true);
        if (words.Front != null || words.Back != null)
        {
            _lines.MaxWidth = Math.Max(1, Width - 16);
            _lines.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double w = Math.Max(_front.DesiredSize.Width, _back.DesiredSize.Width);
            double h = _front.DesiredSize.Height + _back.DesiredSize.Height;
            double x = Math.Clamp(feet.X - Left - w / 2, 0, Math.Max(0, Width - w));
            double y = Math.Clamp(184 * scale + words.Settings.BubbleGap, 0, Math.Max(0, Height - h));
            Canvas.SetLeft(_lines, x);
            Canvas.SetBottom(_lines, y);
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

    private sealed class StageArt : FrameworkElement
    {
        private readonly ImagePair[] _parts;
        private readonly Color[] _tints;
        private double _center, _scale, _beat;
        private bool _lights, _fixtures, _moving, _loud, _singing;
        private readonly bool _evil;
        private StagePyrotechnics _pyro;

        public StageArt(string root, bool evil)
        {
            _evil = evil;
            string prefix = evil ? "lamp_e_" : "lamp_n_";
            _parts = new[] { "back", "head", "front" }.Select(part => ImagePair.Shared(
                Path.Combine(root, "ui", prefix + part + ".png"), null)).ToArray();
            foreach (var part in _parts) part.ReadyFrame(false);
            _tints = evil ? [Color.FromRgb(255, 38, 48), Color.FromRgb(206, 16, 52)]
                : [Color.FromRgb(255, 92, 158), Color.FromRgb(255, 158, 214)];
        }

        public void Update(double center, double scale, double beat, bool lights,
            bool fixtures, bool moving, bool loud, bool singing, StagePyrotechnics pyro)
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
            _lights = lights;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (_lights && ActualHeight > 280 && ActualWidth >= 200)
            {
                Lamp(dc, -1);
                Lamp(dc, 1);
            }
            StagePyroRenderer.Draw(dc, ActualWidth, ActualHeight, _center, _scale, _pyro);
        }

        private void Lamp(DrawingContext dc, int side)
        {
            // Pivot and glass center in the supplied 202 x 348 art, as in Lights.java.
            const double px = 121.2, py = 198.84, gx = 89.6, gy = 263.84;
            double x = Math.Clamp(_center + side * 195, 66, ActualWidth - 66);
            int index = side < 0 ? 0 : 1;
            var cue = StageLighting.At(_beat, index, _loud, _singing, _moving);
            var tint = _tints[index];
            double target = Math.Clamp(_center + side * cue.Travel, 0, ActualWidth);
            double angle = Math.Clamp(Math.Atan2(ActualHeight - py / 2, side * (target - x)) - Math.Atan2(gy - py, gx - px), -.75, .75);
            var rotate = new RotateTransform(angle * 180 / Math.PI, px, py);
            var glass = rotate.Transform(new Point(gx, gy));
            double sx = side * .5 * (1 - .05 * cue.Kick), sy = .5 * (1 + .07 * cue.Kick);
            var tip = new Point(x + sx * (glass.X - px), glass.Y * sy);
            var beam = new StreamGeometry();
            using (var path = beam.Open())
            {
                path.BeginFigure(tip, true, true);
                path.LineTo(new Point(target - 84 * _scale, ActualHeight - 6), false, false);
                path.LineTo(new Point(target + 84 * _scale, ActualHeight - 6), false, false);
            }
            var color = Color.FromArgb((byte)(80 * cue.Level), tint.R, tint.G, tint.B);
            dc.DrawGeometry(new LinearGradientBrush(Color.FromArgb((byte)(79 * cue.Level), 255, 244, 227), color, 90), null, beam);
            dc.DrawEllipse(new SolidColorBrush(color), null, new Point(target, ActualHeight - 8), 84 * _scale, 9);
            if (!_fixtures || _parts[0].ReadyFrame(false) is not { } back ||
                _parts[1].ReadyFrame(false) is not { } head || _parts[2].ReadyFrame(false) is not { } front) return;
            dc.PushTransform(new TranslateTransform(x, 0));
            dc.PushTransform(new ScaleTransform(sx, sy));
            dc.PushTransform(new TranslateTransform(-px, 0));
            var bounds = new Rect(0, 0, 202, 348);
            dc.DrawImage(back.Source, bounds);
            dc.PushTransform(rotate);
            dc.DrawImage(head.Source, bounds);
            dc.Pop();
            dc.DrawImage(front.Source, bounds);
            dc.Pop(); dc.Pop(); dc.Pop();
            dc.DrawEllipse(new RadialGradientBrush(Color.FromArgb((byte)(235 * cue.Level), 255, 248, 235),
                Colors.Transparent), null, tip, 20 + 14 * cue.Kick, 20 + 14 * cue.Kick);
        }
    }
}
