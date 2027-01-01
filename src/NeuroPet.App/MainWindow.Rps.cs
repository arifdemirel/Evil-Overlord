using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using NeuroPet.Core;
using Button = System.Windows.Controls.Button;
using Point = System.Windows.Point;
using CheckBox = System.Windows.Controls.CheckBox;

namespace NeuroPet.App;

public partial class MainWindow
{
    private static readonly string[] Signs = ["Rock", "Scissors", "Paper"];
    private RpsMatch? _match;
    private MainWindow? _opponent;
    private bool _shown;
    private RpsFormation? _formation;
    private MainWindow? _referee;
    private bool _gathering;
    private int? _selectedSign;
    private Window? _choiceCard;
    private RpsMatch? _waiting;
    private CheckBox? _betBox;

    internal bool HasPendingRps => _match != null || _waiting != null;

    private void AskSign(RpsMatch? draw = null)
    {
        if (Leaving || _mascot.IsLonely || _mascot.PosingForPhoto || IsHiding || _match != null || !IsVisible || _paused || _dragging || _mascot.IsSinging ||
            _mascot.IsChanging || _sceneHost != null || _sceneGuest != null || _mount != null || _rider != null)
        {
            ShowBubble("Let's play when I'm free.");
            return;
        }
        _choiceCard?.Close();
        var card = _choiceCard = new Window
        {
            Owner = this, Title = "Rock, paper, scissors", SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.CenterScreen
        };
        _waiting = draw;
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock { FontWeight = FontWeights.SemiBold, FontSize = 15,
            Text = draw == null ? $"Play against {_mascot.CharacterName}" : "A draw! Choose again." });
        _betBox = new CheckBox { Content = "Bet one cookie", Margin = new Thickness(0, 10, 0, 8),
            IsChecked = CookiesOn && (draw?.Wager ?? (_stakeUntil > DateTimeOffset.Now)), IsEnabled = CookiesOn && draw == null };
        panel.Children.Add(_betBox);
        var buttons = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        foreach (int sign in new[] { 0, 2, 1 })
        {
            var button = new Button { Content = Signs[sign], MinWidth = 78, Padding = new Thickness(6),
                Margin = new Thickness(0, 0, 5, 0) };
            button.Click += (_, _) => DoRps(sign);
            buttons.Children.Add(button);
        }
        panel.Children.Add(buttons);
        var countdown = new TextBlock { Margin = new Thickness(0, 10, 0, 0) };
        panel.Children.Add(countdown);
        card.Content = panel;
        var clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        long end = Environment.TickCount64 + 30000;
        void Update()
        {
            long remaining = (end - Environment.TickCount64 + 999) / 1000;
            countdown.Text = $"Choose here or type in chat · {remaining}s";
            if (remaining <= 0 && IsVisible && ReadyForPerformance && !HasConversation && !_busy)
                SayCategory("rps.bored");
            if (remaining <= 0 || !IsVisible || _mascot.IsSinging || _mascot.IsChanging || _sceneHost != null)
                card.Close();
        }
        clock.Tick += (_, _) => Update();
        card.Closed += (_, _) =>
        {
            clock.Stop();
            _choiceCard = null;
            _waiting = null;
            _betBox = null;
            _stakeUntil = default;
        };
        card.Show();
        clock.Start();
        Update();
    }

    private void DoRps(int choice, bool wager = false)
    {
        if (_match != null || choice is < 0 or > 2) return;
        var match = _waiting ?? new RpsMatch(Random.Shared, CookiesOn && (wager || (_betBox?.IsChecked ?? (_stakeUntil > DateTimeOffset.Now))));
        _choiceCard?.Close();
        _stakeUntil = default;
        if (Leaving || _mascot.IsLonely || _mascot.PosingForPhoto || IsHiding || !IsVisible || _paused || _mascot.IsSinging || _mascot.IsChanging || _dragging ||
            _sceneHost != null || _sceneGuest != null || _mount != null || _rider != null)
        {
            ShowBubble("Let's play when I'm free.");
            return;
        }
        EndPair(false);
        ReleaseRider();
        Bubble.Visibility = Visibility.Collapsed;
        _match = match;
        _opponent = null;
        _shown = false;
        BeginFormation(null, choice);
    }

    private void Duel(MainWindow other, bool wager)
    {
        if (Account == "Eviling" && other.Account != "Eviling") { other.Duel(this, wager); return; }
        _choiceCard?.Close();
        other._choiceCard?.Close();
        _match = other._match = new RpsMatch(Random.Shared, CookiesOn && wager);
        _opponent = other;
        other._opponent = this;
        BeginFormation(other, null);
    }

    private void BeginFormation(MainWindow? other, int? choice)
    {
        _nextDuel = DateTimeOffset.Now.AddMinutes(20);
        _leading = _gathering = true;
        _selectedSign = choice;
        _referee = Pets.FirstOrDefault(p => p != this && p != other && p._mascot.CharacterName == "Tuteling" &&
            p._mascot.WorkArea == _mascot.WorkArea && p.AvailableForPair && (p._mascot.IsFree || p._mascot.IsJudging) &&
            p._clone == null && !p._menuPressed && !p.ContextMenu.IsOpen && !p._mascot.IsFollowing && !p.HasConversation);
        _formation = new(_mascot, other?._mascot, _referee?._mascot, _scale, Environment.TickCount64);
        if (other != null) other._leading = false;
    }

    private void ReleaseFormation()
    {
        _formation?.Release();
        _formation = null;
        _referee = null;
        _gathering = false;
    }

    private void StartDuelRound(RpsMatch match, MainWindow other)
    {
        match.Next(evilSecond: other.Account == "Eviling");
        bool stake = match.Wager && match.Round == 1;
        _shown = other._shown = false;
        _mascot.LookRight = _mascot.Anchor.X < other._mascot.Anchor.X;
        other._mascot.LookRight = !_mascot.LookRight;
        _mascot.Rps(match.First, stake);
        other._mascot.Rps(match.Second, stake, match.Late);
        _leading = true;
        other._leading = false;
    }

    private bool _leading;

    private void CancelRps()
    {
        _choiceCard?.Close();
        var match = _match;
        var other = _opponent;
        ReleaseFormation();
        _match = null;
        _opponent = null;
        _stakeUntil = default;
        _mascot.StopRps();
        if (match != null && other != null && other._match == match)
        {
            other.ReleaseFormation();
            other._match = null;
            other._opponent = null;
            other._mascot.StopRps();
        }
    }

    private bool CanContinueRps => IsVisible && !_paused && !_dragging && !_originalRunning &&
        _sceneHost == null && _sceneGuest == null && _mount == null && _rider == null && _mascot.IsRps;

    private void UpdateRps()
    {
        if (_match is not { } match) return;
        var other = _opponent;
        if (!CanContinueRps || other != null && (other._match != match || !other.CanContinueRps))
        {
            CancelRps();
            return;
        }
        if (other != null && !_leading) return;
        if (_gathering)
        {
            var state = _formation!.Advance(Environment.TickCount64, _referee?.CanContinueRps == true);
            if (!_formation.HasReferee) _referee = null;
            if (state == RpsFormation.State.Cancelled) { CancelRps(); return; }
            if (state == RpsFormation.State.Gathering) return;
            _gathering = false;
            if (other != null) StartDuelRound(match, other);
            else
            {
                match.Next(_selectedSign);
                _mascot.Rps(match.Second, match.Wager && match.Round == 1);
            }
            return;
        }
        if (!_mascot.RpsRevealReady || other != null && !other._mascot.RpsRevealReady) return;
        if (!_shown)
        {
            _shown = true;
            Reveal(match, other);
        }
        if (match.Finished)
        {
            _match = null;
            _opponent = null;
            if (other != null) { other._match = null; other._opponent = null; }
        }
        else if (_mascot.RpsReadyAgain && (other == null || other._mascot.RpsReadyAgain))
        {
            if (other != null) BeginFormation(other, null);
            else { _match = null; AskSign(match); }
        }
    }

    private void ShowRoundResult(string summary, string category)
    {
        string line = EventLine(category, "");
        ShowBubble(DialogueAllowed && _settings.DialogueBubbles && line.Length > 0 ? summary + "\n" + line : summary);
        if (line.Length > 0 && VoiceAllowed)
        {
            _speechGeneration++;
            SpeakDialogue(line);
        }
    }

    private void Reveal(RpsMatch match, MainWindow? other)
    {
        var judge = _formation?.HasReferee == true && _referee?.CanContinueRps == true ? _referee : null;
        ReleaseFormation();
        bool first = match.Result == RpsResult.FirstWins;
        var winner = other == null ? (first ? null : this) : (first ? this : other);
        if (judge != null)
        {
            if (match.FirstWonRound is bool firstWon)
            {
                var roundWinner = other == null ? (firstWon ? null : this) : (firstWon ? this : other);
                if (roundWinner != null)
                    judge._mascot.LookRight = roundWinner._mascot.Anchor.X > judge._mascot.Anchor.X;
                judge._mascot.Judge(roundWinner == null ? 'u' : roundWinner.Account == "Eviling" ? 'e' : 'n');
            }
            else judge._mascot.Judge('x');
        }
        if (match.Result == RpsResult.Draw)
        {
            Journal.Count("Draws");
            ShowRoundResult($"{Signs[match.First]}! A draw. Again?", "rps.draw");
            other?.SayCategory("rps.draw");
        }
        else if (match.Result == RpsResult.Foul)
        {
            if (judge != null) judge.SayCategory("rps.foul");
            else SayCategory("rps.unfair");
            other?.SayCategory("rps.caught");
        }
        else if (match.Result == RpsResult.Rematch)
        {
            bool won = match.FirstWonRound == true;
            (won ? this : other!).SayCategory("rps.win");
            (won ? other! : this).SayCategory("rps.again");
        }
        else if (other != null)
        {
            var loser = first ? other : this;
            Journal.Count("Pet games");
            if (match.Wager) Journal.Transfer(loser.Account, winner!.Account);
            winner!._life.Touch(5);
            loser._life.Touch(1);
            winner.SayCategory(match.Wager ? "rps.prize" : "rps.win");
            loser.SayCategory(match.Wager ? "rps.broke" : "rps.lose");
            winner._mascot.FinishRps(true, match.Wager);
            loser._mascot.FinishRps(false, match.Wager);
        }
        else
        {
            _mascot.FinishRps();
            Journal.Count(first ? "User wins" : "Pet wins");
            string result = first ? "You win!" : "I win!";
            _life.Touch(first ? 1 : 5);
            if (match.Wager)
            {
                Journal.Transfer(first ? Account : "You", first ? "You" : Account);
                if (first)
                {
                    var area = _mascot.WorkArea;
                    double side = _mascot.Anchor.X < area.Left + area.Width / 2 ? 1 : -1;
                    for (int i = 0; i < 2; i++)
                        new CookieWindow(Pack, FeedAt) { Owner = this, BankTracked = Journal.BankEnabled }.Offer(area,
                            new Point(_mascot.Anchor.X + side * (78 + 46 * i) * _scale, area.Bottom - 22 * _scale), _scale, won: true);
                    result += " Both cookies are yours.";
                }
                else { Memory.Cookies += 2; result += " Both cookies are mine."; }
            }
            string cue = match.Wager ? first ? "rps.yours" : "rps.pay" : first ? "rps.lost" : "rps.won";
            ShowRoundResult($"You chose {Signs[match.First]}. I chose {Signs[match.Second]}. {result}", cue);
        }
        SaveMemory();
    }
}
