using System.Windows;
using NeuroPet.Core;
using NeuroPet.Core.Actions;
using Point = System.Windows.Point;

namespace NeuroPet.App;

public partial class MainWindow
{
    internal static (MainWindow Pet, System.Windows.Vector Velocity)? AimCookie(
        CookieWindow piece, Rect area, System.Windows.Vector flick, double scale)
    {
        if (!CookiesOn || Memory.Silent(DateTimeOffset.Now)) return null;
        bool intercept = piece.Victim != null && Random.Shared.NextDouble() < .35;
        double best = double.PositiveInfinity;
        (MainWindow, System.Windows.Vector)? aim = null;
        foreach (var pet in Pets)
        {
            bool owner = piece.Victim == pet.Account;
            if (pet.Account == "Tuteling" || !pet.CanEat || pet._mascot.WorkArea != area ||
                !pet._mascot.CurrentOnGround || !(pet._mascot.IsFree || pet._mascot.CookieChase != null) ||
                !owner && (pet.Full || piece.Victim != null && !intercept)) continue;
            if (SnackPursuit.Aim(piece.Center, flick, pet.MouthPosition(), area, scale) is not { } hit) continue;
            double miss = hit.Miss - (intercept && !owner ? 100000 : 0);
            if (miss >= best) continue;
            best = miss;
            aim = (pet, hit.Velocity);
        }
        return aim;
    }

    private CookieWindow? _pursued;
    private void ChaseStolenCookie(CookieWindow cookie)
    {
        if (Account == "Tuteling" || !cookie.Held || cookie.Victim != Account || !CanEat || !_mascot.IsFree ||
            Math.Abs(_mascot.Anchor.Y - _mascot.WorkArea.Bottom) > 2 || _gameMode || _busy || Memory.Silent(DateTimeOffset.Now)) return;
        _pursued = cookie;
        _mascot.ChaseCookie(cookie.Center, _scale);
    }

    private void CheckPursuit()
    {
        if (_pursued is not { } cookie) return;
        var pursuit = _mascot.CookieChase;
        if (pursuit == null || !cookie.Held || !cookie.IsVisible || !CanEat || _gameMode || _busy ||
            Memory.Silent(DateTimeOffset.Now) || cookie.Victim != Account)
        {
            _pursued = null;
            _mascot.StopCookieChase();
            return;
        }
        pursuit.Target = cookie.Center;
        if (!pursuit.Reached) return;
        _pursued = null;
        cookie.Reclaim();
        Consume(cookie, 3);
        _life.Touch(4);
    }

    private MealAction? _meal;
    private string _mealOwner = "";
    private MainWindow? _robber, _shareWith;
    private string? _originalOwner;
    private bool _originalOwnerBankTracked;
    private long _protestAt, _reclaimAt;
    private bool _consideredSharing, _consideredTheft, _shared;
    private long _shareAt;
    private static long _nextTheft, _nextEnvy, _nextGuard;
    internal Mascot Actor => _mascot;
    internal int MealBites => _meal?.Bites ?? -1;
    internal static int FinishedCookies => Memory.Cookies;

    private string GiveCookie()
    {
        if (!CookiesOn) return "Cookies are disabled in Settings.";
        if (Full) return EventLine("cookie.full", "I'm full!");
        if (!CanEat || _meal != null) return "Give me a moment to finish first.";
        BeginMeal(1, 0);
        return EventLine("cookie.fed", "Thanks for the cookie!");
    }

    private void BeginMeal(int way, int eaten, bool shared = false)
    {
        _meal = _mascot.Eat(way, eaten);
        _mealOwner = Account;
        _originalOwner = null;
        _originalOwnerBankTracked = false;
        _shared = shared;
        _consideredSharing = _consideredTheft = shared || eaten > 1;
        _robber = _shareWith = null;
        _shareAt = 0;
    }

    private void ClearMeal()
    {
        _robber?.StopSnackRun();
        _robber = _shareWith = null;
        _meal = null;
        _shared = false;
    }

    private void StopSnackRun()
    {
        if (_mascot.PursuingSnack) _mascot.Sit();
    }

