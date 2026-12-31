using NeuroPet.Core;
using MenuItem = System.Windows.Controls.MenuItem;

namespace NeuroPet.App;

public partial class MainWindow
{
    private string? _skit => _mascot.Skit;
    private MainWindow? _meetingWith, _waitingFor;
    private string? _jointClip;
    private bool _trackingTurtle;
    private long _meetUntil, _turtleRestUntil;
    private int _reunions;
    private PlayWindow? _throwCandidate;

    private CloneMode SplitMode => CloneVisit.Mode(Primary._settings, _clone != null,
        AdditionalPets.Count(p => p._clone != null), AdditionalPets.Count);

    private static readonly Dictionary<string, (string Label, string Clip)> Skits = new()
    {
        ["PullUpShimeji"] = ("Pull up a clone", "PullUpShimeji1"),
        ["Gymbag"] = ("Gym bag", "PullUpShimeji1"),
        ["Potion"] = ("Potion", "PullUpShimeji1"),
        ["NewClone"] = ("Fake split", "Divide1"),
        ["SplitIntoTwo"] = ("Split into two", "Divide1"),
        ["FrickOffAndDisappear"] = ("Taunt and fake split", "FrickYouAction"),
        ["SacrificeForInvasion"] = ("Clone invasion", "TheUltimateDivide"),
        ["EvilRepeatedlyDiesALot"] = ("Laugh and tumble", "LMAO"),
        ["Jumpscare"] = ("Surprise jump", "ThisIsNotJumping")
    };

    private IEnumerable<string> CharacterSkits()
    {
        string[] names = _mascot.CharacterName.Replace(" Classic", "") switch
        {
            "Eviling" => ["PullUpShimeji", "NewClone", "FrickOffAndDisappear", "SacrificeForInvasion",
                "EvilRepeatedlyDiesALot", "Jumpscare"],
            "Neuron" => ["Gymbag", "SplitIntoTwo"],
            "Weuron" => ["Potion", "SplitIntoTwo"],
            _ => []
        };
        return names.Where(n => _mascot.CanPerform(Skits[n].Clip));
    }

    private void AddSkits(MenuItem parent)
    {
        foreach (string name in CharacterSkits())
        {
            var item = new MenuItem { Header = Skits[name].Label };
            item.Click += (_, _) =>
            {
                _pendingSplit = null;
                if (!StartSkit(name)) ShowBubble(SkitBlockReason(name));
            };
            parent.Items.Add(item);
        }
        if (Primary._settings.TransientEffects && _mascot.HasEffect("CreateCursorThrowFromLeft"))
        {
            var preview = new MenuItem { Header = "Temporary pack effect", ToolTip = "Play the pack’s short effect without moving a window." };
            preview.Click += (_, _) =>
            {
                if (!AllowEffect || !_mascot.IsFree) return;
                bool left = _mascot.ActiveWindow is { } window ? window.Left > _mascot.Anchor.X : _mascot.LookRight;
                string cue = (Random.Shared.Next(2) == 0 ? "CreateCursorThrowFrom" : "CreateCursorRunAndThrowFrom")
                    + (left ? "Left" : "Right");
                if (_mascot.HasEffect(cue)) _mascot.Perform(cue);
            };
            parent.Items.Add(preview);
        }
        if (_mascot.CanPerform("SitAffordance"))
        {
            var ask = new MenuItem { Header = "Ask for hugs" };
            ask.Click += (_, _) =>
            {
                if (!SeekPartner("AskForHugs", false)) { _mascot.Perform("SitAffordance"); ShowBubble("Hug, please?"); }
            };
            parent.Items.Add(ask);
        }
    }

    private string SkitBlockReason(string name)
    {
        if (!CharacterSkits().Contains(name)) return "That's another pet's trick.";
        if (_mascot.CreatesClone(Skits[name].Clip) && CloneVisit.BlockReason(SplitMode) is { } reason) return reason;
        return "Try again when I'm free on the floor.";
    }

    private string RequestSkit(string name) => StartSkit(name) ? "Watch this!" : SkitBlockReason(name);

    internal bool StartSkit(string name)
    {
        if (!AvailableForPair || _skit != null || !Skits.TryGetValue(name, out var action) ||
            !CharacterSkits().Contains(name) || _mascot.Meeting || _mascot.Meal != null || _mascot.Tasting != null ||
            _mascot.IsAsleep || _mascot.GoingToSleep || !_mascot.IsOnGround(_mascot.Anchor) ||
            _mascot.Activity == "falling") return false;
        if (name == "Jumpscare") { _mascot.SurpriseJump(_scale); return true; }
        if (!_mascot.CreatesClone(action.Clip)) return _mascot.BeginSkit(name, action.Clip, _scale, null);
        var mode = SplitMode;
        if (CloneVisit.BlockReason(mode) != null || _gameMode || Resting) return false;
        return _mascot.BeginSkit(name, action.Clip, _scale, birth => SpawnSplit(birth, mode));
    }

