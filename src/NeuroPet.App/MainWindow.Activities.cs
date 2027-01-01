using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NeuroPet.Core;
using NeuroPet.Core.Image;
using Point = System.Windows.Point;
using Button = System.Windows.Controls.Button;
using Brushes = System.Windows.Media.Brushes;

namespace NeuroPet.App;

public partial class MainWindow
{
    private static PetJournal Journal => Memory.Journal;
    private string? _transformTo;
    private static DateTimeOffset _askedUntil;
    private int _activeSeconds;
    private string Account => PetResources.Speaker(_mascot.CharacterName);

    private string ClonePet()
    {
        if (CloneVisit.BlockReason(SplitMode) is { } reason) return reason;
        var skit = DefaultSplit;
        if (skit == null) return "This character has no split move.";
        if (TryRequestSplit(skit)) return _pendingSplit == null ? "Double trouble!" : "I'll split when I'm free.";
        return SkitBlockReason(skit);
    }

    private SplitRequest? _pendingSplit;
    private bool TryRequestSplit(string skit)
    {
        _pendingSplit = null;
        if (StartSkit(skit)) return true;
        if (CloneVisit.BlockReason(SplitMode) != null || _paused || _dragging || Resting || _gameMode ||
            _mascot.IsAsleep || _mascot.IsSinging || _mascot.IsChanging || IsHiding || _skit != null) return false;
        if (_sceneHost == null && _sceneGuest == null && _mascot.Activity != "falling" &&
            !_mascot.DescendForSplit(skit == "PullUpShimeji")) return false;
        _pendingSplit = new(skit, _mascot.CharacterName, SplitMode, Environment.TickCount64);
        return true;
    }

    private void AdvanceSplitRequest()
    {
        if (_pendingSplit is not { } request) return;
        long now = Environment.TickCount64;
        if (_dragging || _gameMode || _paused || Resting || _originalRunning || IsHiding ||
            _mascot.IsSinging || _mascot.IsAsleep || request.Expired(now, _mascot.CharacterName, SplitMode))
        { _pendingSplit = null; return; }
        if (!request.Due(now) || _sceneHost != null || _sceneGuest != null || ContextMenu.IsOpen || _menuPressed ||
            _mascot.Activity == "falling") return;
        if (StartSkit(request.Move)) _pendingSplit = null;
        else _mascot.DescendForSplit(request.Move == "PullUpShimeji");
    }

    private string? DefaultSplit => CharacterSkits()
        .Where(n => n != "SacrificeForInvasion" && _mascot.CreatesClone(Skits[n].Clip))
        .OrderByDescending(n => n == "SplitIntoTwo").FirstOrDefault();

    private void SpawnSplit(NeuroPet.Core.Actions.CloneBirth birth, CloneMode mode)
    {
        // Recheck when the pose ends. A second parent may have filled the last slot.
        if (!IsLoaded || _paused || _dragging || _gameMode || Resting || mode != SplitMode) return;
        SpawnPet(_mascot.CharacterName, mode == CloneMode.Saved, clone =>
        {
            if (mode == CloneMode.Temporary)
                clone._clone = new CloneVisit(DateTimeOffset.Now, Primary._settings.CloneSeconds,
                    Random.Shared.NextDouble() < .7, Random.Shared.NextDouble() < .8, Affinity);
            clone._life.Touch(_life.Mood - clone._life.Mood);
            clone._settings.Accessory = SelectedAccessory;
            clone._settings.Scale = clone._scale = _scale;
            clone._mascot.Anchor = _mascot.Anchor;
            clone._mascot.LaunchClone(_mascot.LookRight, birth, _scale);
        });
        _refreshRoster?.Invoke();
    }

    private static string RecallClones()
    {
        var now = DateTimeOffset.Now;
        foreach (var pet in Pets)
        {
            pet._pendingSplit = null;
            pet._mascot.CancelSplit();
            pet._clone?.Recall(now);
        }
        return "Temporary clones will leave when they're free.";
    }

