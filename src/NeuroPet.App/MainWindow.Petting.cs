using System.Windows;
using System.Windows.Media;
using NeuroPet.Core;
using Point = System.Windows.Point;
using Forms = System.Windows.Forms;

namespace NeuroPet.App;

public partial class MainWindow
{
    private HeadStroke? _hand;
    private Point _strokeOrigin;
    private long _repeatUntil;
    private long _nextHandSample;

    private void DetachForDrag()
    {
        CancelMeeting();
        StopRide();
        EndPair(false);
    }

    private bool HitHead(Point imagePoint)
    {
        if (_lastPair is not { } frame || _scale <= 0) return false;
        // WPF's image-local coordinates already undo the sprite transform.
        var (head, pose) = PetData.Head(_mascot.CharacterName, frame.Name);
        if (pose != 'K' && !_mascot.CurrentOnGround && _mascot.BorderPhase == null) return false;
        return HeadStroke.Hit(head, new Point(imagePoint.X / _scale, imagePoint.Y / _scale),
            Environment.TickCount64 <= _repeatUntil, Account == "Tuteling");
    }

    private (Point Local, Rect Image, Rect Head, Rect Shell, char Pose) HandGeometry(Point imagePoint)
    {
        var frame = _lastPair!;
        var image = new Rect(0, 0, PetImage.Width / _scale, PetImage.Height / _scale);
        var (head, pose) = PetData.Head(_mascot.CharacterName, frame.Name);
        head.Intersect(image);
        var shell = Account == "Tuteling" ? PetData.ShellBounds(frame.Name) : Rect.Empty;
        Point local = new(imagePoint.X / _scale, imagePoint.Y / _scale);
        if (frame.RightIsMirror && _mascot.LookRight)
        {
            local.X = image.Width - local.X;
            if (!head.IsEmpty) head.X = image.Width - head.Right;
            if (!shell.IsEmpty) shell.X = image.Width - shell.Right;
        }
        return (local, image, head, shell, pose);
    }

    private void BeginStroke(Point point)
    {
        var (local, image, _, shell, pose) = HandGeometry(point);
        long now = Environment.TickCount64;
        bool peeking = !shell.IsEmpty && (_mascot.Activity == "petted" || _mascot.Sliding) &&
            !_lastPair!.Name.Contains("1pat", StringComparison.Ordinal);
        _strokeOrigin = local;
        _nextHandSample = now + 40;
        _hand = new HeadStroke(local, image, shell, now, peeking);
        if (_sceneGuest == null && _mount == null && _rider == null && _skit == null && _playingWindow == null)
            _mascot.BeginStroke(_hand, pose);
    }

    private void EndStroke(bool linger)
    {
        _hand?.Release();
        _hand = null;
        _stroking = false;
        _flick = null;
        _repeatUntil = linger ? Environment.TickCount64 + HeadStroke.LingerMs : 0;
    }

    private void SampleStroke()
    {
        long now = Environment.TickCount64;
        if (_hand is not { } hand || now < _nextHandSample || _lastPair == null) return;
        _nextHandSample = now + 40;
        var cursor = Forms.Cursor.Position;
        var screen = new Point(cursor.X, cursor.Y);
        var dpi = VisualTreeHelper.GetDpi(this);
        double dx = (screen.X - _pressScreen.X) / dpi.DpiScaleX;
        double dy = (screen.Y - _pressScreen.Y) / dpi.DpiScaleY;
        var (local, image, head, shell, _) = HandGeometry(PetImage.PointFromScreen(screen));
        hand.Sample(now, new Point(_strokeOrigin.X + dx / _scale, _strokeOrigin.Y + dy / _scale),
            local, image, head, shell);
        if (hand.EmitHeart(Random.Shared)) Heart();
        if (!hand.Pulled || _mascot.IsChanging) return;
        EndStroke(false);
        DetachForDrag();
        // A stationary hold can catch Tutel while peeking from the shell.
        _mascot.DragTo(_pressAnchor);
        MoveHeldPet(screen, dpi, dx, dy);
    }
}
