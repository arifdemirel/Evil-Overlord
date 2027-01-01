using System.Windows;
using NeuroPet.Core;
using Point = System.Windows.Point;

namespace NeuroPet.App;

// Keep the original deadline even when the audio service is slow. A stuck
// request must not reserve both pets indefinitely.
internal readonly record struct SpeechTurn(DateTimeOffset Due, DateTimeOffset Deadline)
{
    internal SpeechTurn(DateTimeOffset due) : this(due, due.AddSeconds(9)) { }
    internal SpeechTurn Postpone(DateTimeOffset now) =>
        this with { Due = now.AddMilliseconds(300) < Deadline ? now.AddMilliseconds(300) : Deadline };
}

public partial class MainWindow
{
    private PetLife _life = new();
    private static Conversation? _conversation;
    private static Interjection? _interjection;
    private static DateTimeOffset _nextInterject;
    private int _speechGeneration;

    private sealed record Interjection(MainWindow Source, MainWindow Other, int SourceGeneration,
        int OtherGeneration, SpeechTurn Timing, string Category);

    internal bool HasQueuedInterjection => _interjection?.Source == this || _interjection?.Other == this;

    internal bool TryQueueInterjection(string line, bool toUser, DateTimeOffset now, double roll, double genericRoll, bool tease = false)
    {
        bool replacing = tease && _interjection?.Source == this;
        if (_conversation != null || !replacing && (_interjection != null || now < _nextInterject) || _gameMode || _busy ||
            Memory.Silent(now) || !CanTalk(true, tease) || !tease && _life.Mood < 35 ||
            !SocialReplies.ShouldQueue(Primary._settings.SocialReplyChance, roll) || string.IsNullOrWhiteSpace(line)) return false;
        string? role = PetResources.SocialRole(_mascot.CharacterName);
        if (role == null && Account == "Tuteling") role = "Tuteling";
        if (role == null) return false;
        var other = Pets.Where(p => p != this && p.CanTalk(true) && p._life.Mood >= 35 &&
            PetResources.SocialRole(p._mascot.CharacterName) is { } otherRole && otherRole != role &&
            p._mascot.WorkArea == _mascot.WorkArea && p.Bubble.Visibility != Visibility.Visible && (now >= p._freeAfter || replacing && p == _interjection?.Other))
            .OrderBy(p => Math.Abs(p._mascot.Anchor.X - _mascot.Anchor.X)).FirstOrDefault();
        if (other == null) return false;
        var due = now + SocialReplies.Delay(line, _settings.BubbleSeconds);
        _interjection = new(this, other, _speechGeneration, other._speechGeneration, new SpeechTurn(due),
            tease ? "poke.tease" : SocialReplies.Category(role, toUser, genericRoll));
        _nextInterject = now.AddSeconds(30);
        other._freeAfter = due.AddSeconds(2);
        return true;
    }

    internal static void AdvanceInterjection(DateTimeOffset now)
    {
        if (_interjection is not { } turn) return;
        if (_conversation != null || _gameMode || _busy || Memory.Silent(now) || !turn.Source.CanTalk(true, turn.Category == "poke.tease") ||
            !turn.Other.CanTalk(true) || turn.Source._speechGeneration != turn.SourceGeneration ||
            turn.Other._speechGeneration != turn.OtherGeneration || turn.Source._mascot.WorkArea != turn.Other._mascot.WorkArea ||
            now > turn.Timing.Due.AddSeconds(5))
        { _interjection = null; return; }
        if (now < turn.Timing.Due) return;
        if (now < turn.Timing.Deadline && (turn.Source.VoiceInProgress() || turn.Other.VoiceInProgress()))
        {
            _interjection = turn with { Timing = turn.Timing.Postpone(now) };
            turn.Other._freeAfter = _interjection.Timing.Due.AddSeconds(2);
            return;
        }
        _interjection = null;
        string role = PetResources.SocialRole(turn.Other._mascot.CharacterName)!;
        string? reply = Dialogue.Next($"{role}.{turn.Category}") ?? Dialogue.Next($"{role}.interject");
        if (!string.IsNullOrWhiteSpace(reply)) turn.Other.Respond(AddressText(reply));
    }
    private static DateTimeOffset _nextChat;
    private static DateTimeOffset _nextSocial = DateTimeOffset.Now.AddMinutes(1);
    private static DateTimeOffset _nextSave = DateTimeOffset.Now.AddSeconds(30);
    private DateTimeOffset _freeAfter;
    private int Affinity => _clone?.Affinity ?? Memory.Affection.GetValueOrDefault(_mascot.CharacterName, 50);

