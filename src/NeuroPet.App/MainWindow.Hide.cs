using NeuroPet.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Point = System.Windows.Point;

namespace NeuroPet.App;

internal sealed record HidingPlace(nint Handle, Rect Window, int Side, double Along, Rect Visible)
{
    private static Rect Strip(Rect w, int side, double along, double scale) => side == 0
        ? new(w.Left + along - 44 * scale, w.Top - 66 * scale, 88 * scale, 64 * scale)
        : new(side < 0 ? w.Left - 44 * scale : w.Right + 1, w.Top + along - 122 * scale, 43 * scale, 100 * scale);

    public static HidingPlace? Choose(IEnumerable<(nint Handle, Rect Bounds)> windows, Rect area,
        double scale, IEnumerable<Rect> taken, Random random)
    {
        var blocked = taken.ToList();
        var places = new List<HidingPlace>();
        foreach (var (handle, w) in windows)
        {
            for (int side = -1; side <= 1; side++)
            {
                if (side == 0 ? w.Width < 150 * scale : w.Width < 110 * scale || w.Height < 140 * scale) continue;
                for (int i = 0; i < 7; i++)
                {
                    double along = side == 0 ? 60 * scale + random.NextDouble() * (w.Width - 120 * scale)
                        : i == 0 ? w.Height - 1 : 132 * scale + random.NextDouble() * (w.Height - 136 * scale);
                    if (side != 0)
                    {
                        along = Math.Min(along, area.Bottom - w.Top);
                        if (along < 128 * scale) continue;
                    }
                    Rect strip = Strip(w, side, along, scale);
                    if (!area.Contains(strip) || blocked.Any(b => b.IntersectsWith(strip))) continue;
                    places.Add(new(handle, w, side, along, strip));
                    break;
                }
            }
            blocked.Add(w);
        }
        return places.Count == 0 ? null : places[random.Next(places.Count)];
    }

    internal double Offset(double scale) => Math.Min(Along, Side == 0 ? Window.Width - 40 * scale : Window.Height);

    internal HidingPlace? Follow(Rect moved, Rect area, double scale)
    {
        if (moved.Width < 60 * scale || moved.Height <= 0) return null;
        var next = this with { Window = moved };
        var strip = Strip(moved, Side, next.Offset(scale), scale);
        return area.Contains(strip) ? next with { Visible = strip } : null;
    }
}

// Match the English reading estimate when no clip plays. An actual voice
// replaces that estimate and gets a short pause after its final syllable.
internal sealed class HideOpening(int characters)
{
    private bool _voiced;
    private long _release = characters == 0 ? 0 : Math.Min(3500, 800 + 110 * (long)Math.Ceiling(characters * .4));

    internal int Delay(long elapsed, bool speaking)
    {
        if (_voiced && !speaking) _release = elapsed + 300;
        _voiced = speaking;
        return HideRound.OpeningDelay(elapsed, speaking || elapsed < _release);
    }
}

// All times are monotonic milliseconds. Window enumeration runs off the
// dispatcher, and the search clock starts only once a real spot is ready.
internal sealed class HideRound(long start, int away, double seed)
{
    // The reference uses a seed in [0, 9), both as the sway phase and to
    // choose the direction when peeking over a window.
    internal static double Seed(double sample) => Math.Clamp(sample, 0, Math.BitDecrement(1d)) * 9;
    internal static int OpeningDelay(long elapsed, bool speaking) => elapsed < 600 ? (int)(600 - elapsed)
        : speaking && elapsed < 9600 ? (int)Math.Min(80, 9600 - elapsed) : 0;

    internal long Start => start;
    internal long SearchAt => start + 520 + away;
    internal long? PeekAt { get; private set; }
    internal long? BackAt { get; private set; }
    internal bool Searching { get; private set; }
    internal bool CanFind(long now) => PeekAt is long t && now >= t && now - t < 75000;
    internal bool Won(long now) => PeekAt is long t && now - t >= 75000;
    private long _hint;

