using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using NeuroPet.Core;
using Point = System.Windows.Point;
using Brushes = System.Windows.Media.Brushes;
using Brush = System.Windows.Media.Brush;
using Pen = System.Windows.Media.Pen;

namespace NeuroPet.App;

internal sealed class CelebrationWindow : Window
{
    [DllImport("user32.dll")] private static extern int GetWindowLong(nint h, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(nint h, int index, int value);
    private readonly DispatcherTimer _clock = new(DispatcherPriority.Background);
    private readonly BirthdayParty? _cake;
    private readonly NewYearShow? _show;
    private readonly long _start = Environment.TickCount64;
    private readonly DateTime? _midnight;
    private readonly int _delay;
    private readonly int _duration;
    private readonly double _scale;
    private double _time;
    private readonly Dictionary<(string Text, double Size), Geometry> _labels = new();
    private readonly FireworkDisplay? _fireworks;
    internal event Action<long, double>? Pulse;
    internal int Flames => _cake?.Flames ?? 0;
    internal bool ReadyForWish => _cake?.Ready ?? false;
    internal double Center { get; set; }

    internal CelebrationWindow(Rect area, double center, double scale, bool economy, BirthdayParty? cake = null,
        NewYearShow? show = null, DateTime? midnight = null)
    {
        _cake = cake;
        _show = show;
        _midnight = midnight;
        _delay = show?.Mode == NewYearShow.Kind.Practice ? 17 : 0;
        _duration = show?.Duration ?? 9;
        if (cake == null) _fireworks = new FireworkDisplay(_duration, show?.Mode == NewYearShow.Kind.Midnight, economy, Random.Shared);
        _scale = Math.Min(scale, Math.Min(area.Width / 270, area.Height / 200));
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = Topmost = true;
        ShowActivated = ShowInTaskbar = false;
        Background = null;
        Width = cake == null ? Math.Min(area.Width, 960) : 270 * _scale;
        Height = cake == null ? Math.Min(area.Height, 540) : 200 * _scale;
        Left = Math.Clamp(center - Width / 2, area.Left, Math.Max(area.Left, area.Right - Width));
        Center = center;
        Top = area.Bottom - Height;
        _time = Seconds(_start);
        if (cake == null)
        {
            IsHitTestVisible = false;
            SourceInitialized += (_, _) =>
            {
                nint h = new WindowInteropHelper(this).Handle;
                SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x08000020);
            };
        }
        else
        {
            MouseLeftButtonDown += (_, e) =>
            {
                Point p = e.GetPosition(this);
                double x = (p.X - Width / 2) / _scale, y = (Height - p.Y) / _scale;
                Blow(cake.Nearest(x, y - 133, Math.Abs(x) <= 68 && y <= 94));
            };
            MouseRightButtonDown += (_, _) => Close();
        }
        _clock.Interval = TimeSpan.FromMilliseconds(economy ? 80 : cake == null ? 33 : 40);
        _clock.Tick += (_, _) => Advance(Environment.TickCount64);
        Loaded += (_, _) => _clock.Start();
        Closed += (_, _) => _clock.Stop();
    }

    // Only a real midnight tracks wall time. Sleep and clock adjustments
    // cannot stretch rehearsals or the time allowed to blow out candles.
    private double Seconds(long now) => _midnight is DateTime zero && _show?.Finale == false
        ? (DateTime.Now - zero).TotalSeconds : (now - _start) / 1000d - _delay;

    private long? _finale;
    private void Advance(long now)
    {
        _time = _finale is long launched ? (now - launched) / 1000d : Seconds(now);
        if (_time >= 0 && _midnight != null) _finale ??= now;
        Pulse?.Invoke(now, _time);
        if (!IsVisible) return;
        _fireworks?.Advance(_time, Width, Height);
        if (_cake != null) Opacity = _cake.Opacity(now);
        else if (_show == null && _time >= _duration) { Close(); return; }
        InvalidateVisual();
    }

    internal void Blow(int i)
    {
        if (_cake?.Blow(i, Environment.TickCount64) == true) InvalidateVisual();
    }