    private string StartChange(bool back)
    {
        if (_mascot.IsSinging || _mount != null || _paused || _dragging || _sceneHost != null || _sceneGuest != null)
            return "I'm busy right now.";
        EndHiding();
        var next = _mascot.CharacterName switch
        {
            "Neuron" when !back => "Weuron",
            "Weuron" => "Neuron",
            "Tuteling" when !back => "Tuteling",
            _ => null
        };
        if (next == null || !_mascot.Transform()) return "Try this with Neuron, Weuron or Tuteling.";
        ReleaseRider();
        _transformTo = next;
        return "Poof!";
    }

    private void AdvanceChange(double dt)
    {
        bool changing = _mascot.IsChanging;
        bool sliding = _mascot.Sliding;
        _mascot.MotionScale = _scale;
        _mascot.Tick(dt);
        if (sliding && !_mascot.Sliding && _mascot.CurrentOnGround && Random.Shared.NextDouble() < .6)
            ShellLine("slide.end", 700);
        if (_transformTo is not { } next || _mascot.IsChanging) return;
        _transformTo = null;
        if (!changing) return; // Interrupted by drag or a different action.
        if (next == "Tuteling") { _mascot.LieDown(); return; }
        _settings.Character = next;
        _mascot.LoadCharacter(CharacterDir(next));
        _mascot.Transform(true);
        RefreshMenuStatus(DateTimeOffset.Now);
        SaveAdditionalPets();
    }

    private sealed record RideRequest(MainWindow Carrier, MainWindow Turtle, long Deadline, long Next);
    private static RideRequest? _requestedRide;

    private bool ReadyForPerformance => AvailableForPair && !_mascot.Meeting && !_mascot.IsAsleep &&
        _mascot.Meal == null && _mascot.Tasting == null && _skit == null &&
        !_mascot.PursuingSnack && !_mascot.IsOnErrand && !HasAudienceRole && !_gameMode && !Resting;

    private void StopRide()
    {
        if (_requestedRide is { } request && (request.Carrier == this || request.Turtle == this))
            _requestedRide = null;
        (_mount ?? this).ReleaseRider();
    }

    private static void AdvanceRideRequest(RideRequest request)
    {
        long now = Environment.TickCount64;
        var host = request.Carrier;
        var turtle = request.Turtle;
        if (now > request.Deadline || !host.ReadyForPerformance || !turtle.ReadyForPerformance ||
            host._mascot.WorkArea != turtle._mascot.WorkArea || turtle._mascot.CharacterName != "Tuteling" ||
            Memory.FocusUntil > DateTimeOffset.Now)
        {
            _requestedRide = null;
            return;
        }
        if (now < request.Next) return;
        if (HeadRide.Prepare(host._mascot) & HeadRide.Prepare(turtle._mascot))
        {
            _requestedRide = null;
            host.TurtleAction(false, turtle);
        }
        else _requestedRide = request with { Next = now + 300 };
    }

    private string TurtleAction(bool toss, MainWindow? invited = null)
    {
        if (toss && !Primary._settings.Throwing) return "Throwing is off in Settings.";
        if (!toss && _mascot.CharacterName == "Tuteling")
        {
            var host = Pets.Where(p => p._mascot.CharacterName is "Neuron" or "Eviling" or "Weuron" &&
                p.ReadyForPerformance && p._mascot.WorkArea == _mascot.WorkArea)
                .MinBy(p => Math.Abs(p._mascot.Anchor.X - _mascot.Anchor.X));
            return host?.TurtleAction(false, this) ?? "I need a free carrier nearby.";
        }
        if (_mascot.CharacterName is not ("Neuron" or "Eviling" or "Weuron"))
            return "Ask Neuro, Evil or Weuron.";
        if (_mascot.IsSinging || _paused || _dragging || _mascot.IsChanging) return "I'm busy right now.";
        var turtle = _rider ?? invited ?? Pets.Where(p => p._mascot.CharacterName == "Tuteling" &&
            p._mascot.WorkArea == _mascot.WorkArea && p.ReadyForPerformance)
            .MinBy(p => Math.Abs(p._mascot.Anchor.X - _mascot.Anchor.X));
        if (turtle == null) return "Add a free Tuteling first.";
        if (toss)
        {
            ReleaseRider();
            return BeginPair("TutelBeingThrownAction", turtle);
        }
        if (!ReadyForPerformance || !turtle.ReadyForPerformance || _mascot.WorkArea != turtle._mascot.WorkArea ||
            Memory.FocusUntil > DateTimeOffset.Now)
            return "Let's try when we're both free.";
        _requestedRide = null;
        if (!(HeadRide.Prepare(_mascot) & HeadRide.Prepare(turtle._mascot)))
        {
            long now = Environment.TickCount64;
            _requestedRide = new RideRequest(this, turtle, now + 12000, now + 300);
            return "As soon as we land!";
        }
        string prefix = Account == "Eviling" ? "ride_e" : _mascot.CharacterName == "Weuron" ? "ride_w" : "ride_n";
        if (FrameSet.Load(CharacterDir("Tuteling"), prefix) is not { } frames || !_mascot.Carry())
            return "No riding frames found.";
        MountTurtle(turtle, frames);
        return "Hold on tight!";
    }