    private void AdjustAffinity(int delta)
    {
        if (_clone != null) _clone.AdjustAffinity(delta);
        else Memory.Affection[_mascot.CharacterName] = Math.Clamp(Affinity + delta, 0, 100);
    }

    private sealed class Conversation(MainWindow neuro, MainWindow evil, bool automatic)
    {
        public MainWindow Neuro { get; } = neuro;
        public MainWindow Evil { get; } = evil;
        public bool Automatic { get; } = automatic;
        public bool Friendly { get; init; }
        public MainWindow? Turtle { get; set; }
        public Queue<(string Speaker, string Text, bool Makeup)> Lines { get; } = new();
        public SpeechTurn Timing { get; set; }
        public bool Arguing { get; set; }
    }

    internal bool HasConversation => _conversation?.Neuro == this || _conversation?.Evil == this || _conversation?.Turtle == this;

    private bool CanTalk(bool automatic, bool allowSulk = false) => DialogueAllowed && !_mascot.IsCelebrating && !Leaving && !_mascot.PosingForPhoto && !IsHiding && IsVisible && _sceneHost == null && _sceneGuest == null && _mount == null && !_paused && !_dragging && !_mascot.IsSinging
        && !_mascot.IsRps && !_mascot.IsAsleep && !_mascot.IsLonely && !_mascot.IsChanging && !_mascot.IsOnErrand &&
        !_mascot.ChasingCursor && _mascot.BorderPhase == null
        && (_settings.DialogueBubbles || _settings.VoiceEnabled) &&
        (!automatic || (!ChatterPaused && _settings.SocialChatter && _settings.IdleChatter && (allowSulk || !_life.Sulking(DateTimeOffset.Now))));

    private bool TryFriendlyChat(string? desktop, bool switchOnly = false)
    {
        var now = DateTimeOffset.Now;
        if (_conversation != null || _interjection != null || _lonely != null || _celebration != null || _welcome != null ||
            now < _nextChat || AdditionalPets.Count == 0 || !CanTalk(true) || Account == "Tuteling" ||
            _mascot.IsFollowing || !_mascot.IsFree || _cloneUntil != null || _takingPhoto ||
            Random.Shared.NextDouble() >= (switchOnly ? .9 : .6) * Math.Clamp(Primary._settings.SocialReplyChance, 0, 100) / 100d ||
            Pets.Any(p => p.VoiceInProgress() || p.Bubble.IsVisible)) return false;
        StartConversation(false, true, true, desktop, switchOnly);
        return _conversation != null;
    }

