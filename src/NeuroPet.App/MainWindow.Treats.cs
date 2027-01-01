using System.Windows;
using System.Windows.Controls;
using NeuroPet.Core.Actions;
using System.Windows.Media;
using Point = System.Windows.Point;
using Brushes = System.Windows.Media.Brushes;
using Pen = System.Windows.Media.Pen;

namespace NeuroPet.App;

internal enum Treat { Cookie, BananaRum, Ram, Cork }

internal static class TreatArt
{
    public static DrawingImage Draw(Treat kind, int state = 0)
    {
        var art = new DrawingGroup();
        using (var dc = art.Open())
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0,0,50,50));
            var edge = new Pen(Brushes.MidnightBlue, 1.7);
            if (kind == Treat.Cork)
            {
                dc.DrawRoundedRectangle(Brushes.Peru, edge, new Rect(9, 5, 32, 40), 5, 5);
                dc.DrawEllipse(Brushes.BurlyWood, edge, new Point(25, 8), 16, 5);
                dc.DrawLine(new Pen(Brushes.SaddleBrown, 3), new Point(13, 29), new Point(37, 29));
            }
            else if (kind == Treat.Ram)
            {
                if (state > 0) dc.PushClip(Geometry.Parse("M0,0 H34 L27,16 31,21 25,26 29,31 24,37 V50 H0 Z"));
                dc.DrawRoundedRectangle(Brushes.SeaGreen, edge, new Rect(2,14,46,20),2,2);
                for (int i = 0; i < 4; i++)
                    dc.DrawRectangle(Brushes.MidnightBlue, new Pen(Brushes.Aquamarine,.75), new Rect(6+10*i,17,8,11));
                for (int i = 0; i < 14; i++)
                    if (i != 6) dc.DrawRectangle(Brushes.Gold,null,new Rect(5+3*i,31,2,4));
                if (state > 0) dc.Pop();
            }
            else
            {
                dc.DrawGeometry(state >= 2 ? Brushes.PaleTurquoise : Brushes.SaddleBrown, edge, Geometry.Parse(
                    "M20,4 H30 V16 Q39,20 38,27 L37,45 Q25,50 13,45 L12,27 Q11,20 20,16 Z"));
                if (state == 0) dc.DrawRoundedRectangle(Brushes.OrangeRed, edge, new Rect(18,2,14,6),2,2);
                else dc.DrawEllipse(Brushes.LightBlue, edge, new Point(25, 4), 6, 2);
                dc.DrawRoundedRectangle(Brushes.PapayaWhip, null, new Rect(13,24,24,17),2,2);
                dc.DrawGeometry(Brushes.Gold, new Pen(Brushes.Chocolate,1), Geometry.Parse(
                    "M17,29 Q29,39 32,26 Q34,39 22,37 Q17,36 17,29 Z"));
                dc.DrawLine(new Pen(Brushes.Gold,2),new Point(22,10),new Point(22,17));
            }
        }
        var image = new DrawingImage(art);
        image.Freeze();
        return image;
    }
}

public partial class MainWindow
{
    private static readonly HashSet<CookieWindow> Treats = new();
    private readonly Queue<long> _tasted = new();
    private long _tipsyUntil, _refusedUntil;
    private TasteAction? _taste;
    private readonly RotateTransform _tilt = new();
    private int _heldState;
    private bool _drinkLine;
    internal bool Tipsy => _tipsyUntil > Environment.TickCount64;
    internal static bool Accepts(Treat kind, string character) => kind switch
    {
        Treat.Cork => false,
        Treat.BananaRum => character == "Tuteling",
        Treat.Ram => character != "Tuteling" && character != "Vedaling",
        _ => true
    };

    private bool TreatFull
    {
        get
        {
            while (_tasted.TryPeek(out long oldest) && Environment.TickCount64 - oldest >= 480000) _tasted.Dequeue();
            return _tasted.Count >= 4;
        }
    }

    internal void OfferTreat(bool rum)
    {
        if (Treats.Count(p => !p.Discarded) + Pets.Count(p => p._taste != null) >= 5) { ShowBubble("Five snacks is plenty. Clear some first."); return; }
        var kind = rum ? Treat.BananaRum : Treat.Ram;
        var a = _mascot.Anchor;
        double delta = a.X > _mascot.WorkArea.Left + _mascot.WorkArea.Width / 2 ? -125 : 125;
        var piece = LooseTreat(kind, 0, new Point(a.X + delta * _scale, a.Y - 130 * _scale));
        piece.StartFalling();
        if (!rum) ShowBubble(EventLine("ram.see", "RAM!"), dialogue: true);
        else if (Pets.Any(p => p.Account == "Tuteling" && p.CanEat))
            CommentOnRum("rum.see");
    }

    private static void CommentOnRum(string key)
    {
        var watcher = Pets.FirstOrDefault(p => p.Account is "Eviling" or "Neuron" && p.CanEat && p._mascot.IsFree);
        if (watcher != null && !Memory.Silent(DateTimeOffset.Now) && Dialogue.Next(watcher.Account + "." + key) is { } line)
            watcher.ShowBubble(AddressText(line), dialogue: true);
    }

    private static async Task CommentOnRumLater(string key, int delay = 3800)
    {
        await Task.Delay(delay);
        CommentOnRum(key);
    }

    private async Task AnnounceSoberLater()
    {
        await Task.Delay(900);
        if (!IsLoaded || Tipsy || _taste != null || !CanTalk(true)) return;
        ShowBubble(EventLine("rum.sober", "Squeak?"), dialogue: true);
        _ = CommentOnRumLater("rum.sober", 2600);
    }