    internal bool BeginSearch(long now)
    {
        if (now < SearchAt || Searching || PeekAt != null || BackAt != null) return false;
        Searching = true;
        return true;
    }

    internal void FinishSearch(long now, bool found)
    {
        if (!Searching) return;
        Searching = false;
        if (found) { PeekAt = now; _hint = now + 25000; }
        else BackAt = now;
    }

    internal bool Hint(long now)
    {
        if (PeekAt is not long t || now < _hint || now - t >= 67000) return false;
        _hint = now + 25000;
        return true;
    }

    internal double Down(long now)
    {
        double part = Math.Clamp((now - (BackAt ?? start)) / 520d, 0, 1);
        return 132 * (BackAt == null ? part * part : 1 - part * part);
    }

    internal double Reveal(long now, bool top, bool small)
    {
        static double Smooth(double x) => x * x * (3 - 2 * x);
        double elapsed = now - (PeekAt ?? now);
        double rise = Smooth(Math.Clamp(elapsed / 900, 0, 1));
        double wave = Smooth(.5 + .5 * Math.Sin(elapsed * .0009 + seed));
        double amount = small ? top ? 11 + 8 * wave : 24 + 12 * wave
                              : top ? 36 + 22 * wave : 20 + 13 * wave;
        return Math.Max(0, rise * amount - (1 - rise) * 4);
    }

    internal bool LookRight(int side) => side > 0 || side == 0 && seed > 4.5;
}

public partial class MainWindow
{
    private HidingPlace? _hiding;
    private HideRound? _hideRound;
    private Point _hideStart;
    private bool _checkingHide;
    private int _hideGeneration;
    private int _hideTicket;
    internal bool IsHiding => _hiding != null;
    internal HideRound? ActiveHideRound => _hideRound;