    private IEnumerable<string> IdleOptions()
    {
        _throwCandidate = null;
        if (!AvailableForPair || _mascot.IsFollowing || _cloneUntil != null || _skit != null ||
            _mascot.IsSinging || Pets.Any(p => p._mascot.IsSinging || p._mascot.IsRps)) yield break;
        bool floor = Math.Abs(_mascot.Anchor.Y - _mascot.WorkArea.Bottom) <= 2;
        foreach (var skit in CharacterSkits())
        {
            if (!_mascot.CreatesClone(Skits[skit].Clip)) { yield return skit; continue; }
            if (_settings.AutoSplit && CloneVisit.BlockReason(SplitMode) == null &&
                (floor || skit == "SplitIntoTwo")) yield return skit;
        }
        if (_settings.AutoTransform && floor && (_mascot.CharacterName == "Neuron" ||
            _mascot.CharacterName == "Weuron" && _mascot.CanChangeBackAutomatically))
            yield return _mascot.CharacterName == "Neuron" ? "TransformIntoWeuron" : "TransformIntoNeuro";
        if (_settings.AutoSkits && _mascot.IsOnGround(_mascot.Anchor) && Environment.TickCount64 >= _turtleRestUntil)
        {
            if (Account == "Tuteling")
            {
                if (Primary._settings.Throwing && Present("sister")) yield return "AskToBeThrown";
            }
            else
            {
                string other = Account == "Eviling" ? "Neuron" : "Eviling";
                if (_mascot.CanPerform("SitAffordance") && Present(other)) yield return "AskForHugs";
                if (Partner(other, true) != null)
                {
                    if (_mascot.HasHug) yield return other == "Eviling" ? "HugEvil" : "HugNeuro";
                    if (Primary._settings.Throwing && _mascot.CanPerform("HurlAction")) yield return "HurlEvil";
                }
                if (_mascot.CanPerform("TutelBeingThrownAction"))
                {
                    if (FallingTurtle() != null) yield return "NoticeFallingTutel";
                    if (Primary._settings.Throwing && Partner("Tuteling", true) != null) yield return "ThrowTutel";
                }
            }
        }
        if (!floor || !Primary._settings.Throwing || !Primary._settings.AutoWindowThrows || !_mascot.ScanWindows || !_mascot.CanToss ||
            Environment.TickCount64 < _nextToss || _clickThrough || Primary._previousLedges != null) yield break;
        var target = PlayWindow.Capture(GetForegroundWindow());
        if (target == null || PlayedWindows.ContainsKey(target.Handle)) yield break;
        var w = target.Original(_mascot.DpiX, _mascot.DpiY);
        if (!WindowToss.Fits(_mascot.WorkArea, w, _scale)) yield break;
        string? side = _mascot.Anchor.X < w.Left ? "Left" : _mascot.Anchor.X > w.Right ? "Right" : null;
        if (side == null) yield break;
        _throwCandidate = target;
        yield return "ThrowIEFrom" + side;
        yield return "RunAndThrowIEFrom" + side;
    }

    private bool StartIdleBehavior(string name)
    {
        if (!Primary._settings.Throwing && name is "ThrowTutel" or "HurlEvil" or "AskToBeThrown") return false;
        if (Skits.ContainsKey(name)) return StartSkit(name);
        if (name.StartsWith("TransformInto")) { StartChange(false); return _mascot.IsChanging; }
        if (name.Contains("ThrowIEFrom"))
            return _throwCandidate != null && PlayWithWindow(_throwCandidate, name.StartsWith("Run"), true);
        if (name is "AskForHugs" or "AskToBeThrown") return _mascot.OfferPlay(name);
        return SeekPartner(name, true);
    }

    private bool Present(string role) => Pets.Any(p => p != this && p.IsVisible && !p.IsHiding &&
        p._clone == null && p._mascot.WorkArea == _mascot.WorkArea &&
        (role == "sister" ? p.Account != "Tuteling" : p.Account == role));

    private bool HasInvitation(string name) =>
        Partner(name == "ThrowTutel" ? "Tuteling" : name == "HugNeuro" ? "Neuron" : "Eviling", true)
            ?._mascot.Invitation != null;

    private MainWindow? Partner(string role, bool automatic) => Pets
        .Where(p => p != this && (role == "sister" ? p.Account != "Tuteling" : p.Account == role) &&
            p.AvailableForPair && p._skit == null && !p._mascot.Meeting && !p._mascot.IsFollowing && !p.ContextMenu.IsOpen &&
            !p._menuPressed && !p.HasConversation && p._cloneUntil == null && p._mascot.WorkArea == _mascot.WorkArea &&
            p._mascot.Meal == null && p._mascot.Tasting == null && !p._mascot.IsAsleep && !p.HasAudienceRole &&
            (!automatic || Environment.TickCount64 >= p._turtleRestUntil &&
                Math.Abs(p._mascot.Anchor.Y - _mascot.Anchor.Y) <= 4 && p._mascot.IsOnGround(p._mascot.Anchor) &&
                p._settings.AutoSkits && p._settings.AutoPlay && (p._mascot.IsFree || p._mascot.Invitation != null)))
        .OrderByDescending(p => p._mascot.Invitation != null)
        .ThenBy(p => Math.Abs(p._mascot.Anchor.X - _mascot.Anchor.X)).FirstOrDefault();