    private string Settle(bool pay)
    {
        if (!Journal.BankEnabled) return "Cookie bank is paused. Existing balances are preserved.";
        if (Journal.Debt == 0) return "All paid up.";
        if (!pay && DateTimeOffset.Now >= _askedUntil) return "No pending request.";
        _askedUntil = default;
        int paid = Journal.Settle(pay, DateTimeOffset.Now);
        var evil = Pets.FirstOrDefault(p => p.Account == "Eviling");
        evil?._life.Touch(pay ? 8 : -5);
        if (pay)
        {
            if (evil != null) { evil.AdjustAffinity(1); evil._mascot.Eat(); }
            else Memory.Pet("Eviling");
        }
        SaveMemory();
        return pay ? $"Returned {paid} to Evil." : $"One more in interest. Owed to Evil: {Journal.Debt}.";
    }

    private string PlayFavourite()
    {
        if (_songPlayer != null)
            foreach (var title in Journal.Favourites())
                for (int i = 0; i < _songPlayer.Playlist.Count; i++)
                    if (Path.GetFileNameWithoutExtension(_songPlayer.Playlist[i]) == title)
                    {
                        PlaySongAt(i);
                        return _songPlayer.CurrentTitle ?? "Couldn't start playback.";
                    }
        return "Play a local song first.";
    }

    private void TickJournal(DateTimeOffset now)
    {
        foreach (var pet in Pets.ToArray())
        {
            if (pet.ContextMenu.IsOpen) pet.RefreshMenuStatus(now);
            else if (pet._clone != null) pet.TickClone(now);
        }
        TickBedtime(now);
        if (Journal.RecordingEnabled && _desktop.UserActive() && ++_activeSeconds >= 60) { Journal.Count("Minutes"); _activeSeconds = 0; SaveMemory(); }
        if (_gameMode || _busy || Memory.Silent(now) || !IsVisible || _paused || !_settings.IdleChatter) return;
        var day = DateOnly.FromDateTime(now.LocalDateTime);
        if (Journal.LastGreeting != day)
        {
            if (Journal.Greeting(day, _settings.Birthday) is { } greeting &&
                !(_settings.ShowBirthdayCake && PetEvents.IsBirthday(_settings.Birthday, day))) Alerts.Enqueue(greeting);
            if (Journal.RecordingEnabled && _settings.MilestoneCards && PetJournal.IsMilestone(Journal.DayNumber(day)))
                ShowJournalCard(day, true, true);
            SaveMemory();
        }
        if (Journal.BankEnabled && Journal.Debt > 0 && now >= Journal.AskAfter && Random.Shared.Next(240) == 0 &&
            Pets.FirstOrDefault(p => p.Account == "Eviling" && p.CanTalk(true)) is { } e)
        {
            Journal.AskAfter = now.AddMinutes(25);
            _askedUntil = now.AddSeconds(30);
            e.ShowBubble($"You owe me {Journal.Debt} cookies. Say “pay debt” or “refuse”.");
            e._bubbleUntil = _askedUntil.LocalDateTime;
            SaveMemory();
        }
    }