    private HidingPlace? FindSpot(List<(nint Handle, Rect Bounds)> windows)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        Rect Convert(Rect w) => new(w.X / dpi.DpiScaleX, w.Y / dpi.DpiScaleY, w.Width / dpi.DpiScaleX, w.Height / dpi.DpiScaleY);
        return HidingPlace.Choose(windows.Select(w => (w.Handle, Convert(w.Bounds))), _mascot.WorkArea,
            _scale, Pets.Where(p => p != this && p.IsHiding && p._hideRound?.BackAt == null)
                .Select(p => p._hiding!.Visible), Random.Shared);
    }

    private bool CanHide => IsLoaded && !_locked && !_clickThrough && !_busy && !_originalRunning &&
        ReadyForPerformance && !HasConversation && !HasPendingRps && _mascot.SnackBites < 0;

    private async void StartHiding(bool everyone)
    {
        if (_clickThrough || _gameMode || _locked || _busy) { ShowBubble("Turn off click-through and quiet modes to play."); return; }
        var host = Primary;
        int id = ++host._hideGeneration;
        bool Current() => IsLoaded && host.IsLoaded && id == host._hideGeneration && !_locked && !_gameMode && !_busy && !_clickThrough;
        var group = Pets.Where(p => (everyone ? p._cloneUntil == null : p == this) && p.CanHide)
            .Select(p => (Pet: p, Ticket: p._hideTicket)).ToArray();
        if (group.Length == 0) return;
        var windows = await Task.Run(WindowScanner.HidingWindows);
        if (!Current()) return;
        var ready = group.Where(x => x.Pet.CanHide && x.Pet._hideTicket == x.Ticket).ToArray();
        if (ready.Length == 0) return;
        var speaker = ready.Select(x => x.Pet).Where(p => p.Account != "Tuteling")
            .OrderByDescending(p => p == this).FirstOrDefault();
        if (!ready.Any(x => x.Pet.FindSpot(windows) != null))
        {
            var narrator = speaker ?? Pets.FirstOrDefault(p => p.CanHide && p.Account != "Tuteling") ?? this;
            narrator.Respond(narrator.EventLine("hide.nowhere", "I need an open window with some space around it."));
            return;
        }

        var line = speaker?.EventLine("hide.start", "Find me!");
        if (speaker != null && line != null) speaker.Respond(line);
        var opening = new HideOpening(speaker is { DialogueAllowed: true } && speaker._settings.DialogueBubbles ? line?.Length ?? 0 : 0);
        long start = Environment.TickCount64;
        while (Current())
        {
            int wait = opening.Delay(Environment.TickCount64 - start,
                speaker is { IsLoaded: true } && (speaker.VoiceInProgress() || speaker.HasConversation));
            if (wait == 0) break;
            await Task.Delay(wait);
        }
        if (!Current()) return;
        windows = await Task.Run(WindowScanner.HidingWindows);
        bool started = false;
        foreach (var (pet, ticket) in ready)
        {
            if (started) await Task.Delay(350);
            if (!Current()) return;
            if (!pet.CanHide || pet._hideTicket != ticket || pet.FindSpot(windows) is not { } spot) continue;
            pet.HideAt(spot, 0);
            started = true;
        }
        if (!started && speaker?.CanHide == true && speaker.FindSpot(windows) == null)
            speaker.Respond(speaker.EventLine("hide.nowhere", "I couldn't find a place to hide."));
    }

    internal void HideAt(HidingPlace spot, int delay)
    {
        _hideStart = _mascot.Anchor;
        _hiding = spot;
        _hideRound = new HideRound(Environment.TickCount64 + delay, Random.Shared.Next(1560, 3121), HideRound.Seed(Random.Shared.NextDouble()));
        _mascot.BeginHiding();
    }

    private async void FindAfterCountdown(HideRound round)
    {
        if (_hiding?.Handle == 0) { round.FinishSearch(round.SearchAt, true); return; }
        var windows = await Task.Run(WindowScanner.HidingWindows);
        if (!IsLoaded || _hideRound != round) return;
        var spot = FindSpot(windows);
        CompleteHideSearch(round, spot, Environment.TickCount64);
    }

    internal void CompleteHideSearch(HideRound round, HidingPlace? spot, long now)
    {
        if (!IsLoaded || _hideRound != round || !round.Searching) return;
        round.FinishSearch(now, spot != null);
        if (spot != null) _hiding = spot;
        else if (Account != "Tuteling") Respond(EventLine("hide.nowhere", "I couldn't find a place to hide."));
    }

    private async void UpdateHiding()
    {
        if (_checkingHide || !Pets.Any(p => p.IsHiding)) return;
        if (_gameMode || _busy || _clickThrough) { EndAllHiding(); return; }
        var active = Pets.Where(p => p._hideRound?.PeekAt != null && p._hiding?.Handle != 0)
            .Select(p => (Pet: p, Round: p._hideRound)).ToArray();
        if (active.Length == 0) return;
        _checkingHide = true;
        try
        {
            var windows = await Task.Run(WindowScanner.HidingWindows);
            foreach (var (pet, round) in active)
            {
                if (!pet.IsLoaded || pet._hideRound != round || pet._hiding is not { } place) continue;
                var w = windows.FirstOrDefault(w => w.Handle == place.Handle).Bounds;
                var dpi = VisualTreeHelper.GetDpi(pet);
                var moved = new Rect(w.Left / dpi.DpiScaleX, w.Top / dpi.DpiScaleY, w.Width / dpi.DpiScaleX, w.Height / dpi.DpiScaleY);
                if (place.Follow(moved, pet._mascot.WorkArea, pet._scale) is { } next) pet._hiding = next;
                else pet.FinishFind(false);
            }
        }
        finally { _checkingHide = false; }
    }

    private void RenderHiding()
    {
        var round = _hideRound!;
        long now = Environment.TickCount64;
        if (!_mascot.InHidingPose || _gameMode || _busy || _clickThrough) { EndHiding(); return; }
        if (now < round.Start) return;
        if (round.BeginSearch(now)) FindAfterCountdown(round);
        if (round.PeekAt == null)
        {
            if (round.BackAt == null) Bubble.Visibility = Visibility.Collapsed;
            if (round.BackAt is long back && now - back >= 520)
            {
                EndHiding(fall: false);
                return;
            }
            if (now >= round.Start + 520 && round.BackAt == null) { Sprite.Opacity = 0; return; }
            if (_mascot.CurrentFramePair() is not { } sitting) return;
            RenderSprite(sitting);
            if (!double.IsFinite(Sprite.Height) || !double.IsFinite(Sprite.Width)) return;
            Sprite.Opacity = 1;
            double down = round.Down(now) * _scale;
            Top = _hideStart.Y - Sprite.Height + down - Canvas.GetTop(Sprite);
            Sprite.Clip = new RectangleGeometry(new Rect(0, 0, Sprite.Width, Math.Max(0, Sprite.Height - down)));
            return;
        }
        if (round.Won(now)) { EndHiding(EventLine("hide.win", "I win! You couldn't find me.")); return; }
        if (round.Hint(now) && Account != "Tuteling" && !Memory.Silent(DateTimeOffset.Now) &&
            !Pets.Any(p => p.HasConversation || p.VoiceInProgress() || p._mascot.IsSinging || p._chatRequest != null))
            Respond(EventLine("hide.hint", "Still looking?"));

        var place = _hiding!;
        bool top = place.Side == 0, small = Account == "Tuteling";
        double reveal = round.Reveal(now, top, small) * _scale;
        double along = place.Offset(_scale);
        var w = place.Window;
        _mascot.LookRight = round.LookRight(place.Side);
        _mascot.Anchor = top ? new Point(w.Left + along, w.Top + (small ? 34 : 122) * _scale - reveal)
            : new Point((place.Side < 0 ? w.Left : w.Right) + place.Side * (reveal - 40 * _scale), w.Top + along);
        if (_mascot.CurrentFramePair() is not { } pair) return;
        RenderSprite(pair);
        double width = Sprite.Width, height = Sprite.Height;
        if (!double.IsFinite(width) || !double.IsFinite(height)) return;
        Sprite.Opacity = 1;
        if (top)
        {
            double y = Math.Min(reveal, height);
            Top = w.Top - y - Canvas.GetTop(Sprite) - (Bubble.Visibility == Visibility.Visible ? CaptionHeight : 0);
            Sprite.Clip = new RectangleGeometry(new Rect(0, 0, width, y));
        }
        else
        {
            double x = Math.Min(reveal, width);
            bool left = place.Side < 0;
            Left = (left ? w.Left - x : w.Right - width + x) - Canvas.GetLeft(Sprite);
            bool start = left != (Sprite.RenderTransform == Flip);
            Sprite.Clip = new RectangleGeometry(new Rect(start ? 0 : width - x, 0, x, height));
        }
    }

    private void FindHidingPet()
    {
        if (_hideRound?.CanFind(Environment.TickCount64) != true || !_mascot.InHidingPose) return;
        FinishFind(true);
    }

    private async void FinishFind(bool clicked)
    {
        EndHiding();
        if (clicked)
        {
            StopVoice();
            Bubble.Visibility = Visibility.Collapsed;
            Journal.Count("Hide-and-seek finds");
            SaveMemory();
            if (!Primary._settings.Muted && !_locked && !_busy && !_gameMode && !Memory.Silent(DateTimeOffset.Now))
                ReferenceChime.Play();
        }
        int spoken = _speechGeneration, game = Primary._hideGeneration, ticket = _hideTicket;
        await Task.Delay(150);
        if (CanHide && _speechGeneration == spoken && Primary._hideGeneration == game && _hideTicket == ticket)
            Respond(EventLine("hide.found", clicked ? "You found me!" : "There goes my hiding place!"));
    }

    internal void EndHiding(string? message = null, bool fall = true)
    {
        _hideTicket++; // Also cancel a participant still waiting for the opening line or a group turn.
        if (_hiding == null) return;
        _hiding = null;
        _hideRound = null;
        Sprite.Clip = null;
        Sprite.Opacity = 1;
        _mascot.FinishHiding(fall);
        if (message != null && Account != "Tuteling") Respond(message);
    }

    private static void EndAllHiding()
    {
        Primary._hideGeneration++;
        foreach (var pet in Pets) pet.EndHiding();
    }
}