    private string StartConversation(bool makeup, bool automatic, bool friendly = false,
        string? desktop = null, bool switchOnly = false)
    {
        if (!DialogueAllowed || _gameMode || _busy || Memory.Silent(DateTimeOffset.Now)) return "We're keeping quiet.";
        if (automatic && !LifeEnabled) return "Automatic social chatter is off.";
        if (_conversation != null) return "We're already talking.";
        var participants = Pets.Where(p => p.CanTalk(automatic) && p.ReadyForPerformance && !p.HasPendingRps &&
            (!automatic || p._cloneUntil == null && p._mascot.IsFree && !p._mascot.IsFollowing &&
                !p._menuPressed && !p.ContextMenu.IsOpen && DateTimeOffset.Now >= p._freeAfter)).ToArray();
        MainWindow? Select(string role, MainWindow? partner = null) => participants
            .Where(p => PetResources.SocialRole(p._mascot.CharacterName) == role)
            .OrderByDescending(p => p == this)
            .ThenByDescending(p => partner != null && p._mascot.WorkArea == partner._mascot.WorkArea)
            .ThenByDescending(p => p._mascot.CharacterName == role)
            .FirstOrDefault();
        MainWindow? n, e;
        if (PetResources.SocialRole(_mascot.CharacterName) == "Eviling")
        {
            e = Select("Eviling");
            n = Select("Neuron", e);
        }
        else { n = Select("Neuron"); e = Select("Eviling", n); }
        if (n == null || e == null) return "We need both Neuron and Eviling awake and available.";
        var now = DateTimeOffset.Now;
        var scene = new Conversation(n, e, automatic) { Friendly = friendly, Timing = new(now.AddSeconds(1)) };
        if (friendly)
        {
            var turtle = participants.FirstOrDefault(p => p.Account == "Tuteling" && p._mascot.WorkArea == n._mascot.WorkArea);
            IEnumerable<string> categories = switchOnly ? ["Chat." + desktop] :
                Occasions.Chats(now.LocalDateTime, Primary._settings.Birthday, desktop, Random.Shared);
            foreach (var section in categories)
            {
                foreach (var line in Dialogue.Script(section, turtle != null))
                {
                    if (line.Speaker == "Tuteling") scene.Turtle = turtle;
                    scene.Lines.Enqueue((line.Speaker, line.Text, false));
                }
                if (scene.Lines.Count > 0) break;
            }
        }
        else
        {
            if (!makeup)
                foreach (var line in Dialogue.Script("Squabble")) scene.Lines.Enqueue((line.Speaker, line.Text, false));
            foreach (var line in Dialogue.Script("Makeup")) scene.Lines.Enqueue((line.Speaker, line.Text, true));
        }
        if (scene.Lines.Count == 0) return "No dialogue found.";
        _nextChat = now.AddMinutes(4);
        _nextSocial = now.AddMinutes(1);
        _interjection = null;
        _conversation = scene;
        n._mascot.Sit();
        e._mascot.Sit();
        n._mascot.LookRight = n._mascot.Anchor.X < e._mascot.Anchor.X;
        e._mascot.LookRight = !n._mascot.LookRight;
        return makeup ? "Let's make up." : "Neuro and Evil have something to say...";
    }

    private static void AdvanceConversation(DateTimeOffset now)
    {
        if (_conversation is not { } scene) return;
        var n = scene.Neuro;
        var e = scene.Evil;
        if (!n.CanTalk(scene.Automatic) || !e.CanTalk(scene.Automatic) || scene.Turtle?.CanTalk(scene.Automatic) == false || PetResources.SocialRole(n._mascot.CharacterName) != "Neuron"
            || PetResources.SocialRole(e._mascot.CharacterName) != "Eviling" || _gameMode || _busy || Memory.Silent(now))
        {
            _conversation = null;
            return;
        }
        if (now < scene.Timing.Due) return;
        if (now < scene.Timing.Deadline && (n.VoiceInProgress() || e.VoiceInProgress() || scene.Turtle?.VoiceInProgress() == true))
        {
            scene.Timing = scene.Timing.Postpone(now);
            n._freeAfter = e._freeAfter = scene.Timing.Due.AddSeconds(3);
            return;
        }
        if (!scene.Lines.TryDequeue(out var line))
        {
            _conversation = null;
            if (scene.Friendly)
            {
                n._life.Touch(3);
                e._life.Touch(3);
                scene.Turtle?._life.Touch(3);
                return;
            }
            n._life.Touch(18);
            e._life.Touch(18);
            n.BeginPair("HugAction", e);
            return;
        }
        if (line.Makeup && scene.Arguing)
        {
            n._life.Touch(-6);
            e._life.Touch(-6);
            scene.Arguing = false;
        }
        if (!scene.Friendly && !line.Makeup) scene.Arguing = true;
        var speaker = line.Speaker switch { "Neuron" => n, "Tuteling" => scene.Turtle!, _ => e };
        speaker.Respond(line.Text);
        scene.Timing = new(now.AddSeconds(Math.Clamp(2 + line.Text.Length / 16, 3, 8)));
        n._freeAfter = e._freeAfter = scene.Timing.Due.AddSeconds(3);
    }


    private static DateTimeOffset _nextRide = DateTimeOffset.Now.AddMinutes(3);
    private static DateTimeOffset _nextDuel = DateTimeOffset.Now.AddMinutes(20);


