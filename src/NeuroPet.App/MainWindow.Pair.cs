using System.Windows;
using Point = System.Windows.Point;

namespace NeuroPet.App;

public partial class MainWindow
{
    private MainWindow? _sceneHost, _sceneGuest;
    private string? _sceneClip;
    private bool AvailableForPair => !_mascot.IsCelebrating && !Leaving && !_mascot.IsLonely && _playingWindow == null && !IsHiding && IsVisible && !_paused && !_dragging && _sceneHost == null && _sceneGuest == null &&
        _mount == null && _rider == null && !_mascot.IsSinging && !_mascot.IsChanging && !_mascot.IsRps && !_mascot.InTurtleFlight && !_mascot.PosingForPhoto;

    private string PairBehavior(string clip) => clip switch
    {
        "HurlAction" => "HurlEvil",
        "TutelBeingThrownAction" => "ThrowTutel",
        _ => Account == "Eviling" ? "HugNeuro" : "HugEvil"
    };

    private string BeginPair(string clip, MainWindow? guest = null, bool arrived = false)
    {
        if (!AvailableForPair || _mascot.Meeting || _mascot.Meal != null || _mascot.Tasting != null ||
            _skit != null) return "I'm busy right now.";
        bool hug = clip == "HugAction";
        if (!hug && !Primary._settings.Throwing) return "Throwing is off in Settings.";
        string other = Account == "Eviling" ? "Neuron" : "Eviling";
        guest ??= Partner(other, false);
        if (guest == null || !guest.AvailableForPair)
        {
            if (!hug) return "I need a free partner.";
            _mascot.Hug(); return "Hugs!";
        }
        if (guest._mascot.WorkArea != _mascot.WorkArea || guest._mascot.Meeting ||
            guest._mascot.Meal != null || guest._mascot.Tasting != null || guest._mascot.IsAsleep)
            return "Let's wait until we're both free.";
        if (hug ? !_mascot.HasHug : !_mascot.CanPerform(clip))
            return "That move isn't available for this character.";
        if (!arrived)
        {
            ArrangeMeeting(guest, PairBehavior(clip), clip);
            return hug ? "Here I come!" : "Ready?";
        }
        if (!_mascot.StartSharedPose(clip)) return "I need somewhere to stand.";
        if (Math.Abs(guest._mascot.Anchor.X - _mascot.Anchor.X) > 1)
            _mascot.LookRight = guest._mascot.Anchor.X > _mascot.Anchor.X;
        _sceneClip = clip;
        _sceneGuest = guest;
        guest._sceneHost = this;
        guest.Sprite.Visibility = Visibility.Hidden;
        guest.Bubble.Visibility = Visibility.Collapsed;
        guest._mascot.WorkArea = _mascot.WorkArea;
        guest._mascot.Anchor = _mascot.Anchor;
        if (hug) { Heart(); guest._life.Touch(5); }
        return hug ? "Hugs!" : "Catch!";
    }

    private void AdvancePair(string? before)
    {
        if (_sceneGuest is not { } guest) return;
        if (_mascot.ActingTogether && !_mascot.IsOnGround(_mascot.Anchor))
        {
            string clip = _sceneClip!;
            bool recover = clip is "HugAction" or "HurlAction" && ++_reunions <= 6 &&
                Environment.TickCount64 < _meetUntil && !_paused && !guest._paused && guest.IsVisible &&
                !_dragging && !guest._dragging && !_gameMode && !Resting;
            EndPair(false, recover);
            if (recover) ArrangeMeeting(guest, PairBehavior(clip), clip, resume: true);
            return;
        }
        if (_mascot.ActingTogether) return;
        if (before != _sceneClip) { EndPair(false); return; }
        bool turtle = _sceneClip == "TutelBeingThrownAction";
        EndPair(_sceneClip != "HugAction");
        if (turtle) _mascot.Perform("TutelBeingThrownAction2");
    }

    private void EndPair(bool toss, bool recover = false)
    {
        if (_sceneGuest is not { } guest) return;
        bool hurl = toss && _sceneClip == "HurlAction";
        _sceneGuest = null;
        _sceneClip = null;
        guest._sceneHost = null;
        guest.Sprite.Visibility = Visibility.Visible;
        _mascot.LeaveSharedPose();
        int direction = _mascot.LookRight ? 1 : -1;
        var area = _mascot.WorkArea;
        guest._mascot.WorkArea = area;
        if (recover)
        {
            guest._mascot.Anchor = _mascot.Anchor;
            return;
        }
        guest._mascot.Anchor = toss ? _mascot.Anchor :
            new Point(Math.Clamp(_mascot.Anchor.X + direction * 82 * _scale, area.Left, area.Right), _mascot.Anchor.Y);
        if (hurl)
        {
            _mascot.Recoil(-direction, false, _scale);
            guest._mascot.Recoil(direction, true, guest._scale);
        }
        else if (toss)
        {
            guest._turtleRestUntil = Environment.TickCount64 + 20000;
            guest._mascot.LaunchTurtle(direction, guest._scale);
        }
        else guest._mascot.ReleaseDrag();
        if (toss && !Memory.Silent(DateTimeOffset.Now)) guest.SayCategory(guest._life.Thrown(DateTimeOffset.Now, Primary._settings));
    }
}
