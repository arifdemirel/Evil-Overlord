using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using NeuroPet.Core;
using NeuroPet.Core.Actions;
using Point = System.Windows.Point;
using WinForms = System.Windows.Forms;

namespace NeuroPet.App;

public partial class MainWindow
{
    private static string Pack => Path.Combine(AppContext.BaseDirectory, "assets", "NeuroPet");
    private static readonly string Photos = Path.Combine(AppContext.BaseDirectory, "photos");
    private static readonly Companion Memory = Companion.Load();
    private static readonly OfflineResponses Responses = new(Path.Combine(Pack, "source", "resources"));
    private static readonly PetResources PetData = new(Pack);
    private static readonly Queue<string> Alerts = new();
    private static bool _gameMode;
    private OfflineChatWindow? _chat;
    private MediaPlayer? _recording;
    private DateTime _nextAlert;
    private DateTime _lastPat;

    private static MainWindow Primary => (MainWindow)System.Windows.Application.Current.MainWindow;
    private static string AddressText(string line) => Memory.Address(line, (System.Windows.Application.Current?.MainWindow as MainWindow)?._settings);
    private static IEnumerable<MainWindow> Pets => AdditionalPets.Prepend(Primary);
    private nint _lastForeground;

    private void KeepPetsAboveForeground()
    {
        if (_gameMode || _busy || DesktopActivity.ForegroundFullscreen()) { _lastForeground = 0; return; }
        nint foreground = GetForegroundWindow();
        if (foreground == _lastForeground) return;
        _lastForeground = foreground;
        if (foreground == 0 || foreground == GetShellWindow()) return;
        GetWindowThreadProcessId(foreground, out uint process);
        if (process == Environment.ProcessId) return;
        var pets = Pets.Where(p => p.IsVisible).ToArray();
        WindowLayering.Raise(pets.Select(p => p._stage).OfType<Window>(), pets);
    }