    private static void PlayTogether(DateTimeOffset now)
    {
        if (_conversation != null || AdditionalPets.Count == 0 || _lonely != null ||
            Memory.FocusUntil > now || _welcome != null || _celebration != null) return;
        bool ride = _requestedRide == null && Primary._settings.AutoHeadRide && now > _nextRide && Random.Shared.Next(150) == 0;
        bool duel = Primary._settings.AutoRps && now > _nextDuel && Random.Shared.Next(1500) == 0;
        if (!ride && !duel || Pets.Any(p => p._rider != null || p._mascot.IsSinging || p._mascot.IsRps ||
            p._mascot.PosingForPhoto || p.VoiceInProgress()) || DesktopActivity.ForegroundFullscreen()) return;
        var available = Pets.Where(p => p.FreeForDance(false) && p._settings.AutoPlay &&
            p._mascot.IsOnGround(p._mascot.Anchor) && !p._life.Sulking(now)).ToArray();
        if (ride && available.FirstOrDefault(p => p._mascot.CharacterName == "Tuteling") is { } turtle)
        {
            var mount = available.Where(p => p._mascot.CharacterName is "Neuron" or "Eviling" or "Weuron" &&
                p._mascot.WorkArea == turtle._mascot.WorkArea && Math.Abs(p._mascot.Anchor.Y - turtle._mascot.Anchor.Y) <= 8)
                .Select(p => (Pet: p, Distance: Math.Abs(p._mascot.Anchor.X - turtle._mascot.Anchor.X) *
                    (.4 + Random.Shared.NextDouble()) / p._scale))
                .Where(candidate => candidate.Distance < 520).OrderBy(candidate => candidate.Distance)
                .Select(candidate => candidate.Pet).FirstOrDefault();
            if (mount != null)
            {
                mount.TurtleAction(false, turtle);
                if (mount._rider != null) return;
            }
        }
        if (!duel) return;
        foreach (var neuro in available.Where(p => PetResources.SocialRole(p._mascot.CharacterName) == "Neuron"))
        {
            var evil = available.FirstOrDefault(p => PetResources.SocialRole(p._mascot.CharacterName) == "Eviling" &&
                p._mascot.WorkArea == neuro._mascot.WorkArea && Math.Abs(p._mascot.Anchor.Y - neuro._mascot.Anchor.Y) <= 8 &&
                Math.Abs(p._mascot.Anchor.X - neuro._mascot.Anchor.X) <= 900 * neuro._scale);
            if (evil == null) continue;
            neuro.Duel(evil, Random.Shared.NextDouble() < .4);
            return;
        }
    }

    private void UpdateLife(DateTimeOffset now)
    {
        if (now >= _nextSave) { SavePositions(); _nextSave = now.AddSeconds(30); }
        AdvanceConversation(now);
        AdvanceInterjection(now);
        if (_gameMode || _busy || Memory.Silent(now)) return;
        if (_welcome == null) TryAutomaticLonely(now);
        PlayTogether(now);
        if (!LifeEnabled) return;
        foreach (var pet in Pets)
        {
            if (pet.IsHiding || !pet.IsVisible || pet._sceneHost != null || pet._mount != null || pet._paused) continue;
            pet._life.Tick(pet.Affinity, false, _settings.LonelySeconds);
            if (_conversation == null && _lonely == null && _welcome == null && _celebration == null && pet._life.BoredSeconds >= _settings.LonelySeconds &&
                pet.CanTalk(true) && pet._mascot.IsFree && !pet._mascot.IsFollowing && pet._settings.AutoPlay &&
                !pet._menuPressed && !pet.ContextMenu.IsOpen && !pet.HasAudienceRole)
            {
                bool started = pet._mascot.ChaseCursor();
                pet._life.LimitBoredom(_settings.LonelySeconds, started ? Random.Shared.Next(40, 60) : 92);
                if (!started) continue;
                pet.SayCategory("lonely");
                foreach (var other in Pets.Where(p => p != pet))
                    other._life.LimitBoredom(_settings.LonelySeconds, Random.Shared.Next(45, 65));
            }
        }
        if (_conversation == null && _celebration == null && _welcome == null && !(_settings.NewYearCountdown && PetEvents.CloseToMidnight(now.LocalDateTime)) &&
            now > _nextSocial && Random.Shared.NextDouble() < Math.Clamp(_settings.SquabblePerHour, 0, 30) / 3600d)
        {
            StartConversation(false, true);
            _nextSocial = now.AddMinutes(1);
        }
    }
}
