using System.Windows;
using NeuroPet.Core;
using Point = System.Windows.Point;

namespace NeuroPet.App;

public partial class MainWindow
{
    private ShellFlick? _flick;
    private Point _shellFrom;
    private long _hitUntil;
    private int _shellEvent;

    private void BeginFlick(Point head)
    {
        _flick = null;
        if (!_stroking || _mascot.CharacterName != "Tuteling" || !Primary._settings.ShellSlide ||
            !_mascot.CurrentOnGround || _mascot.CurrentFramePair() is not { } frame) return;
        var bounds = PetData.ShellBounds(frame.Name);
        if (bounds.IsEmpty) return;
        _shellFrom = new Point(head.X / _scale, head.Y / _scale);
        if (_mascot.LookRight && frame.RightIsMirror)
        {
            double width = PetImage.Width / _scale;
            _shellFrom.X = width - _shellFrom.X;
            bounds.X = width - bounds.Right;
        }
        _flick = new ShellFlick(_shellFrom, bounds, Environment.TickCount64);
    }

    private bool TryFlick(double dx, double dy, bool released)
    {
        if (_flick == null) return false;
        double push = _flick.Push(new Point(_shellFrom.X + dx / _scale, _shellFrom.Y + dy / _scale),
            Environment.TickCount64, released);
        if (push == 0) return false;
        bool wasDragging = _dragging;
        _dragging = false;
        if (!StartShellSlide(push * _scale)) { _dragging = wasDragging; return false; }
        _flick = null;
        EndStroke(false);
        _dragging = false;
        CancelClicks();
        ReleaseMouseCapture();
        return true;
    }

    internal bool StartShellSlide(double push, bool announce = true)
    {
        if (!Primary._settings.ShellSlide || !AvailableForPair || _mascot.Meal != null || _mascot.Tasting != null ||
            _mascot.Meeting || _skit != null || _gameMode || Resting ||
            !_mascot.PushShell(push, _scale, MeetShell)) return false;
        _shellEvent++;
        _life.Touch();
        if (announce && Random.Shared.NextDouble() < .6) ShellLine("slide.start", 0);
        return true;
    }

    private async void ShellLine(string topic, int delay)
    {
        int generation = _shellEvent;
        if (delay > 0) await Task.Delay(delay);
        if (_shellEvent == generation && IsLoaded && IsVisible && !_gameMode && !_busy && !_paused &&
            !_dragging && !_locked && !Memory.Silent(DateTimeOffset.Now) && !_mascot.IsSinging)
            SayCategory(topic);
    }

    private double MeetShell(double x, double velocity)
    {
        long now = Environment.TickCount64;
        foreach (var target in Pets)
        {
            if (target == this || target._hitUntil > now || !target.AvailableForPair || target._mascot.Meeting ||
                target._mascot.WorkArea != _mascot.WorkArea || !target._mascot.CurrentOnGround ||
                Math.Abs(target._mascot.Anchor.Y - _mascot.Anchor.Y) > 12 * _scale) continue;
            double distance = (target._mascot.Anchor.X - x) * Math.Sign(velocity);
            if (distance < 0 || distance > 62 * _scale + Math.Abs(velocity) * .5) continue;
            bool free = target._mascot.IsFree && !target._mascot.PursuingSnack && target._skit == null &&
                !target.HasConversation && !target.ContextMenu.IsOpen && !target._menuPressed;
            if (target.Account == "Tuteling")
            {
                if (!free || !target.StartShellSlide(velocity * .8, false)) continue;
                target._hitUntil = now + 1500;
                return velocity * .2;
            }
            target._hitUntil = now + 1500;
            if (free)
            {
                double jump = Math.Min(7, 2 + Math.Abs(velocity) / _scale * .2);
                target._mascot.ReleaseDrag(Math.Sign(velocity) * jump * _scale * 25, -325 * _scale);
                target._life.Touch();
                target._shellEvent++;
                target.ShellLine("slide.hit", 350);
            }
            return velocity * -.62;
        }
        return velocity;
    }
}
