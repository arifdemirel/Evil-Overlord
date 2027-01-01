using System.IO;
// Ported from original Mascot.java (simplified): the anchor is the pet's
// position; the window is drawn at anchor - image centre. One action at a
// time; when it ends, pick the next. Default cycle: Stay -> walk along the
// floor -> walk off the edge -> Fall -> land -> Stay, occasionally Jump.
using System.Windows;
using NeuroPet.Core.Actions;
using NeuroPet.Core.Image;

namespace NeuroPet.Core;

public sealed class Mascot : IGround
{
    public Point Anchor { get; set; }
    public bool LookRight { get; set; }
    public Rect WorkArea { get; set; }
    private BehaviorWeights _behaviors = new();
    private string? _previous;
    private Point _cursor;
    public bool CanClimb { get; private set; }
    public bool AutoClimb { get; set; } = true;
    public bool AutoCharacterMoves { get; set; }
    public Func<IEnumerable<string>>? ExtraBehaviors { get; set; }
    public Func<string, bool>? StartBehavior { get; set; }
    public bool LifeEnabled { get; set; } = true;
    public (double Mood, int Affinity, double Boredom, bool Sulking) Life { get; set; } = (60, 50, 0, false);
    public Rect? ActiveWindow { get; set; }
    public bool IsOnLedge => _ledges != null && Math.Abs(Anchor.Y - WorkArea.Bottom) > 2 && IsOnGround(Anchor);
    public bool UseOriginalDurations { get; set; }
    public ActivityLevel Level { get => _behaviors.Level; set => _behaviors.Level = value; }
    public Func<string, bool>? Invited { get => _behaviors.Invited; set => _behaviors.Invited = value; }
    private long _formSince;
    public bool CanChangeBackAutomatically => ActivityRules.CanChangeBack(Environment.TickCount64 - _formSince);
    private bool _cursorKnown;
    private double _characterCooldown;
    private static readonly IReadOnlyDictionary<string, string> IdleMoves = new Dictionary<string, string>
    {
        ["FrickYou"] = "FrickYouAction", ["HeartHeartHeart"] = "HeartHeartHeartAction",
        ["Wink"] = "Wink", ["MagicTrick"] = "MagicTrickAction"
    };
    public string? BorderPhase => (_action as BorderAction)?.Phase ?? (_action as WindowClimbAction)?.Phase;
    public bool Jumping => _action is JumpAction;
    public bool IsFree => _action is StayAction or MoveAction or SurfaceRoutine { Grounded: true } or ErrandAction { Snack: true };
    public bool Sliding => _action is ShellSlideAction;
    public bool IsTipsyWalking => _action is TipsyAction;
    public bool IsOnErrand => _action is ErrandAction;
    public bool ChasingCursor => _action is CursorChaseAction;
    internal Point CursorPosition => _cursor;
    private MAction? _sleep, _yawn;
    private FallAction? _sleepDescent;
    public bool GoingToSleep => _sleepDescent != null && _action == _sleepDescent;
    public string Activity
    {
        get
        {
            if (_action is DraggedAction) return "dragged";
            if (_action is PatAction) return "petted";
            if (InTurtleFlight || _action is SequenceAction { Current: PackFall or LaunchPose }
                or PartnerAction { InFlight: true }) return "falling";
            if (Sliding) return "slide";
            if (IsAsleep) return "sleep";
            if (PosingForPhoto) return "photo";
            if (IsSinging) return "sing";
            if (IsListening) return "sit";
            if (IsOnErrand && !PursuingSnack || IsFollowing || ChasingCursor) return "mouse";
            if (Meal != null || Tasting != null || CookieChase != null || PursuingSnack) return "cookie";
            if (_action is TossAction) return "carry";
            if (BorderPhase is "grabCeiling" or "ceiling") return "ceiling";
            if (BorderPhase is "grabWall" or "wall") return "wall";
            if (_action is FallAction or JumpAction or SurfaceRoutine { Current: FallAction } || BorderPhase == "jump") return "falling";
            if (_action.Frames is { } pose)
            {
                if (_action is DanceAction || pose == _frames["dance"] || IsLonely) return "dance";
                if (pose == _frames["hug"]) return "hug";
                if (pose == _frames["lie"]) return "lie";
                if (pose == _frames["pat"] || pose.ActionName.EndsWith("Blush")) return "petted";
                if (pose.ActionName == "SitAffordance") return "askhug";
                if (IsDangling || IsOnLedge && _action is not SurfaceRoutine { Current: MoveAction }) return "perch";
                if (pose == _frames["sit"] || pose == _frames["lookAtMouse"] || pose.ActionName is "SitWithLegsUp" or "SitWithLegsDown") return "sit";
            }
            if (_action is MoveAction or SurfaceRoutine { Current: MoveAction } || BorderPhase == "approach") return "walk";
            return CurrentOnGround && Math.Abs(WorkArea.Bottom - Anchor.Y) > 2 ? "window" : "stand";
        }
    }

    public bool IsYawning => _yawn != null && _action == _yawn;
    public bool IsAsleep => _sleep != null && _action == _sleep;
    public bool IsLonely => _action is LonelyAction;
    public bool Focusing { get; set; }
    public bool IsFollowing { get; private set; }
    public bool IsDangling => DisplayFrames()?.ActionName is "SitAndDangleLegs" or "PatHigh";
    public bool CurrentOnGround { get; private set; } = true;

    private MAction _action;
    private (MAction Action, HeadStroke Hand, FrameSet Frames)? _grip;
    private MAction? _singAction, _putMicAway;
    private volatile List<Rect> _windows = new();
    private List<Rect>? _ledges;
    private List<Rect> _platforms => _ledges ?? _windows;

    // Match scrolling in window-local coordinates, then move the pet in desktop coordinates.
    public void SetLedges(List<Rect>? next, Vector windowMotion = default, IReadOnlyDictionary<Rect, Rect>? tracked = null)
    {
        var previous = _ledges;
        _ledges = next;
        if (previous == null || InHidingPose || _action is not (StayAction or MoveAction or DanceAction or SurfaceRoutine { Grounded: true } or PerformAction or SkitAction or PatAction or MealAction or ShellSlideAction or PartnerAction { Settled: true } or PartnerAction { HeadingToEdge: true } or CursorChaseAction { AtEdge: true }) ||
            IsSinging || Math.Abs(Anchor.Y - WorkArea.Bottom) <= 2) return;
        var floor = previous.FirstOrDefault(p => Math.Abs(Anchor.Y - p.Top) <= 2 &&
            Anchor.X >= p.Left && Anchor.X <= p.Right);
        if (floor.Width == 0) return;
        Rect expected = floor;
        expected.Offset(windowMotion);
        Rect moved = next == null ? default :
            tracked != null && tracked.TryGetValue(floor, out var target) && next.Contains(target)
                ? target : LedgeDetector.Match(expected, next);
        if (moved.Width > 0)
        {
            double shift = moved.X - floor.X;
            Anchor = new Point(Anchor.X + shift, moved.Top);
            if (_action is SurfaceRoutine routine) routine.Shift(shift);
            else if (_action is CursorChaseAction chase) chase.Shift(shift);
            else if (_action is PartnerAction partner) partner.Shift(shift);
            else if (_action is MoveAction move) move.Shift(shift);
        }
        // A large sideways displacement is a new ledge, even if it still
        // supports the pet. Recalculate the edge before committing to a jump.
        else if (_action is PartnerAction { HeadingToEdge: true } moving) moving.ResetExit();
        else if (_action is CursorChaseAction { AtEdge: true } leaving) leaving.ResetExit(this);
        else if (_action is not PartnerAction && !ActingTogether && !ChasingCursor && !IsOnGround(Anchor)) ReleaseDrag(_action is ShellSlideAction slide ? slide.Velocity * 25 : 0);
    }

    internal LedgeExit? ExitToward(double x, Random? random = null)
    {
        if (Math.Abs(Anchor.Y - WorkArea.Bottom) <= 2) return null;
        var support = _platforms.FirstOrDefault(p => Math.Abs(p.Top - Anchor.Y) <= 2 &&
            Anchor.X >= p.Left + 4 && Anchor.X <= p.Right - 4);
        return LedgeExit.Plan(WorkArea, support, Anchor.X, x, random ?? _rng);
    }

    internal bool HeadingToPartnerEdge => _action is PartnerAction { HeadingToEdge: true };

    public bool JumpToLedge()
    {
        if (_ledges is not { Count: > 0 }) return false;
        var target = _ledges.MinBy(p => Math.Abs(p.Left + p.Width / 2 - Anchor.X) + Math.Abs(p.Top - Anchor.Y));
        JumpTo(new Point(target.X + target.Width / 2, target.Y));
        return true;
    }
    public double DpiX { get; set; } = 1;
    public double DpiY { get; set; } = 1;
    public bool ScanWindows { get; set; } = true;
    private double _scanTimer;
    private volatile bool _scanRunning;
    private int _preloadVersion;
    private readonly Random _rng = new();
    private readonly Dictionary<string, FrameSet?> _frames = new();
    private IReadOnlyDictionary<string, FrameSet>? _catalog;