    private void OpenJournal()
    {
        var view = new Window { Owner = this, Title = "Diary", Width = 450, Height = 520,
            MinWidth = 355, MinHeight = 310, WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(255, 247, 237)) };
        var panel = new StackPanel { Margin = new Thickness(22) };
        var accent = new SolidColorBrush(System.Windows.Media.Color.FromRgb(173, 57, 83));
        var selected = DateOnly.FromDateTime(DateTime.Today);
        void Label(string line, bool title = false) => panel.Children.Add(new TextBlock
        {
            Text = line, FontSize = title ? 18 : 14, FontWeight = title ? FontWeights.SemiBold : FontWeights.Normal,
            Margin = new Thickness(0, title ? 14 : 4, 0, 4), TextWrapping = TextWrapping.Wrap
        });
        void Refresh()
        {
            panel.Children.Clear();
            var today = DateOnly.FromDateTime(DateTime.Today);
            var dates = Journal.Days.Keys.Where(d => d <= today).Append(today).Distinct().Order().ToArray();
            int index = Array.IndexOf(dates, selected);
            if (index < 0) { index = dates.Length - 1; selected = dates[index]; }
            Label($"Together since {Journal.FirstDay:d}");
            if (!Journal.RecordingEnabled) Label("Diary recording is paused. Previously recorded days are still available.");
            panel.Children.Add(new TextBlock { Text = $"Day {Journal.DayNumber(selected)} together",
                Foreground = accent, FontSize = 25, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 6, 0, 2) });
            Label(selected.ToString("dddd, MMMM d, yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-US")) + (selected == today ? " (Today)" : ""), true);
            var navigation = new WrapPanel { Margin = new Thickness(0, 4, 0, 8) };
            void Navigate(string title, bool enabled, Action action)
            {
                var button = new Button { Content = title, IsEnabled = enabled, Padding = new Thickness(9, 5, 9, 5),
                    Margin = new Thickness(0, 0, 5, 0) };
                button.Click += (_, _) => { action(); Refresh(); };
                navigation.Children.Add(button);
            }
            Navigate("Previous", index > 0, () => selected = dates[index - 1]);
            Navigate("Today", selected != today, () => selected = today);
            Navigate("Next", index < dates.Length - 1, () => selected = dates[index + 1]);
            panel.Children.Add(navigation);
            if (PetJournal.IsMilestone(Journal.DayNumber(selected))) Label("A milestone day!", true);
            var rows = Journal.DayRows(selected);
            if (rows.Count == 0) Label("Nothing recorded for this day yet.");
            var cards = new WrapPanel { Margin = new Thickness(0, 5, 0, 8) };
            void Card(string label, bool anniversary)
            {
                var button = new Button { Content = label, Padding = new Thickness(9, 5, 9, 5), Margin = new Thickness(0, 0, 5, 0) };
                button.Click += (_, _) => ShowJournalCard(selected, anniversary);
                cards.Children.Add(button);
            }
            Card("Diary card", false);
            Card("Days together card", true);
            panel.Children.Add(cards);
            Label(DiaryLine(selected, false));
            foreach (var row in rows)
            {
                var line = new Grid { Margin = new Thickness(0, 2, 0, 4) };
                line.ColumnDefinitions.Add(new ColumnDefinition());
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                line.Children.Add(new TextBlock { Text = row.Label, FontSize = 14, TextWrapping = TextWrapping.Wrap });
                var value = new TextBlock { Text = row.Value, FontWeight = FontWeights.SemiBold, Foreground = accent,
                    FontSize = 14, Margin = new Thickness(10, 0, 0, 0) };
                Grid.SetColumn(value, 1);
                line.Children.Add(value);
                panel.Children.Add(line);
                panel.Children.Add(new Border { Height = 1, Background = Brushes.MistyRose });
            }
            Label("All-time memories", true);
            Label($"Cookies eaten  {Memory.Cookies}    ·    Affection  {Affinity}/100");
            Label("Cookie ranking", true);
            if (!Journal.BankEnabled) Label("Cookie bank is paused. Existing balances are preserved.");
            Label(Journal.Ranking());
            if (Journal.BankEnabled && Journal.Debt > 0)
            {
                var pay = new Button { Content = "Pay debt", Padding = new Thickness(6), Margin = new Thickness(0, 8, 0, 0) };
                pay.Click += (_, _) => { Respond(Settle(true)); Refresh(); };
                panel.Children.Add(pay);
            }
            if (Journal.Songs.Count > 0) Label("Most played", true);
            foreach (var title in Journal.Favourites().Take(5)) Label($"{Journal.Songs[title]} ×  {title}");
        }
        Refresh();
        view.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        view.Show();
    }
}