    private void UpdateMeal()
    {
        if (_meal is not { } meal) return;
        if (meal.Bites >= 4 || meal != _mascot.Meal)
        {
            ClearMeal();
            if (meal.Removed >= 4)
            {
                Memory.Cookies++;
                Journal.Count("Cookies");
                _meals.Enqueue(Environment.TickCount64);
                _life.Touch(4);
                SaveMemory();
                if (!_gameMode && !_busy && !Memory.Silent(DateTimeOffset.Now))
                {
                    if (Full) SayCategory("cookie.full");
                    else if (Random.Shared.NextDouble() < .6) SayCategory("cookie.yum");
                }
            }
            else if (IsVisible && !_gameMode && !IsHiding)
            {
                var piece = new CookieWindow(Pack, FeedAt) { Owner = Primary };
                piece.Offer(_mascot.WorkArea, MouthPosition(), _scale, bites: meal.Removed);
                piece.DropFrom(this);
            }
            return;
        }
        if (_gameMode || _busy || _paused || _dragging || !IsVisible || Resting || Memory.Silent(DateTimeOffset.Now) ||
            Account == "Tuteling" || _menuPressed || ContextMenu.IsOpen) return;
        long now = Environment.TickCount64;
        bool autoplay = _settings.AutoPlay && _settings.AutoSkits && !HasConversation;
        if (_originalOwner is { } victim && autoplay && _robber == null && now >= _protestAt)
        {
            if (CookiePartner(victim, 1100) is { } owner)
            {
                if (_reclaimAt == 0)
                {
                    owner.SayCategory("cookie.mine");
                    _reclaimAt = now + 1000;
                }
                else if (now >= _reclaimAt)
                {
                    _robber = owner;
                    owner._mascot.ApproachSnack(_mascot.Anchor.X);
                }
            }
            _protestAt = now + 300;
        }
        if (!autoplay && _robber == null && _shareWith == null) return;
        if (DialogueAllowed && autoplay && now >= _nextGuard && meal.Removed < 4 && _settings.DialogueBubbles)
        {
            var cursor = System.Windows.Forms.Cursor.Position;
            var point = new Point(cursor.X / _mascot.DpiX, cursor.Y / _mascot.DpiY);
            if ((point - MouthPosition()).Length < 52 * _scale)
            {
                _nextGuard = now + 15000;
                if (Random.Shared.NextDouble() < .5) SayCategory("cookie.guard");
            }
        }
        if (!_consideredTheft && _shareWith == null && Account == "Neuron" && meal.Bites <= 1)
        {
            _consideredTheft = true;
            if (now >= _nextTheft)
            {
                _nextTheft = now + 20000;
                if (Random.Shared.NextDouble() < .4 && CookiePartner("Eviling", 1100) is { } other)
                    StartTheft(other);
            }
        }
        if (_robber is { } thief)
        {
            if (!CanJoinMeal(thief) || !thief._mascot.PursuingSnack && DistanceTo(thief) > 50 || meal.Removed >= 4)
            {
                thief.StopSnackRun();
                _robber = null;
            }
            else if (DistanceTo(thief) <= 50)
            {
                ClearMeal();
                _mascot.Sit();
                thief.BeginMeal(3, meal.Removed, true);
                bool reclaimed = _originalOwner == thief.Account;
                Journal.Transfer(_mealOwner, thief.Account);
                if (reclaimed && thief.Account == "Eviling" && _originalOwnerBankTracked) Journal.ReclaimDebt();
                Journal.Count(reclaimed ? "Cookies reclaimed" : "Pet thefts");
                SaveMemory();
                SayCategory(reclaimed ? "cookie.stolen" : "cookie.robbed");
                thief.SayCategory(reclaimed ? "cookie.regain" : "cookie.rob");
                return;
            }
        }
        if (_robber != null) return;
        if (!_consideredSharing && meal.Bites == 1)
        {
            _consideredSharing = true;
            if (now >= _nextEnvy && Random.Shared.NextDouble() < .65 &&
                CookiePartner(Account == "Neuron" ? "Eviling" : "Neuron", 1000) is { } sister)
            {
                _nextEnvy = now + 45000;
                if (Random.Shared.NextDouble() < (Account == "Eviling" ? .24 : .4)) WaitToShare(sister);
                else sister.SayCategory("cookie.eye");
            }
        }
        if (_shareWith is not { } recipient || meal.Bites < 1) return;
        if (!CanJoinMeal(recipient) || meal.Bites > 2) { _shareWith = null; return; }
        if (_shareAt == 0)
        {
            SayCategory("cookie.share");
            _shareAt = now + (long)(1100 / Math.Max(1, _mascot.Speed));
            return;
        }
        if (now < _shareAt) return;
        _shareWith = null;
        if (!meal.Split()) return;
        _shared = true;
        var half = new CookieWindow(Pack, FeedAt) { Owner = Primary };
        half.Offer(_mascot.WorkArea, MouthPosition(), _scale, bites: 2);
        half.PassTo(recipient, recipient.MouthPosition());
        _life.Touch(6);
        recipient._life.Touch(6);
        Journal.Count("Cookies shared");
        SaveMemory();
    }