    public string CharacterName { get; private set; } = "Neuron";
    public double Speed { get; set; } = 1.0;
    public double MotionScale { get; set; } = 1.0;

    public FrameMode Frames { get; set; }
    public Mascot(Rect workArea, string characterDir, FrameMode mode = FrameMode.Smooth)
    {
        Frames = mode;
        WorkArea = workArea;
        Anchor = new Point(workArea.X + workArea.Width / 2, workArea.Bottom);
        LoadCharacter(characterDir);
    }
    public void CancelPreloading() { System.Threading.Interlocked.Increment(ref _preloadVersion); }

    [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(_action))]    
    public void LoadCharacter(string characterDir)
    {
        var preloadVersion = System.Threading.Interlocked.Increment(ref _preloadVersion);
        var character = Path.GetFileName(characterDir.TrimEnd(Path.DirectorySeparatorChar));
        if (CharacterName != character) _formSince = Environment.TickCount64;
        CharacterName = character;
        var weights = BehaviorWeights.Load(characterDir);
        weights.Level = Level;
        weights.Invited = Invited;
        _behaviors = weights;
        _previous = null;
        _userDrop = null;
        _photoAction = null;
        _celebrationPlace = null;
        _celebrationPose = null;
        _rpsPlace = null;
        _sharedPose = null;
        _lowerArms = null;
        CarryPose = null;
        _characterCooldown = 0;
        _cursorKnown = false;
        IsFollowing = false;
        string[] moves = [
            "CreateCursorThrowFromLeft", "CreateCursorThrowFromRight",
            "CreateCursorRunAndThrowFromLeft", "CreateCursorRunAndThrowFromRight",
            "FallWithIe", "WalkWithIe", "RunWithIe", "ThrowIe", "PullUpShimeji1", "PullUpShimeji2", "BeginDivides",
            "ThisIsNotJumping", "HurledBounce", "HurledSprawlAction", "HurledSprawlActionBlush", "HurledKnockback",
            "HurledKnockback2", "HurlKnockback", "ThrownAndFly", "ThrownAndFly2", "SitAffordance", "RunAffordance", "RunAffordance2", "RunToThrowTutel", "RunToThrow",
            "PatHigh", "Drowsy", "SitBlush", "SprawlActionBlush", "SitAndLookUp", "SitWithLegsUp", "SitWithLegsDown",
            "TutelBeingThrownAction", "TutelBeingThrownAction2", "HurlAction", "FrickYouAction", "LMAO",
            "HeartHeartHeartAction", "MagicTrickAction", "Divide1", "DivideBounce", "Tripping", "Resisting", "TheUltimateDivide", "Drunk"
        ];
        _catalog = FrameSet.LoadActions(characterDir, Frames, [..moves, "Wink",
            "ClimbWall", "ClimbCeiling", "GrabWall", "GrabCeiling", "Run", "Dash", "SitAndLookAtMouse", "Creep", "Sprawl", "SitAndDangleLegs", "Bouncing",
            "Stand", "Walk", "Falling", "Jumping", "Pinched", "StandingBlush", "StandActionBlush",
            "TransformIntoWeuron", "TransformIntoNeuro", "TransformIntoVedal", "TransformedIn", "CarryAction", "ListenAction",
            "DanceAction", "LonelyAction", "PhotoAction", "RpsAction", "YawnAction", "Asleep", "HugAction", "SnackAction", "WantAction", "Sit", "SlideAction"]);
        var clips = _catalog;
        FrameSet? Clip(string name, params string[] fallback) =>
            clips.GetValueOrDefault(name) ?? FrameSet.Load(characterDir, fallback) ?? _frames["stay"];

        _frames["stay"] = clips.GetValueOrDefault("Stand") ?? FrameSet.Load(characterDir, "shime1.png", "stay", "shime", "beg");
        _frames["walk"] = Clip("Walk", "walk", "run");
        CanClimb = clips.ContainsKey("ClimbWall") && clips.ContainsKey("ClimbCeiling");
        _frames["approach"] = clips.GetValueOrDefault("Run") ?? _frames["walk"];
        _frames["dash"] = clips.GetValueOrDefault("Dash") ?? _frames["approach"];
        _frames["lookAtMouse"] = clips.GetValueOrDefault("SitAndLookAtMouse");
        _frames["Wink"] = clips.GetValueOrDefault("Wink");
        _frames["grabWall"] = Clip("GrabWall");
        _frames["wall"] = Clip("ClimbWall");
        _frames["grabCeiling"] = Clip("GrabCeiling");
        _frames["ceiling"] = Clip("ClimbCeiling");
        _frames["crawl"] = Clip("Creep");
        _frames["lie"] = Clip("Sprawl");
        _frames["dangle"] = Clip("SitAndDangleLegs");
        _frames["land"] = Clip("Bouncing");
        _frames["fall"] = Clip("Falling", "tw_fall", "run");
        _frames["jump"] = Clip("Jumping", "tw_jump", "run");
        _frames["drag"] = Clip("Pinched", "tw_held", "beg");
        _frames["sing"] = FrameSet.Load(characterDir, "sing");
        _frames["dance"] = Clip("DanceAction", "dance");
        _frames["pat"] = clips.GetValueOrDefault("StandActionBlush") ?? Clip("StandingBlush", "pat_s", "beg");
        _snacks = clips.Where(kv => kv.Key.StartsWith("snack-")).ToDictionary();
        _frames["eat"] = Clip("SnackAction", "eat");
        _frames["hug"] = Clip("HugAction", "hug");
        _frames["yawn"] = Clip("YawnAction", "yawn");
        _frames["sleep"] = Clip("Asleep", "yawn");
        _frames["sit"] = Clip("Sit");
        _frames["slide"] = Clip("SlideAction", "slide");
        _frames["listen"] = clips.GetValueOrDefault("ListenAction");
        _frames["carry"] = clips.GetValueOrDefault("CarryAction");
        _frames["change"] = clips.GetValueOrDefault("TransformIntoWeuron") ?? clips.GetValueOrDefault("TransformIntoNeuro")
            ?? clips.GetValueOrDefault("TransformIntoVedal");
        _frames["arrival"] = clips.GetValueOrDefault("TransformedIn");
        _frames["photoRole"] = clips.GetValueOrDefault("PhotoAction");
        _frames["rpsRole"] = clips.GetValueOrDefault("RpsAction");
        _frames["lonely"] = clips.GetValueOrDefault("LonelyAction") is { Role: { } role } dance &&
            dance.Frames.Count == role.Walk + role.Run + 33 ? dance : FrameSet.Load(characterDir, "lonely");
        _frames["photo"] = FrameSet.Load(characterDir, "photo");
        _frames["bet"] = FrameSet.Load(characterDir, "bet");
        _frames["rps"] = FrameSet.Load(characterDir, "rps");
        _frames["wink"] = Clip("Wink", "wink", "tw_wink", "shime1w");
        _singAction = null;
        _action = new StayAction(_frames["stay"], 2);
        _action.Start();
        foreach (string key in moves) _frames[key] = clips.GetValueOrDefault(key);
        // Warm only the first frame of common motion at startup. Full action
        // sequences are preloaded by PrepareCurrentAction when they are used.
        string[] common = ["stay", "walk", "fall", "land", "drag", "pat", "sit", "approach"];
        var framesToWarm = common.Select(key => _frames[key]).OfType<FrameSet>().Distinct().ToArray();
        _ = Task.Run(() =>
        {
            foreach (var pair in framesToWarm.Select(set => set.Frames.FirstOrDefault()).OfType<ImagePair>().Distinct())
            {
                if (Volatile.Read(ref _preloadVersion) != preloadVersion) return;
                pair.Preload();
            }
        });
    }

    // A requested split can follow a fall or a shared pose. Leave the wall
    // without turning the descent into a user throw.
    public bool DescendForSplit(bool floorOnly)
    {
        if (BorderPhase == null && (!floorOnly || !IsOnGround(Anchor) ||
            Math.Abs(Anchor.Y - WorkArea.Bottom) <= 2 || !IsFree || PursuingSnack)) return false;
        Anchor = new Point(Math.Clamp(Anchor.X + (BorderPhase is "wall" or "grabWall" ?
            (LookRight ? -2 : 2) : 0), WorkArea.Left, WorkArea.Right), Math.Min(WorkArea.Bottom, Anchor.Y + 4));
        ReleaseDrag();
        return true;
    }

    public string? Skit => (_action as SkitAction)?.Name;
    internal bool OwnsSkit(SkitAction action) => ReferenceEquals(action, _action);

    public Action<TransientBirth>? EmitEffect { get; set; }
    public EffectScene EffectScene(Point origin) => new(origin, _cursor, WorkArea, ActiveWindow);
    public bool HasEffect(string clip) => _frames.GetValueOrDefault(clip)?.Effect != null;

    public bool CreatesClone(string clip) => _frames.GetValueOrDefault(clip)?.Birth != null;

    public bool BeginSkit(string name, string clip, double scale, Action<CloneBirth>? spawn)
    {
        if (!IsOnGround(Anchor) || Skit != null || _frames.GetValueOrDefault(clip) is not { } first ||
            first.Birth != null && spawn == null ||
            first.Birth is { PulledUp: true } && Math.Abs(Anchor.Y - WorkArea.Bottom) > 2) return false;
        FrameSet? next = name switch
        {
            "FrickOffAndDisappear" => _frames.GetValueOrDefault("Divide1"),
            "SacrificeForInvasion" => _frames.GetValueOrDefault("BeginDivides"),
            _ => null
        };
        if (name is "FrickOffAndDisappear" or "SacrificeForInvasion" &&
            (next == null || (next.Birth != null) != (first.Birth != null))) return false;
        _action = new SkitAction(name, first, next, scale, spawn);
        return true;
    }

    public void CancelSplit()
    {
        if (_action is not SkitAction { Breeds: true }) return;
        if (IsOnGround(Anchor)) _action = new StayAction(_frames["stay"], .7);
        else ReleaseDrag();
    }

    public string? Performing => _action is PerformAction ? _action.Frames?.ActionName : null;
    public bool CanPerform(string name) => _frames.TryGetValue(name, out var frames) && frames != null;
    internal bool TryIdleCharacterMove(string behavior)
    {
        if (!AutoCharacterMoves || Focusing || IsFollowing || _characterCooldown > 0 ||
            !IsOnGround(Anchor) || !IdleMoves.TryGetValue(behavior, out string? move) ||
            !CanPerform(move)) return false;
        if (!Perform(move)) return false;
        _characterCooldown = 15;
        return true;
    }
    private bool CanChase => !Focusing && !IsChanging && !IsSinging && !IsRps && !IsAsleep && !GoingToSleep &&
        !PosingForPhoto && !Meeting && !ActingTogether && !IsLonely && Skit == null && !InTurtleFlight &&
        _action is not (DraggedAction or TossAction) && Meal == null && Tasting == null;

    public bool ChaseCursor(bool requested = false)
    {
        if ((!requested && !AutoCharacterMoves) || !CanChase || IsFollowing || !_cursorKnown ||
            !WorkArea.Contains(_cursor) || WorkArea.Width < 10 || !IsOnGround(Anchor) && BorderPhase == null) return false;
        return BeginChase(0, 0, 0);
    }

    // A summon can also bring a pet from another screen or out of hiding.
    // Keep ordinary chases local and leave ongoing throws alone.
    public bool CanSummon => CanChase && _userDrop != _action && !PursuingSnack && !IsOnErrand &&
        (IsOnGround(Anchor) || BorderPhase != null || _action is FallAction { Generation: < 0 });

    public bool Summon(Rect area, Point cursor, int index, int count, double spacing = 110)
    {
        if (!CanSummon || area.Width < 10 || area.Height <= 0 || !double.IsFinite(spacing) || spacing <= 0 || index < 0 || index >= count) return false;
        if (WorkArea != area)
        {
            WorkArea = area;
            _ledges = null;
            _windows = new();
            Anchor = new Point(Math.Clamp(Anchor.X, area.Left, area.Right), Math.Clamp(Anchor.Y, area.Top, area.Bottom));
        }
        IsFollowing = false;
        FacePoint(cursor);
        return BeginChase(index, count, spacing);
    }

    private bool BeginChase(int index, int count, double spacing)
    {
        if (BorderPhase is "wall" or "grabWall")
            Anchor = new Point(Math.Clamp(Anchor.X + (LookRight ? -1 : 1), WorkArea.Left, WorkArea.Right), Anchor.Y);
        else if (BorderPhase is "ceiling" or "grabCeiling")
            Anchor = new Point(Anchor.X, Math.Min(WorkArea.Bottom, Anchor.Y + 1));
        CurrentOnGround = IsOnGround(Anchor);
        _action = new CursorChaseAction(this, _frames, _rng, index, count, spacing);
        _previous = "ChaseMouse";
        return true;
    }
    public bool Perform(string name)
    {
        if (!_frames.TryGetValue(name, out var frames) || frames == null) return false;
        _action = new PerformAction(frames, frames.Seconds / Math.Max(.1, Speed));
        return true;
    }
    private PerformAction ClipStep(string clip, double? seconds = null)
    {
        var set = _frames.GetValueOrDefault(clip) ?? _frames["stay"];
        return new PerformAction(set, (seconds ?? set?.Seconds ?? .3) / Math.Max(.1, Speed));
    }

    private void SplitOffset(double x, double y)
    {
        Anchor = new Point(Math.Clamp(Anchor.X + x, WorkArea.Left, WorkArea.Right),
            Math.Clamp(Anchor.Y + y, WorkArea.Top, WorkArea.Bottom));
    }

    // Breed mirrors the birth offset with the parent. The subsequent
    // Offset in the parent's own XML sequence uses desktop coordinates.
    public void LaunchClone(bool facingRight, bool pulledUp, bool invasion, double scale)
    {
        var clip = invasion ? "TheUltimateDivide" : pulledUp ? "PullUpShimeji1" : "Divide1";
        if (_frames.GetValueOrDefault(clip)?.Birth is { } birth) LaunchClone(facingRight, birth, scale);
    }

    public void LaunchClone(bool facingRight, CloneBirth birth, double scale)
    {
        bool pulledUp = birth.PulledUp;
        LookRight = facingRight;
        int facing = facingRight ? 1 : -1;
        bool witch = CharacterName.StartsWith("Weuron");
        SplitOffset(-facing * birth.X * scale, birth.Y * scale);
        int direction = facing * (witch ? -1 : 1) * (pulledUp ? -1 : 1);
        SplitFall(direction, pulledUp, scale);
    }

    private void SplitFall(int direction, bool pulledUp, double scale)
    {
        string bounce = pulledUp ? (CharacterName.StartsWith("Weuron") ? "land" : "DivideBounce")
            : CharacterName.StartsWith("Eviling") ? "HurledBounce" : "land";
        _action = new SequenceAction(new PackFall(_frames["fall"], direction * 10 * scale,
            (pulledUp ? -40 : -5) * scale, scale),
            ClipStep(CanPerform(bounce) ? bounce : "land"));
    }

    public void FinishSplit(bool pulledUp, double scale, bool invasion = false)
    {
        int direction = LookRight ? 1 : -1;
        bool witch = CharacterName.StartsWith("Weuron");
        if (pulledUp)
        {
            if (witch) direction *= -1;
            _action = new SequenceAction(new LaunchPose(_frames["PullUpShimeji2"], LookRight, scale),
                new PackFall(_frames["fall"], direction * 20 * scale, 0, scale),
                ClipStep(!witch && CanPerform("HurledBounce") ? "HurledBounce" : "land"), ClipStep("lie", 1.6));
            return;
        }
        if (invasion)
        {
            SplitOffset(-16 * scale, -96 * scale);
            SplitFall(direction, false, scale);
            return;
        }
        SplitOffset(16 * scale, 0);
        LookRight = !LookRight;
        if (witch) _action = new StayAction(_frames["stay"], .6);
        else SplitFall(-direction, false, scale);
    }

    public void Recoil(int direction, bool thrown, double scale = 1)
    {
        // The partners face one another through the contact pose, then turn
        // with the direction of flight. Only Evil gets the long second arc.
        LookRight = direction < 0;
        var kick = new LaunchPose(_frames[thrown ? "HurledKnockback" : "HurlKnockback"], LookRight, scale);
        var land = ClipStep(CanPerform("HurledBounce") ? "HurledBounce" : "land");
        var rest = ClipStep(thrown && CanPerform("HurledSprawlAction") ? "HurledSprawlAction" : "lie", thrown ? 6 : 1.6);
        if (thrown)
        {
            var flying = _frames["HurledKnockback2"] ?? _frames["fall"];
            _action = new SequenceAction(kick, new PackFall(flying, direction * 50 * scale, -48 * scale, scale),
                new PackFall(_frames["fall"], direction * 50 * scale, 0, scale), land, rest);
        }
        else _action = new SequenceAction(kick, new PackFall(_frames["fall"], direction * 20 * scale, 0, scale), land, rest);
    }

    public void SurpriseJump(double scale = 1)
    {
        var target = new Point(Anchor.X, Math.Max(WorkArea.Top, Anchor.Y - 150));
        double duration = Math.Max(.04, (Anchor.Y - target.Y) / (25 * 25 * Math.Max(.1, scale * Speed)));
        _action = new SequenceAction(new JumpAction(_frames["ThisIsNotJumping"] ?? _frames["jump"], Anchor, target, duration)
            { Vertical = true }, new PackFall(_frames["fall"], 0, 0, scale), ClipStep("land"));
    }

    public bool Meeting => _action is PartnerAction { Offer: null };
    public string? Invitation => _action is PartnerAction { Settled: true } offer ? offer.Offer : null;
    public bool OfferPlay(string request)
    {
        bool turtle = request == "AskToBeThrown";
        if (!IsOnGround(Anchor) || (turtle ? CharacterName != "Tuteling" :
            request != "AskForHugs" || !CanPerform("SitAffordance"))) return false;
        var pose = _frames[turtle ? "stay" : "SitAffordance"];
        _action = new PartnerAction(_frames, null, pose, Anchor, true, 0, 0)
        {
            Offer = request,
            OfferSeconds = (turtle ? Level.StayTicks(400) / 25d : pose!.Seconds) / Math.Max(.1, Speed)
        };
        return true;
    }

    private MAction? _sharedPose;
    public bool ActingTogether => _action == _sharedPose && _sharedPose != null;
    public bool StartSharedPose(string clip)
    {
        if (clip is not ("HugAction" or "HurlAction" or "TutelBeingThrownAction") ||
            !IsOnGround(Anchor) || !Perform(clip == "HugAction" ? "hug" : clip) || Performing != clip) return false;
        _sharedPose = _action;
        return true;
    }
    public void LeaveSharedPose()
    {
        if (!ActingTogether) return;
        _sharedPose = null;
        if (IsOnGround(Anchor)) _action = new StayAction(_frames["stay"], .5);
        else ReleaseDrag();
    }
    public bool ApproachingPartner => _action is PartnerAction { Running: true };
    public bool ReadyToMeet => _action is PartnerAction { Settled: true } && IsOnGround(Anchor);

    public void TrackPartner(double x)
    {
        if (_action is PartnerAction approach) approach.Track(new Point(x, Anchor.Y), false);
    }

    public void TrackPartner(Mascot partner)
    {
        if (_action is PartnerAction approach) approach.Track(partner.Anchor, partner.ReadyToMeet, waitForLanding: true);
    }

    public void Meet(double goal, bool wait, string behavior = "HugEvil")
    {
        bool turtle = behavior is "ThrowTutel" or "AskToBeThrown" or "NoticeFallingTutel";
        string pose = wait && !turtle && CanPerform("SitAffordance") ? "SitAffordance" : "stay";
        string run = behavior switch
        {
            "ThrowTutel" => "RunToThrowTutel", "AskToBeThrown" or "NoticeFallingTutel" => "RunToThrow",
            "HurlEvil" => "RunAffordance2", _ => "RunAffordance"
        };
        int delay = behavior == "ThrowTutel" ? 10 : 20;
        double seconds = Level.StayTicks(_rng.Next(delay, 2 * delay)) / 25d;
        var frames = _frames[run] ?? _frames["RunAffordance"] ?? _frames["approach"];
        double speed = turtle ? (CharacterName.StartsWith("Evil") ? 1000 : 500) : 200;
        if (!wait) LookRight = goal > Anchor.X;
        _action = new PartnerAction(_frames, frames, _frames[pose], new Point(goal, Anchor.Y),
            wait, wait ? 0 : seconds / Math.Max(.1, Speed), speed);
    }

    private MAction? _flight;
    public bool InTurtleFlight => _flight != null && _action == _flight;
    public bool CatchTurtle(Point hands)
    {
        if (!InTurtleFlight || Math.Abs(Anchor.X - hands.X) > 4 || Math.Abs(Anchor.Y - hands.Y) > 4 ||
            !IsOnGround(hands)) return false;
        Anchor = hands;
        _action = new StayAction(_frames["stay"], .5);
        return true;
    }

    public void LaunchTurtle(int direction, double scale = 1)
    {
        LookRight = direction > 0;
        // The pack defines velocities per 25 Hz frame. The second flight starts on first contact.
        var first = _frames["ThrownAndFly2"] ?? _frames["fall"];
        _action = _flight = new SequenceAction(new LaunchPose(_frames["ThrownAndFly"], LookRight, scale),
            new PackFall(first, direction * 50 * scale, -48 * scale, scale),
            new PackFall(_frames["fall"], direction * 35 * scale, -35 * scale, scale), ClipStep("land"));
    }

    public void EndMeeting()
    {
        if (!Meeting) return;
        if (IsOnGround(Anchor)) _action = new StayAction(_frames["stay"], .5);
        else ReleaseDrag();
    }

    public bool IsListening => _action.Frames != null && _action.Frames == _frames["listen"];
    private double _glowStart = double.NaN;
    public bool CanListen => _frames["listen"] != null;
    public bool CanSing => _frames["sing"] != null;

    public bool ErrandTo(double goal) => _action is ErrandAction { Snack: false } trip && Math.Abs(trip.Goal - goal) < 1;
    public void CancelErrandTo(double goal) { if (ErrandTo(goal)) _action = new StayAction(_frames["stay"], .6); }

    public bool Listen(double singerX)
    {
        if (_frames["listen"] is not { } frames) return false;
        LookRight = Anchor.X < singerX;
        _glowStart = double.NaN;
        _action = new PerformAction(frames, double.PositiveInfinity);
        return true;
    }
    public void StopListening()
    {
        if (IsListening) _action = new StayAction(_frames["stay"], .75);
    }
    public ImagePair? ListeningPose(double beat, bool loud)
    {
        if (!IsListening || _action.Frames is not { } clip) return null;
        bool turtle = CharacterName == "Tuteling";
        int intro = turtle ? 12 : 10, beats = turtle ? 2 : 4;
        int first = 48 + intro, glow = turtle ? 0 : 36;
        int sway = clip.Frames.Count - first - glow;
        if (sway < 1) return null;
        beat = Math.Max(0, beat);
        if (_action.Elapsed < intro / 25d) return clip.Frames[48 + (int)(_action.Elapsed * 25)];
        if (loud && glow > 0)
        {
            if (double.IsNaN(_glowStart)) _glowStart = beat;
            double phase = Math.Max(0, beat - _glowStart);
            int offset = phase < 1 ? (int)(phase * 12) : 12 + (int)((phase - 1) % 2 * 12);
            return clip.Frames[first + sway + offset];
        }
        _glowStart = double.NaN;
        return clip.Frames[first + (int)(beat % beats / beats * sway)];
    }

    public bool IsCarrying => _action.Frames != null && _action.Frames == _frames["carry"];
    public bool IsChanging => _action.Frames != null && _action.Frames == _frames["change"];
    public string? CarryPose { get; set; }
    private MAction? _lowerArms;
    public bool Carry()
    {
        if (_frames["carry"] is not { } frames) return false;
        CarryPose = null;
        _action = new PerformAction(frames, 25);
        return true;
    }
    public void LowerArms()
    {
        if (!IsCarrying || _action == _lowerArms) return;
        CarryPose = null;
        _lowerArms = _action = new PerformAction(_frames["carry"], .32);
    }

    public void HopDown(double floor, double scale, FrameSet? air, FrameSet? crouch)
    {
        if (air == null || crouch == null) { ReleaseDrag(LookRight ? 175 : -175, -140); return; }
        var goal = HeadRide.ExitGoal(WorkArea, Anchor, floor, LookRight, scale);
        _action = new HopDownAction(Anchor, goal, scale, air, crouch);
    }

    public bool Transform(bool arriving = false)
    {
        if (_frames[arriving ? "arrival" : "change"] is not { } frames) return false;
        _action = new PerformAction(frames, frames.Seconds / Math.Max(.1, Speed));
        return true;
    }
    private Dictionary<string,FrameSet> _snacks = new();
    public MealAction? Meal => _action as MealAction;
    public int SnackBites => Meal?.Bites ?? -1;
    public MealAction Eat(int way = 1, int eaten = 0)
    {
        eaten = Math.Clamp(eaten, 0, 3);
        var frames = _snacks.GetValueOrDefault($"snack-{way}-{eaten}") ?? _frames["eat"] ?? _frames["stay"];
        var meal = new MealAction(frames, eaten);
        _action = meal;
        return meal;
    }

    public TasteAction? Tasting => _action as TasteAction;
    public TasteAction Taste(bool bottle, bool opened)
    {
        var action = new TasteAction(_frames["sit"] ?? _frames["stay"], bottle, opened);
        _action = action;
        return action;
    }
    public void CancelTaste()
    {
        if (Tasting != null) _action = new StayAction(_frames["stay"], .6);
    }

    public CookieChaseAction? CookieChase => _action as CookieChaseAction;
    public void ChaseCookie(Point target, double scale) =>
        _action = new CookieChaseAction(_catalog?.GetValueOrDefault("WantAction"), _frames["approach"], target, scale);
    public void StopCookieChase()
    {
        if (CookieChase != null) _action = new StayAction(_frames["stay"], .6);
    }

    public void WaitForSnack(double fromX)
    {
        LookRight = fromX > Anchor.X;
        _action = new StayAction(_frames["stay"], 8);
    }

    public bool PursuingSnack => _action is ErrandAction { Snack: true };
    public void ApproachSnack(double x)
    {
        double goal = Math.Clamp(x, WorkArea.Left, WorkArea.Right);
        if (_action is ErrandAction { Snack: true } current && Math.Abs(current.Goal - goal) < 25) return;
        _action = new ErrandAction(_frames["approach"], _frames["fall"], _frames["land"], goal, true);
    }

    public bool IsOnGround(Point anchor) => Math.Abs(anchor.Y - WorkArea.Bottom) <= 2
        || _platforms.Any(p => Math.Abs(anchor.Y - p.Top) <= 2 && anchor.X >= p.Left + 4 && anchor.X <= p.Right - 4);

    // Land on a window top only when it is at/below the pet's feet (within a
    // short drop), so walking on the screen floor never snaps up onto windows.
    public double FloorY(double x)
    {
        double best = WorkArea.Bottom;
        foreach (var p in _platforms)
            if (p.Top >= WorkArea.Top + 48 && x >= p.Left + 4 && x <= p.Right - 4 && p.Top >= Anchor.Y - 2 && p.Top < best)
                best = p.Top;
        return best;
    }

    private void RefreshPlatforms()
    {
        if (_scanRunning) return;
        _scanRunning = true;
        double dx = DpiX, dy = DpiY;
        Rect area = WorkArea;
        _ = Task.Run(() =>
        {
            try
            {
                _windows = WindowScanner.ScanShared()
                    .Select(p => Rect.Intersect(new Rect(p.X / dx, p.Y / dy, p.Width / dx, p.Height / dy), area))
                    .Where(p => !p.IsEmpty && p.Width >= 60 && p.Top >= area.Top + 48).ToList();
            }
            finally { _scanRunning = false; }
        });
    }

    private FrameSet? DisplayFrames()
    {
        var set = _action.Frames;
        if (set == null || InHidingPose || Anchor.Y >= WorkArea.Bottom - 3) return set;
        return set.ActionName switch
        {
            "Sit" or "SitAndLookUp" or "SitAndLookAtMouse" or "Sprawl" or "HurledSprawlAction" =>
                _catalog?.GetValueOrDefault("SitAndDangleLegs") ?? set,
            "SitBlush" or "SprawlActionBlush" or "HurledSprawlActionBlush" =>
                _frames["PatHigh"] ?? _frames["SitWithLegsDown"] ?? set,
            "Creep" => _frames["walk"] ?? set,
            "Bouncing" or "DivideBounce" or "HurledBounce" => _frames["land"]?.ElevatedLanding ?? set,
            _ => set
        };
    }

    public void PrepareCurrentAction() => DisplayFrames()?.WarmOnce();

    public Point? SharedPoseAnchor(ImagePair pair) => DisplayFrames()?.SharedAnchor(pair);

    public ImagePair? CurrentFramePair()
    {
        if (_grip is { } grip && grip.Action == _action && grip.Hand.Down) return grip.Frames.Frames[0];
        if (_action is PatAction pat) return pat.Picture(LookRight, Speed);
        if (IsCelebrating && _celebrationPose != null) return _celebrationPose;
        var set = DisplayFrames();
        if (_action is StageAction { ApproachPicture: { } stepPicture }) return stepPicture;
        if (_action is StageAction { MicrophonePose: { } pickup }) return pickup;
        if (_action == _putMicAway && set != null)
            return set.Named($"sing_i{Math.Max(0, 11 - (int)(_action.Elapsed * 25)):00}") ?? set.Frames[0];
        if (set != null && set == _frames["photo"])
        {
            int tick = (int)(_action.Elapsed * 25);
            int index = _leavingPhoto ? 5 - tick : Math.Min(6, tick);
            if (index < 0) return _frames["stay"]?.Frames[0] ?? set.Frames[0];
            return set.Named($"photo_{_pose}{index:00}") ?? set.Frames[0];
        }
        if (_action is HopDownAction hop) return hop.Picture;
        if (IsCarrying && set != null)
        {
            if (_action == _lowerArms)
                return set.Named($"carry_i{Math.Max(0, 7 - (int)(_action.Elapsed * 25)):00}") ?? set.Frames[0];
            if (CarryPose != null && set.Named(CarryPose) is { } carried) return carried;
            int tick = (int)(_action.Elapsed * Speed * 25);
            string name = tick < 8 ? $"carry_i{tick:00}" : $"carry_a{(tick - 8) % 24:00}";
            return set.Named(name) ?? set.At(_action.Elapsed);
        }
        if (_action is LonelyAction lonely && lonely.Picture(Frames) is { } pose) return pose;
        if (IsJudging && set != null)
        {
            double t = _action.Elapsed;
            int k = t < .32 ? (int)(t / .04) : t < 1.23 ? 8 + (Frames == FrameMode.Smooth ? (int)(t / .07) % 12 : 0)
                : Math.Clamp(7 - (int)((t - 1.23) / .04), 0, 7);
            return set.Named($"rps_{_flag}{k:00}") ?? set.Frames[0];
        }
        if (CookieChase?.Pose() is { } begging) return begging;
        if (_action is DanceAction dance) return dance.Pose(Frames);
        if (_action is TipsyAction tipsy && set?.Named(tipsy.Pose) is { } wobble) return wobble;
        if (_action is ShellSlideAction slide)
            return slide.Frames.At((slide.Pose + .01) / 25);
        if (_action is RpsAction { Stake: { } stake }) return stake;
        if (_action is RpsAction { Standing: true }) return _frames["stay"]?.At(0);
        if (_action is RpsAction rps && set?.Named(rps.Picture(Frames == FrameMode.Smooth)) is { } rpsFrame) return rpsFrame;
        if (set is not { Frames.Count: > 0 }) return null;
        return set.At(_action switch
        {
            StageAction stage => stage.LegTime,
            LonelyAction dancer => dancer.LegTime,
            CursorChaseAction chase => chase.PhaseTime,
            // The position at the end of a movement tick belongs to the
            // pose that supplied that displacement.
            MoveAction { UsePoseSpeed: true } move => move.PoseTime,
            PartnerAction { Recovery: { } landing } => landing.PoseTime,
            PartnerAction { InFlight: true } airborne => airborne.PhaseTime,
            PartnerAction partner => partner.PhaseTime * Speed,
            MealAction meal => meal.FrameTime,
            BorderAction border => border.PhaseTime,
            TossAction toss => toss.PhaseTime,
            SurfaceRoutine { Current: MoveAction step } => step.PoseTime,
            SurfaceRoutine routine => (routine.Current?.Elapsed ?? 0) * Speed,
            SkitAction skit => Math.Min(skit.PhaseTime, skit.Frames.Seconds - 1e-8),
            SequenceAction { Current: PackFall or LaunchPose } motion => motion.Current!.Elapsed,
            SequenceAction sequence => (sequence.Current?.Elapsed ?? 0) * Speed,
            WindowClimbAction climb => climb.PhaseTime,
            ErrandAction errand => errand.PhaseTime * Speed,
            _ => _action.Elapsed * Speed
        });
    }

    public void Tick(double dt)
    {
        _characterCooldown = Math.Max(0, _characterCooldown - dt);
        _scanTimer += dt;
        if (ScanWindows && _scanTimer >= 2.0) { _scanTimer = 0; RefreshPlatforms(); }
        if (_action is WindowClimbAction climbing && (!ScanWindows || !_platforms.Contains(climbing.Window))) ReleaseDrag();
        if (_grip is { } grip)
        {
            if (_action == grip.Action && grip.Hand.Down) return;
            _grip = null;
        }
        if ((_action is StayAction or DanceAction or PatAction or SurfaceRoutine { Grounded: true } || IsAsleep || IsYawning) &&
            !IsOnGround(Anchor)) ReleaseDrag();
        if (ActingTogether && !IsOnGround(Anchor)) return; // Pair owner restarts the broken approach.
        if (_action.HasNext(dt))
        {
            _action.Tick(dt, this, this);
            // Release on the duration boundary. Waiting for the following tick
            // would wrap a completed non-looping pose back to its first image.
            if (ActingTogether && !_action.HasNext(0)) LeaveSharedPose();
        }
        else if (ActingTogether) LeaveSharedPose();
        else if (GoingToSleep)
        {
            if (IsOnGround(Anchor)) _action = _sleep!;
            else ReleaseDrag();
            _sleepDescent = null;
        }
        else if (_action is RpsAction result)
        {
            if (!IsOnGround(Anchor)) ReleaseDrag();
            else if (Focusing || result.After == RpsAction.Reaction.None) _action = new StayAction(_frames["stay"], .65);
            else if (result.After == RpsAction.Reaction.Sit) Sit();
            else if (!Perform("HeartHeartHeartAction") && !Perform("Wink")) Dance();
        }
        else if (_action is PatAction pat)
        {
            if (!pat.SendHearts || Focusing || !Perform("HeartHeartHeartAction"))
                _action = new StayAction(pat.Rest, 1.5);
        }
        else if (_action is CursorChaseAction)
        {
            FaceCursor();
            if (!IsOnGround(Anchor)) ReleaseDrag();
            else if (_frames["lookAtMouse"] == null || !StartSurfaceRoutine("SitAndFaceMouse", WorkArea))
                _action = new StayAction(_frames["stay"], 3);
            else _previous = "SitAndFaceMouse";
        }
        else if (Tasting != null) CancelTaste();
        else if (CookieChase != null) StopCookieChase();
        else if (Meeting) EndMeeting();
        else if (Sliding) _action = new StayAction(_frames["stay"], 1.4);
        else if (_action is TossAction) _action = new StayAction(_frames["stay"], 2 + _rng.NextDouble() * 2);
        else if (_action is BorderAction) ReleaseDrag(Anchor.X > WorkArea.Left + WorkArea.Width / 2 ? -160 : 160);
        else if (_action is WindowClimbAction) { _previous = "ClimbIEWall"; NextAction(); }

        else if (_action is HopDownAction || _action == _lowerArms || _action == _putMicAway)
        {
            if (IsOnGround(Anchor)) _action = new StayAction(_frames["stay"], .7);
            else ReleaseDrag();
        }
        else if (_action is JumpAction) _action = new StayAction(_frames["stay"], 1.4);
        else if (_action is FallAction) _action = new PerformAction(_frames["land"], 0.48);
        else if (_action is MoveAction { SitAfter: true } sit)
            _action = new StayAction(sit.FaceCursorAfter ? _frames["lookAtMouse"] ?? _frames["sit"] : _frames["sit"], 3);
        else if (_action is ErrandAction) _action = new StayAction(_frames["stay"], 1.4);
        else NextAction();
        if (_action is MoveAction { LostGround: true }) ReleaseDrag(LookRight ? 60 : -60);
        CurrentOnGround = IsOnGround(Anchor);
    }

    public void Follow(bool enabled)
    {
        IsFollowing = enabled;
        if (_action is StayAction or MoveAction or ErrandAction or CursorChaseAction) _action = new StayAction(_frames["stay"], 0);
    }

    public void JumpTo(Point target)
    {
        var bounded = new Point(Math.Clamp(target.X, WorkArea.Left, WorkArea.Right),
            Math.Clamp(target.Y, WorkArea.Top, WorkArea.Bottom));
        _action = new JumpAction(_frames["jump"], Anchor, bounded);
    }

    public bool Climb(bool right, bool halfway = false)
    {
        if (!CanClimb) return false;
        IsFollowing = false;
        _action = new BorderAction(_frames, right, halfway, !halfway, false);
        return true;
    }

    public bool JumpToWall(bool? right = null, bool halfway = false)
    {
        if (!CanClimb) return false;
        IsFollowing = false;
        bool towardRight = right ?? Anchor.X >= WorkArea.Left + WorkArea.Width / 2;
        _action = new BorderAction(_frames, towardRight, halfway, Anchor, _rng);
        return true;
    }

    private Rect ClimbTarget() => _platforms.Where(w => w.Width >= 100 && w.Height >= 80 &&
        w.Top > WorkArea.Top + 60 && w.Bottom <= WorkArea.Bottom - 64)
        .OrderBy(w => _ledges == null && ActiveWindow == w ? 0 :
            Math.Abs(w.Left + w.Width / 2 - Anchor.X) + Math.Abs(w.Bottom - Anchor.Y)).FirstOrDefault();

    public bool CanToss => CanPerform("FallWithIe") && CanPerform("WalkWithIe") && CanPerform("RunWithIe") && CanPerform("ThrowIe");
    public WindowToss.Frame? TossFrame => (_action as TossAction)?.Sample;
    public bool BeginToss(Rect target, double scale, bool run)
    {
        if (!CanToss || !WindowToss.Fits(WorkArea, target, scale)) return false;
        IsFollowing = false;
        _action = new TossAction(new WindowToss(WorkArea, target, Anchor, scale, run), _frames);
        return true;
    }

    public bool ClimbWindow()
    {
        Rect target = ClimbTarget();
        if (!CanClimb || !ScanWindows || target.Width == 0) return false;
        IsFollowing = false;
        _action = new WindowClimbAction(_frames, Anchor, target);
        return true;
    }

    public void LieDown() => _action = new PerformAction(_frames["lie"], 6);

    internal void FaceCursor()
    {
        if (_cursorKnown) LookRight = _cursor.X >= Anchor.X;
    }

    internal bool StartSurfaceRoutine(string name, Rect surface)
    {
        if (surface.Width < 10 || !IsOnGround(Anchor)) return false;
        if (SurfaceRoutine.Create(name, surface, _frames, _rng, Speed, UseOriginalDurations, Level) is not { } routine) return false;
        _action = routine;
        return true;
    }

    private void NextAction()
    {
        if (!IsOnGround(Anchor)) { ReleaseDrag(); return; }
        if (!Focusing && IsFollowing)
        {
            double goal = Math.Clamp(_cursor.X, WorkArea.Left, WorkArea.Right);
            double dx = goal - Anchor.X;
            _action = Math.Abs(dx) < 25
                ? new StayAction(_frames["sit"], 0.25)
                : new MoveAction(_frames["approach"], Anchor.X + Math.Clamp(dx, -75, 75), 250);
            return;
        }
        bool floor = Math.Abs(Anchor.Y - WorkArea.Bottom) <= 2;
        var options = new List<string> { "StandUp", "SitDown", "SitAndFaceMouse", "LieDown", "SitWhileDanglingLegs" };
        if (floor)
        {
            options.AddRange(new[] { "WalkAlongWorkAreaFloor", "RunAlongWorkAreaFloor", "CrawlAlongWorkAreaFloor",
                "WalkLeftAlongFloorAndSit", "WalkRightAlongFloorAndSit", "WalkLeftAndSit", "WalkRightAndSit" });
            if (AutoClimb && CanClimb)
                options.AddRange(new[] { "RunAndGrabBottomLeftWall", "RunAndGrabBottomRightWall",
                    "GrabWorkAreaBottomLeftWall", "GrabWorkAreaBottomRightWall" });
        }
        else options.AddRange(new[] { "WalkAlongIECeiling", "RunAlongIECeiling", "CrawlAlongIECeiling",
            "JumpFromLeftEdgeOfIE", "JumpFromRightEdgeOfIE", "SitOnTheLeftEdgeOfIE", "SitOnTheRightEdgeOfIE",
            "WalkLeftAlongIEAndSit", "WalkRightAlongIEAndSit", "WalkLeftAlongIEAndJump", "WalkRightAlongIEAndJump" });
        var platforms = _platforms;
        Rect targetWindow = default;
        if (AutoClimb && CanClimb)
        {
            if (BorderAction.CanJump(Anchor, WorkArea, false)) options.Add("JumpFromLeftWall");
            if (BorderAction.CanJump(Anchor, WorkArea, true)) options.Add("JumpFromRightWall");
            if (ScanWindows)
            {
                double nearest = double.PositiveInfinity;
                string? jump = null;
                foreach (Rect w in platforms)
                {
                    if (w.Width < 100 || w.Height < 80 || !WorkArea.Contains(w) || w.Top <= WorkArea.Top + 60 ||
                        WindowClimbAction.JumpBehavior(Anchor, w, floor) is not string entry) continue;
                    double distance = _ledges == null && ActiveWindow == w ? 0 :
                        Math.Abs(w.Left + w.Width / 2 - Anchor.X) + Math.Abs(w.Bottom - Anchor.Y);
                    if (distance >= nearest) continue;
                    nearest = distance;
                    targetWindow = w;
                    jump = entry;
                }
                if (jump != null) options.Add(jump);
            }
        }
        if (AutoCharacterMoves && floor && _characterCooldown <= 0)
            options.AddRange(IdleMoves.Where(move => CanPerform(move.Value)).Select(move => move.Key));
        if (AutoCharacterMoves && _cursorKnown && WorkArea.Contains(_cursor)) options.Add("ChaseMouse");
        int regular = options.Count;
        if (!Focusing && AutoCharacterMoves && ExtraBehaviors != null && _characterCooldown <= 0)
            options.AddRange(ExtraBehaviors());
        bool ledgeSeat = IsOnLedge;
        string? behavior = _behaviors.Choose(_previous, options, _rng, name =>
            BehaviorWeights.Factor(name, Life.Mood, Life.Affinity, Life.Boredom, Life.Sulking, Focusing, !floor, ledgeSeat, LifeEnabled));
        if (behavior != null && options.IndexOf(behavior) >= regular && StartBehavior?.Invoke(behavior) == true)
        {
            _characterCooldown = 15;
            _previous = behavior;
            return;
        }
        _previous = behavior;
        bool right = behavior?.Contains("Right") ?? false;
        Rect surface = floor ? WorkArea : platforms.FirstOrDefault(w => Math.Abs(w.Top - Anchor.Y) <= 2 &&
            Anchor.X >= w.Left + 4 && Anchor.X <= w.Right - 4);
        if (surface.Width < 10) { ReleaseDrag(); return; }
        if (behavior != null && StartSurfaceRoutine(behavior, surface)) return;
        double edge = Math.Min(64, surface.Width / 2);
        double x = surface.Left + edge + _rng.NextDouble() * (surface.Width - 2 * edge);
        int ticks = _rng.Next(500, 1500);
        double duration = Level.StayTicks(UseOriginalDurations ? ticks : ticks / 10) / (25 * Math.Max(.1, Speed));
        if (behavior != null && TryIdleCharacterMove(behavior)) return;
        switch (behavior)
        {
            case "ChaseMouse":
                if (!ChaseCursor()) _action = new StayAction(_frames["stay"], duration);
                break;
            case "RunAndGrabBottomLeftWall": case "RunAndGrabBottomRightWall":
            case "GrabWorkAreaBottomLeftWall": case "GrabWorkAreaBottomRightWall":
            case "JumpFromLeftWall": case "JumpFromRightWall":
                _action = new BorderAction(_frames, right, behavior, Anchor, _rng, ceiling =>
                {
                    string[] choices = ceiling ? ["HoldOntoCeiling", "ClimbAlongCeiling", "FallFromCeiling"]
                        : ["HoldOntoWall", "ClimbHalfwayAlongWall", "ClimbAlongWall", "FallFromWall"];
                    return _previous = _behaviors.Choose(_previous, choices, _rng, name =>
                        BehaviorWeights.Factor(name, Life.Mood, Life.Affinity, Life.Boredom, Life.Sulking, Focusing, true, false, LifeEnabled));
                });
                break;
            case "JumpFromBottomOfIE": case "JumpOnIELeftWall": case "JumpOnIERightWall":
                _action = new WindowClimbAction(_frames, Anchor, targetWindow, behavior, _behaviors, _rng);
                break;
            case "CrawlAlongWorkAreaFloor": case "CrawlAlongIECeiling":
                _action = new MoveAction(_frames["crawl"], x, 42) { UsePoseSpeed = true };
                break;
            case "RunAlongWorkAreaFloor": case "RunAlongIECeiling":
                TravelTo(x, true);
                break;
            case "WalkAlongWorkAreaFloor": case "WalkAlongIECeiling":
                TravelTo(x, false);
                break;
            case "LieDown": _action = new StayAction(_frames["lie"], duration); break;

            case "SitDown": _action = new StayAction(_frames["sit"], duration); break;

            case null when !Focusing && _rng.Next(2) == 0: JumpTo(new Point(x, WorkArea.Bottom)); break;
            default: _action = new StayAction(_frames["stay"], duration); break;
        }
    }

    public bool HasHug => _frames["hug"]?.ActionName == "HugAction";
    public void Hug() => Perform("hug");
    internal void TravelTo(double x, bool run) =>
        _action = new MoveAction(_frames[run ? "approach" : "walk"], x, run ? 185 : 70) { UsePoseSpeed = true };

    public void Yawn() { _yawn = _action = new PerformAction(_frames["yawn"] ?? _frames["stay"], 3); _action.Start(); }
    private char _pose;
    private MAction? _photoAction;
    private bool _leavingPhoto;
    public bool PosingForPhoto => _photoAction != null && _photoAction == _action;

    public void GatherForPhoto(double x, double scale = 1)
    {
        _action = _photoAction = new StageAction(_frames, Anchor, new Point(x, WorkArea.Bottom), photo: true, scale: scale);
    }

    public void Photo(char pose = 'a', bool leaving = false)
    {
        _pose = pose;
        _leavingPhoto = leaving;
        _action = _photoAction = new PerformAction(_frames["photo"] ?? _frames["stay"],
            leaving ? .5 : double.PositiveInfinity);
    }

    public void EndPhoto()
    {
        if (PosingForPhoto)
        {
            if (IsOnGround(Anchor)) _action = new StayAction(_frames["stay"], .65);
            else ReleaseDrag();
        }
        _photoAction = null;
    }
    public void Rps(int sign, bool bet = false, bool late = false) =>
        _action = new RpsAction(_frames["rps"] ?? _frames["stay"], sign, bet ? _frames["bet"] : null, late);
    public void FinishRps(bool? won = null, bool wager = false)
    {
        if (_action is RpsAction round)
            round.Finish(won == false ? RpsAction.Reaction.Sit :
                won == true && !wager ? RpsAction.Reaction.Celebrate : RpsAction.Reaction.None);
    }

    public bool RpsReadyAgain => _action is RpsAction { ReadyAgain: true };
    private char _flag;
    private MAction? _judging;
    public bool IsJudging => _action == _judging;
    public void Judge(char flag)
    {
        if (CharacterName != "Tuteling" || _frames["rps"] == null) return;
        _flag = flag;
        _judging = _action = new PerformAction(_frames["rps"], 1.55);
    }
    private StageAction? _celebrationPlace;
    private ImagePair? _celebrationPose;
    private int _celebrationIndex;
    public bool IsCelebrating => _celebrationPlace != null && _action == _celebrationPlace;
    internal bool CanJoinCelebration => !Focusing && !IsFollowing && !PursuingSnack && !IsOnErrand &&
        (IsFree || BorderPhase != null || Performing == "Sit");
    internal StageAction TakeCelebrationPlace(double x, double scale)
    {
        _celebrationPose = null;
        _celebrationIndex = -1;
        _celebrationPlace = new StageAction(_frames, Anchor, new Point(x, WorkArea.Bottom), photo: true, scale: scale);
        _action = _celebrationPlace;
        return _celebrationPlace;
    }
    internal bool OwnsCelebration(StageAction walk) => _action == walk && _celebrationPlace == walk;
    internal void ShowCelebrationPose(StageAction walk, long raised, long? lowered)
    {
        if (!OwnsCelebration(walk)) return;
        bool turtle = CharacterName == "Tuteling";
        int index = CelebrationFormation.Pose(raised, lowered, turtle, Frames == FrameMode.Smooth);
        if (index == _celebrationIndex) return;
        _celebrationIndex = index;
        // Reuse the pack's indexed ListenAction frames without loading another sprite set.
        int intro = turtle ? 8 : 12;
        string prefix = turtle ? index < intro ? "dance_i" : "dance_a" : index < intro ? "glow_i" : "glow_w";
        _celebrationPose = index < 0 ? null : _frames["listen"]?.Named(
            $"{prefix}{(index < intro ? index : index - intro):00}");
    }
    public void StopCelebrating()
    {
        if (_celebrationPlace != null) LeaveCelebration(_celebrationPlace);
    }
    internal void LeaveCelebration(StageAction walk)
    {
        if (_celebrationPlace != walk) return;
        _celebrationPlace = null;
        _celebrationPose = null;
        if (_action != walk) return;
        if (IsOnGround(Anchor)) _action = new StayAction(_frames["stay"], .65);
        else ReleaseDrag();
    }

    private StageAction? _rpsPlace;
    internal StageAction TakeRpsPlace(double x, double scale)
    {
        _rpsPlace = new StageAction(_frames, Anchor, new Point(x, WorkArea.Bottom), photo: true, scale, _frames["rpsRole"]);
        _action = _rpsPlace;
        return _rpsPlace;
    }
    internal bool OwnsRpsPlace(StageAction walk) => _action == walk && _rpsPlace == walk;
    public bool IsRps => _action is RpsAction || _action == _rpsPlace;
    public void StopRps()
    {
        if (!IsRps) return;
        if (IsOnGround(Anchor)) _action = new StayAction(_frames["stay"], .6);
        else ReleaseDrag();
        _rpsPlace = null;
    }
    public bool RpsRevealReady => _action is RpsAction rps && rps.Revealed;
    public void Wink() { _action = new PerformAction(_frames["wink"] ?? _frames["stay"], 1.5); _action.Start(); }

    public Point StagePosition => _action is StageAction stage ? stage.Goal : Anchor;
    public bool TakingStage => _action is StageAction { Ready: false } or StageAction { PickingUp: true };
    public void TakeStage(int placement, double scale, Point? partner = null)
    {
        var area = WorkArea;
        if (!area.Contains(Anchor))
            Anchor = new Point(Math.Clamp(Anchor.X, area.Left, area.Right), Math.Clamp(Anchor.Y, area.Top, area.Bottom));
        Point goal = StageSeating.Destination(area, Anchor, scale, placement, IsOnGround, partner);
        _putMicAway = null;
        _singAction = _action = new StageAction(_frames, Anchor, goal, scale: scale);
    }
    public void Sing(double duration = 8) { _singAction = _action = new PerformAction(_frames["sing"] ?? _frames["stay"], duration); _action.Start(); }
    // A hand can briefly displace a singer. Explicit commands replace the
    // stage action and must never be overwritten by a late playback poll.
    public bool StageInterrupted => _singAction is StageAction && !IsSinging &&
        (_action is DraggedAction or FallAction || _action.Frames is { } frames && frames == _frames["land"]);
    public bool RejoinStage(int placement, double scale, Point? partner = null)
    {
        if (!StageInterrupted || _action is DraggedAction || _action is FallAction fall && fall.HasNext(0) ||
            !IsOnGround(Anchor)) return false;
        TakeStage(placement, scale, partner);
        return true;
    }

    public void StopSinging()
    {
        if (IsSinging)
        {
            if (!IsOnGround(Anchor)) ReleaseDrag();
            else if (_action is StageAction { HasMicrophone: true } && _frames["sing"] is { } set)
                _putMicAway = _action = new PerformAction(set, .48);
            else _action = new StayAction(_frames["stay"], .6);
        }
        _singAction = null;
    }
    public ImagePair? SingingFramePair(string? name) => name != null && IsSinging && !TakingStage ? _action.Frames?.Named(name) : null;
    public ImagePair? StageFramePair(SongPlayer player, bool duet, bool sway)
    {
        if (!IsSinging || TakingStage || !player.Playing || _action is not StageAction stage) return null;
        return SingingFramePair(player.StageFrame(CharacterName, duet, sway, Frames == FrameMode.Smooth, ref stage.Joined));
    }
    public bool IsSinging => _singAction != null && ReferenceEquals(_action, _singAction);
    private static readonly DanceClock DefaultDance = new();
    public bool DancingToDesktop => _action is DanceAction { Automatic: true };
    public void Dance(double duration = 8) => DanceTo(DefaultDance, duration * 2, false);

    public void DanceTo(DanceClock clock, double beats, bool automatic)
    {
        if ((_frames["dance"] ?? _frames["walk"] ?? _frames["stay"]) is not { } frames) return;
        _action = new DanceAction(frames, clock, beats, automatic);
        _action.Start();
    }

    public void EndDesktopDance()
    {
        if (_action is DanceAction { Automatic: true } dance) dance.Finish();
    }
    public bool BeginStroke(HeadStroke hand, char pose)
    {
        if ((pose == 'W' && BorderPhase is "wall" or "grabWall" ||
            pose == 'C' && BorderPhase is "ceiling" or "grabCeiling") &&
            _frames[pose == 'W' ? "grabWall" : "grabCeiling"] is { } hold)
        {
            _grip = (_action, hand, hold);
            return true;
        }
        if (pose is not ('S' or 'T' or 'L' or 'H') || !IsOnGround(Anchor) || IsChanging || IsSinging ||
            IsListening || IsRps || PosingForPhoto || IsAsleep || Meeting || Tasting != null || Meal != null ||
            CookieChase != null || _action is TossAction or FallAction or JumpAction or DraggedAction) return false;
        bool high = Anchor.Y < WorkArea.Bottom - 3 && pose is 'T' or 'L' or 'H';
        string key = high ? "PatHigh" : pose switch
        {
            'T' => "SitBlush", 'L' => "SprawlActionBlush", 'H' => "HurledSprawlActionBlush", _ => "pat"
        };
        var frames = _frames[key] ?? (high ? _frames["SitWithLegsDown"] : null) ?? _frames["pat"];
        if (frames == null) return false;
        var rest = high ? _frames["dangle"] : pose switch
        {
            'T' => _frames["sit"], 'L' => _frames["lie"], 'H' => _frames["HurledSprawlAction"] ?? _frames["lie"],
            _ => _frames["stay"]
        };
        _action = new PatAction(frames, hand, rest);
        return true;
    }

    public void Pat()
    {
        string? pose = _action.Frames?.ActionName switch
        {
            "Sit" or "SitBlush" => "SitBlush",
            "Sprawl" or "SprawlActionBlush" => "SprawlActionBlush",
            "HurledSprawlAction" or "HurledSprawlActionBlush" => "HurledSprawlActionBlush",
            "PatHigh" or "StandingBlush" => "PatHigh",
            _ => null
        };
        if (pose == null || !Perform(pose)) _action = new PerformAction(_frames["pat"], 1.5);
    }
    public void DragTo(Point anchor) { Anchor = anchor; CurrentOnGround = false; if (_action is not DraggedAction) _action = new DraggedAction(_frames["drag"]); }
    private FallAction? _userDrop;
    private Point _releasePoint;
    private bool _fastRelease;
    public enum DropResult { Pending, Gentle, Thrown }

    internal FallAction? ThrowFlight => _action is FallAction { Generation: >= 0 } flight && flight.HasNext(0) ? flight : null;
    public bool CanBump => ThrowFlight is { Generation: < 2 };
    internal object ContactId { get; } = new();
    internal bool CanReceiveKnock => IsFree && !PursuingSnack && !IsFollowing && _grip == null ||
        ThrowFlight != null;

    internal void Knock(Vector velocity, int generation)
    {
        _action = new FallAction(_frames["fall"], velocity.X, velocity.Y, rate: 25, gravity: 1250)
            { Generation = generation };
    }

    public void PutDown(double vx, double vy, bool collisions = true)
    {
        _releasePoint = Anchor;
        _fastRelease = vx * vx + vy * vy > 300 * 300;
        _action = _userDrop = new FallAction(_frames["fall"], vx, vy) { Generation = collisions ? 0 : -1 };
    }

    // Only pointer releases affect mood. Catching her again or starting a new
    // action cancels the pending decision, including a fall begun by a skit.
    public DropResult CheckLanding()
    {
        if (_userDrop == null) return DropResult.Pending;
        var drop = _userDrop;
        _userDrop = null;
        if (_action != drop) return DropResult.Pending;
        var distance = Anchor - _releasePoint;
        if (distance.Y > 90 || _fastRelease && distance.LengthSquared > 24 * 24) return DropResult.Thrown;
        if (drop.HasNext(0) && drop.Elapsed < 4)
        {
            _userDrop = drop;
            return DropResult.Pending;
        }
        if (_singAction is not StageAction && distance.Y <= 45 && IsOnGround(Anchor)) _action = new StayAction(_frames["stay"], 1);
        return DropResult.Gentle;
    }

    public void ReleaseDrag(double vx = 0, double vy = 0) { _action = new FallAction(_frames["fall"], vx, vy); _action.Start(); }
    public void Doze(double duration = 8)
    {
        _sleep = new PerformAction(_frames["sleep"], duration);
        if (!IsOnGround(Anchor))
        {
            double inward = BorderPhase is "wall" or "grabWall" ?
                (Anchor.X < WorkArea.Left + WorkArea.Width / 2 ? 160 : -160) : 0;
            _action = _sleepDescent = new FallAction(_frames["fall"], inward);
        }
        else _action = _sleep;
    }
    public void Wake()
    {
        if (!IsAsleep && !IsYawning && !GoingToSleep) return;
        _sleepDescent = null;
        if (IsOnGround(Anchor)) _action = new StayAction(_frames["stay"], 1);
        else ReleaseDrag();
    }
    internal LonelyAction TakeDanceMark(double x, bool inward, double scale)
    {
        var dancer = new LonelyAction(_frames, this, x, inward, scale);
        _action = dancer;
        return dancer;
    }
    internal bool OwnsDance(LonelyAction action) => _action == action;
    internal void LeaveDance(LonelyAction action)
    {
        if (!OwnsDance(action)) return;
        if (IsOnGround(Anchor)) _action = new StayAction(_frames["stay"], .65);
        else ReleaseDrag();
    }
    public void AfterHeadTap(double roll)
    {
        if (_action is PatAction pat && roll < .4 && CanPerform("HeartHeartHeartAction")) pat.SendHearts = true;
    }

    public bool ReactToPoke(string topic, bool mouseOnRight, double roll)
    {
        if (!IsOnGround(Anchor) || IsFollowing || Focusing || PursuingSnack ||
            !IsFree && _action is not PatAction && Performing != "Wink") return false;
        if (topic == "poke.angry")
        {
            if (roll < .5 && CharacterName.StartsWith("Eviling") && Perform("FrickYouAction")) return true;
            var surface = Math.Abs(Anchor.Y - WorkArea.Bottom) <= 2 ? WorkArea :
                _platforms.FirstOrDefault(w => Math.Abs(w.Top - Anchor.Y) <= 2 &&
                    Anchor.X >= w.Left + 4 && Anchor.X <= w.Right - 4);
            return StartSurfaceRoutine(mouseOnRight ? "WalkLeftAlongFloorAndSit" : "WalkRightAlongFloorAndSit", surface);
        }
        if (topic == "sulk") return false;
        if (topic == "poke" && roll < .4 && Perform("Wink")) return true;
        if (_frames["lookAtMouse"] == null) return false;
        FaceCursor();
        return StartSurfaceRoutine("SitAndFaceMouse", WorkArea);
    }

    private MAction? _hidingPose;
    public bool InHidingPose => _action == _hidingPose;
    public void BeginHiding()
    {
        Sit();
        _hidingPose = _action;
    }

    public void FinishHiding(bool fall)
    {
        if (!InHidingPose) return;
        _hidingPose = null;
        if (fall || !IsOnGround(Anchor)) ReleaseDrag();
        else _action = new StayAction(_frames["stay"], .6);
    }

    public void Sit() => _action = new PerformAction(_frames["sit"], 10);
    public bool PushShell(double push, double scale, Func<double, double, double>? contact = null)
    {
        if (CharacterName != "Tuteling" || !IsOnGround(Anchor) || push == 0 || scale <= 0 ||
            _frames["slide"] is not { } frames) return false;
        LookRight = false;
        _action = new ShellSlideAction(frames, push, scale, contact);
        return true;
    }

    public bool StartTipsy(double scale, Func<bool> active, Action hiccup, TasteAction? completedTaste = null)
    {
        if (!IsOnGround(Anchor) || !IsFree && !(completedTaste is { Finished: true } && ReferenceEquals(Tasting, completedTaste))) return false;
        _action = new TipsyAction(_frames.GetValueOrDefault("Drunk") ?? _frames["walk"] ?? _frames["stay"],
            scale, active, hiccup, _rng);
        return true;
    }
    public void ComeTo(Point target)
    {
        IsFollowing = false;
        // On a different monitor, enter the destination work area at the nearest edge.
        // Within that monitor, actually run instead of teleporting.
        Anchor = new Point(Math.Clamp(Anchor.X, WorkArea.Left, WorkArea.Right),
            Math.Clamp(Anchor.Y, WorkArea.Top, WorkArea.Bottom));
        CurrentOnGround = IsOnGround(Anchor);
        double goal = Math.Clamp(target.X, WorkArea.Left, WorkArea.Right);
        _action = new ErrandAction(_frames["approach"], _frames["fall"], _frames["land"], goal);
    }
    /// <summary>While staying, turn to face a point (original SitAndFaceMouse).</summary>
    public void FacePoint(Point p) { _cursor = p; _cursorKnown = true; if (_action is StayAction) LookRight = p.X >= Anchor.X; }
}
