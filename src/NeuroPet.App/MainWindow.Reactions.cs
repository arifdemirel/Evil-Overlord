using System.Windows;
using System.Windows.Threading;
using NeuroPet.Core;
using Point = System.Windows.Point;
using Forms = System.Windows.Forms;

namespace NeuroPet.App;

public partial class MainWindow
{
    private readonly TopicChanges _topics = new();
    private readonly RecentWindowTopic _recentTopic = new();

    private string DesktopGuess()
    {
        if (!_settings.WindowComments)
            return "Window-title reactions are off. You can enable them in Settings → Chat.";
        if (_locked || _gameMode || _busy || _originalRunning ||
            _recentTopic.Read(Environment.TickCount64) is not { } topic)
            return "I couldn't tell from the last window title. I only check local topic matches.";
        var answer = Dialogue.Next(Account + "." + topic) ?? Dialogue.Next("Neuron." + topic);
        return answer == null ? "I'm not sure what you were doing." : "My guess from the window title? " + answer;
    }
    private readonly HoverReaction _hover = new();
    private long _pokeUntil, _nextStare, _nextSwitchComment, _hushedUntil;
    private bool ChatterPaused => Environment.TickCount64 < _hushedUntil;
    private int _clicks;
    private DispatcherTimer? _clickTimer;
    private bool _hushOnTap, _wasHead, _dragRemark;

    private bool CanReact => IsLoaded && IsVisible && !_paused && !_dragging && !_locked && !_busy && !_gameMode &&
        !_originalRunning && !IsHiding && _sceneHost == null && !ContextMenu.IsOpen && !_menuPressed &&
        !Memory.Silent(DateTimeOffset.Now);

    private void BeginTap()
    {
        _clickTimer?.Stop();
        _wasHead = _stroking;
        _hushOnTap = !_wasHead && Environment.TickCount64 >= _pokeUntil &&
            (Bubble.IsVisible || VoiceInProgress());
    }

    private void CancelClicks()
    {
        _clickTimer?.Stop();
        _clicks = 0;
    }

    private void HushDialogue()
    {
        _speechGeneration++;
        _captionTiming = null;
        Bubble.Visibility = Visibility.Collapsed;
        StopVoice();
        _hushedUntil = Environment.TickCount64 + 1000L * Math.Clamp(Primary._settings.ShutUpCooldownSeconds, 0, 3600);
    }

    internal void HandleClick(Point release)
    {
        if (_hushOnTap) HushDialogue();
        // Let go of a pinched sprite immediately, even when reactions are off.
        if (_mascot.Activity == "dragged") _mascot.ReleaseDrag();
        _lastClickScreen = release;
        if (_clickTimer == null)
        {
            _clickTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(350) };
            _clickTimer.Tick += (_, _) => FinishClicks();
        }
        _clickTimer.Stop();
        _clicks++;
        _clickTimer.Start();
        if (!_wasHead && !_hushOnTap && _settings.PokeReactions)
        {
            int total = _life.RegisterPoke(DateTimeOffset.Now);
            if (_clicks >= 3 && (total == 3 || total >= 5)) ReactToPoke();
        }
    }

    private void FinishClicks()
    {
        int count = _clicks;
        CancelClicks();
        if (!IsLoaded || !IsVisible || _paused || _dragging || ContextMenu.IsOpen || _menuPressed) return;
        if (count == 2)
        {
            _life.ResetPokes();
            _mascot.ReactToPoke("look", false, 1);
            OpenChat();
        }
        else if (count == 1 && !_hushOnTap)
        {
            if (_wasHead)
            {
                CreditPat();
                if (CanReact) SayCategory("petted");
                if (_settings.PokeReactions) _mascot.AfterHeadTap(Random.Shared.NextDouble());
            }
            else if (_settings.PokeReactions) ReactToPoke();
        }
    }

    private void ReactToPoke()
    {
        string topic = _life.Poke(DateTimeOffset.Now, 0, LifeEnabled);
        if (topic == "poke" && _life.EarnPokeAffection())
        {
            AdjustAffinity(1);
            SaveMemory();
        }
        _pokeUntil = Environment.TickCount64 + 6000;
        if (CanReact)
        {
            SayCategory(topic, topic is "poke.angry" or "poke.annoyed");
            _pokeUntil = Math.Max(_pokeUntil, Environment.TickCount64 + (long)(_bubbleUntil - DateTime.Now).TotalMilliseconds);
        }
        if (!AvailableForPair || _mascot.Meeting || _mascot.Meal != null || _mascot.Tasting != null || _skit != null) return;
        _mascot.ReactToPoke(topic, PointFromScreen(_lastClickScreen).X > ActualWidth / 2, Random.Shared.NextDouble());
    }

    private string? IdleTopic()
    {
        if (!_settings.WindowComments || Random.Shared.NextDouble() >= _topics.Chance(_settings.TopicChance)) return null;
        string? key = WindowScanner.ForegroundTopic(Dialogue, _settings.ExcludedTitles);
        if (key == null || !Dialogue.HasCategory(Account + "." + key)) return null;
        _topics.Commented();
        return key;
    }

    private void CheckReactions()
    {
        long now = Environment.TickCount64;
        var mouse = Forms.Cursor.Position;
        var cursor = new Point(mouse.X, mouse.Y);
        bool talking = _celebration != null || _welcome != null || _conversation != null ||
            Pets.Any(p => p.Bubble.IsVisible || p.VoiceInProgress());
        foreach (var pet in Pets)
        {
            var s = pet._settings;
            bool ready = pet.DialogueAllowed && s.IdleChatter && !pet.ChatterPaused && pet.CanReact && !pet._mascot.IsSinging && !pet._mascot.IsAsleep &&
                !pet._mascot.IsRps && pet._cloneUntil == null && (s.DialogueBubbles || s.VoiceEnabled);
            if (pet._hover.Notice(cursor, s.PokeReactions && pet.Sprite.IsMouseOver && !pet._dragging,
                ready && !talking && now >= _nextStare, now))
            {
                _nextStare = now + 90000;
                if (Random.Shared.NextDouble() < .7) { pet.SayCategory("stared"); talking = true; }
            }
            if (!pet.DialogueAllowed || !s.WindowComments || !pet.IsVisible || _locked || _gameMode || _busy || _originalRunning)
            { pet._recentTopic.Clear(); continue; }
            string? key = WindowScanner.ForegroundTopic(Dialogue, s.ExcludedTitles, out bool own);
            pet._recentTopic.Observe(key, own, now);
            if (!s.SwitchReactions || !s.IdleChatter || pet.Account == "Tuteling") continue;
            if (!pet._topics.Observe(key, now, ready && now >= _nextSwitchComment, talking) || key == null ||
                !Dialogue.HasCategory(pet.Account + "." + key)) continue;
            if (!pet.TryFriendlyChat(key, switchOnly: true)) pet.SayCategory(key, true);
            pet._nextIdleTalk = DateTime.Now.AddSeconds(25);
            _nextSwitchComment = now + 40000;
            talking = true;
        }
    }
}
