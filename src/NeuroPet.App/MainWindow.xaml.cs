using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using MenuItem = System.Windows.Controls.MenuItem;
using ContextMenu = System.Windows.Controls.ContextMenu;
using WinForms = System.Windows.Forms;
using Point = System.Windows.Point;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using System.Windows.Input;
using System.Windows.Media;
using NeuroPet.Core;
using NeuroPet.Core.Deployment;
using NeuroPet.Core.Image;

namespace NeuroPet.App;

// Translucent pet window, ported from original GenericTranslucentWindow +
// Mascot: the window is drawn at anchor - image centre, one action at a time.
public partial class MainWindow : Window
{
    private Mascot _mascot;
    private readonly bool _isPrimary;
    private static readonly List<MainWindow> AdditionalPets = new();
    private bool _didRestorePets;
    private DateTime _last;
    // Queue at most one update below input priority. Resizing a layered HWND
    // during CompositionTarget.Rendering can continually request another layout.
    private readonly System.Windows.Threading.DispatcherTimer _animation = new(
        System.Windows.Threading.DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(16) };
    private LocalPlaylists SongLists => (_isPrimary ? _settings : Primary._settings).Playlists;
    private LinkedList<string> _upNext => SongLists.Upcoming;
    private void SavePlaylists() => (_isPrimary ? _settings : Primary._settings).Save();
    private bool Enqueue(string file)
    {
        if (_songPlayer?.AvailableKey(file) is not { } key) return false;
        _upNext.AddLast(key);
        SavePlaylists();
        return true;
    }
    private void ClearQueue() { SongLists.Clear(); SavePlaylists(); }
    private bool _paused; private MenuItem? _pauseMenu; private WinForms.ToolStripMenuItem? _trayPauseMenu;
    private int _repeatMode; private MenuItem? _repeatMenu; private WinForms.ToolStripMenuItem? _trayRepeatMenu;
    private bool _dragging;
    private Point _dragOffset;
    private WinForms.NotifyIcon? _trayIcon;
    private Icon? _trayArtwork;
    private PetSettings _settings = new();
    private double _scale = 1.0;
    private static readonly DialogueLibrary Dialogue = new(Path.Combine(Pack, "conf", "neuro_lines.txt"),
        Path.Combine(Pack, "conf", "neuro_translations.tsv"), events: true);
    private string EventLine(string key, string fallback) => AddressText(Dialogue.Next(Account + "." + key) ?? fallback);
    private SongPlayer? _songPlayer;
    private StagePlayback? _performance;
    private readonly System.Windows.Threading.DispatcherTimer _songPoll = new(
        System.Windows.Threading.DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(40) };
    internal bool PollingSong => _songPoll.IsEnabled;
    private DateTime _bubbleUntil;
    private DateTime _nextIdleTalk = DateTime.Now.AddSeconds(20);
    private bool _stroking;
    private bool _rubbed;
    private DateTime _pressTime;
    private Point _lastClickScreen;
    private Point _lastDragPoint;
    private Point _dragVelocity;
    private Point _pressAnchor, _pressScreen;
    private DateTime _lastDragTime;

