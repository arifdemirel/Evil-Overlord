using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using NeuroPet.Core.Actions;
using Image = System.Windows.Controls.Image;

namespace NeuroPet.App;

public partial class MainWindow
{
    private int _effectCount;
    private bool AllowEffect => IsLoaded && IsVisible && !_paused && !_gameMode && !_locked && !_busy &&
        !IsHiding && Primary._settings.TransientEffects;

    private async void ShowTransient(TransientBirth birth)
    {
        if (_effectCount >= 8 || !AllowEffect) return;
        var name = _mascot.CharacterName;
        var right = _mascot.LookRight;
        var scale = _scale;
        var position = birth.Position(_mascot.Anchor, right, scale);
        var mode = _mascot.Frames;
        var scene = _mascot.EffectScene(position);
        _effectCount++;
        Window? overlay = null;
        bool released = false, shown = false;
        void Release()
        {
            if (released) return;
            released = true;
            _effectCount--;
        }
        try
        {
            var frames = await Task.Run(() => birth.Resolve(CharacterDir(name), mode, right, scene));
            if (frames == null || !AllowEffect || _mascot.CharacterName != name) return;
            var image = new Image { RenderTransformOrigin = new System.Windows.Point(.5, .5) };
            overlay = new Window
            {
                Owner = this, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None,
                AllowsTransparency = true, Background = System.Windows.Media.Brushes.Transparent,
                ResizeMode = ResizeMode.NoResize, IsHitTestVisible = false, Focusable = false, Content = image
            };
            overlay.SourceInitialized += (_, _) =>
            {
                var handle = new WindowInteropHelper(overlay).Handle;
                SetWindowLong(handle, -20, GetWindowLong(handle, -20) | 0x20 | 0x08000000);
            };
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
            var elapsed = Stopwatch.StartNew();
            void Tick()
            {
                double t = elapsed.Elapsed.TotalSeconds * Math.Clamp(_mascot.Speed, .5, 2);
                if (!AllowEffect || name != _mascot.CharacterName || t >= Math.Min(30, frames.Seconds))
                { overlay.Close(); return; }
                var pair = frames.At(t);
                bool direction = frames.FacesRight(t, right);
                if (pair.ReadyFrame(direction) is not { } frame) return;
                image.Source = SpriteFilter.Resolve(frame.Source, _settings.HqxScaling, scale, _settings.SmoothScaling);
                image.RenderTransform = direction && pair.RightIsMirror ? Flip : System.Windows.Media.Transform.Identity;
                overlay.Width = frame.Width * scale;
                overlay.Height = frame.Height * scale;
                var corner = frames.TopLeft(position, t, right, scale, frame.Width, frame.Height);
                overlay.Left = corner.X;
                overlay.Top = corner.Y;
            }
            overlay.Closed += (_, _) => { timer.Stop(); Release(); };
            timer.Tick += (_, _) => Tick();
            Tick();
            if (released) return;
            if (image.Source == null) { overlay.Close(); return; }
            overlay.Show();
            if (!released) { shown = true; timer.Start(); }
        }
        catch (Exception e) when (e is InvalidOperationException or System.IO.IOException or ArgumentException or
            System.ComponentModel.Win32Exception or NotSupportedException or UnauthorizedAccessException)
        {
            if (overlay?.IsVisible == true) overlay.Close();
        }
        finally { if (!shown) Release(); }
    }
}