    private Point MouthPosition()
    {
        var point = PetImage.TranslatePoint(new Point(PetImage.ActualWidth / 2, PetImage.ActualHeight / 2), this);
        return new Point(Left + point.X, Top + point.Y + (Account == "Tuteling" ? 42 * _scale : 0));
    }

    private double DistanceTo(MainWindow other) => Math.Abs(_mascot.Anchor.X - other._mascot.Anchor.X) / _scale;
    private bool CanJoinMeal(MainWindow p) => p != this && p.IsLoaded && p.CanEat && !p.Full &&
        p._meal == null && p._mascot.IsFree && !p._mascot.IsFollowing && !p._mascot.Meeting && !p.ContextMenu.IsOpen &&
        p._mascot.WorkArea == _mascot.WorkArea && Math.Abs(p._mascot.Anchor.Y - _mascot.Anchor.Y) <= 8 &&
        Math.Abs(p._mascot.Anchor.Y - _mascot.WorkArea.Bottom) <= 8 && !p._life.Sulking(DateTimeOffset.Now);

    private MainWindow? CookiePartner(string account, int range) => Pets.Where(p => p.Account == account &&
        CanJoinMeal(p) && DistanceTo(p) <= range && !Pets.Any(other => other._robber == p || other._shareWith == p) &&
        !_snackClaims.ContainsValue(p)).MinBy(DistanceTo);

    private string ShareCookie()
    {
        if (!CookiesOn) return "Cookies are disabled in Settings.";
        if (Account == "Tuteling") return "Ask Neuro or Evil to share.";
        if (_shared || _meal?.Bites >= 2 || _robber != null || _shareWith != null) return "Try again with a fresh cookie.";
        var other = CookiePartner(Account == "Neuron" ? "Eviling" : "Neuron", 1000);
        if (other == null) return "I need my sister nearby on the floor.";
        if (_meal == null)
        {
            string reply = GiveCookie();
            if (_meal == null) return reply;
        }
        WaitToShare(other);
        return "I'll split it with my sister.";
    }

    private void WaitToShare(MainWindow other)
    {
        _shareWith = other;
        other._mascot.WaitForSnack(_mascot.Anchor.X);
        _consideredTheft = _consideredSharing = true;
    }

    private string RobCookie()
    {
        if (!CookiesOn) return "Cookies are disabled in Settings.";
        var owner = Pets.Where(p => p.Account == "Neuron" && p._meal is { Bites: <= 1 } && p._robber == null &&
            p._shareWith == null && !p._shared && p.IsVisible && !p._paused).MinBy(DistanceTo);
        if (owner == null) return "Neuro needs to be eating a fresh cookie.";
        var thief = Account == "Eviling" && owner.CanJoinMeal(this) && owner.DistanceTo(this) <= 1100
            ? this : owner.CookiePartner("Eviling", 1100);
        if (thief == null) return "Evil needs to be nearby on the floor.";
        owner.StartTheft(thief);
        return "Evil is going for Neuro's cookie!";
    }

    private void StartTheft(MainWindow thief)
    {
        _nextTheft = Environment.TickCount64 + 120000;
        _consideredTheft = true;
        _robber = thief;
        thief._mascot.ApproachSnack(_mascot.Anchor.X);
    }
}