    private void Label(DrawingContext dc, string text, double x, double y, double size, Brush color)
    {
        if (!_labels.TryGetValue((text, size), out var outline))
        {
            var word = new FormattedText(text, CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight,
                new Typeface("Segoe UI Black"), size, color, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            outline = word.BuildGeometry(new Point(-word.Width / 2, -word.Height / 2));
            outline.Freeze();
            _labels.Add((text, size), outline);
        }
        dc.PushTransform(new TranslateTransform(x, y));
        dc.DrawGeometry(null, new Pen(Brushes.MidnightBlue, size > 30 ? 5 : 2), outline);
        dc.DrawGeometry(color, null, outline);
        dc.Pop();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (_cake != null)
        {
            dc.PushTransform(new ScaleTransform(_scale, _scale));
            DrawCake(dc, _cake);
            dc.Pop();
            return;
        }
        double t = _time;
        if (t >= 0 && t < _duration) _fireworks?.Draw(dc, t);
        if (_show == null || _show.Mode == NewYearShow.Kind.Fireworks || t < -10 || t >= 7) return;
        double cx = Math.Clamp(Center - Left, Width * .23, Width * .77);
        double cy = Height * .5;
        if (t < 0)
        {
            int number = (int)Math.Ceiling(-t);
            double pulse = Math.Max(0, 1 - (number + t) * 4);
            dc.PushTransform(new ScaleTransform(1 + pulse * .16, 1 + pulse * .16, cx, cy));
            Label(dc, number.ToString(CultureInfo.InvariantCulture), cx, cy, 94,
                number <= 3 ? Brushes.Gold : number % 2 == 0 ? Brushes.HotPink : Brushes.Coral);
            dc.Pop();
        }
        else
        {
            dc.PushOpacity(Math.Clamp(7 - t, 0, 1));
            Label(dc, _show.Year.ToString(CultureInfo.InvariantCulture), cx, cy - 26, 78, Brushes.Gold);
            Label(dc, "Happy New Year!", cx, cy + 42, 32, Brushes.White);
            dc.Pop();
        }
    }

    private void DrawCake(DrawingContext dc, BirthdayParty cake)
    {
        const double cx = 135, floor = 191;
        dc.DrawEllipse(Brushes.MidnightBlue, null, new Point(cx, floor), 88, 8);
        dc.DrawEllipse(Brushes.Lavender, null, new Point(cx, floor - 3), 89, 7);
        dc.DrawRoundedRectangle(Brushes.LightPink, new Pen(Brushes.Maroon, 2), new Rect(cx-68, floor-76,136,73),12,12);
        dc.DrawRectangle(Brushes.HotPink, null, new Rect(cx-67, floor-38,134,12));
        for (int i = 0; i < 9; i++)
            dc.DrawEllipse(Brushes.FloralWhite, null, new Point(cx-60+i*15, floor-62),9,13 + i%3*3);
        dc.DrawEllipse(Brushes.FloralWhite, null, new Point(cx, floor-75), 70, 12);
        for (int i = 0; i < cake.Digits.Length; i++)
        {
            double x = cx + cake.Offset(i);
            double width = cake.Digits[i] == '*' ? 14 : 18;
            dc.DrawRoundedRectangle(Brushes.MediumPurple, new Pen(Brushes.Indigo, 1), new Rect(x-width/2, floor-110,width,35),5,5);
            Label(dc, cake.Digits[i] == '*' ? "♥" : cake.Digits[i].ToString(), x, floor-94, 16, Brushes.White);
            dc.DrawLine(new Pen(Brushes.Black, 2), new Point(x, floor-110), new Point(x, floor-117));
            if (!cake.Burning(i)) continue;
            double offset = Math.Sin(12*_time + i) * 1.8;
            dc.DrawEllipse(Brushes.OrangeRed, null, new Point(x+offset, floor-124),7,11+offset);
            dc.DrawEllipse(Brushes.Gold, null, new Point(x, floor-121),4,7);
        }
        Label(dc, cake.Wished ? "Wish made!" : cake.Ready ? "Click the candles" : "Happy birthday!", cx, floor-161, 20, Brushes.White);
    }

}

public partial class MainWindow
{
    private static CelebrationWindow? _celebration;
    private sealed record Welcome(MainWindow Host, MainWindow? Other, long Start, DateOnly Day)
    {
        public bool Answered { get; set; }
    }
    private static Welcome? _welcome;
    private static void EndCelebration()
    {
        _welcome = null;
        _celebration?.Close();
    }
    private readonly long _calendarStart = Environment.TickCount64;
    private int _nearYear;
    private bool CelebrationAvailable => IsLoaded && IsVisible && !Leaving && !_paused && !_dragging &&
        !IsHiding && _cloneUntil == null && !_mascot.IsSinging && !_mascot.IsAsleep && !_mascot.IsRps &&
        !_mascot.IsChanging && !_mascot.PosingForPhoto && !_mascot.Meeting && !_mascot.IsLonely &&
        _sceneHost == null && _sceneGuest == null && _mount == null && _rider == null && !HasConversation;
    private static MainWindow[] CountdownPets() => Pets.Where(p => p.CelebrationAvailable && p.Account is "Neuron" or "Eviling")
        .DistinctBy(p => p.Account).OrderBy(p => p.Account == "Neuron" ? 0 : 1).ToArray();