    public MainWindow() : this(null, true) { }
    internal MainWindow(string? character, bool isPrimary, PetSettings? startup = null, bool attachDesktop = true)
    {
        InitializeComponent();
        _isPrimary = isPrimary;
        var workArea = SystemParameters.WorkArea;
        _settings = startup ?? PetSettings.Load();
        if (_isPrimary)
        {
            Addon.Services = _settings.Services;
            _clickThrough = _settings.ClickThrough;
            _gameMode = _settings.GameMode;
            Journal.RecordingEnabled = _settings.DiaryEnabled;
            Journal.BankEnabled = _settings.CookieBankEnabled && _settings.CookiesEnabled;
        }
        ApplySpriteFilter();
        if (_isPrimary && !File.Exists(PetSettings.DefaultPath)) _settings.NewsSeen = NewsWindow.Edition;
        _nextIdleTalk = DateTime.Now.AddSeconds(Math.Clamp(_settings.IdleTalkIntervalSeconds, 10, 3600));
        if (character != null) _settings.Character = character;
        if (AssetPack.IsExcludedCharacter(_settings.Character)) _settings.Character = "Eviling";
        _scale = _settings.Scale;
        var dir = CharacterDir(_settings.Character);
        _mascot = new Mascot(workArea, dir, _settings.Frames)
        {
            Level = _settings.ActivityLevel,
            LifeEnabled = LifeEnabled,
            ExtraBehaviors = IdleOptions,
            Invited = HasInvitation,
            EmitEffect = ShowTransient,
            StartBehavior = StartIdleBehavior
        };
        _mascot.Speed = _settings.Speed;
        DpiChanged += (_, e) =>
        {
            // Child visuals also raise this routed event. Rescale the pet just once.
            if (ReferenceEquals(e.OriginalSource, this)) ApplyDisplayScale(e.OldDpi, e.NewDpi);
        };
        _last = DateTime.Now;
        SourceInitialized += (_, _) =>
        {
            if (_clickThrough) ApplyMouseMode();
            var source = (System.Windows.Interop.HwndSource)PresentationSource.FromVisual(this);
            source.AddHook(MenuMouseMessage);
            if (_isPrimary) { source.AddHook(DictationMessage); UpdateDictationKey(); }
        };
        _animation.Tick += OnRendering;
        _animation.Interval = TimeSpan.FromMilliseconds(RenderInterval(_settings.SmoothRendering, _settings.PerformanceMode,
            _locked && _settings.RestWhenLocked));
        if (attachDesktop) _animation.Start();
        _repeatMode = Math.Clamp(_settings.RepeatMode, 0, 2);
        _mascot.ScanWindows = !_gameMode && !_busy && !_settings.PerformanceMode;
        _mascot.AutoClimb = _settings.Climbing;
        _songPlayer = _isPrimary ? new SongPlayer() : Primary._songPlayer!.NewPlayer();
        _songPlayer.Volume = _settings.Muted ? 0 : _settings.MusicVolume;
        if (_isPrimary) _songPlayer.LoadPlaylist(Path.Combine(Pack, "songs"));
        _songPoll.Tick += (_, _) => PollSong();
        Closed += (_, _) => { _songPoll.Stop(); _songPlayer?.Dispose(); };
        CreateContextMenu();
        if (_isPrimary && attachDesktop) { CreateTrayIcon(); StartClock(); StartupCheck.Attach(this); }
        AllowDrop = true;
        DragOver += (_, e) =>
        {
            e.Effects = CanAcceptFiles(e) ? System.Windows.DragDropEffects.Copy : System.Windows.DragDropEffects.None;
            e.Handled = true;
        };
        Drop += async (_, e) =>
        {
            e.Effects = System.Windows.DragDropEffects.None;
            e.Handled = true;
            if (!CanAcceptFiles(e) || e.Data.GetData(System.Windows.DataFormats.FileDrop, false) is not string[] paths) return;
            e.Effects = System.Windows.DragDropEffects.Copy;
            await HandleDropAsync(paths);
        };
        Bubble.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            CancelClicks();
            HushDialogue();
        };
        MouseLeftButtonDown += OnPress;
        PetImage.QueryCursor += (_, e) =>
        {
            if (!_dragging && !_paused && !_menuPressed && HitHead(e.GetPosition(PetImage)))
            {
                e.Cursor = System.Windows.Input.Cursors.Hand;
                e.Handled = true;
            }
        };
        MouseLeftButtonUp += OnRelease;
        MouseMove += OnMove;
        LostMouseCapture += (_, _) => EndDrag("lost-capture");
        Deactivated += (_, _) => EndDrag("deactivated");
        if (_isPrimary) Loaded += (_, _) =>
        {
            if (_didRestorePets) return;
            RestoreAdditionalPets();
            RestorePlaces();
            WatchSession();
            ApplySharedSettings();
            StartHandsFreeMic();
        };
    }

    private static bool CanAcceptFiles(System.Windows.DragEventArgs args) =>
        Primary._settings.FileDrop && (args.AllowedEffects & System.Windows.DragDropEffects.Copy) != 0 &&
        args.Data.GetDataPresent(System.Windows.DataFormats.FileDrop, false);

    private readonly MenuItem _menuStatus = new() { IsEnabled = false, Focusable = false };
    private record Meter(string Label, int Value, string Color);

    private void RefreshMenuStatus(DateTimeOffset now)
    {
        string feeling = _life.Sulking(now) ? "Sulking" : _life.Mood < 35 ? "Feeling low" :
            _life.Mood > 75 ? "Very happy" : "Content";
        if (_cloneUntil is { } expiry)
            feeling = expiry <= now ? "Leaving when free" : $"Clone · {Math.Ceiling((expiry - now).TotalSeconds)}s";
        _menuStatus.Header = _mascot.CharacterName;
        _menuStatus.DataContext = new
        {
            Feeling = feeling,
            Meters = new[]
            {
                new Meter("Mood", (int)Math.Round(_life.Mood), "#70DAD6"),
                new Meter("Affection", Affinity, "#FF86AC"),
                new Meter("Boredom", Math.Min(100, _life.BoredSeconds * 100 / Primary._settings.LonelySeconds), "#B696FA")
            }
        };
    }

    private void CreateContextMenu()
    {
        ContextMenu = new ContextMenu { FontSize = 13 };
        MenuAim.Attach(ContextMenu);
        _menuStatus.Template = (ControlTemplate)Resources["PetStatus"];
        _menuStatus.Header = _mascot.CharacterName;
        ContextMenu.Items.Add(_menuStatus);
        MenuItem Add(string header, Action? action = null, MenuItem? parent = null)
        {
            var item = new MenuItem { Header = header };
            if (action != null) item.Click += (_, _) => { _pendingSplit = null; action(); };
            (parent?.Items ?? ContextMenu.Items).Add(item);
            return item;
        }

        var chat = Add("Chat and commands", OpenChat);
        chat.FontWeight = FontWeights.SemiBold;
        chat.InputGestureText = "Double-click";
        var conversation = Add("Chat options");
        Add("Manage memories...", () => Primary.OpenMemories(), conversation);
        Add("Say something", Say, conversation);
        Add("Say a custom quote", () => Respond(PickQuote() ?? "Add a quote in Settings → Chat."), conversation);
        conversation.Items.Add(new Separator());
        Add("Optional services...", () =>
        {
            try { new AddonsWindow { Owner = this }.Show(); }
            catch (Exception e) { ShowBubble(e.Message); }
        }, conversation);
        Add("Online chat...", () => new HostedChatWindow(_mascot.CharacterName,
            Primary._settings.Persona(Account).Personality is { Length: > 0 } voice ? voice : _settings.Personality, Respond, ModelCommand)
            { Owner = this }.Show(), conversation);
        Add("Ollama...", () => new LocalChatWindow(_mascot.CharacterName, Respond, Primary._settings.LocalModelName,
            name => SaveModelName(name, false), Primary._settings.Ollama.OnDevice() ? LocalPersona() : _ => RemotePersona(), ModelCommand, Primary._settings.VisionModelName, name =>
            {
                Primary._settings.VisionModelName = _settings.VisionModelName = name;
                Primary._settings.Save();
            }, Primary._settings.Ollama) { Owner = this }.Show(), conversation);
        Add("Unsloth Studio...", () => new UnslothChatWindow(_mascot.CharacterName, Respond, _settings.UnslothModelName,
            name => SaveModelName(name, true), LocalPersona(), ModelCommand) { Owner = this }.Show(), conversation);
        ContextMenu.Items.Add(new Separator());
        var play = Add("Play");
        Add("Pat", DoPat, play);
        Add("Hug", () => Respond(RunCommand("hug")!), play);
        Add("Dance", () => _mascot.Dance(), play);
        Add("Wink", () => _mascot.Wink(), play);
        play.Items.Add(new Separator());
        var together = Add("Play together", parent: play);
        var turtle = Add("Turtle rides", parent: play);
        var tricks = Add("Solo actions", parent: play);
        Add("Transform", () => Respond(StartChange(false)), tricks);
        var split = Add("Temporary clone", () => Respond(ClonePet()), tricks);
        tricks.SubmenuOpened += (_, e) =>
        {
            if (e.OriginalSource != tricks) return;
            split.Header = !Primary._settings.TemporaryClones && Primary._settings.KeepSplits ? "Split into a saved pet" : "Temporary clone";
            string? reason = DefaultSplit == null ? "This character has no split move." : CloneVisit.BlockReason(SplitMode);
            split.IsEnabled = reason == null;
            split.ToolTip = reason;
            ToolTipService.SetShowOnDisabled(split, true);
        };
        Add("Recall clones", () => Respond(RecallClones()), tricks);
        Add("Carry turtle", () => Respond(TurtleAction(false)), turtle);
        Add("Hop down", StopRide, turtle);
        Add("Throw turtle", () => Respond(TurtleAction(true)), turtle);
        Add("Yawn", () => _mascot.Yawn(), tricks);
        Add("Doze", () => { _mascot.Doze(); ShowBubble("Zzz..."); }, tricks);
        var poses = Add("Character moves", parent: play);
        (string Character, FrameMode Frames, bool Effects)? moveList = null;
        poses.SubmenuOpened += (_, args) =>
        {
            if (args.OriginalSource != poses) return;
            var current = (_mascot.CharacterName, _mascot.Frames, Primary._settings.TransientEffects);
            if (moveList == current) return;
            moveList = current;
            poses.Items.Clear();
            void Move(string label, string clip) { if (_mascot.CanPerform(clip)) Add(label, () => _mascot.Perform(clip), poses); }
            string character = _mascot.CharacterName.Replace(" Classic", "", StringComparison.Ordinal);
            switch (character)
            {
                case "Eviling": Move("Laugh", "LMAO"); Move("Taunt", "FrickYouAction"); Move("Split trick", "TheUltimateDivide"); break;
                case "Neuron": Move("Send hearts", "HeartHeartHeartAction"); Move("Wink", "Wink"); if (_mascot.CanPerform("HurlAction")) Add("Toss Evil", () => Respond(BeginPair("HurlAction")), poses); break;
                case "Weuron": Move("Magic trick", "MagicTrickAction"); break;
                case "Tuteling": Add("Shell slide", () =>
                {
                    if (!StartShellSlide((_mascot.LookRight ? 20 : -20) * _scale))
                        ShowBubble(Primary._settings.ShellSlide ? "Try that when I'm free and on the ground." : "Enable shell sliding in Settings first.");
                }, poses); break;
            }
            if (character is "Neuron" or "Eviling" or "Weuron")
            {
                Move("Legs up", "SitWithLegsUp"); Move("Legs down", "SitWithLegsDown");
                Move("Look up", "SitAndLookUp"); Move("Trip", "Tripping");
            }
            var skits = Add("Skits", parent: poses);
            AddSkits(skits);
            if (!skits.HasItems) poses.Items.Remove(skits);
            Move("Wriggle", "Resisting");
            if (poses.Items.Count == 0) poses.Items.Add(new MenuItem { Header = "No additional moves for this sprite pack", IsEnabled = false });
        };
        poses.Items.Add(new MenuItem { Header = "Moves" });
        play.SubmenuOpened += (_, _) => poses.IsEnabled = _mascot.CharacterName.Replace(" Classic", "", StringComparison.Ordinal) is "Neuron" or "Eviling" or "Weuron" or "Tuteling";
        Add("Dance together", () => RunCommand("dance together"), together);
        Add("Lonely dance", () => Respond(RunCommand("lonely dance")!), together);
        Add("Neuro and Evil banter", () => Respond(RunCommand("banter")!), together);
        Add("Squabble and make up", () => Respond(RunCommand("squabble")!), together);
        Add("Make up", () => Respond(RunCommand("make up")!), together);
        var treats = Add("Treats");
        Add("Give a cookie", () => Respond(RunCommand("cookie")!), treats);
        Add("Share a cookie", () => Respond(ShareCookie()), treats);
        Add("Steal Neuro's cookie", () => Respond(RobCookie()), treats);
        Add("Steal a cookie", () => Respond(RunCommand("steal cookie")!), treats);
        Add("Pay debt", () => Respond(Settle(true)), treats);
        Add("Cookie pile", OfferPile, treats);
        Add("Sweep cookie piles", SweepPiles, treats);
        Add("Toss a cookie", OfferCookie, treats);
        Add("Eat", () => Respond(GiveCookie()), treats);
        var games = Add("Games", parent: play);
        Add("Hide and seek", () => StartHiding(false), games);
        Add("Everyone hide", () => StartHiding(true), games);
        Add("Come out", EndAllHiding, games);
        var celebrations = Add("Celebrations", parent: play);
        Add("Rehearse the countdown", () => StartCelebration(false), celebrations);
        Add("Fireworks", () => StartCelebration(false, DateTime.Now), celebrations);
        Add("Birthday cake", () => StartCelebration(true), celebrations);
        Add("Stop celebration", EndCelebration, celebrations);
        var snacks = Add("Snacks", parent: treats);
        Add("Banana rum", () => OfferTreat(true), snacks);
        Add("Stick of RAM", () => OfferTreat(false), snacks);
        Add("Sober up", SoberUp, snacks);
        Add("Clear snacks", ClearTreats, snacks);
        var rps = Add("Rock, paper, scissors", parent: play);
        Add("Start a match...", () => AskSign(), rps);
        Add("Rock", () => DoRps(0), rps);
        Add("Paper", () => DoRps(2), rps);
        Add("Scissors", () => DoRps(1), rps);
        var bet = Add("Play for a cookie", parent: rps);
        Add("Rock", () => DoRps(0, true), bet);
        Add("Paper", () => DoRps(2, true), bet);
        Add("Scissors", () => DoRps(1, true), bet);
        Add("Pets play each other", () => Respond(RunCommand("play each other")!), rps);
        Add("Pets play for cookies", () => Respond(RunCommand("play for cookies")!), rps);

        var music = Add("Sing");
        Add("Songs and queue...", OpenLibrary, music);
        Add("Karaoke requests...", () => OpenKaraoke(""), music);
        Add("Most played song", () => Respond(PlayFavourite()), music);
        Add("Random song", DoSing, music);
        var songs = Add("Choose song", parent: music);
        var playlist = Add("Queue and playlists", parent: music);
        var queue = Add("Queue song", parent: playlist);
        var upcoming = Add("Upcoming songs", parent: playlist);
        Add("Play queue", () => { if (!PlayQueuedSong()) ShowBubble("Queue a song first."); }, playlist);
        Add("Save queue as playlist...", () => PlaylistFile(true), playlist);
        Add("Load playlist into queue...", () => PlaylistFile(false), playlist);
        IReadOnlyList<string>? displayed = null;
        var shownQueue = new List<(LinkedListNode<string> Node, string Key)>();
        int queueCount = -1;
        bool QueueChanged()
        {
            if (queueCount != _upNext.Count) return true;
            // Click handlers refer to individual nodes. Removing and re-adding
            // the same title still needs a new command for the new node.
            var next = _upNext.First;
            foreach (var (shown, key) in shownQueue)
            {
                if (shown != next || shown.Value != key) return true;
                next = shown.Next;
            }
            return false;
        }
        void FillMusicMenu()
        {
            if (_songPlayer == null) return;
            if (displayed != _songPlayer.Playlist)
            {
                displayed = _songPlayer.Playlist;
                songs.Items.Clear();
                queue.Items.Clear();
                PopulateSongItems(songs, displayed, path => PlaySongAt(_songPlayer.PositionOf(path)));
                PopulateSongItems(queue, displayed, path => ShowBubble(Enqueue(path)
                    ? $"Queued: {Path.GetFileNameWithoutExtension(path)}" : "That song is no longer available."));
            }
            if (QueueChanged())
            {
                queueCount = _upNext.Count;
                RefreshUpcoming(upcoming, shownQueue);
            }
        }
        music.SubmenuOpened += async (_, e) =>
        {
            if (e.OriginalSource != music || _songPlayer == null) return;
            FillMusicMenu();
            await _songPlayer.RefreshPlaylistAsync(Path.Combine(Pack, "songs"));
            if (music.IsSubmenuOpen && !songs.IsSubmenuOpen && !queue.IsSubmenuOpen && !upcoming.IsSubmenuOpen &&
                displayed != _songPlayer.Playlist) FillMusicMenu();
        };
        music.Items.Add(new Separator());
        Add("Previous song", PlayPreviousSong, music);
        Add("Next song", PlayNextSong, music);
        var playback = Add("Playback options", parent: music);
        Add("Encore", () => Respond(RequestEncore(false)), playback);
        Add("Sing it again", () => Respond(RequestEncore(true)), playback);
        _shuffleMenu = Add(ShuffleLabel, () => ToggleShuffle(), playback);
        _repeatMenu = Add(RepeatLabel, CycleRepeat, playback);
        var effects = Add("Concert effects", ToggleConcertEffects, music);
        effects.ToolTip = "Stage lights, glow sticks and fireworks for all pets. Captions stay independent.";
        var lights = Add("Stage lights", () =>
        {
            _settings.StageLights = !_settings.StageLights;
            _stageFailed = false;
            if (_isPrimary) _settings.Save();
        }, playback);
        var captions = Add("Show local LRC captions", () =>
        {
            _settings.Captions = !_settings.Captions;
            if (_isPrimary) _settings.Save();
        }, playback);
        music.SubmenuOpened += (_, _) =>
        {
            effects.IsChecked = Primary._settings.ConcertEffects;
            lights.IsEnabled = effects.IsChecked;
            lights.IsChecked = _settings.StageLights;
            captions.IsChecked = _settings.Captions;
        };
        Add("Stop song", StopSong, music);

        var movement = Add("Movement");
        var pets = Add("Pets");
        var characters = Add("Character", parent: pets);
        var addPet = Add("Add pet", parent: pets);
        AddDesktopMenus(movement, Add("Accessories", parent: pets));
        Add("Summon everyone", () => Summon(), pets);
        Add("Manage pets...", OpenRoster, pets);
        if (!_isPrimary) Add("Remove this pet", RemovePet, pets);
        var tools = Add("Tools");
        var photo = Add("Photos", parent: tools);
        Add("Photo studio...", OpenStudio, photo);
        Add("Save replay GIF", () => Primary.ExportReplay(), photo);
        Add("Save group photo", () => ShowBubble(TakePhoto()), photo);
        Add("Open photos folder", OpenPhotos, photo);
        Add("Diary and cookie ranking", OpenJournal, tools);
        var timers = Add("Focus and quiet time", parent: tools);
        Add("Stop speaking", HushDialogue, timers);
        Add("Status and timers", () => ShowBubble(RunCommand("status")!), timers);
        Add("Manage reminders...", () => Primary.OpenReminderList(), timers);
        var quickTimer = Add("Quick timer", parent: timers);
        foreach (int minutes in new[] { 5, 10, 15, 30, 60 })
            Add($"{minutes} minutes", () => Respond(RunCommand($"set a timer for {minutes} minutes")!), quickTimer);
        Add("List reminders", () => { OpenChat(); _chat?.ListReminders(); }, timers);
        var quiet = Add("", () => Respond(RunCommand(Memory.QuietUntil > DateTimeOffset.Now ? "unmute" : "quiet")!), timers);
        var focus = Add("", () => Respond(RunCommand(Memory.BreakUntil > DateTimeOffset.Now ? "cancel break" : Memory.FocusUntil > DateTimeOffset.Now ? "cancel focus" : "focus")!), timers);
        ContextMenu.Items.Add(new Separator());
        foreach (string name in AvailableCharacters())
        {
            var item = Add(name, () => SwitchCharacter(name), characters);
            characters.SubmenuOpened += (_, _) => item.IsChecked = name == _mascot.CharacterName;
            Add(name, () => SpawnPet(name), addPet);
        }
        var controls = Add("Controls");
        var game = Add("Game mode", ToggleGameMode, controls);
        var activity = Add("Activity level", parent: controls);
        foreach (var level in Enum.GetValues<ActivityLevel>())
        {
            var option = Add(level.ToString(), () =>
            {
                Primary.ApplyActivityLevel(level);
                Primary._settings.Save();
            }, activity);
            activity.SubmenuOpened += (_, _) => option.IsChecked = Primary._settings.ActivityLevel == level;
        }
        var mute = Add("Mute", () => ShowBubble(ToggleShared(true)), controls);
        var performance = Add("Performance mode", () => ShowBubble(ToggleShared(false)), controls);
        Add("What's new...", () => Primary.ShowNews(Primary), tools);
        Add("Updates and assets...", () => Primary.OpenDistribution(), tools);
        Add("Weather status", () => ShowBubble(Primary._weatherNote), tools);
        controls.SubmenuOpened += (_, _) =>
        {
            mute.IsChecked = Primary._settings.Muted;
            performance.IsChecked = Primary._settings.PerformanceMode;
        };
        ContextMenu.Opened += (_, _) =>
        {
            Primary.MarkReplay();
            RefreshMenuStatus(DateTimeOffset.Now);
            quiet.Header = Memory.QuietUntil > DateTimeOffset.Now ? "End quiet time" :
                $"Quiet for {Math.Clamp(Primary._settings.QuietDefaultMinutes, 1, 600)} min";
            focus.Header = Memory.BreakUntil > DateTimeOffset.Now ? "End break" : Memory.FocusUntil > DateTimeOffset.Now ? "Cancel focus" : "Focus for 25 minutes";
            game.Header = _gameMode ? "End game mode" : "Game mode";
        };
        _pauseMenu = Add(_paused ? "Resume animation" : "Pause animation", TogglePause);
        Add("Settings...", OpenSettings);
        if (OriginalAvailable) Add("Switch to original NeuroPet...", () => Primary.OpenOriginal(), tools);
        ContextMenu.Items.Add(new Separator());
        if (_isPrimary) Add("Hide pet", Hide);
        Add("Exit", ExitPets);
    }

    private static bool OriginalAvailable => File.Exists(Path.Combine(Pack, "jre", "bin", "javaw.exe"))
        && File.Exists(Path.Combine(Pack, "Neurolings.jar"));

    private static void ExitPets()
    {
        Primary.SaveMemory();
        Primary.SavePositions();
        System.Windows.Application.Current.Shutdown();
    }

    private MainWindow SpawnPet(string character, bool persist = true, Action<MainWindow>? prepare = null)
    {
        var pet = new MainWindow(character, false);
        var area = _mascot.WorkArea;
        pet._mascot.WorkArea = area;
        var x = _mascot.Anchor.X + 150 <= area.Right ? _mascot.Anchor.X + 150 : _mascot.Anchor.X - 150;
        pet._mascot.Anchor = new Point(Math.Clamp(x, area.Left, area.Right), _mascot.Anchor.Y);
        prepare?.Invoke(pet);
        pet.Show();
        AdditionalPets.Add(pet);
        if (persist) SaveAdditionalPets();
        return pet;
    }

    private static void SaveAdditionalPets() { if (System.Windows.Application.Current.MainWindow is MainWindow primary) { primary._settings.AdditionalCharacters = AdditionalPets.Where(p => p._cloneUntil == null).Select(p => p._settings.Character).ToList(); primary.SavePositions(); } }
    private void RemovePet()
    {
        if (_isPrimary || !AdditionalPets.Contains(this)) return;
        CancelRps();
        _sceneHost?.EndPair(false);
        EndPair(false);
        _mount?.ReleaseRider();
        ReleaseRider();
        AdditionalPets.Remove(this);
        SaveAdditionalPets();
        Close();
    }
    private void RestoreAdditionalPets() { if (_didRestorePets) return; _didRestorePets = true; var available = AvailableCharacters().ToHashSet(StringComparer.OrdinalIgnoreCase); var parent = this; foreach (var name in _settings.AdditionalCharacters ?? new List<string>()) if (name != null && available.Contains(name)) parent = parent.SpawnPet(name, false); }

    private void PlaylistFile(bool save)
    {
        if (_songPlayer == null) return;
        if (save && _upNext.Count == 0) { ShowBubble("Queue a song first."); return; }
        Microsoft.Win32.FileDialog dialog = save ? new Microsoft.Win32.SaveFileDialog() : new Microsoft.Win32.OpenFileDialog();
        dialog.Filter = "UTF-8 playlist (*.m3u8)|*.m3u8";
        dialog.DefaultExt = ".m3u8";
        dialog.InitialDirectory = Path.Combine(Pack, "songs");
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            if (save)
            {
                _songPlayer.SaveQueue(dialog.FileName, _upNext.Select(_songPlayer.IndexedPath).OfType<string>());
                ShowBubble("Playlist saved.");
            }
            else
            {
                var songs = _songPlayer.ReadQueue(dialog.FileName).ToList();
                foreach (var song in songs) _upNext.AddLast(_songPlayer.Key(song));
                SavePlaylists();
                ShowBubble($"Added {songs.Count} songs from your library.");
            }
        }
        catch (Exception ex) { ShowBubble(ex.Message); }
    }

    internal static void PopulateSongItems(MenuItem parent, IReadOnlyList<string> paths, Action<string> choose)
    {
        // Bound the work per popup. Build long libraries a page at a time.
        const int page = 50;
        if (paths.Count > page)
        {
            for (int i = 0; i < paths.Count; i += page)
            {
                int first = i, count = Math.Min(paths.Count - i, page);
                var range = new MenuItem { Header = $"{first + 1}–{first + count}  ·  {Path.GetFileNameWithoutExtension(paths[first])}" };
                range.Items.Add(new MenuItem { Header = "Loading…", IsEnabled = false });
                range.SubmenuOpened += (_, args) =>
                {
                    if (args.OriginalSource != range || range.Tag != null) return;
                    range.Tag = true;
                    range.Items.Clear();
                    PopulateSongItems(range, paths.Skip(first).Take(count).ToArray(), choose);
                };
                parent.Items.Add(range);
            }
            return;
        }
        foreach (string path in paths)
        {
            var item = new MenuItem { Header = Path.GetFileNameWithoutExtension(path) };
            item.Click += (_, _) => choose(path);
            parent.Items.Add(item);
        }
    }

    private void RefreshUpcoming(MenuItem upcoming, List<(LinkedListNode<string> Node, string Key)> shownQueue)
    {
        shownQueue.Clear();
        upcoming.Items.Clear();
        var clear = new MenuItem { Header = "Clear queue", IsEnabled = _upNext.Count > 0 };
        clear.Click += (_, _) => ClearQueue();
        upcoming.Items.Add(clear);
        if (_upNext.Count > 50)
        {
            var manage = new MenuItem { Header = $"Manage all {_upNext.Count} songs…" };
            manage.Click += (_, _) => OpenLibrary();
            upcoming.Items.Add(manage);
        }
        int shown = 0;
        for (var node = _upNext.First; node != null && shown++ < 50; node = node.Next)
        {
            var entry = node;
            shownQueue.Add((entry, entry.Value));
            var remove = new MenuItem { Header = $"Remove: {Path.GetFileNameWithoutExtension(entry.Value)}" };
            remove.Click += (_, _) => { if (entry.List == _upNext) { _upNext.Remove(entry); SavePlaylists(); } };
            upcoming.Items.Add(remove);
        }
    }

    private bool PlayQueuedSong()
    {
        if (_songPlayer == null || _upNext.Count == 0 && !SongLists.InRound) return false;
        int index = SongLists.Next(_songPlayer, _settings.Shuffle, _repeatMode == 2, Random.Shared);
        SavePlaylists();
        if (index < 0) return false;
        PlaySongAt(index, queued: true);
        return true;
    }

    private void Say() => SayCategory("idle");
    private void SayCategory(string mood, bool inviteInterjection = false)
    {
        if (!DialogueAllowed || !_settings.DialogueBubbles && !_settings.VoiceEnabled) return;
        string speaker = PetResources.Speaker(_mascot.CharacterName);
        var line = Dialogue.Next($"{speaker}.{mood}")
            ?? (mood.StartsWith("drop.") ? Dialogue.Next($"{speaker}.drop.other") : null)
            ?? Dialogue.Next($"{speaker}.idle") ?? "...";
        line = AddressText(line);
        _speechGeneration++;
        if (_settings.DialogueBubbles) ShowBubble(line, dialogue: true);
        SpeakDialogue(line);
        if (inviteInterjection)
            TryQueueInterjection(line, false, DateTimeOffset.Now, Random.Shared.NextDouble(), Random.Shared.NextDouble(), mood == "poke.angry");
    }
    private object? _voice;
    internal bool LifeEnabled => (System.Windows.Application.Current?.MainWindow as MainWindow)?._settings.LifeEnabled ?? _settings.LifeEnabled;
    private bool SpeechEnabled => (System.Windows.Application.Current?.MainWindow as MainWindow)?._settings.SpeechEnabled ?? _settings.SpeechEnabled;
    // A prepared, playing, or temporarily interrupted performance owns the sound stage.
    private static bool ConcertInProgress =>
        (System.Windows.Application.Current?.MainWindow is MainWindow primary && primary._performance != null) ||
        AdditionalPets.Any(p => p._performance != null);
    internal bool DialogueAllowed => SpeechEnabled && !ConcertInProgress;
    private bool VoiceAllowed => DialogueAllowed && _settings.VoiceEnabled && _settings.VoiceVolume > 0 && !Primary._settings.Muted && !Resting && !_gameMode && !_busy && !Memory.Silent(DateTimeOffset.Now);
    private void SpeakWindows(string text)
    {
        if (!VoiceAllowed || string.IsNullOrWhiteSpace(text)) return;
        try
        {
            var type = Type.GetTypeFromProgID("SAPI.SpVoice");
            if (type == null) { SpeechServices.VoiceDiagnostic("SpeakWindows: SAPI.SpVoice not registered"); return; }
            _voice ??= Activator.CreateInstance(type);
            if (_voice != null) { ((dynamic)_voice).Volume = Math.Clamp(_settings.VoiceVolume, 0, 100); ((dynamic)_voice).Speak(text, 19); }
            else SpeechServices.VoiceDiagnostic("SpeakWindows: voice instance is null");
        }
        catch (Exception ex) { SpeechServices.VoiceDiagnostic("SpeakWindows failed", ex); }
    }
    private void StopVoice()
    {
        CancelSpeech();
        var player = _recording;
        _recording = null;
        player?.Close();
        if (_voice == null) return; try { ((dynamic)_voice).Speak("", 3); System.Runtime.InteropServices.Marshal.FinalReleaseComObject(_voice); } catch { } finally { _voice = null; } }

    private void DoPat() { PetHead(); SayCategory("petted"); }

    private void SwitchCharacter(string name)
    {
        EndHiding();
        _tipsyUntil = 0;
        _chat?.Close();
        StopSong();
        _life = new PetLife();
        _settings.Character = name;
        if (_isPrimary) _settings.Save();
        else SaveAdditionalPets();
        _mascot.LoadCharacter(CharacterDir(name));
        RefreshMenuStatus(DateTimeOffset.Now);
        ShowBubble($"Now I'm {name}!");
    }

    private void OpenSettings()
    {
        var chars = AvailableCharacters().ToList();
        if (chars.Count == 0) chars.Add(_settings.Character);
        if (!_isPrimary) _settings.ConcertEffects = Primary._settings.ConcertEffects;
        var win = new SettingsWindow(_settings, chars, ApplySettings, _isPrimary, _songPlayer?.Playlist);
        win.ShowDialog();
    }

    private void ApplyActivityLevel(ActivityLevel level)
    {
        foreach (var pet in Pets)
        {
            pet._settings.ActivityLevel = level;
            pet._mascot.Level = level;
        }
    }

    private void ApplySpriteFilter()
    {
        var filter = _settings.SmoothScaling ? BitmapScalingMode.HighQuality : BitmapScalingMode.NearestNeighbor;
        foreach (var layer in Sprite.Children.OfType<System.Windows.Controls.Image>())
            RenderOptions.SetBitmapScalingMode(layer, filter);
    }

    private void ApplySettings(PetSettings s)
    {
        _stage?.RefreshWords();
        RefreshConcertEffects();
        UpdateDictationKey();
        if (_isPrimary) _handsFree?.Refresh();
        if (_isPrimary)
        {
            RefreshMemories();
            foreach (var pet in AdditionalPets) pet._clone?.UpdateLifetime(s.CloneSeconds);
            CancelSongLookup();
            foreach (var pet in Pets) pet._karaoke?.SyncConsent();
        }
        if (_isPrimary && (_sampling || _previousLedges != null)) ResetLedges();
        ApplySpriteFilter();
        if (_isPrimary) foreach (var pet in Pets) pet._chat?.RefreshMicrophoneAccess();
        _nextHolidayCheck = default;
        _topics.Reset();
        _recentTopic.Clear();
        if (_isPrimary) _desktop.ListenForMusic(false);
        _scale = s.Scale;
        _mascot.Speed = s.Speed;
        _mascot.AutoClimb = s.Climbing;
        if (_songPlayer != null) _songPlayer.Volume = Primary._settings.Muted || Resting ? 0 : s.MusicVolume;
        if (_isPrimary)
        {
            ModelAvailabilityChanged(false);
            if (Addon.Services != s.Services) NeoService.Stop();
            Addon.Services = s.Services;
            if (!s.Throwing) RestorePlayedWindows();
            ApplyActivityLevel(s.ActivityLevel);
            ApplySharedSettings();
        }
        if (!s.EncoreCard && _offeredPath == null) _songCard?.Close();
        if (_isPrimary && (!s.SongCounts || !s.SongOffers))
            foreach (var pet in Pets)
            {
                if (!s.SongCounts) pet._chosenSong = false;
                if (pet._offeredPath != null) pet.CancelSongPrompt();
            }
        if (!s.SongRide && _mascot.IsSinging && _rider != null) ReleaseRider();
        _nextIdleTalk = DateTime.Now.AddSeconds(Math.Clamp(s.IdleTalkIntervalSeconds, 10, 3600));
        if (!s.DialogueBubbles) Bubble.Visibility = Visibility.Collapsed;
        StopVoice(); // Apply voice-volume and backend changes before another utterance.
        if (_mascot.CharacterName != s.Character || _mascot.Frames != s.Frames)
        {
            CancelRps();
            StopSong();
            _chat?.Close();
            _mascot.Frames = s.Frames;
            _mascot.LoadCharacter(CharacterDir(s.Character));
            RefreshMenuStatus(DateTimeOffset.Now);
        }
        BubbleText.Configure(Bubble, s, Account);
        if (!_isPrimary) SaveAdditionalPets();
    }

    private void DoSing() => SelectTrack("", false);

    private MainWindow? _rider, _mount;
    private FrameSet? _rideFrames;
    private StageWindow? _stage;
    private bool _stageFailed;

    private static void ToggleConcertEffects()
    {
        var settings = Primary._settings;
        settings.ConcertEffects = !settings.ConcertEffects;
        settings.Save();
        RefreshConcertEffects();
    }

    private static void RefreshConcertEffects()
    {
        foreach (var pet in Pets)
        {
            pet._stageFailed = false;
            if (pet._stage != null || pet._mascot.IsSinging) pet.UpdateStage();
        }
    }

    private void UpdateStage()
    {
        var player = (_duetLeader ?? this)._songPlayer;
        StageWords words = _settings.Captions && _duetLeader == null && player?.Playing == true
            ? new(player, _settings, Account, _duetPartner?.Account, _rider != null, player.CaptionLine(false), player.CaptionLine(true))
            : default;
        bool effects = Primary._settings.ConcertEffects && !Primary._settings.PerformanceMode;
        bool lights = effects && _settings.StageLights;
        bool evil = PetResources.Speaker(_mascot.CharacterName) == "Eviling";
        bool pyro = effects && evil && Primary._settings.EvilPyrotechnics && player?.Playing == true;
        if (!_mascot.IsSinging || _mascot.TakingStage || _stageFailed || !IsVisible || player?.CurrentTitle == null ||
            _originalRunning || _gameMode || (!lights && !pyro && words.Front == null && words.Back == null))
        {
            _stage?.Hide();
            return;
        }
        try
        {
            _stage ??= new StageWindow(this, Pack, evil);
            var feet = PetImage.TranslatePoint(new Point(PetImage.ActualWidth / 2, PetImage.ActualHeight), this);
            bool duet = _duetLeader != null || _duetPartner != null;
            bool singing = !duet && _rider == null || player.Sounds(_mascot.CharacterName, duet);
            _stage.Present(_mascot.WorkArea, new Point(Left + feet.X, Top + feet.Y), _scale, player.Beat, lights, words,
                _settings.ShowLamps, _settings.MovingLights, player.Loud, singing,
                StagePyrotechnics.At(player.CaptionPosition - .12, player.Beat, pyro, player.Loud, singing, player.NearEnd));
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _stageFailed = true;
            _stage?.Close();
            _stage = null;
            ShowBubble("Stage unavailable. Playback continues.");
        }
    }

    private HeadRide? _headRide;
    private bool _rideLine, _turtleLine;
    private long _rideStart;
    private Point _rideFrom;
    private HeadRide? _songRide;
    private string? _songRidePose;
    private bool _songRideSeated;
    private FrameSet? _crouchFrames, _airFrames;

    private void MountTurtle(MainWindow turtle, FrameSet poses)
    {
        _rider = turtle;
        _rideFrames = poses;
        turtle._mount = this;
        turtle._crouchFrames ??= FrameSet.Load(CharacterDir("Tuteling"), "ride_j");
        turtle._airFrames ??= FrameSet.Load(CharacterDir("Tuteling"), "ride_f");
        turtle.Bubble.Visibility = Visibility.Collapsed;
        turtle._rideStart = Environment.TickCount64;
        turtle._rideFrom = turtle._mascot.Anchor;
        if (_mascot.IsCarrying)
        {
            _headRide = new HeadRide(turtle._rideFrom, RideSeat(), Random.Shared.NextDouble());
            _rideLine = true;
            _turtleLine = Random.Shared.Next(2) == 0;
            _mascot.CarryPose = "carry_i00";
        }
        if (turtle._mascot.WorkArea != _mascot.WorkArea)
        {
            turtle._mascot.WorkArea = _mascot.WorkArea;
            turtle._rideFrom = _mascot.Anchor;
        }
        _songRideSeated = false;
        turtle._mascot.LookRight = _mascot.Anchor.X > turtle._rideFrom.X;
    }

    private Point RideSeat() => HeadRide.Seat(_mascot.CharacterName, _mascot.Anchor, _mascot.LookRight, _scale);

    private void AdvanceHeadRide(HeadRide ride, MainWindow turtle)
    {
        long elapsed = Environment.TickCount64 - turtle._rideStart;
        if (!_mascot.IsCarrying || !_mascot.IsOnGround(_mascot.Anchor) || !turtle.IsVisible ||
            turtle._dragging || _paused || turtle._paused || _gameMode || _locked ||
            elapsed >= ride.LeaveMs || Memory.FocusUntil > DateTimeOffset.Now)
        {
            ReleaseRider();
            return;
        }
        var pose = ride.Sample(elapsed, RideSeat(), _mascot.LookRight, _mascot.Frames);
        _mascot.CarryPose = pose.Carrier;
        turtle._mascot.Anchor = pose.Position;
        turtle._mascot.LookRight = pose.Right;
        if (pose.Attached)
        {
            turtle.Sprite.Visibility = Visibility.Hidden;
            long seated = elapsed - ride.SeatedMs;
            if (_rideLine && seated >= 300)
            {
                _rideLine = false;
                if (!_busy && !Memory.Silent(DateTimeOffset.Now)) SayCategory("head.up");
            }
            if (_turtleLine && seated >= 1200 && !VoiceInProgress())
            {
                _turtleLine = false;
                if (!_busy && !Memory.Silent(DateTimeOffset.Now)) turtle.SayCategory("head.up");
            }
        }
        else if (pose.Rider != null &&
            (turtle._crouchFrames?.Named(pose.Rider) ?? turtle._airFrames?.Named(pose.Rider)) is { } picture)
            turtle.RenderSprite(picture);
    }

    private void AdvanceStageRide(MainWindow turtle)
    {
        if (!turtle.IsVisible || turtle._dragging || turtle._paused || !_settings.SongRide)
        {
            ReleaseRider();
            return;
        }
        if (_mascot.TakingStage) return;
        long now = Environment.TickCount64;
        if (_songRide == null)
        {
            _songRide = new HeadRide(turtle._rideFrom, RideSeat(), 0);
            turtle._rideStart = now;
        }
        long elapsed = now - turtle._rideStart;
        var pose = _songRide.ForStage(elapsed, RideSeat(), _mascot.LookRight, _mascot.Frames);
        _songRideSeated = elapsed >= _songRide.SeatedMs - 320;
        _songRidePose = _songRideSeated ? null : pose.Carrier;
        turtle._mascot.Anchor = pose.Position;
        turtle._mascot.LookRight = pose.Right;
        if (pose.Attached) turtle.Sprite.Visibility = Visibility.Hidden;
        else if (pose.Rider != null &&
            (turtle._crouchFrames?.Named(pose.Rider) ?? turtle._airFrames?.Named(pose.Rider)) is { } picture)
            turtle.RenderSprite(picture);
    }

    private void ReleaseRider()
    {
        if (_rider == null) return;
        bool hop = (_headRide != null || _songRide != null) && _rider.Sprite.Visibility == Visibility.Hidden &&
            !_dragging && !_rider._dragging && _mascot.IsOnGround(_mascot.Anchor);
        if (_headRide != null) _nextRide = DateTimeOffset.Now.AddMinutes(3);
        _headRide = _songRide = null;
        _songRidePose = null;
        _songRideSeated = false;
        _mascot.LowerArms();
        _rider._mascot.WorkArea = _mascot.WorkArea;
        if (_rider.Sprite.Visibility == Visibility.Hidden) _rider._mascot.Anchor = RideSeat();
        if (hop) _rider._mascot.HopDown(_mascot.Anchor.Y, _scale, _rider._airFrames, _rider._crouchFrames);
        else _rider._mascot.ReleaseDrag(_mascot.LookRight ? 175 : -175, -140);
        _rider._mount = null;
        _rider.Sprite.Visibility = Visibility.Visible;
        _rider = null;
        _rideFrames = null;
        Rider.Source = null;
    }

    private MainWindow? _listeningTo;
    private MainWindow? _duetLeader;
    private MainWindow? _duetPartner;

    private readonly OccasionalSongs _solo = new();
    private bool _oneSong;
    private void MaybeSing()
    {
        bool available = _settings.SingAlone && !Resting && !_paused && !_gameMode && !_settings.Muted &&
            !_busy && _celebration == null && !Memory.Silent(DateTimeOffset.Now) && IsVisible;
        if (!_solo.Due(Environment.TickCount64, _settings.SingAlone ? _settings.SingAloneMinutes : 0,
            Pets.Any(p => p._mascot.IsSinging), available, Random.Shared)) return;
        if (!_desktop.CanSingNow() || Pets.Any(p => p._upNext.Count > 0 || p.IsHiding || p._mascot.IsRps)) return;
        var candidates = Pets.Where(p => !p._paused && !p._dragging && p._cloneUntil == null &&
            p.IsVisible && p._mascot.IsFree && p._mascot.CanSing && !p._mascot.IsAsleep &&
            p.Account != "Tuteling" && p._songPlayer != null).ToArray();
        if (candidates.Length == 0) return;
        var singer = candidates[Random.Shared.Next(candidates.Length)];
        var player = singer._songPlayer!;
        HashSet<string>? allowed = null;
        if (SongLists.Source.Length > 0)
        {
            if (SongLists.Find(SongLists.Source) is not { } list) return;
            allowed = list.Tracks.Select(player.IndexedPath).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        int pick = _solo.Pick(player.Playlist, allowed == null && _settings.SingFavourites ? Journal.Favourites() : null, Random.Shared, allowed);
        if (pick >= 0) singer.PlaySongAt(pick, true);
    }

    private void PlaySongAt(int idx, bool once = false, bool chosen = true, bool queued = false)
    {
        if (_songPlayer == null || idx < 0 || idx >= _songPlayer.Playlist.Count) { ShowBubble("No songs found"); return; }
        if (!queued) SongLists.EndRound();
        StopSong();
        EndHiding();
        foreach (var previous in Pets.Where(p => p != this && p._performance != null).ToArray())
            previous.EndPerformance(true);
        foreach (var pet in Pets.Where(p => p != this && (p._songCard != null || p._offeredPath != null))) pet.CancelSongPrompt();
        _oneSong = once;
        if (!_songPlayer.PrepareAt(idx)) { ShowBubble("Unable to find the local song."); return; }
        _performance = new StagePlayback(Environment.TickCount64);
        SilenceDialogueForConcert();
        _songPoll.Start();
        var area = _mascot.WorkArea;
        _mascot.TakeStage(_settings.SongPlace, _scale);
        var title = _songPlayer.CurrentTitle ?? "";
        _chosenSong = chosen && !once && Primary._settings.SongCounts;
        string artist = title.Split(" - ", 2)[0];
        if (_settings.SongRide && _mascot.CharacterName is ("Eviling" or "Neuron" or "Weuron") &&
            (artist.Contains("vedal", StringComparison.OrdinalIgnoreCase) || artist.Contains("tutel", StringComparison.OrdinalIgnoreCase) ||
                artist.Contains("turtle", StringComparison.OrdinalIgnoreCase)))
        {
            var turtle = Pets.FirstOrDefault(p => p._mascot.CharacterName == "Tuteling" && p.ReadyForPerformance &&
                CanTravel(p._mascot.WorkArea, area, MultiscreenEnabled));
            string prefix = _mascot.CharacterName switch { "Eviling" => "ride_e", "Weuron" => "ride_w", _ => "ride_n" };
            if (turtle != null && FrameSet.Load(CharacterDir("Tuteling"), prefix) is { } frames)
            {
                MountTurtle(turtle, frames);
            }
        }
        if (SongRequests.By(artist, "Neuron") && SongRequests.By(artist, "Eviling"))
        {
            string? partner = PetResources.SocialRole(_mascot.CharacterName) switch { "Neuron" => "Eviling", "Eviling" => "Neuron", _ => null };
            _duetPartner = partner == null ? null : Pets.FirstOrDefault(p => PetResources.SocialRole(p._mascot.CharacterName) == partner &&
                p.ReadyForPerformance && p._mascot.CanSing && p._songPlayer?.CurrentTitle == null && p._duetLeader == null &&
                CanTravel(p._mascot.WorkArea, area, MultiscreenEnabled));
            if (_duetPartner != null)
            {
                _duetPartner._duetLeader = this;
                if (_settings.SongPlace != 2) _duetPartner._mascot.WorkArea = area;
                _duetPartner._mascot.TakeStage(_settings.SongPlace, _duetPartner._scale, _mascot.StagePosition);
            }
        }
    }

    private static void SilenceDialogueForConcert()
    {
        _conversation = null;
        _interjection = null;
        _idleRequest?.Cancel();
        foreach (var pet in Pets)
        {
            pet._speechGeneration++;
            pet.StopVoice();
            if (pet._captionTiming?.Dialogue == true) pet.Bubble.Visibility = Visibility.Collapsed;
        }
    }

    private void PlayNextSong() => PlayNextSong(true);
    private void PlayNextSong(bool chosen)
    {
        if (PlayQueuedSong()) return;
        if (_songPlayer == null || _songPlayer.Playlist.Count == 0) { ShowBubble("No songs found"); return; }
        int count = _songPlayer.Playlist.Count;
        int step = _settings.Shuffle && count > 1 ? Random.Shared.Next(1, count) : 1;
        PlaySongAt((_songPlayer.CurrentIndex + step) % count, chosen: chosen);
    }
    private void PlayPreviousSong() { if (_songPlayer != null && _songPlayer.Playlist.Count > 0) PlaySongAt(_songPlayer.CurrentIndex < 0 ? _songPlayer.Playlist.Count - 1 : (_songPlayer.CurrentIndex - 1 + _songPlayer.Playlist.Count) % _songPlayer.Playlist.Count); else PlaySongAt(-1); }

    private CaptionTiming? _captionTiming;
    private static long _captionSequence;
    private long _captionOrder;
    private Rect _captionBounds = Rect.Empty;
    private void ShowBubble(string text, bool dialogue = false)
    {
        if (dialogue && !DialogueAllowed) return;
        _captionOrder = ++_captionSequence;
        _captionBounds = Rect.Empty;
        int lifetime = Math.Clamp(_settings.BubbleSeconds, 1, 60);
        BubbleText.Text = text;
        BubbleText.Configure(Bubble, _settings, Account);
        Bubble.Visibility = Visibility.Visible;
        Bubble.Measure(new System.Windows.Size(BubbleText.MaxWidth + 34, double.PositiveInfinity));
        _captionTiming = new CaptionTiming(Environment.TickCount64, BubbleText.ElementCount, lifetime, _settings.Typewriter, dialogue);
        BubbleText.Reveal(_captionTiming.Typing ? 0 : 1);
        _bubbleUntil = DateTime.Now.AddSeconds(_captionTiming.Lifetime);
    }

    private void SyncSpeech(CaptionTiming? timing, double seconds)
    {
        if (timing == null || timing != _captionTiming || Bubble.Visibility != Visibility.Visible) return;
        var now = DateTime.Now;
        if (now >= _bubbleUntil) return;
        var until = now.AddSeconds(timing.SyncVoice(Environment.TickCount64, seconds));
        if (until > _bubbleUntil) _bubbleUntil = until;
    }

    private MenuItem? _shuffleMenu;
    private string ShuffleLabel => _settings.Shuffle ? "Shuffle: on" : "Shuffle: off";
    private string RepeatLabel => _repeatMode switch { 1 => "Repeat: current song", 2 => "Repeat: all songs", _ => "Repeat: off" };

    private void SaveModelName(string name, bool unsloth)
    {
        if (unsloth) Primary._settings.UnslothModelName = _settings.UnslothModelName = name;
        else Primary._settings.LocalModelName = _settings.LocalModelName = name;
        Primary._settings.Save();
    }

    private string ToggleShuffle() => SetShuffle(!_settings.Shuffle);

    private string SetShuffle(bool enabled)
    {
        foreach (var pet in Pets)
        {
            pet._settings.Shuffle = enabled;
            if (pet._shuffleMenu != null) pet._shuffleMenu.Header = pet.ShuffleLabel;
        }
        Primary._settings.Save();
        return ShuffleLabel;
    }

    private void CycleRepeat() => SetRepeat((_repeatMode + 1) % 3);
    private void SetRepeat(int mode)
    {
        foreach (var pet in Pets)
        {
            pet._settings.RepeatMode = pet._repeatMode = mode;
            if (pet._repeatMenu != null) pet._repeatMenu.Header = pet.RepeatLabel;
            if (pet._trayRepeatMenu != null) pet._trayRepeatMenu.Text = pet.RepeatLabel;
        }
        Primary._settings.Save();
    }

    private void StopSong()
    {
        CancelSongLookup();
        EndPerformance(false);
    }

    private void EndPerformance(bool interrupted)
    {
        _performance = null;
        _songPoll.Stop();
        CancelSongPrompt();
        FinishChoice();
        _oneSong = false;
        ClearAudience();
        CancelAudienceApproach();
        if (_listeningTo != null) { _listeningTo = null; _mascot.StopListening(); }
        foreach (var listener in Pets.Where(p => p != null && p._listeningTo == this))
        {
            listener._mascot.StopListening();
            listener._listeningTo = null;
        }
        if (!interrupted)
        {
            _sceneHost?.EndPair(false);
            EndPair(false);
        }
        _stage?.Close();
        _stage = null;
        if (!interrupted) _mount?.ReleaseRider();
        if (_headRide == null || !interrupted) ReleaseRider();
        if (_duetLeader is { } leader) { leader.StopSong(); return; }
        if (_duetPartner is { } partner)
        {
            partner._stage?.Close();
            partner._stage = null;
            partner._duetLeader = null;
            partner._mascot.StopSinging();
            _duetPartner = null;
        }
        string? previousSong = _songPlayer?.ActiveFile;
        _songPlayer?.Stop();
        if (previousSong != null) CleanupKaraoke(previousSong);
        _mascot.StopSinging();
    }

    private bool SingerReady => IsVisible && !_paused && !_dragging && _mascot.IsSinging && !_mascot.TakingStage;

    private void ReturnToStage(MainWindow? other)
    {
        if (!_dragging && !_paused && IsVisible && !_menuPressed && !ContextMenu.IsOpen && _mascot.StageInterrupted)
            _mascot.RejoinStage(_settings.SongPlace, _scale, other?._mascot.StagePosition);
    }

    private bool AdvancePlayback(SongPlayer player, StagePlayback performance)
    {
        ReturnToStage(_duetPartner);
        _duetPartner?.ReturnToStage(this);
        if (_duetPartner is { } partner && !partner._mascot.IsSinging && !partner._dragging &&
            !partner._mascot.StageInterrupted)
        {
            partner._duetLeader = null;
            partner._mascot.StopSinging();
            partner._stage?.Close();
            partner._stage = null;
            _duetPartner = null;
        }
        if (!_mascot.IsSinging && !_dragging && !_mascot.StageInterrupted && _duetPartner != null)
            _mascot.StopSinging();
        if (_gameMode || _locked || _originalRunning ||
            (!_mascot.IsSinging && !_dragging && !_mascot.StageInterrupted && _duetPartner == null))
        {
            EndPerformance(true);
            return false;
        }
        bool talking = Pets.Any(p => p.VoiceInProgress());
        var cue = performance.Update(Environment.TickCount64, SingerReady || _duetPartner?.SingerReady == true,
            SingerReady && (_duetPartner == null || _duetPartner.SingerReady),
            _rider == null || _songRideSeated, talking);
        if (cue == StagePlayback.Cue.Stop) { EndPerformance(true); return false; }
        if (performance.Running)
        {
            player.Mix(talking, SpeechServices.Dictating);
            if (player.CurrentTitle == null) { EndPerformance(true); return false; }
        }
        bool ok = cue switch
        {
            StagePlayback.Cue.Wait when !performance.Started && !talking => player.OpenPrepared(),
            StagePlayback.Cue.Start => player.StartPrepared(),
            StagePlayback.Cue.Resume => player.SetPaused(false),
            StagePlayback.Cue.Pause => player.SetPaused(true),
            _ => true
        };
        if (!ok)
        {
            EndPerformance(true);
            ShowBubble("Unable to play the local song.");
            return false;
        }
        if (cue == StagePlayback.Cue.Start)
        {
            ShowBubble($"🎵 {player.CurrentTitle}");
            Journal.Count("Songs");
            SaveMemory();
        }
        return true;
    }

    private void PollSong()
    {
        if (_songPlayer == null || _performance == null || !AdvancePlayback(_songPlayer, _performance)) return;
        if (!_songPlayer.PlaybackFinished())
        {
            if (_stage != null || _mascot.IsSinging) UpdateStage();
            _duetPartner?.UpdateStage();
            if (SingerReady || _duetPartner?.SingerReady == true) UpdateAudience();
            return;
        }
        bool natural = _songPlayer.EndedNaturally;
        bool once = _oneSong;
        var requested = _requestedEncore;
        int index = _songPlayer.CurrentIndex;
        string title = _songPlayer.CurrentTitle ?? "";
        EndPerformance(true);
        if (!natural) return;
        if (requested is bool same) { PlayAfterApplause(same); return; }
        if (once) return;
        if (_repeatMode == 1 && index >= 0) { PlaySongAt(index, chosen: false, queued: SongLists.InRound); return; }
        bool wasQueued = SongLists.InRound || _upNext.Count > 0;
        if (PlayQueuedSong()) return;
        if (!wasQueued && (_repeatMode == 2 || _settings.Shuffle)) PlayNextSong(chosen: false);
        else if (_settings.EncoreCard && SongCardAllowed) ShowSongCard(false, title);
    }
    private void TogglePause() { _paused = !_paused; if (_paused) { _mascot.StopCelebrating(); EndHiding(); CancelMeeting(); CancelRps(); _sceneHost?.EndPair(false); EndPair(false); EndDrag("pause"); } CancelClicks(); _last = DateTime.Now; if (_pauseMenu != null) _pauseMenu.Header = _paused ? "Resume animation" : "Pause animation"; if (_trayPauseMenu != null) _trayPauseMenu.Text = _paused ? "Resume animation" : "Pause animation"; }
    internal WinForms.ContextMenuStrip? TrayMenu => _trayIcon?.ContextMenuStrip;
    private void CreateTrayIcon()
    {
        _trayArtwork = TrayArtwork.Create(Pack);
        _trayIcon = new WinForms.NotifyIcon
        {
            Text = "Evil Pet",
            Icon = _trayArtwork,
            Visible = true,
        };
        _trayIcon.ContextMenuStrip = BuildTrayMenu();
        _trayIcon.DoubleClick += (_, _) => ShowPet();
    }

    private void ShowPet()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    internal WinForms.ContextMenuStrip BuildTrayMenu()
    {
        var menu = new WinForms.ContextMenuStrip();
        WinForms.ToolStripMenuItem Add(string label, Action? run = null, WinForms.ToolStripMenuItem? parent = null)
        {
            var item = new WinForms.ToolStripMenuItem(label);
            if (run != null) item.Click += (_, _) => run();
            (parent?.DropDownItems ?? menu.Items).Add(item);
            return item;
        }

        // Paint before animation updates can fill the shared dispatcher queue.
        menu.Opened += (_, _) => menu.Refresh();
        Add("Show pet", ShowPet);
        Add("Open pet menu", () => Dispatcher.InvokeAsync(() => { ShowPet(); OpenPetMenu(); }));
        Add("Chat and commands", () => { ShowPet(); OpenChat(); });
        menu.Items.Add(new WinForms.ToolStripSeparator());

        var play = Add("Play");
        Add("Pat", DoPat, play);
        Add("Hug", () => Respond(RunCommand("hug")!), play);
        Add("Dance", () => _mascot.Dance(), play);
        Add("Wink", () => _mascot.Wink(), play);
        Add("Yawn", () => _mascot.Yawn(), play);
        Add("Doze", () => { _mascot.Doze(); ShowBubble("Zzz..."); }, play);
        Add("Eat", () => Respond(GiveCookie()), play);
        Add("Say something", Say, play);
        var rps = Add("Rock, paper, scissors", parent: play);
        Add("Rock", () => DoRps(0), rps);
        Add("Paper", () => DoRps(2), rps);
        Add("Scissors", () => DoRps(1), rps);

        var music = Add("Sing");
        Add("Songs and queue...", OpenLibrary, music);
        Add("Random song", DoSing, music);
        _trayRepeatMenu = Add(RepeatLabel, CycleRepeat, music);
        var effects = Add("Concert effects", ToggleConcertEffects, music);
        Add("Stop song", StopSong, music);
        var pets = Add("Pets");
        Add("Summon everyone", () => Summon(), pets);
        Add("Manage pets...", OpenRoster, pets);
        Add("Hide pet", Hide, pets);
        var tools = Add("Tools");
        Add("Save group photo", () => ShowBubble(TakePhoto()), tools);
        Add("Save replay GIF", () => ExportReplay(), tools);
        Add("Manage reminders...", OpenReminderList, tools);
        Add("Restore moved windows", RestorePlayedWindows, tools);
        var game = Add("Game mode", ToggleGameMode, tools);
        Add("Updates and assets...", () => Dispatcher.InvokeAsync(OpenDistribution), tools);
        if (OriginalAvailable) Add("Switch to original NeuroPet...", OpenOriginal, tools);

        menu.Items.Add(new WinForms.ToolStripSeparator());
        _trayPauseMenu = Add(_paused ? "Resume animation" : "Pause animation", TogglePause);
        var passthrough = Add("Click through", ToggleMouseMode);
        var mute = Add("Mute", () => ShowBubble(ToggleShared(true)));
        menu.Opening += (_, _) =>
        {
            MarkReplay();
            passthrough.Checked = _clickThrough;
            mute.Checked = _settings.Muted;
            effects.Checked = _settings.ConcertEffects;
            game.Text = _gameMode ? "End game mode" : "Game mode";
        };
        Add("Settings...", OpenSettings);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        Add("Exit", ExitPets);
        return menu;
    }

    private static IEnumerable<CookieWindow> LooseCookies =>
        System.Windows.Application.Current.Windows.OfType<CookieWindow>().Where(c => c.Kind == Treat.Cookie);
    private static bool CookieLimit => LooseCookies.Count(p => !p.Won && p.Recipient == null) >= 6;

    private long _nextPileSnack;

    private static IEnumerable<CookieHeapWindow> Piles =>
        System.Windows.Application.Current.Windows.OfType<CookieHeapWindow>();

    private void OfferPile()
    {
        if (!CookiesOn) { ShowBubble("Cookies are disabled in Settings."); return; }
        if (PourCookies(CookieHeap.PourSize) == 0) ShowBubble("That is enough cookies!");
    }

    internal int PourCookies(int amount)
    {
        if (!CookiesOn) return 0;
        int remaining = CookieHeap.Limit - Piles.Sum(w => w.Heap.Count);
        if (remaining <= 0 || amount <= 0) return 0;
        int add = Math.Min(remaining, amount);
        PileAt(_mascot.WorkArea, _scale).Pour(_mascot.Anchor.X, _mascot.LookRight, add);
        return add;
    }

    private static CookieHeapWindow PileAt(Rect area, double scale)
    {
        var window = Piles.FirstOrDefault(w => w.Heap.Area == area);
        if (window != null) return window;
        window = new CookieHeapWindow(Pack, area, scale, (center, size, bites) =>
        {
            var piece = new CookieWindow(Pack, FeedAt) { Owner = Primary };
            piece.Offer(area, center, size, bites: bites, small: true);
            piece.Grab();
        }) { Owner = Primary };
        window.Show();
        return window;
    }

    internal static void DropCookieAt(Rect area, double scale, Point center)
    {
        if (CookiesOn && Piles.Sum(w => w.Heap.Count) < CookieHeap.Limit)
            PileAt(area, scale).DropAt(center);
    }

    internal static CookieHeapWindow? LandingPile(Rect area)
    {
        if (!CookiesOn || Piles.Sum(w => w.Heap.Count) >= CookieHeap.Limit) return null;
        return Piles.FirstOrDefault(w => w.Heap.Area == area);
    }

    private static void SweepPiles()
    {
        foreach (var pile in Piles) pile.Sweep();
    }

    private void ApproachPile()
    {
        if (!CookiesOn || Environment.TickCount64 < _nextPileSnack) return;
        var pile = Piles.FirstOrDefault(w => w.IsVisible && w.Heap.Area == _mascot.WorkArea && !w.Heap.Moving);
        if (pile == null) return;
        var heap = pile.Heap;
        var anchor = _mascot.Anchor;
        var neighbours = Pets.Where(p => p != this && p.IsVisible && p._mascot.WorkArea == heap.Area).ToArray();
        double Cost(CookieHeap.Piece p) => Math.Abs(anchor.X - p.Center.X) +
            (neighbours.Any(n => Math.Abs(n._mascot.Anchor.X - p.Center.X) < 72 * heap.Scale) ? 400 * heap.Scale : 0);
        var snack = heap.Pieces.Where(p => heap.Accessible(p) && Math.Abs(anchor.Y - p.Center.Y) <= 60 * heap.Scale).MinBy(Cost);
        if (snack == null) return;
        if (Math.Abs(anchor.X - snack.Center.X) > 40 * _scale) _mascot.ApproachSnack(snack.Center.X);
        else
        {
            pile.Take(snack);
            BeginMeal(0, snack.Bites);
            SayCategory("cookie.pick");
            _nextPileSnack = Environment.TickCount64 + 25000;
        }
    }

    private void OfferCookie() => OfferCookie(null, 0, false);
    private void OfferCookie(string? victim, int eaten = 0, bool won = false, Point? hand = null)
    {
        if (!CookiesOn) { ShowBubble("Cookies are disabled in Settings."); return; }
        if (CookieLimit) { ShowBubble("Six loose cookies is plenty. Try a pile!"); return; }
        var piece = new CookieWindow(Pack, FeedAt) { Owner = Primary, BankTracked = Journal.BankEnabled };
        var area = _mascot.WorkArea;
        double dx = _mascot.Anchor.X < area.Left + area.Width / 2 ? 105 : -105;
        piece.Offer(area, hand ?? new Point(_mascot.Anchor.X + dx * _scale, _mascot.Anchor.Y - 48 * _scale),
            _scale, victim, eaten, won);
        if (hand.HasValue) { piece.Grab(); ChaseStolenCookie(piece); }
        else piece.StartFalling();
    }

    private readonly Queue<long> _meals = new();
    private bool Full
    {
        get
        {
            while (_meals.TryPeek(out long oldest) && Environment.TickCount64 - oldest > 480000) _meals.Dequeue();
            return _meals.Count >= 4;
        }
    }

    private string TakeSnack(Point? hand = null)
    {
        if (!CookiesOn) return "Cookies are disabled in Settings.";
        if (CookieLimit || LooseCookies.Any(p => p.Victim == Account)) return "You already took one!";
        if (_meal == null || _meal != _mascot.Meal || _meal.Removed >= 4 || Account == "Tuteling")
            return "Try while I'm eating a cookie.";
        int bites = _meal.Removed;
        ClearMeal();
        _mascot.WaitForSnack(_mascot.Anchor.X);
        Journal.Steal(Account, DateTimeOffset.Now);
        _life.Touch(-3);
        SaveMemory();
        OfferCookie(Account, Math.Clamp(bites, 0, 3), false, hand);
        return $"You took one from {Account}!";
    }

    private bool CanEat => !Leaving && !_mascot.IsLonely && !_mascot.PosingForPhoto && !IsHiding && !Resting && IsVisible && _sceneHost == null && _sceneGuest == null && !_paused && !_dragging && _mount == null && !_mascot.IsSinging &&
        !_mascot.IsRps && !_mascot.IsChanging && !_mascot.IsCarrying && _mascot.SnackBites < 0 && _meal == null &&
        !_mascot.Meeting && _playingWindow == null && _taste == null;

    private void Consume(CookieWindow? piece, int way)
    {
        if (piece != null && piece.Kind != Treat.Cookie) { Taste(piece.Kind, piece.Bites); return; }
        if (!CookiesOn) return;
        if (piece?.BankTracked == true)
        {
            if (piece.Victim is { } victim) Journal.ReturnCookie(victim, Account);
            else if (piece.Won) Journal.Transfer("You", Account);
        }
        if (piece?.Victim != null || piece?.Won == true) SaveMemory();
        BeginMeal(way, piece?.Bites ?? 0, piece?.Shared == true);
        if (piece?.Victim is { } stolen && stolen != Account)
        {
            SayCategory(way == 2 ? "cookie.intercept" : "cookie.gift");
            _consideredSharing = _consideredTheft = true;
            if (way == 1) Pets.FirstOrDefault(p => p.Account == stolen)?.SayCategory("cookie.given");
            else
            {
                _originalOwner = stolen;
                _originalOwnerBankTracked = piece.BankTracked && Journal.BankEnabled;
                _protestAt = Environment.TickCount64 + 900;
                _reclaimAt = 0;
            }
            return;
        }
        SayCategory(way == 3 ? "cookie.regain" : piece?.Shared == true ? "cookie.thanks" : piece?.Victim == Account ? "cookie.back" :
            way == 2 ? "cookie.catch" : "cookie.fed");
    }

    private static bool FeedAt(CookieWindow piece)
    {
        if (piece.Discarded || piece.Kind == Treat.Cookie && !CookiesOn) return false;
        var recipient = piece.Recipient;
        var eligible = Pets.Where(p => p.CanEat && (recipient == null || recipient == p)).Select(p =>
        {
            return (Pet: p, Distance: (p.MouthPosition() - piece.Center).Length / Math.Max(.1, p._scale));
        }).Where(p => p.Distance <= 53)
          .OrderByDescending(p => p.Pet.Account == piece.Victim).ThenBy(p => p.Distance);
        var nearest = eligible.FirstOrDefault().Pet;
        if (nearest == null) return false;
        if (piece.Kind == Treat.Cookie && nearest.Full && piece.Victim != nearest.Account)
        {
            if (Environment.TickCount64 >= nearest._refusedUntil)
            {
                nearest._refusedUntil = Environment.TickCount64 + 4000;
                nearest.SayCategory("cookie.full");
            }
            return false;
        }
        if (piece.Kind != Treat.Cookie && (nearest.TreatFull || !Accepts(piece.Kind, nearest._mascot.CharacterName)))
        {
            if (Environment.TickCount64 >= nearest._refusedUntil)
            {
                nearest._refusedUntil = Environment.TickCount64 + 4000;
                nearest.ShowBubble(nearest.TreatFull
                    ? nearest.EventLine(piece.Kind == Treat.Ram ? "ram.full" : "rum.scold", "I'm full!")
                    : piece.Kind == Treat.Ram ? nearest.EventLine("ram.see", "Too hard to chew!")
                    : nearest.EventLine("rum.no", "That's for Tuteling!"));
            }
            return false;
        }
        nearest.Consume(piece, piece.Flying ? 2 : 1);
        return true;
    }

    private static Dictionary<CookieWindow, MainWindow> _snackClaims = new();

    private static void FindSnacks()
    {
        long now = Environment.TickCount64;
        foreach (var old in LooseCookies.Where(c => !c.Held && !c.Flying && !c.Won && now >= c.Expires).ToArray())
            old.Close();
        var pieces = System.Windows.Application.Current.Windows.OfType<CookieWindow>().Where(c =>
            c.IsVisible && !c.Won && !c.Discarded && (CookiesOn || c.Kind != Treat.Cookie) && (c.Held || c.Flying || c.AvailableAfter < now)).ToArray();
        foreach (var piece in pieces.Where(p => p.Victim != null && p.Held))
            if (!Pets.Any(p => p._pursued == piece))
                Pets.FirstOrDefault(p => p.Account == piece.Victim && p.CanEat && p._mascot.IsFree && !p._mascot.IsFollowing)
                    ?.ChaseStolenCookie(piece);
        var reserved = Pets.SelectMany(p => new[] { p._robber, p._shareWith }).OfType<MainWindow>().ToHashSet();
        var pets = Pets.Where(p => !reserved.Contains(p) && p.CanEat && p._mascot.IsFree && p._mascot.CurrentOnGround &&
            !p._mascot.IsFollowing && !p._mascot.Focusing).ToArray();
        var candidates = new List<SnackPursuit.Candidate>();
        var targets = pieces.Select(c => c.PursuitX).ToArray();
        for (int j = 0; j < pieces.Length; j++)
        {
            var piece = pieces[j];
            for (int i = 0; i < pets.Length; i++)
            {
                var pet = pets[i];
                if (piece.Recipient is { } recipient && (recipient != pet || piece.Flying) || !piece.Catchable) continue;
                bool owner = piece.Victim == pet.Account;
                var anchor = pet._mascot.Anchor;
                double scale = Math.Max(.1, pet._scale);
                if (!pet._mascot.WorkArea.Contains(piece.Center)) continue;
                if (piece.Kind == Treat.Cookie ? !owner && pet.Full :
                    pet.TreatFull || !Accepts(piece.Kind, pet._mascot.CharacterName)) continue;
                // Only the victim pursues a stolen cookie still in the mouse.
                if (piece.Held && !owner) continue;
                double distance = Math.Abs(anchor.X - targets[j]) / scale;
                if (piece.Flying && distance > 450) continue;
                if (!piece.Held && !piece.Flying && Math.Abs(anchor.Y - piece.Center.Y) > 90 * scale) continue;
                if ((piece.Held || piece.Flying) && anchor.Y < pet._mascot.WorkArea.Bottom - 60 * scale) continue;
                candidates.Add(new(i, j, distance, owner, _snackClaims.GetValueOrDefault(piece) == pet,
                    pet.Account == "Tuteling"));
            }
        }
        var next = new Dictionary<CookieWindow, MainWindow>();
        var assigned = new HashSet<int>();
        foreach (var claim in SnackPursuit.Assign(candidates))
        {
            var pet = pets[claim.Pet];
            var piece = pieces[claim.Snack];
            assigned.Add(claim.Pet);
            double x = targets[claim.Snack];
            if (Math.Abs(pet._mascot.Anchor.X - x) > 40 * pet._scale)
            {
                pet._mascot.ApproachSnack(x);
                next[piece] = pet;
            }
            else if (!piece.Held && !piece.Flying)
            {
                pet.Consume(piece, 0);
                piece.Close();
            }
            else next[piece] = pet;
        }
        _snackClaims = next;
        for (int i = 0; i < pets.Length; i++)
            if (!assigned.Contains(i) && !pets[i].Full) pets[i].ApproachPile();
    }
    protected override void OnClosed(EventArgs e)
    {
        _waitingForSprite = null;
        _requestedSprite = null;
        _handsFree?.Dispose();
        DisableDictationKey();
        ClearMeal();
        CancelMeeting();
        StopWindowPlay(true);
        _animation.Stop();
        CancelClicks();
        if (_isPrimary) { RestorePlayedWindows(); EndCelebration(); RemoveTreatWindows(); }
        ContextMenu.IsOpen = false;
        if (!_isPrimary) AdditionalPets.Remove(this);
        if (_isPrimary)
        {
            ModelAvailabilityChanged(false);
            NeoService.Stop();
            foreach (var addon in Addon.All)
                try { addon.Stop(); } catch (Exception stopError) when (stopError is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        }
        _updates?.Dispose();
        _desktop.Dispose();
        _mascot.CancelPreloading();
        StopSong();
        StopVoice();
        _trayIcon?.Dispose();
        _trayArtwork?.Dispose();
        base.OnClosed(e);
    }

    private static string CharacterDir(string character)
    {
        var baseDir = AppDomain.CurrentDomain.BaseDirectory;
        var p = Path.Combine(baseDir, "assets", "NeuroPet", "img", character);
        if (Directory.Exists(p)) return p;
        var fallback = Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "assets", "NeuroPet", "img", character));
        return Directory.Exists(fallback) ? fallback : Path.Combine(baseDir, "assets", "NeuroPet", "img", "Neuron");
    }

    private static IEnumerable<string> AvailableCharacters()
    {
        var root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "assets", "NeuroPet", "img");
        if (!Directory.Exists(root)) yield break;
        foreach (var dir in Directory.GetDirectories(root))
            if (!AssetPack.IsExcludedCharacter(Path.GetFileName(dir)) && Directory.EnumerateFiles(dir, "*.png").Any())
                yield return Path.GetFileName(dir);
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (_pendingSplit != null) AdvanceSplitRequest();
        if (_isPrimary && _requestedRide is { } request) AdvanceRideRequest(request);
        if (_isPrimary && _lonely != null) AdvanceLonely();
        if (_playingWindow != null && (Resting || _paused || _gameMode || _busy || !IsVisible || _dragging ||
            _mount != null || _sceneHost != null || IsHiding || _originalRunning || _mascot.TossFrame == null))
            StopWindowPlay(true);
        if (Resting) return;
        if (_isPrimary && _previousLedges != null) FollowWindow();
        if (DropPaper.IsVisible) UpdatePaper();
        var now = DateTime.Now;
        if (_captionTiming is { Typing: true } timing && Bubble.Visibility == Visibility.Visible)
            BubbleText.Reveal(timing.Progress(Environment.TickCount64));
        if (Bubble.Visibility == Visibility.Visible && now > _bubbleUntil) Bubble.Visibility = Visibility.Collapsed;
        if (Leaving && AdvanceCloneExit()) return;
        if ((_gameMode || _busy && !_mascot.IsSinging) && !_dragging && (now - _last).TotalMilliseconds < 80) return;
        double dt = Math.Min(_gameMode || _busy ? 0.12 : 0.05, (now - _last).TotalSeconds);
        _last = now;
        if (_taste != null && _mascot.Tasting != _taste) UpdateTaste();
        if (_meal != null && _mascot.Meal != _meal) UpdateMeal();
        if (_originalRunning) return;
        if (_dragging && Mouse.LeftButton == MouseButtonState.Released) EndDrag("released");
        if (_dragging && _stroking) SampleStroke();
        // A partner can own the shared pose while the primary sprite is hidden.
        if (_sceneHost != null) { TrackReplay(); return; }
        if (_hiding != null) { RenderHiding(); TrackReplay(); return; }
        if (_mount != null)
        {
            TrackReplay();
            return;
        }
        if (_headRide != null && _rider != null) AdvanceHeadRide(_headRide, _rider);
        else if (_mascot.IsSinging && _rider != null) AdvanceStageRide(_rider);
        else if (!_mascot.IsSinging && !_mascot.IsCarrying) ReleaseRider();
        if (dt <= 0) return;
        if (!_paused)
        {
            _mascot.Focusing = Memory.FocusUntil > DateTimeOffset.Now;
            _mascot.LifeEnabled = LifeEnabled;
            _mascot.Life = (_life.Mood, Affinity, 100d * _life.BoredSeconds / Primary._settings.LonelySeconds,
                _life.Sulking(DateTimeOffset.Now));
            _mascot.UseOriginalDurations = _settings.OriginalDurations;
            AdvanceMeeting();
            _mascot.AutoCharacterMoves = _pendingSplit == null && _settings.AutoPlay && !_gameMode && !_busy && !Memory.Silent(DateTimeOffset.Now) &&
                _sceneGuest == null && _rider == null && !HasConversation && !HasQueuedInterjection &&
                !_dragging && !ContextMenu.IsOpen && !_menuPressed && _skit == null && _transformTo == null &&
                _meetingWith == null && _waitingFor == null && _playingWindow == null && _celebration == null;
            var before = _mascot.Performing;
            CheckPursuit();
            AdvanceChange(dt);
            if (_mascot.CanBump && Primary._settings.ThrowCollision && AdditionalPets.Count > 0)
                CheckThrowCollision();
            switch (_mascot.CheckLanding())
            {
                case Mascot.DropResult.Gentle:
                    _life.Touch();
                    break;
                case Mascot.DropResult.Thrown:
                    AdjustAffinity(-2);
                    SaveMemory();
                    string reaction = _life.Thrown(DateTimeOffset.Now, Primary._settings);
                    if (!Memory.Silent(DateTimeOffset.Now)) SayCategory(reaction);
                    break;
            }
            UpdateTaste();
            UpdateMeal();
            AdvanceWindowPlay();
            AdvancePair(before);
            UpdateRps();
        }
        if (!_paused && !_dragging)
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            _mascot.DpiX = dpi.DpiScaleX;
            _mascot.DpiY = dpi.DpiScaleY;
            var cursor = WinForms.Cursor.Position;
            _mascot.FacePoint(new Point(cursor.X / dpi.DpiScaleX, cursor.Y / dpi.DpiScaleY));
        }
        if (_celebration == null && IsVisible && _headRide == null && _lonely == null && _conversation == null && DateTimeOffset.Now >= _freeAfter && !_mascot.IsSinging && !_mascot.IsAsleep &&
            !_paused && !_gameMode && !_busy && !Memory.Silent(DateTimeOffset.Now) && _settings.IdleChatter &&
            LifeEnabled && DialogueAllowed && (_settings.DialogueBubbles || _settings.VoiceEnabled) && !_mascot.IsRps && Bubble.Visibility != Visibility.Visible &&
            DateTime.Now >= _nextIdleTalk && !ChatterPaused && !HasQueuedInterjection)
        {
            if (Pets.Any(p => p.VoiceInProgress())) _nextIdleTalk = DateTime.Now.AddSeconds(1);
            else
            {
                string? topic = IdleTopic();
                SayIdle(topic ?? _life.Category(DateTimeOffset.Now, Random.Shared.NextDouble()));
                _nextIdleTalk = DateTime.Now.AddSeconds(Math.Clamp(_settings.IdleTalkIntervalSeconds, 10, 3600) * (1 + Random.Shared.NextDouble()));
            }
        }
        var pair = _mascot.CurrentFramePair();
        if (_mascot.IsSinging)
        {
            var leader = _duetLeader ?? this;
            if (_songRidePose != null) pair = _mascot.SingingFramePair(_songRidePose) ?? pair;
            else if (leader._songPlayer is { Playing: true } player)
                pair = _mascot.StageFramePair(player, leader._duetPartner != null, _settings.SongSway) ?? pair;
        }
        if (_listeningTo is { } singer)
        {
            if (!_mascot.IsListening || !singer._mascot.IsSinging || singer._songPlayer is not { } song)
            {
                _mascot.StopListening();
                _listeningTo = null;
            }
            else pair = _mascot.ListeningPose(song.Beat, song.Loud && Primary._settings.ConcertEffects && singer._settings.GlowSticks) ?? pair;
        }
        if (pair == null) return;
        // Request the current image first. Subsequent frames warm off the UI thread.
        RenderSprite(pair);
        _mascot.PrepareCurrentAction();
        TrackReplay();
    }

    private void LogDrag(string msg)
    {
        try { File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app.log"), $"{DateTime.Now:HH:mm:ss.fff} {msg} dragging={_dragging}\n"); } catch { }
    }

    // The next frame may put a transparent pixel (or the desktop) under the
    // pointer before button-up. Keep the gesture with the pet that got the press.
    private bool _menuPressed;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SetCapture(IntPtr hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetCapture();
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    private IntPtr MenuMouseMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // Windows already hit-tested the layered window. WPF can hit-test a
        // different frame if we wait for the routed MouseButton event.
        const int rightDown = 0x0204, rightUp = 0x0205, captureChanged = 0x0215, cancelMode = 0x001F;
        if (message == captureChanged || message == cancelMode) _menuPressed = false;
        if (message == rightDown && !_clickThrough && !ContextMenu.IsOpen)
        {
            EndDrag("right-click");
            CancelClicks();
            // A tray click can leave the WinForms notification window active.
            // Native mouse capture on a background window is limited to its visible pixels.
            if (!IsActive) Activate();
            // Use the HWND that received the message. The WPF mouse device
            // may still point at the tray or a popup that just closed.
            SetCapture(hwnd);
            _menuPressed = GetCapture() == hwnd;
            handled = _menuPressed;
        }
        else if (message == rightUp && _menuPressed)
        {
            handled = true;
            _menuPressed = false;
            if (GetCapture() == hwnd) ReleaseCapture();
            // Keep the release point on its original display even if the pointer
            // or the sprite moves before the dispatcher's next input turn.
            var device = PresentationSource.FromVisual(this)!.CompositionTarget.TransformFromDevice;
            var client = new Point((short)(lParam.ToInt64() & 0xffff), (short)(lParam.ToInt64() >> 16));
            var release = device.Transform(PointToScreen(device.Transform(client)));
            Dispatcher.InvokeAsync(() => OpenPetMenu(release), System.Windows.Threading.DispatcherPriority.Input);
        }
        return IntPtr.Zero;
    }

    private void OpenPetMenu(Point? release = null)
    {
        if (!IsVisible || ContextMenu.IsOpen || !IsEnabled) return;
        if (!IsActive) Activate();
        ContextMenu.PlacementTarget = this;
        ContextMenu.Placement = release.HasValue ? System.Windows.Controls.Primitives.PlacementMode.AbsolutePoint :
            System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        ContextMenu.HorizontalOffset = release?.X ?? 0;
        ContextMenu.VerticalOffset = release?.Y ?? 0;
        ContextMenu.IsOpen = true;
        // Give the popup its normal opportunity to capture first. If the tray
        // released capture late, restore it once, without taking it from a submenu,
        // a new gesture or another window, or reopening a dismissed menu.
        Dispatcher.InvokeAsync(() =>
        {
            if (IsActive && ContextMenu.IsOpen && ContextMenu.IsVisible && !ContextMenu.IsMouseCaptureWithin &&
                Mouse.Captured == null && GetCapture() == IntPtr.Zero && Mouse.LeftButton == MouseButtonState.Released &&
                Mouse.RightButton == MouseButtonState.Released)
                Mouse.Capture(ContextMenu, CaptureMode.SubTree);
        }, System.Windows.Threading.DispatcherPriority.Input);
    }


    private void OnPress(object sender, MouseButtonEventArgs e)
    {
        if (_hiding != null) { FindHidingPet(); e.Handled = true; return; }
        if (_paused || _menuPressed) return;
        LogDrag("press");
        var head = e.GetPosition(PetImage);
        if (_meal is { Removed: < 4 } && Account != "Tuteling" && _meal == _mascot.Meal && Mouse.DirectlyOver == PetImage &&
            head.Y >= PetImage.ActualHeight * .42 && head.Y <= PetImage.ActualHeight * .84 &&
            Math.Abs(head.X - PetImage.ActualWidth / 2) < 32 * _scale)
        {
            var hand = e.GetPosition(this);
            TakeSnack(new Point(Left + hand.X, Top + hand.Y));
            e.Handled = true;
            return;
        }
        _pendingSplit = null;
        _rubbed = false;
        _stroking = HitHead(head);
        if (!_stroking) DetachForDrag();
        BeginTap();
        BeginFlick(head);
        if (_stroking) BeginStroke(head);
        _pressTime = DateTime.Now;
        _dragging = true;
        _dragOffset = e.GetPosition(this);
        _pressAnchor = _mascot.Anchor;
        _dragRemark = false;
        _pressScreen = PointToScreen(_dragOffset); _lastDragPoint = _pressAnchor; _lastDragTime = DateTime.Now; _dragVelocity = new Point();
        Mouse.Capture(this);
    }

    // End a drag without a release event (capture lost / window deactivated /
    // safety timeout): fall back to a normal drop so input never gets stuck.
    private void EndDrag(string why)
    {
        if (!_dragging) return;
        CancelClicks();
        LogDrag($"end-drag ({why})");
        _dragging = false;
        ReleaseMouseCapture();
        if (_stroking) EndStroke(false);
        else _mascot.ReleaseDrag();
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;
        var p = PointToScreen(e.GetPosition(this));
        var delta = VisualTreeHelper.GetDpi(this);
        double dx = (p.X - _pressScreen.X) / delta.DpiScaleX;
        double dy = (p.Y - _pressScreen.Y) / delta.DpiScaleY;
        if (_stroking && TryFlick(dx, dy, false)) return;
        if (_stroking)
        {
            if (Math.Abs(dx) + Math.Abs(dy) > 5 * _scale)
            {
                if (!_rubbed || (DateTime.Now - _lastPat).TotalSeconds >= 1) CreditPat();
                _rubbed = true;
            }
            return;
        }
        MoveHeldPet(p, delta, dx, dy);
    }

    private void MoveHeldPet(Point p, DpiScale delta, double dx, double dy)
    {
        if (Math.Abs(dx) + Math.Abs(dy) <= 8 && _mascot.Activity != "dragged") return;
        if (!_dragRemark)
        {
            CancelClicks();
            _dragRemark = true;
            if (_settings.PokeReactions && !_gameMode && !_busy && !Memory.Silent(DateTimeOffset.Now) &&
                Random.Shared.NextDouble() < .7) SayCategory("dragged");
        }
        DragAcrossDisplays(p, delta, new Point(_pressAnchor.X + dx, _pressAnchor.Y + dy));
    }

    internal void DragAcrossDisplays(Point p, DpiScale delta, Point anchor)
    {
        var screen = WinForms.Screen.FromPoint(new System.Drawing.Point((int)p.X, (int)p.Y));
        Rect? pinned = _fixedScreen == null ? null : ScreenArea(_fixedScreen, delta);
        _mascot.WorkArea = TravelArea(_mascot.WorkArea, ScreenArea(screen, delta), pinned, MultiscreenEnabled);
        if (pinned != null || !MultiscreenEnabled) anchor = ClampTravelPoint(anchor, _mascot.WorkArea);
        // Use the actual constrained anchor for velocity rather than the pointer outside that monitor.
        var now = DateTime.Now; double dt = Math.Max(0.016, (now - _lastDragTime).TotalSeconds); _dragVelocity = new Point((anchor.X - _lastDragPoint.X) / dt, (anchor.Y - _lastDragPoint.Y) / dt); _lastDragPoint = anchor; _lastDragTime = now;
        _mascot.DragTo(anchor);
    }


    private void OnRelease(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        LogDrag("release");
        _dragging = false;
        ReleaseMouseCapture();
        var release = PointToScreen(e.GetPosition(this));
        var difference = release - _pressScreen;
        bool wasClick = !_dragRemark && Math.Abs(difference.X) + Math.Abs(difference.Y) <= 8 &&
            (DateTime.Now - _pressTime).TotalMilliseconds <= 400;
        if (_stroking)
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            if (TryFlick((release.X - _pressScreen.X) / dpi.DpiScaleX, (release.Y - _pressScreen.Y) / dpi.DpiScaleY, true)) return;
            EndStroke(true);
            if (!_rubbed && wasClick) { HandleClick(release); return; }
            CancelClicks();
            if (!_rubbed) CreditPat();
            if (CanReact) SayCategory("petted");
        }
        else if (wasClick) HandleClick(release);
        else
        {
            CancelClicks();
            bool recent = (DateTime.Now - _lastDragTime).TotalMilliseconds < 80;
            _mascot.PutDown(recent ? _dragVelocity.X : 0, recent ? _dragVelocity.Y : 0, Primary._settings.ThrowCollision);
        }
    }
}