    private async Task CommentOnRamLater(bool full)
    {
        await Task.Delay(300);
        if (IsLoaded && CanTalk(true) && !VoiceInProgress())
            ShowBubble(full ? EventLine("ram.full", "I'm full!") : EventLine("ram.yum", "Crunchy! More memory for me."), dialogue: true);
    }

    private CookieWindow LooseTreat(Treat kind, int state, Point point)
    {
        var piece = new CookieWindow(Pack, FeedAt) { Owner = Primary, Kind = kind };
        Treats.Add(piece);
        piece.Closed += (_, _) => Treats.Remove(piece);
        piece.Offer(_mascot.WorkArea, point, _scale, bites: state);
        return piece;
    }

    internal static void SoberUp()
    {
        long now = Environment.TickCount64;
        foreach (var p in Pets) if (p._tipsyUntil > now) p._tipsyUntil = now;
    }

    private static void RemoveTreatWindows()
    {
        foreach (var piece in Treats.ToArray()) piece.Close();
    }

    private static void ClearTreats()
    {
        foreach (var p in Pets)
        {
            p._mascot.CancelTaste();
            p.InHand.Source = null;
            p._taste = null;
            p._tipsyUntil = 0;
        }
        RemoveTreatWindows();
    }

    private static void TickTreats()
    {
        long now = Environment.TickCount64;
        foreach (var piece in Treats.Where(t => !t.Held && !t.Flying && now >= t.Expires).ToArray()) piece.Close();
        foreach (var p in Pets)
        {
            if (p._tipsyUntil > 0 && p._tipsyUntil <= now)
            {
                p._tipsyUntil = 0;
                if (p.CanEat && p.Account == "Tuteling") _ = p.AnnounceSoberLater();
            }
            if (p._tipsyUntil <= now || p._mascot.CharacterName != "Tuteling" || !p.CanEat || !p._mascot.IsFree) continue;
            p.BeginTipsy();
        }
    }

    private void BeginTipsy(TasteAction? completedTaste = null) => _mascot.StartTipsy(_scale, () => Tipsy, () =>
    {
        if (!VoiceInProgress() && !HasConversation)
            ShowBubble(EventLine("rum.hic", "Hic!"), dialogue: true);
    }, completedTaste);

    internal void Taste(Treat kind, int state)
    {
        bool bottle = kind == Treat.BananaRum;
        _taste = _mascot.Taste(bottle, state > 0);
        _drinkLine = false;
        _heldState = -1;
        InHand.RenderTransform = _tilt;
        if (bottle && state == 0)
        {
            var cork = LooseTreat(Treat.Cork, 0, MouthPosition());
            cork.LaunchCork(_mascot.LookRight, _scale);
            if (!Primary._settings.Muted && !_locked && !_gameMode && !_busy && !Memory.Silent(DateTimeOffset.Now))
                ReferenceCork.Play(Primary._settings.VoiceVolume);
        }
    }

    private void PlaceTreat(double width, double height)
    {
        if (_taste is not { } action || _mascot.Tasting != action) { InHand.Source = null; return; }
        if (_heldState != action.State || InHand.Source == null)
        {
            _heldState = action.State;
            InHand.Source = TreatArt.Draw(action.Bottle ? Treat.BananaRum : Treat.Ram, action.State);
        }
        double t = action.Elapsed;
        double lift = Math.Clamp(t / .38, 0, 1) * Math.Clamp((2.36 - t) / .45, 0, 1);
        double size = (action.Bottle ? 44 : 38) * _scale;
        double x = width / 2 - (action.Bottle ? 36 - lift * 13 : 7) * _scale;
        double y = height - (action.Bottle ? 19 + 17 * lift : 42 + 3 * Math.Sin(t * 14)) * _scale;
        _tilt.Angle = action.Bottle ? lift * (107 + 8 * Math.Sin(t * 12)) : -12 + 7 * Math.Sin(t * 9);
        InHand.Width = InHand.Height = size;
        Canvas.SetLeft(InHand, x - size / 2);
        Canvas.SetTop(InHand, y - size / 2);
    }

    private void UpdateTaste()
    {
        if (_taste is not { } action) return;
        if (_mascot.Tasting == action && !action.Finished)
        {
            if (action.Bottle && !_drinkLine && action.Elapsed >= .35)
            {
                _drinkLine = true;
                ShowBubble(EventLine("rum.drink", "Banana rum! Hic!"), dialogue: true);
            }
            return;
        }
        _taste = null;
        InHand.Source = null;
        var kind = action.Bottle ? Treat.BananaRum : Treat.Ram;
        if (action.Bottle || !action.Finished)
        {
            var a = _mascot.Anchor;
            var side = _mascot.LookRight ? 46.5 : -46.5;
            var drop = LooseTreat(kind, action.State, action.Finished ?
                new Point(a.X + side * _scale, a.Y - 24 * _scale) : MouthPosition());
            if (drop.Discarded) drop.StartFalling();
            else drop.DropFrom(this);
        }
        if (!action.Finished && !action.Sipped) return;
        long now = Environment.TickCount64;
        _ = TreatFull; // Expire old snacks before choosing the first-drink response.
        _tasted.Enqueue(now);
        _life.Touch(5);
        AdjustAffinity(1);
        bool rum = kind == Treat.BananaRum;
        Journal.Count(rum ? "Banana rum" : "RAM sticks");
        SaveMemory();
        if (rum)
        {
            _tipsyUntil = Math.Min(now + 100000, Math.Max(now, _tipsyUntil) + 38000);
            if (action.Finished && _mascot.CharacterName == "Tuteling" && CanEat) BeginTipsy(action);
            _ = CommentOnRumLater(_tasted.Count > 1 ? "rum.scold" : "rum.drunk");
        }
        else
        {
            _ = CommentOnRamLater(TreatFull);
        }
    }
}