    private MainWindow[] PartyGuests(Rect area) => Pets.Where(p => p.CelebrationAvailable &&
        p.ReadyForPerformance && !p.HasPendingRps && !p._mascot.IsFollowing && p._mascot.WorkArea == area)
        .DistinctBy(p => p.Account).ToArray();

    private static bool SingingNow => Pets.Any(p => p._mascot.IsSinging || p._performance != null);
    private static bool AwayFromParty => _gameMode || _locked || _originalRunning || _busy || Memory.Silent(DateTimeOffset.Now);
    private static bool PartyTalking => Pets.Any(p => p.HasConversation || p.VoiceInProgress());

    private void PartyLine(string key, string fallback)
    {
        if (CelebrationAvailable && !AwayFromParty) Respond(EventLine(key, fallback));
    }

    private bool StartCelebration(bool cake, DateTime? zero = null, bool annual = false, bool late = false)
    {
        if (_gameMode || _locked || _originalRunning || _paused || !IsVisible) return false;
        var settings = Primary._settings;
        var now = DateTime.Now;
        if (cake && settings.NewYearCountdown && PetEvents.CloseToMidnight(now)) return false;
        EndCelebration();
        if (cake) BeginBirthday(settings, now);
        else
        {
            var kind = annual ? late ? NewYearShow.Kind.CatchUp : NewYearShow.Kind.Midnight :
                zero.HasValue ? NewYearShow.Kind.Fireworks : NewYearShow.Kind.Practice;
            var show = new NewYearShow(kind, annual ? (zero ?? now).Year : now.Year + (now.Month >= 7 ? 1 : 0));
            BeginCountdown(settings, show, kind == NewYearShow.Kind.Midnight ? zero : null);
        }
        return true;
    }