    private MainWindow? FallingTurtle() => Pets.Where(p => p != this && p._mascot.InTurtleFlight &&
        p._waitingFor == null && p._settings.AutoSkits && p._settings.AutoPlay && p.IsVisible &&
        !p._paused && !p._dragging && !p.ContextMenu.IsOpen && !p._menuPressed &&
        p._mascot.WorkArea == _mascot.WorkArea).MinBy(p => Math.Abs(p._mascot.Anchor.X - _mascot.Anchor.X));

    internal bool SeekPartner(string behavior, bool automatic)
    {
        if (!AvailableForPair || _mascot.Meeting || _skit != null) return false;
        if (!Primary._settings.Throwing && behavior is "ThrowTutel" or "AskToBeThrown" or "HurlEvil") return false;
        string role = behavior switch
        {
            "ThrowTutel" => "Tuteling", "AskToBeThrown" => "sister",
            _ => Account == "Eviling" ? "Neuron" : "Eviling"
        };
        bool tracking = behavior == "NoticeFallingTutel";
        var other = tracking ? FallingTurtle() : Partner(role, automatic);
        if (other == null) return false;
        var runner = behavior.StartsWith("Ask") ? other : this;
        var waiting = runner == this ? other : this;
        string clip = behavior switch
        {
            "ThrowTutel" or "AskToBeThrown" or "NoticeFallingTutel" => "TutelBeingThrownAction",
            "HurlEvil" => "HurlAction", _ => "HugAction"
        };
        if (clip == "HugAction" ? !runner._mascot.HasHug : !runner._mascot.CanPerform(clip)) return false;
        runner.ArrangeMeeting(waiting, behavior, clip, tracking);
        return true;
    }

    private void ArrangeMeeting(MainWindow waiting, string behavior, string clip, bool tracking = false, bool resume = false)
    {
        if (!resume)
        {
            _reunions = 0;
            _meetUntil = Environment.TickCount64 + (tracking ? 12000 : 60000);
        }
        _trackingTurtle = tracking;
        _meetingWith = waiting;
        _jointClip = clip;
        waiting._waitingFor = this;
        if (!tracking)
        {
            waiting._mascot.LookRight = _mascot.Anchor.X > waiting._mascot.Anchor.X;
            waiting._mascot.Meet(_mascot.Anchor.X, true, behavior);
        }
        _mascot.Meet(waiting._mascot.Anchor.X, false, behavior);
    }

    private void AdvanceMeeting()
    {
        if (_waitingFor != null && !_mascot.Meeting && !_mascot.InTurtleFlight) CancelMeeting();
        if (_meetingWith is not { } partner) return;
        if (!AvailableForPair || !_mascot.Meeting || Environment.TickCount64 >= _meetUntil || _gameMode ||
            Resting || _busy || _mascot.WorkArea != partner._mascot.WorkArea || partner._paused || !partner.IsVisible)
        { CancelMeeting(); return; }
        if (_trackingTurtle)
        {
            if (!partner._mascot.InTurtleFlight || partner._dragging || partner.ContextMenu.IsOpen || partner._menuPressed ||
                !_settings.AutoSkits || !_settings.AutoPlay || Memory.Silent(DateTimeOffset.Now))
            { CancelMeeting(); return; }
            _mascot.TrackPartner(partner._mascot.Anchor.X);
            if (!_mascot.ApproachingPartner || !partner._mascot.CatchTurtle(_mascot.Anchor)) return;
        }
        else
        {
            if (!partner.AvailableForPair || !partner._mascot.Meeting) { CancelMeeting(); return; }
            _mascot.TrackPartner(partner._mascot);
            partner._mascot.TrackPartner(_mascot);
            if (!_mascot.ApproachingPartner || !_mascot.ReadyToMeet || !partner._mascot.ReadyToMeet ||
                Math.Abs(_mascot.Anchor.Y - partner._mascot.Anchor.Y) > 4 ||
                Math.Abs(_mascot.Anchor.X - partner._mascot.Anchor.X) > 1) return;
        }
        var clip = _jointClip!;
        CancelMeeting();
        BeginPair(clip, partner, arrived: true);
    }

    private void CancelMeeting()
    {
        if (_waitingFor is { } runner) { runner.CancelMeeting(); return; }
        if (_meetingWith is not { } guest) return;
        guest._waitingFor = null;
        _meetingWith = null;
        _trackingTurtle = false;
        _jointClip = null;
        guest._mascot.EndMeeting();
        _mascot.EndMeeting();
    }
}