    private void StartClock()
    {
        void OnSnoozed(Reminder item) { ForgetNotice(item); ShowReminderNotice(); }
        Memory.Snoozed += OnSnoozed;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            ModelAvailabilityChanged();
            NeoService.CheckIdle(_settings.Services.IdleMinutes);
            if (NoticeWaiting && (_reminderNotice?.IsVisible == true) == (Resting || _locked || _gameMode || _originalRunning))
                ShowReminderNotice();
            if (_originalRunning || Resting || _locked)
            {
                _desktop.ListenForMusic(false);
                UpdateDesktopDance(null, DanceClock.Seconds);
                return;
            }
            var now = DateTimeOffset.Now;
            CheckDesktop();
            KeepPetsAboveForeground();
            CheckNews(now);
            CheckReactions();
            ExtrasClock(now);
            UpdateLedges();
            TickJournal(now);
            if (!_gameMode && !_busy && !Memory.Silent(now)) { TickTreats(); FindSnacks(); }
            UpdateLife(now);
            int minutes = Memory.FocusMinutesLogged;
            bool reward = Memory.FocusUntil <= now;
            bool breakOver = Memory.BreakUntil <= now;
            bool changed = Memory.QuietUntil <= now || Memory.Reminders.FirstOrDefault()?.Due <= now;
            Reminder? fired = null;
            foreach (string message in Memory.TakeDue(now, item => fired = item,
                _settings.RemindersEnabled && Memory.Reminders.Count > 0 ? DesktopActivity.IdleMilliseconds() : null,
                _settings.RemindersEnabled))
            {
                if (fired != null) DeliverReminder(fired, now);
                else if (!_gameMode && !_busy && !Memory.Silent(now)) Alerts.Enqueue(message);
                changed = true;
            }
            if (fired != null || reward || breakOver)
            {
                if (_settings.CanChime(_gameMode || _busy || Memory.Silent(now)))
                    ReferenceChime.Play();
                ShowReminderNotice();
            }
            if (changed) RefreshReminderList();
            if (changed || minutes != Memory.FocusMinutesLogged) SaveMemory();
            if (reward && CookiesOn && IsVisible && !_gameMode && !_busy && !IsHiding)
            {
                var area = _mascot.WorkArea;
                double side = _mascot.Anchor.X < area.Left + area.Width / 2 ? 1 : -1;
                new CookieWindow(Pack, FeedAt) { Owner = this, BankTracked = Journal.BankEnabled }.Offer(area,
                    new Point(_mascot.Anchor.X + side * 78 * _scale, area.Bottom - 22 * _scale), _scale, won: true);
                if (!Memory.Silent(now)) Alerts.Enqueue(EventLine("focus.cookie", "Here's your cookie!"));
            }
            if (Alerts.Count == 0 || DateTime.Now < _nextAlert) return;
            string alert = Alerts.Dequeue();
            _nextAlert = DateTime.Now.AddSeconds(Math.Max(_settings.BubbleSeconds, 8));
            if (IsVisible)
            {
                ShowBubble(alert, dialogue: true);
                if (_bubbleUntil < _nextAlert) _bubbleUntil = _nextAlert;
                else _nextAlert = _bubbleUntil;
            }
            _trayIcon?.ShowBalloonTip(8000, "Evil Pet", alert, WinForms.ToolTipIcon.Info);
            SpeakDialogue(alert);
        };
        timer.Start();
        Closed += (_, _) => { timer.Stop(); Memory.Snoozed -= OnSnoozed; };
    }

    private void SaveMemory()
    {
        if (!Memory.Save())
            Primary?._trayIcon?.ShowBalloonTip(5000, "Evil Pet", "Could not save memories or timers. Changes will last this session only.", WinForms.ToolTipIcon.Warning);
    }

    private void OpenChat()
    {
        if (_chat != null)
        {
            _chat.WindowState = WindowState.Normal;
            _chat.Activate();
            return;
        }
        var policy = Primary._settings.Model;
        var openedServer = Primary._settings.Ollama;
        _modelHistory.Clear();
        _chat = new OfflineChatWindow(_mascot.CharacterName,
            text => { Journal.Count("Chats"); return AddressedReply(text, true)!; },
            () => Primary._settings.MicrophoneAccess,
            consent =>
            {
                Primary._settings.MicrophoneAccess = consent;
                if (consent != MicrophoneConsent.Allowed)
                {
                    Primary._settings.DesktopDictation = false;
                    Primary._settings.MicMode = MicrophoneMode.PushToTalk;
                }
                Primary._handsFree?.Refresh();
                Primary.UpdateDictationKey();
                Primary._settings.Save();
                foreach (var pet in Pets) pet._chat?.RefreshMicrophoneAccess();
            }, () => Primary._settings.DictationKey, policy.Enabled ? (text, ct) => CompanionChat(text, policy, openedServer, ct) : null,
            policy.Source, _modelHistory.Clear) { Owner = this };
        _chat.Closed += (_, _) => { _modelHistory.Clear(); _chat = null; };
        _chat.Show();
    }

    private void Respond(string text)
    {
        text = AddressText(text);
        _speechGeneration++;
        if (!DialogueAllowed) { StopVoice(); return; }
        if (_settings.DialogueBubbles) ShowBubble(text, dialogue: true);
        SpeakDialogue(text);
    }

    private LocalPetReply? ModelCommand(string text)
    {
        // Free-form text always goes to the selected provider. Slash commands stay here.
        if (text.StartsWith("/say ", StringComparison.OrdinalIgnoreCase) && text[5..].Trim() is { Length: > 0 } words)
            return ReplyHere(words);
        return text.StartsWith('/') ? AddressedReply(text[1..], false) ?? ReplyHere("Unknown command. Try /help.") : null;
    }

    private LocalPetReply ReplyHere(string answer, bool inviteInterjection = false) => new(_mascot.CharacterName, answer, () =>
    {
        Respond(answer);
        if (inviteInterjection && answer.Length <= 200)
            TryQueueInterjection(answer, true, DateTimeOffset.Now, Random.Shared.NextDouble(), Random.Shared.NextDouble());
    });

    private LocalPetReply? AddressedReply(string text, bool scriptedFallback)
    {
        _interjection = null; // A new user request takes precedence over an idle reply.
        var address = PetAddress.Parse(text);
        MainWindow target = this;
        if (address?.All == true)
        {
            var action = Companion.GroupAction(address.Text);
            if (address.Text.Trim().Equals("hide", StringComparison.OrdinalIgnoreCase) || action?.Action == "hideAll")
            {
                StartHiding(true);
                return new("Everyone", "Ready or not!", () => { });
            }
            if (action == null) return ReplyHere("Address a single pet for that command.");
            var group = Pets.Where(p => p.IsVisible && !p._paused && !p._dragging).ToArray();
            if (group.Length == 0) return ReplyHere("No pets are available right now.");
            if (action.Action is "sing" or "requestSong" or "playLocal" or "queueSong" or "encore" or "karaoke" or "stop")
            {
                var lead = group.FirstOrDefault(p => p._mascot.CanSing && p.ReadyForPerformance) ?? group[0];
                if (action.Action is "requestSong" or "playLocal" or "queueSong" or "sing")
                    return lead.ReplyHere(lead.SelectTrack(action.Argument, action.Action == "queueSong", true, action.Action == "playLocal"));
                return lead.ReplyHere(lead.ExecuteCommand(action, true) ?? "No singer is available.");
            }
            if (action.Action == "doing") return GroupActivities(group);
            if (action.Action == "recall") return ReplyHere(RecallClones());
            if (action.Action == "clone")
            {
                var candidates = group.Where(p => p._clone == null && p.DefaultSplit != null).ToArray();
                Random.Shared.Shuffle(candidates);
                foreach (var pet in candidates)
                    if (pet.TryRequestSplit(pet.DefaultSplit!)) return pet.ReplyHere(pet._pendingSplit == null ? "Double trouble!" : "I'll split when I'm free.");
                return ReplyHere(candidates.Length == 0 ? "Nobody here has a split move." :
                    candidates[0].SkitBlockReason(candidates[0].DefaultSplit!));
            }
            if (action.Action == "look") return ReplyHere(DesktopGuess());
            if (action.Action == "listening") return ReplyHere(Primary.ListeningReport());
            if (action.Action == "photo") return ReplyHere(TakePhoto());
            if (action.Action == "gif") return ReplyHere(Primary.ExportReplayCommand());
            if (action.Action is "play" or "hug" or "throw" or "hurl")
            {
                if (!Primary._settings.Throwing && action.Action is "throw" or "hurl")
                    return ReplyHere("Throwing is off in Settings.");
                foreach (var candidate in group)
                    if (candidate.TryPartnerRequest(action.Action, action.Argument) is { } started)
                        return candidate.ReplyHere(started);
                var free = group.FirstOrDefault(p => p.AvailableForPair && !p._mascot.Meeting && p._skit == null);
                if (free == null || _busy || _gameMode) return ReplyHere("Nobody is free to play right now.");
                if (action.Action == "play") return free.ReplyHere(free.PlayFallback(action.Argument));
                if (action.Action == "hug") return free.ReplyHere(free.BeginPair("HugAction"));
                return ReplyHere("I need a free partner on this screen.");
            }
            if (action.Action is "banter" or "squabble" or "lonely")
            {
                var lead = group.FirstOrDefault(p => p.Account == "Neuron" && p.AvailableForPair) ??
                    group.FirstOrDefault(p => p.AvailableForPair) ?? group[0];
                return lead.ReplyHere(lead.ExecuteCommand(action, true) ?? "I'm busy right now.");
            }
            if (action.Action == "wear")
            {
                var supported = group.Where(p => p.SupportsAccessory(action.Argument)).ToArray();
                foreach (var pet in supported) pet.ChooseAccessory(action.Argument);
                return ReplyHere(supported.Length == 0 ? "That doesn't fit anyone here." :
                    supported.Length == group.Length ? "Everyone's changed!" : "Changed everyone who can wear it.");
            }
            if (action.Action == "come") return ReplyHere(SummonReply(Summon(selected: group)));
            foreach (var pet in group) pet.ExecuteCommand(action, true);
            string answer = $"{group.Length} pet(s) responded.";
            return new("Everyone", answer, () => Respond(answer));
        }
        if (address != null)
        {
            var available = Pets.Where(p => p.IsVisible).ToArray();
            int index = address.Pick(available.Select(p => p._mascot.CharacterName).ToArray(), Array.IndexOf(available, this));
            if (index < 0) return ReplyHere($"{address.Target} isn't on the desktop. Add that pet first.");
            target = available[index];
            text = address.Text;
        }
        if (text.Trim().Equals("unmute", StringComparison.OrdinalIgnoreCase) && Primary._settings.Muted)
            ToggleShared(true);
        var command = target.InterpretCommand(text);
        if (command?.Action == "tellVedal" && Pets.FirstOrDefault(p => p.IsVisible && !p._paused &&
            p._cloneUntil == null && PetResources.SocialRole(p._mascot.CharacterName) == "Neuron") is { } neuro)
            target = neuro;
        string? reply = command != null ? target.ExecuteCommand(command, address != null) : null;
        if (command?.Action is "memory" or "hide" or "hideAll" && reply != null)
            return new(target._mascot.CharacterName, reply, () => { });
        if (reply == null && scriptedFallback)
            reply = Primary._settings.Persona(target._mascot.CharacterName).Answer(text) ??
                Responses.Reply(target._mascot.CharacterName, text) ?? (text.ToLowerInvariant() switch
            {
                var t when t.StartsWith("hi ") || t.StartsWith("hello") => "Hi! I'm here, even offline.",
                var t when t.StartsWith("thanks") || t.StartsWith("thank you") => "You're welcome!",
                var t when t.StartsWith("bye") || t.StartsWith("goodbye") => "See you later!",
                _ => "I only know scripted replies offline. Try Help, or open a local model chat from my menu."
            });
        return reply == null ? null : target.ReplyHere(AddressText(reply), true);
    }

    private Func<string, string> LocalPersona()
    {
        string name = _mascot.CharacterName;
        return input => Primary._settings.Persona(name).Prompt(name, _settings.Personality, Primary._settings.SharedFacts ?? "", input);
    }

    internal bool IsFollowingCursor => _mascot.IsFollowing;
    internal string? BorderPhase => _mascot.BorderPhase;

    private DateTimeOffset _stakeUntil;
    private string? RunCommand(string text)
    {
        _interjection = null;
        if (text.Trim().Equals("unmute", StringComparison.OrdinalIgnoreCase) && Primary._settings.Muted)
            ToggleShared(true);
        var command = InterpretCommand(text);
        return command == null ? null : ExecuteCommand(command);
    }

    private PetCommand? InterpretCommand(string text)
    {
        var now = DateTimeOffset.Now;
        var started = Memory.FocusStarted;
        var prompt = Memory.FocusPrompt;
        string birthday = Primary._settings.Birthday;
        if (_offeredPath != null && Environment.TickCount64 < _answerUntil)
        {
            var answer = text.Trim().TrimEnd('.', '!').ToLowerInvariant();
            if (answer is "sing it" or "yes sing it" or "yes, sing it" or "no thanks" or "not now")
                return new PetCommand("songOffer", answer is "no thanks" or "not now" ? "no" : "yes");
        }
        var previousQuiet = Memory.QuietUntil;
        var command = Memory.Interpret(text, now, Account, Primary._settings);
        if (Memory.QuietUntil > now && Memory.QuietUntil != previousQuiet)
        {
            StopActiveSongs();
            foreach (var pet in Pets) pet.HushDialogue();
        }
        if (birthday != Primary._settings.Birthday) Primary.SaveBirthday();
        if (prompt != Memory.FocusPrompt) Primary.ShowReminderNotice();
        if (Memory.FocusStarted != started && Memory.FocusUntil > now)
        {
            foreach (var pet in Pets)
            {
                if (pet._songPlayer?.CurrentTitle != null) pet.StopSong();
                if (pet._mascot.IsFree && pet._mascot.CurrentOnGround && !pet._dragging &&
                    !pet.IsHiding && !pet._paused && !pet.HasConversation && !pet._mascot.PursuingSnack)
                    pet._mascot.Sit();
            }
        }
        return command;
    }

    // Stop the active performer even when the request went to an audience member.
    private static void StopActiveSongs()
    {
        CancelSongLookup();
        foreach (var pet in Pets) pet._karaoke?.CancelPerformanceRequest();
        foreach (var pet in Pets.ToArray())
            if (pet._performance != null || pet._songPlayer?.CurrentTitle != null) pet.StopSong();
    }

    private string? ExecuteCommand(PetCommand command, bool addressed = false)
    {
        if (command.Action is not ("status" or "doing" or "listening" or "help")) _pendingSplit = null;
        _life.Touch();
        switch (command.Action)
        {
            case "manageMemories": Primary.OpenMemories(); return "Here are your saved memories.";
            case "memory": SaveMemory(); Primary.RefreshMemories(); return command.Argument;
            case "reply":
                SaveMemory();
                Primary.RefreshReminderList();
                if (Memory.Silent(DateTimeOffset.Now)) foreach (var pet in Pets) pet.StopVoice();
                return command.Argument;
            case "doing": return WhatAmIDoing();
            case "wear": return WearAccessory(command.Argument);
            case "play": return PlayTogether(command.Argument);
            case "hide": case "hideAll": StartHiding(command.HideTogether(addressed)); return "Ready or not!";
            case "reveal": EndAllHiding(); return "Here I am!";
            case "countdown": StartCelebration(false); return EventLine("eve.again", "Let’s practice the countdown!");
            case "fireworks": StartCelebration(false, DateTime.Now); return EventLine("eve.show", "Look up!");
            case "cake": return StartCelebration(true) ? "Here comes the cake!" : "Let’s wait until I’m free to bring the cake.";
            case "endParty": EndCelebration(); return "Party over.";
            case "ram": case "rum": OfferTreat(command.Action == "rum"); return "Snack time!";
            case "quote": return PickQuote() ?? "Add a quote in Settings → Chat.";
            case "weather": return Primary._weatherNote;
            case "umbrella": return UmbrellaMode(true);
            case "fold": return UmbrellaMode(false);
            case "autoUmbrella": return UmbrellaMode(null);
            case "muteSound": return Primary._settings.Muted ? "Muted." : ToggleShared(true);
            case "soundOn": return Primary._settings.Muted ? ToggleShared(true) : "Sound on.";
            case "dayCard": ShowJournalCard(DateOnly.FromDateTime(DateTime.Today), true); return "Here are our days together.";
            case "diaryCard": ShowJournalCard(DateOnly.FromDateTime(DateTime.Today), false); return "Here's today's diary card.";
            case "diary": OpenJournal(); return "Here's our diary.";
            case "bank": return Journal.Ranking();
            case "pay": return Settle(true);
            case "refuse": return Settle(false);
            case "steal": return TakeSnack();
            case "clone": return ClonePet();
            case "skit": return RequestSkit(command.Argument);
            case "recall": return RecallClones();
            case "transform": case "back": return StartChange(command.Action == "back");
            case "carry": return TurtleAction(false);
            case "down": StopRide(); return "Back on the ground!";
            case "throw":
                if (!Primary._settings.Throwing) return "Throwing is off in Settings.";
                return Account == "Tuteling" ? TryPartnerRequest("throw", "") ?? "I need a free thrower." : TurtleAction(true);
            case "songOffer": return AnswerSongOffer(command.Argument == "yes");
            case "favourite": return PlayFavourite();
            case "banter":
                StopActiveSongs();
                if (Memory.QuietUntil != null) { Memory.QuietUntil = null; SaveMemory(); }
                return StartConversation(false, false, friendly: true);
            case "squabble": return StartConversation(false, false);
            case "makeup": return StartConversation(true, false);
            case "tellVedal":
                if (PetResources.SocialRole(_mascot.CharacterName) == "Neuron" &&
                    Dialogue.Next("Neuron.lonely.vedal") is { } line) return line;
                goto case "lonely";
            case "lonely": return StartLonely() ? "Will someone dance with me?" : "I can't dance right now.";
            case "look": return DesktopGuess();
            case "listening": return Primary.ListeningReport();
            case "dance": _mascot.Dance(); return "Watch this!";
            case "groupDance": foreach (var pet in Pets) pet._mascot.Dance(); return "Everyone, dance!";
            case "follow": _mascot.Follow(true); return "I'll follow the cursor.";
            case "chase": return ChaseOnce();
            case "unfollow": _mascot.Follow(false); return "I'll wander on my own.";
            case "ledge": return TryLedge();
            case "climb":
                bool right = command.Argument == "climb right" || command.Argument == "climb" &&
                    _mascot.Anchor.X > _mascot.WorkArea.Left + _mascot.WorkArea.Width / 2;
                return _mascot.Climb(right) ? "Up we go!" : "This character has no climbing frames.";
            case "lie": _mascot.LieDown(); return "Just resting.";
            case "come": return SummonReply(Summon(addressed));
            case "move": return _mascot.Perform(command.Argument) ? "Watch this!" : "That's another pet's trick.";
            case "hurl": return BeginPair("HurlAction");
            case "hug":
                _life.Touch(4);
                if (TryPartnerRequest("hug", "") is { } hugging) return hugging;

                return BeginPair("HugAction");
            case "sit": _mascot.Sit(); return "I'll sit here.";
            case "goodnight":
                Primary._bedtime.Enough(DateTimeOffset.Now);
                if (_mascot.IsFree || _mascot.IsYawning || _mascot.BorderPhase != null) _mascot.Doze(45);
                return "Good night. Sleep well!";
            case "skipBed":
                Primary._bedtime.Enough(DateTimeOffset.Now);
                return EventLine("bed.ok", "Okay, I'll let you stay up.");
            case "wake": _mascot.Wake(); return "I'm awake!";
            case "sleep": _mascot.Doze(); return "Zzz...";
            case "pat": PetHead(); return "That feels nice.";
            case "cookie": return GiveCookie();
            case "sober": SoberUp(); return "Time for some water.";
            case "share": return ShareCookie();
            case "rob": return RobCookie();
            case "pile":
                if (!CookiesOn) return "Cookies are disabled in Settings.";
                int added = PourCookies(int.TryParse(command.Argument, out int amount) ? amount : CookieHeap.PourSize);
                return added == 0 ? "That is enough cookies!" : $"Here come {added} cookies!";
            case "sweep": SweepPiles(); return "Sweeping up the cookie piles.";
            case "gif": return Primary.ExportReplayCommand();
            case "studio": OpenStudio(); return "Pick a picture or paste one into the studio.";
            case "photo": return TakePhoto();
            case "toss": if (!CookiesOn) return "Cookies are disabled in Settings."; if (CookieLimit) return "Six loose cookies is plenty. Try a pile!"; OfferCookie(); return "Drag the cookie to feed me, or flick it my way!";
            case "chooseSign": AskSign(); return "Choose rock, paper or scissors.";
            case "stake":
                if (!CookiesOn) return "Cookies are disabled. You can still play for fun.";
                _stakeUntil = DateTimeOffset.Now.AddSeconds(30);
                return "Bet one cookie. Choose rock, paper or scissors.";
            case "bet": _stakeUntil = default; DoRps(Array.IndexOf(new[] { "rock", "scissors", "paper" }, command.Argument), CookiesOn); return CookiesOn ? "One cookie on the line!" : "Cookies are disabled. Let's play for fun!";
            case "rps":
                DoRps(Array.IndexOf(new[] { "rock", "scissors", "paper" }, command.Argument), _stakeUntil > DateTimeOffset.Now);
                _stakeUntil = default; return "Rock, paper, scissors...";
            case "duel":
                if (!AvailableForPair || Account == "Tuteling") return "Ask a free player. Tuteling can referee.";
                var other = Pets.FirstOrDefault(p => p != this && p.AvailableForPair && p.Account != Account &&
                    p.Account != "Tuteling" && p._mascot.WorkArea == _mascot.WorkArea);
                if (other == null) return "Add another available pet first.";
                Duel(other, command.Argument == "wager");
                return "Let's play!";
            case "playlists": EditSongLists(this, null); return "Local playlists";
            case "playQueue": return PlayQueuedSong() ? "Playing the queue." : "Queue a local song first.";
            case "mixQueue":
                if (_upNext.Count < 2) return "Queue at least two songs first.";
                SongLists.Mix(Random.Shared);
                SavePlaylists();
                return "Mixed the upcoming songs.";
            case "playList": case "shuffleList": case "queueList":
                return UsePlaylist(command.Argument, command.Action);
            case "karaoke": OpenKaraoke(command.Argument); return "Karaoke requests";
            case "playLocal": return SelectTrack(command.Argument, false, localOnly: true);
            case "requestSong": case "queueSong":
                return SelectTrack(command.Argument, command.Action == "queueSong");
            case "sing": return SelectTrack("", false);
            case "stop": StopActiveSongs(); return "Music stopped.";
            case "previous": PlayPreviousSong(); return _songPlayer?.CurrentTitle ?? "No song available.";
            case "next": PlayNextSong(); return _songPlayer?.CurrentTitle ?? "No song available.";
            case "encore": return RequestEncore(command.Argument == "same");
            case "repeat": SetRepeat(int.Parse(command.Argument)); return RepeatLabel;
            case "shuffle": return SetShuffle(command.Argument switch
            {
                "on" => true, "off" => false, _ => !_settings.Shuffle
            });
            case "status":
                string status = $"Mood {_life.Mood:0}/100 · Affection {Affinity}/100 · Cookies {Memory.Cookies} · Reminders {Memory.Reminders.Count}";
                if (_gameMode) status += "\nGame mode";
                if (_busy && Primary._desktop.QuietReason is string why) status += $"\nQuiet because of {why.ToLowerInvariant()}";
                if (Memory.BreakUntil is { } rest) status += $"\nBreak until {rest.LocalDateTime:g}";
                if (Memory.FocusUntil is { } focus) status += $"\nFocus until {focus.LocalDateTime:g}";
                if (Memory.QuietUntil is { } quiet) status += $"\nQuiet until {quiet.LocalDateTime:g}";
                return status;
            default: return null;
        }
    }

    private void PetHead()
    {
        _mascot.Pat();
        CreditPat();
    }

    private void CreditPat()
    {
        if ((DateTime.Now - _lastPat).TotalSeconds < 1) return;
        _lastPat = DateTime.Now;
        if (!_life.Pat(DateTimeOffset.Now)) return;
        Journal.Count("Pats");
        AdjustAffinity(1);
        SaveMemory();
    }

    private static string SummonReply(int count) => count switch
    {
        0 => "Give us a moment to finish what we're doing.",
        1 => "On my way!",
        _ => $"{count} pets are on their way!"
    };

    private int Summon(bool onlyThis = false, MainWindow[]? selected = null) =>
        SummonAt(WinForms.Cursor.Position, onlyThis, selected);

    internal int SummonAt(System.Drawing.Point cursor, bool onlyThis = false, MainWindow[]? selected = null)
    {
        if (_originalRunning || _gameMode || Resting || Memory.FocusUntil > DateTimeOffset.Now) return 0;
        var screen = _fixedScreen ?? WinForms.Screen.FromPoint(cursor);
        Primary._hideGeneration++; // Cancel a pending hide request before its window scan returns.
        var requested = selected ?? (onlyThis ? new[] { this } : Pets.ToArray());
        if (_fixedScreen == null && !MultiscreenEnabled)
            requested = requested.Where(p => CanTravel(p._mascot.WorkArea,
                ScreenArea(screen, VisualTreeHelper.GetDpi(p)), false)).ToArray();
        foreach (var pet in requested)
        {
            if (pet._paused || pet._dragging || pet.Leaving) continue;
            if (pet.IsHiding) pet.EndHiding();
            if (!pet.IsVisible && pet._sceneHost == null && pet._mount == null) pet.Show();
        }
        var group = requested.Where(p => p.ReadyForPerformance && !p.HasConversation && !p.HasPendingRps &&
                p._mascot.CanSummon)
            .OrderBy(p => p._mascot.Anchor.X).ToArray();
        if (group.Length == 0) return 0;
        double spacing = 110 * group.Max(p => p._scale);
        int started = 0;
        for (int i = 0; i < group.Length; i++)
        {
            var pet = group[i];
            var dpi = VisualTreeHelper.GetDpi(pet);
            var point = new Point(cursor.X / dpi.DpiScaleX, cursor.Y / dpi.DpiScaleY);
            if (pet._mascot.Summon(ScreenArea(screen, dpi), point, i, group.Length, spacing)) started++;
        }
        return started;
    }

    private void ToggleGameMode()
    {
        _gameMode = !_gameMode;
        Primary.ModelAvailabilityChanged();
        Primary._settings.GameMode = _gameMode;
        Primary._settings.Save();
        if (_gameMode) Primary._replay.Clear();
        Primary.UpdateDictationKey();
        if (_gameMode) { EndAllHiding(); EndCelebration(); }
        foreach (var pet in Pets)
        {
            pet._mascot.ScanWindows = !_gameMode && !_busy && !Primary._settings.PerformanceMode;
            if (_gameMode) { pet._chat?.CancelDictation?.Invoke(); pet.StopVoice(); pet.StopSong(); }
        }
        ShowBubble(_gameMode ? "Game mode on" : "Game mode off");
    }

    private string TakePhoto()
    {
        if (Primary._takingPhoto || _gameMode || _originalRunning || _locked || _celebration != null ||
            Memory.FocusUntil > DateTimeOffset.Now || Pets.Any(p => p._mascot.IsSinging || p._rider != null))
            return "Try a photo again when we're free.";
        var participants = Pets.Where(p => p.IsVisible).OrderBy(p => p._mascot.Anchor.X).ToList();
        if (participants.Count == 0 || participants.Any(p => !p.AvailableForPair || p._mascot.Meeting ||
            p._mascot.Meal != null || p._mascot.Tasting != null || p.HasConversation))
            return "Wait until everyone is free for a photo.";
        Primary.StartPhoto(participants);
        return EventLine("photo.start", "Say cheese!");
    }

    private void OpenPhotos()
    {
        try
        {
            Directory.CreateDirectory(Photos);
            Process.Start(new ProcessStartInfo(Photos) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) { ShowBubble(ex.Message); }
    }

    private void SpeakDialogue(string text)
    {
        var settings = Primary._settings;
        if (!DialogueAllowed) { SpeechServices.VoiceDiagnostic("SpeakDialogue blocked: DialogueAllowed=false"); return; }
        bool clip = DialogueAllowed && _settings.VoiceEnabled && _settings.VoiceVolume > 0 && _settings.UseRecordings &&
            settings.Services.CanPlayClip(_busy, _gameMode, Memory.Silent(DateTimeOffset.Now), settings.Muted, Resting || _locked);
        if ((!VoiceAllowed && !clip) || string.IsNullOrWhiteSpace(text))
        {
            SpeechServices.VoiceDiagnostic($"SpeakDialogue gated busy={_busy} game={_gameMode} silent={Memory.Silent(DateTimeOffset.Now)} resting={Resting} locked={_locked} muted={settings.Muted} voiceAllowed={VoiceAllowed} clip={clip}");
            return;
        }
        StopVoice();
        var timing = BubbleText.Text == text ? _captionTiming : null;
        if (PetResources.Speaker(_mascot.CharacterName) == "Tuteling")
        {
            if (VoiceAllowed && _settings.TutelSqueak) PlayTutelSound();
            return;
        }
        var recording = clip ? PetData.Recording(PetResources.Speaker(_mascot.CharacterName), text) : null;
        SpeechServices.VoiceDiagnostic(recording == null ? "SpeakDialogue: no recording, generated" : $"SpeakDialogue: recording {Path.GetFileName(recording)}");
        if (recording != null && TryPlayRecording(recording, timing, () => SpeakGenerated(text, timing))) return;
        SpeakGenerated(text, timing);
    }

    private bool TryPlayRecording(string file, CaptionTiming? timing, Action failed, Action? opened = null)
    {
        try
        {
            var player = _recording = new MediaPlayer { Volume = Math.Clamp(_settings.VoiceVolume, 0, 100) / 100d };
            if (timing == _captionTiming && timing?.Typing == true && Bubble.Visibility == Visibility.Visible)
            {
                timing.Hold(Environment.TickCount64);
                _bubbleUntil = _bubbleUntil.AddMilliseconds(1500);
            }
            player.MediaOpened += (_, _) =>
            {
                if (_recording != player) return;
                SpeechServices.VoiceDiagnostic($"recording opened {Path.GetFileName(file)} duration={player.NaturalDuration}");
                opened?.Invoke();
                if (player.NaturalDuration.HasTimeSpan)
                    SyncSpeech(timing, player.NaturalDuration.TimeSpan.TotalSeconds);
                else timing?.Release(Environment.TickCount64);
                player.Play();
            };
            player.MediaFailed += (_, e) =>
            {
                if (_recording != player) return;
                SpeechServices.VoiceDiagnostic($"recording failed {Path.GetFileName(file)}", e.ErrorException);
                timing?.Release(Environment.TickCount64);
                StopVoice();
                failed();
            };
            player.MediaEnded += (_, _) => { if (_recording == player) { SpeechServices.VoiceDiagnostic($"recording ended {Path.GetFileName(file)}"); StopVoice(); } };
            player.Open(new Uri(file));
            return true;
        }
        catch { timing?.Release(Environment.TickCount64); StopVoice(); return false; }
    }
}