    private void BeginBirthday(PetSettings settings, DateTime now)
    {
        var area = _mascot.WorkArea;
        var guests = PartyGuests(area);
        var speakers = guests.Where(p => p.Account != "Tuteling").ToArray();
        Random.Shared.Shuffle(speakers);
        var a = speakers.FirstOrDefault();
        var b = speakers.LastOrDefault();
        var group = new CelebrationFormation(area, guests.Select(p => p._mascot), _scale, true, Environment.TickCount64);
        var party = new BirthdayParty(PetEvents.Age(settings.Birthday, now.Year));
        var show = _celebration = new CelebrationWindow(area, group.Center, _scale, settings.PerformanceMode, cake: party);
        CelebrationWindow? sparks = null;
        MainWindow? speaking = null;
        void Say(MainWindow? who, string key, string fallback)
        {
            speaking = who;
            who?.PartyLine(key, fallback);
        }
        bool CanPlay() => !settings.Muted && !AwayFromParty && !SingingNow &&
            settings.BirthdayTrack.Length != 0 && _songPlayer?.PositionOf(settings.BirthdayTrack) >= 0;
        var dancers = guests.Where(p => p._mascot.IsCelebrating && p.Account != "Tuteling").ToList();
        StagePlayback? track = null;
        long checkSpeech = 0;
        bool talking = false;
        show.Pulse += (clock, _) =>
        {
            if (!IsLoaded || !IsVisible || _paused || _locked || _gameMode || _originalRunning || _mascot.WorkArea != area)
            { show.Close(); return; }
            group.Advance(clock);
            dancers.RemoveAll(p => !p.CelebrationAvailable || p._mascot.WorkArea != area ||
                !p._mascot.IsCelebrating && !p._mascot.IsFree);
            if (party.WaitingForSpeech && clock >= checkSpeech)
            {
                talking = speaking?.VoiceInProgress() == true;
                checkSpeech = clock + 150;
            }
            switch (party.Advance(clock, group.Ready, talking, party.NeedsTrackChoice && CanPlay(),
                track != null && _performance == track, speakers.Length > 1))
            {
                case BirthdayParty.Cue.Cake:
                    Say(a, "bday.cake", "Happy birthday! Here's your cake.");
                    break;
                case BirthdayParty.Cue.Sing:
                    Say(b, "bday.sing", "Time for your song!");
                    break;
                case BirthdayParty.Cue.Play:
                    if (CanPlay() && CelebrationAvailable && (_mascot.IsCelebrating || _mascot.IsFree))
                    {
                        PlaySongAt(_songPlayer!.PositionOf(settings.BirthdayTrack), once: true);
                        track = _performance;
                    }
                    break;
                case BirthdayParty.Cue.Wish:
                    Say(a?.CelebrationAvailable == true ? a : b, "bday.wish", "Make a wish, then click the candles.");
                    break;
                case BirthdayParty.Cue.Fireworks:
                    if (!AwayFromParty)
                    {
                        sparks = new CelebrationWindow(area, group.Center, _scale, settings.PerformanceMode);
                        sparks.Show();
                        foreach (var pet in guests) if (pet.CelebrationAvailable) pet.Heart();
                    }
                    Say(b, "bday.blown", "Happy birthday!");
                    break;
                case BirthdayParty.Cue.SecondCheer:
                    Say(a, "bday.blown", "Happy birthday!");
                    break;
                case BirthdayParty.Cue.Lower:
                    group.Lower(clock);
                    break;
                case BirthdayParty.Cue.Dance:
                    if (!AwayFromParty)
                        foreach (var pet in dancers.Where(p => p._mascot.IsFree && !p._mascot.IsFollowing && !p._mascot.PursuingSnack))
                            pet._mascot.Dance(8);
                    break;
                case BirthdayParty.Cue.Close:
                    show.Close();
                    break;
            }
        };
        show.Closed += (_, _) =>
        {
            group.Release();
            if (sparks?.IsVisible == true) sparks.Close();
            if (track != null && _performance == track && IsLoaded) EndPerformance(true);
            if (show == _celebration) _celebration = null;
        };
        show.Show();
    }

    private void BeginCountdown(PetSettings settings, NewYearShow sequence, DateTime? midnight)
    {
        var area = _mascot.WorkArea;
        var show = _celebration = new CelebrationWindow(area, area.Left + area.Width / 2, _scale,
            settings.PerformanceMode, show: sequence, midnight: midnight);
        CelebrationFormation? group = null;
        if (sequence.Mode != NewYearShow.Kind.Midnight && !SingingNow)
        {
            string key = sequence.Mode == NewYearShow.Kind.CatchUp ? "eve.late" : sequence.Counting ? "eve.again" : "eve.show";
            (CountdownPets().FirstOrDefault() ?? this).PartyLine(key, "Look up!");
        }
        long sampleAt = 0;
        bool singing = false, talking = false;
        MainWindow[] speakers = [];
        show.Pulse += (clock, t) =>
        {
            if (!IsLoaded || !IsVisible || _paused || _locked || _gameMode || _originalRunning ||
                _mascot.WorkArea != area || sequence.Annual && AwayFromParty) { show.Close(); return; }
            group?.Advance(clock);
            if (clock >= sampleAt)
            {
                sampleAt = clock + 200;
                singing = SingingNow;
                talking = PartyTalking;
                speakers = CountdownPets();
            }
            var cue = sequence.Advance(t, singing, talking, speakers.Length, group?.Count > 0);
            if (sequence.Ended) { show.Close(); return; }
            if (cue.Minute) speakers.FirstOrDefault()?.PartyLine("eve.minute", "One minute to go!");
            if (cue.Gather && !AwayFromParty)
            {
                group = new CelebrationFormation(area, PartyGuests(area).Select(p => p._mascot), _scale, false, clock);
                show.Center = group.Center;
            }
            if (cue.Number != 0 && !SingingNow)
                for (int i = 0; i < speakers.Length; i++)
                    if (PetEvents.CountsDown(cue.Number, i, speakers.Length))
                        speakers[i].PartyLine("eve." + cue.Number, cue.Number + "!");
            if (cue.Midnight)
            {
                if (sequence.Annual)
                {
                    settings.LastNewYear = sequence.Year;
                    settings.Save();
                    if (sequence.Counting) { Journal.Count("New Year"); SaveMemory(); }
                }
                if (sequence.Counting && !SingingNow)
                    foreach (var pet in Pets.Where(p => p.CelebrationAvailable).DistinctBy(p => p.Account))
                    {
                        pet.PartyLine("eve.zero", "Happy New Year!");
                        pet.Heart();
                    }
            }
            if (cue.After > 0) speakers[cue.After - 1].PartyLine("eve.after", "What a way to start the year!");
            if (cue.Lower) group?.Lower(clock);
        };
        show.Closed += (_, _) =>
        {
            group?.Release();
            if (show == _celebration) _celebration = null;
        };
        show.Show();
    }

    private void WelcomeBirthday(DateTime local)
    {
        var day = DateOnly.FromDateTime(local);
        long now = Environment.TickCount64;
        if (_welcome is { } welcome)
        {
            if (SingingNow || PartyTalking || _takingPhoto) return;
            long elapsed = now - welcome.Start;
            if (_settings.IdleChatter && !welcome.Answered && elapsed >= 900 && elapsed < 8000 && welcome.Other?.CelebrationAvailable == true)
            {
                welcome.Answered = true;
                welcome.Other.PartyLine("when.birthday", "Happy birthday!");
            }
            if (elapsed < 9000 || !welcome.Host.CelebrationAvailable && !CelebrationAvailable) return;
            var host = welcome.Host.CelebrationAvailable ? welcome.Host : this;
            host.StartCelebration(true);
            return;
        }
        if (!_settings.ShowBirthdayCake || _settings.LastCakeYear == local.Year ||
            !PetEvents.IsBirthday(_settings.Birthday, day) || SingingNow || PartyTalking || _takingPhoto ||
            _settings.NewYearCountdown && PetEvents.CloseToMidnight(local)) return;
        var guests = PartyGuests(_mascot.WorkArea).Where(p => !p._mascot.ChasingCursor && !p._menuPressed &&
            !p.ContextMenu.IsOpen && (p._mascot.IsFree || p._mascot.BorderPhase != null || p._mascot.Performing == "Sit")).ToArray();
        if (guests.Length == 0) return;
        var speakers = guests.Where(p => p.Account != "Tuteling").ToArray();
        Random.Shared.Shuffle(speakers);
        var first = speakers.FirstOrDefault() ?? guests[0];
        var second = speakers.Skip(1).FirstOrDefault();
        _welcome = new Welcome(first, second, now, day);
        _settings.LastCakeYear = local.Year;
        _settings.Save();
        if (!_settings.IdleChatter) return;
        first.PartyLine("when.birthday", "Happy birthday!");
        foreach (var pet in speakers)
        {
            pet._freeAfter = DateTimeOffset.Now.AddSeconds(12);
            if (pet._settings.AutoPlay) pet._mascot.ChaseCursor(requested: true);
        }
    }

    private void CheckCalendar(DateTime local)
    {
        if (_welcome is { } pending && (pending.Day != DateOnly.FromDateTime(local) ||
            !_settings.ShowBirthdayCake || !PetEvents.IsBirthday(_settings.Birthday, pending.Day))) _welcome = null;
        if (_paused || AwayFromParty || !IsVisible || IsHiding) return;
        if (_celebration != null) return;
        if (_settings.NewYearCountdown && local is { Month: 12, Day: 31 } or { Month: 1, Day: 1 })
        {
            long running = Environment.TickCount64 - _calendarStart;
            uint? idle = DesktopActivity.IdleMilliseconds();
            if (PetEvents.NewYear(local, _settings.LastNewYear) is DateTime zero)
            {
                bool late = zero < local;
                if (!late || (running >= 15000 && idle <= 60000 && !SingingNow && !PartyTalking && CountdownPets().Length != 0))
                {
                    StartCelebration(false, late ? local : zero, annual: true, late: late);
                    return;
                }
            }
            if (!PartyTalking && !SingingNow && PetEvents.NewYearNotice(local, _settings.NewYearTold, _nearYear, running, idle) is { } notice &&
                CountdownPets().FirstOrDefault() is { } speaker)
            {
                speaker.PartyLine(notice, "Let's count down at midnight!");
                if (notice == "eve.near") _nearYear = local.Year;
                else { _settings.NewYearTold = local.Year; _settings.Save(); }
            }
        }
        WelcomeBirthday(local);
    }
}
