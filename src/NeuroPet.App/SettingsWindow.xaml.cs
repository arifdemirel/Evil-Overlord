using System.Windows;
using System.Windows.Controls;
using NeuroPet.Core;

namespace NeuroPet.App;

public partial class SettingsWindow : Window
{
    private readonly PetSettings _settings;
    private readonly Action<PetSettings> _onSave;
    private readonly bool _persist;
    private readonly string[] _tracks;
    private readonly System.Windows.Forms.Screen[] _screens = System.Windows.Forms.Screen.AllScreens.OrderByDescending(s => s.Primary).ToArray();
    private readonly int _initialScreen;
    private readonly Dictionary<string, PetPersona> _profiles = new();
    private string? _editingRole;

    private void StoreProfile()
    {
        if (!_persist || _editingRole == null) return;
        var profile = new PetPersona(PersonaText.Text.Trim(), ExamplesText.Text.Trim());
        if (profile == new PetPersona()) _profiles.Remove(_editingRole);
        else _profiles[_editingRole] = profile;
    }

    private void OnNews(object sender, RoutedEventArgs e)
    {
        if (System.Windows.Application.Current.MainWindow is MainWindow pet) pet.ShowNews(this);
    }

    public SettingsWindow(PetSettings settings, IReadOnlyList<string> characters, Action<PetSettings> onSave, bool persist = true, IReadOnlyList<string>? tracks = null)
    {
        InitializeComponent();
        _settings = settings;
        _onSave = onSave;
        _persist = persist;
        RememberBox.IsChecked = settings.RememberPositions;
        RememberBox.IsEnabled = ChoosePetsBox.IsEnabled = persist;
        ChoosePetsBox.IsChecked = settings.ChoosePetsOnStartup;
        SmoothScaleBox.SelectedIndex = settings.HqxScaling ? 2 : settings.SmoothScaling ? 1 : 0;
        ShellBox.IsChecked = settings.ShellSlide;
        ShellBox.IsEnabled = persist;
        ThrowCollisionBox.IsEnabled = persist;
        ThrowCollisionBox.IsChecked = settings.ThrowCollision;
        HeartsBox.IsChecked = settings.Hearts;
        EffectsBox.IsEnabled = persist;
        EffectsBox.IsChecked = settings.TransientEffects;
        ThrowingBox.IsEnabled = persist;
        ThrowingBox.IsChecked = settings.Throwing;
        AutoSkitsBox.IsChecked = settings.AutoSkits;
        AutoSplitBox.IsChecked = settings.AutoSplit;
        AutoTransformBox.IsChecked = settings.AutoTransform;
        OriginalDurationsBox.IsChecked = settings.OriginalDurations;
        ActivityLevelBox.SelectedIndex = Enum.IsDefined(settings.ActivityLevel) ? (int)settings.ActivityLevel : 1;
        ActivityLevelBox.IsEnabled = persist;
        LifeOptions.IsEnabled = persist;
        LifeEnabledBox.IsChecked = settings.LifeEnabled;
        ClonesBox.IsChecked = settings.TemporaryClones;
        KeepSplitsBox.IsChecked = settings.KeepSplits;
        CloneSecondsSlider.Value = settings.CloneSeconds;
        MaxClonesSlider.Value = settings.MaxClones;
        LonelyMinutesSlider.Value = settings.LonelyMinutes;
        SulkThrowsSlider.Value = settings.SulkThrows;
        SulkWindowSecondsSlider.Value = settings.SulkWindowSeconds;
        SulkSecondsSlider.Value = settings.SulkSeconds;
        SquabblePerHourSlider.Value = settings.SquabblePerHour;
        AwayMinutesSlider.Value = settings.AwayMinutes;
        AutoHeadRideBox.IsChecked = settings.AutoHeadRide;
        AutoRpsBox.IsChecked = settings.AutoRps;
        AutoLonelyBox.IsChecked = settings.AutoLonelyDance;
        AutoHeadRideBox.IsEnabled = AutoRpsBox.IsEnabled = AutoLonelyBox.IsEnabled = persist;
        AutoPlayBox.IsChecked = settings.AutoPlay;
        AutoQuietBox.IsEnabled = MusicDanceBox.IsEnabled = MilestoneBox.IsEnabled = AwayBox.IsEnabled = persist;
        DetectBusyBox.IsEnabled = CheckAppsBox.IsEnabled = IgnoredAppsBox.IsEnabled = CheckPortsBox.IsEnabled = persist;
        DetectBusyBox.IsChecked = settings.DetectBusy;
        CheckAppsBox.IsChecked = settings.CheckBusyApps;
        IgnoredAppsBox.Text = settings.IgnoredBusyApps;
        CheckPortsBox.IsChecked = settings.CheckBusyPorts;
        AutoQuietBox.IsChecked = settings.AutoQuiet;
        FullscreenBox.IsEnabled = ServicePortsBox.IsEnabled = persist;
        FullscreenBox.IsChecked = settings.QuietFullscreen ?? settings.AutoQuiet;
        ServicePortsBox.Text = settings.QuietServicePorts;
        QuietCpuSlider.IsEnabled = QuietAppsBox.IsEnabled = persist;
        QuietCpuSlider.Value = Math.Clamp(settings.QuietCpuPercent, 50, 100);
        QuietAppsBox.Text = settings.QuietApplications ?? "";
        AutoGpuQuietBox.IsEnabled = QuietGpuSlider.IsEnabled = QuietRunningAppsBox.IsEnabled = persist;
        AutoGpuQuietBox.IsChecked = settings.AutoGpuQuiet;
        QuietGpuSlider.Value = Math.Clamp(settings.QuietGpuPercent, 50, 100);
        QuietRunningAppsBox.Text = settings.QuietRunningApplications ?? "";
        MilestoneBox.IsChecked = settings.MilestoneCards;
        CookiesEnabledBox.IsChecked = settings.CookiesEnabled;
        CookiesEnabledBox.IsEnabled = persist;
        CookieBankEnabledBox.IsChecked = settings.CookieBankEnabled;
        CookieBankEnabledBox.IsEnabled = persist;
        DiaryEnabledBox.IsChecked = settings.DiaryEnabled;
        DiaryEnabledBox.IsEnabled = persist;
        AwayBox.IsChecked = settings.AwayGreetings;
        MusicDanceBox.IsChecked = settings.MusicDance;
        CatalogBox.IsChecked = settings.Karaoke;
        CatalogChatBox.IsChecked = settings.KaraokeChat;
        CatalogDownloadBox.IsChecked = settings.KaraokeManualDownload;
        CleanupBox.IsChecked = settings.KaraokeDelete;
        SongCountsBox.IsChecked = settings.SongCounts;
        SongOffersBox.IsChecked = settings.SongOffers;
        EncoreCardBox.IsChecked = settings.EncoreCard;
        SongSwayBox.IsChecked = settings.SongSway;
        GlowSticksBox.IsChecked = settings.GlowSticks;
        SongRideBox.IsChecked = settings.SongRide;
        ConcertEffectsBox.IsChecked = settings.ConcertEffects;
        ConcertEffectsBox.IsEnabled = persist;
        ShowLampsBox.IsChecked = settings.ShowLamps;
        MovingLightsBox.IsChecked = settings.MovingLights;
        PyroBox.IsChecked = settings.EvilPyrotechnics;
        PyroBox.IsEnabled = persist;
        AudienceBox.IsChecked = settings.Audience;
        SocialBox.IsChecked = settings.SocialChatter;
        SocialChanceSlider.IsEnabled = persist;
        SocialChanceSlider.Value = Math.Clamp(settings.SocialReplyChance, 0, 100);
        PokeBox.IsChecked = settings.PokeReactions;
        SwitchBox.IsChecked = settings.SwitchReactions;
        TopicSlider.Value = Math.Clamp(settings.TopicChance, 0, 100);
        ExcludeBox.Text = settings.ExcludedTitles;
        WindowCommentsBox.IsChecked = settings.WindowComments;
        LedgesBox.IsEnabled = RemindersBox.IsEnabled = ChimeBox.IsEnabled = persist;
        if (!persist) WindowEdgesBox.IsEnabled = GameEdgesBox.IsEnabled = false;
        GameEdgesBox.IsChecked = settings.SitInGames;
        WindowEdgesBox.IsChecked = settings.SitInWindows;
        RemindersBox.IsChecked = settings.RemindersEnabled;
        ChimeBox.IsChecked = settings.RemindSound;
        LedgesBox.IsChecked = settings.SitOnUi;
        foreach (var c in characters) CharacterBox.Items.Add(new ComboBoxItem { Content = c });
        CharacterBox.SelectedItem = CharacterBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Content == settings.Character) ?? CharacterBox.Items[0];
        ScaleBox.SelectedIndex = settings.Scale switch { 0.75 => 0, 1.0 => 1, 1.5 => 2, 2.0 => 3, _ => 1 };
        SpeedBox.SelectedIndex = settings.Speed switch { 0.5 => 0, 1.0 => 1, 1.5 => 2, 2.0 => 3, _ => 1 };
        DialogueBubblesBox.IsChecked = settings.DialogueBubbles;
        SpeechEnabledBox.IsChecked = settings.SpeechEnabled;
        SpeechEnabledBox.IsEnabled = persist;
        IdleChatterBox.IsChecked = settings.IdleChatter;
        QuietMinutes.Value = settings.QuietDefaultMinutes;
        DismissSeconds.Value = settings.ShutUpCooldownSeconds;
        QuietMinutes.IsEnabled = DismissSeconds.IsEnabled = persist;
        IdleIntervalBox.SelectedIndex = settings.IdleTalkIntervalSeconds switch { 60 => 1, 120 => 2, _ => 0 };
        BubbleDurationBox.SelectedIndex = settings.BubbleSeconds switch { 8 => 1, 12 => 2, _ => 0 };
        StagePosition.SelectedIndex = Math.Clamp(settings.SongPlace, 0, 2);
        MusicVolumeSlider.Value = settings.MusicVolume;
        VoiceBox.IsChecked = settings.VoiceEnabled;
        VoiceVolumeSlider.Value = Math.Clamp(settings.VoiceVolume, 0, 100);
        TutelSqueakBox.IsChecked = settings.TutelSqueak;
        NeoNeuronBox.Text = settings.VoiceName("Neuron", false);
        NeoEvilBox.Text = settings.VoiceName("Eviling", false);
        RecordingsBox.IsChecked = settings.UseRecordings;
        PersonalityBox.Text = settings.Personality;
        AddressStyleBox.IsEnabled = persist;
        AddressStyleBox.SelectedIndex = Enum.IsDefined(settings.AddressStyle) ? (int)settings.AddressStyle : 0;
        CustomAddressBox.Text = AddressPreferences.Clean(settings.CustomAddress);
        CustomAddressBox.IsEnabled = persist && AddressStyleBox.SelectedIndex == (int)AddressStyle.Custom;
        AddressStyleBox.SelectionChanged += (_, _) => CustomAddressBox.IsEnabled = persist && AddressStyleBox.SelectedIndex == (int)AddressStyle.Custom;
        _profiles = new(settings.Personas ?? new());
        PersonaText.IsReadOnly = ExamplesText.IsReadOnly = FactsText.IsReadOnly = !persist;
        DialogueGroup.IsEnabled = persist;
        ModelSourceBox.SelectedIndex = (int)settings.Model.Source;
        ModelChance.Value = settings.Model.Chance;
        PaidIdleBox.IsChecked = settings.Model.PaidIdle;
        TitleShareBox.IsChecked = settings.Model.ShareTitles;
        ModelNoticeBox.IsChecked = settings.Model.PauseNotices;
        ScreenLookBox.IsChecked = settings.Model.ScreenLook;
        VoiceServicesGroup.IsEnabled = persist;
        var service = settings.Services;
        EarPath.Text = service.EarFolder;
        NeoPath.Text = service.NeoFolder;
        NeoUrlBox.Text = service.NeoUrl;
        NeoExe.Text = service.Executable;
        NeoArgs.Text = service.Arguments;
        NeoWork.Text = service.WorkDir;
        NeoIdle.Text = service.IdleMinutes.ToString();
        BusyClipBox.IsChecked = service.ClipsWhenBusy;
        OllamaGroup.IsEnabled = persist;
        var local = settings.Ollama.Normalize();
        OllamaPort.Text = !string.IsNullOrEmpty(local.Address) ? local.Address : local.Port == 0 ? "" : local.Port.ToString();
        TextMinutesBox.Text = local.TextMinutes.ToString();
        VisionMinutesBox.Text = local.VisionMinutes.ToString();
        TextGpuBox.IsChecked = local.TextGpu;
        VisionGpuBox.IsChecked = local.VisionGpu;
        FactsText.Text = settings.SharedFacts;
        PersonaRole.ItemsSource = new[] { "Eviling", "Neuron", "Tuteling" };
        PersonaRole.SelectionChanged += (_, _) =>
        {
            StoreProfile();
            _editingRole = (string)PersonaRole.SelectedItem;
            var selected = _profiles.GetValueOrDefault(_editingRole) ?? new();
            PersonaText.Text = selected.Personality;
            ExamplesText.Text = selected.Examples;
        };
        PersonaRole.SelectedItem = PetResources.Speaker(settings.Character);
        EngineBox.SelectedIndex = settings.VoiceEngine switch { "CPU" => 1, "NeoTTS" => 2, "GPUWaveform" => 3, _ => 0 };
        VoiceFallbackBox.IsChecked = settings.UseWindowsVoiceFallback;
        NeoVoiceNames.IsEnabled = EngineBox.SelectedIndex == 2;
        EngineBox.SelectionChanged += (_, _) => NeoVoiceNames.IsEnabled = EngineBox.SelectedIndex == 2;
        MicAccessBox.IsEnabled = persist;
        DictationKeyBox.ItemsSource = DictationShortcut.Choices;
        DictationKeyBox.SelectedItem = DictationShortcut.Normalize(settings.DictationKey);
        DictationKeyBox.IsEnabled = persist;
        MicrophoneModeBox.SelectedIndex = Math.Clamp((int)settings.MicMode, 0, 4);
        void UpdateDesktopShortcut()
        {
            MicrophoneModeBox.IsEnabled = persist && MicAccessBox.SelectedIndex == 1;
            DesktopDictationBox.IsEnabled = persist && MicAccessBox.SelectedIndex == 1 && MicrophoneModeBox.SelectedIndex == 0 &&
                DictationShortcut.VirtualKey(DictationKeyBox.SelectedItem as string) != 0;
            if (!DesktopDictationBox.IsEnabled) DesktopDictationBox.IsChecked = false;
        }
        MicAccessBox.SelectionChanged += (_, _) => UpdateDesktopShortcut();
        DictationKeyBox.SelectionChanged += (_, _) => UpdateDesktopShortcut();
        MicrophoneModeBox.SelectionChanged += (_, _) => UpdateDesktopShortcut();
        MicAccessBox.SelectedIndex = settings.MicrophoneAccess switch { MicrophoneConsent.Allowed => 1, MicrophoneConsent.Denied => 2, _ => 0 };
        DesktopDictationBox.IsChecked = DesktopDictationBox.IsEnabled && settings.DesktopDictation;
        TypewriterBox.IsChecked = settings.Typewriter;
        FrameModeBox.SelectedIndex = Math.Clamp((int)settings.Frames, 0, 2);
        CaptionBox.IsChecked = settings.CaptionStyle;
        RoleColorBox.IsChecked = settings.RoleColors;
        ShadowBox.IsChecked = settings.CaptionShadow;
        FontBox.ItemsSource = System.Windows.Media.Fonts.SystemFontFamilies.Select(f => f.Source).Order().ToArray();
        FontBox.SelectedItem = settings.BubbleFont;
        if (FontBox.SelectedIndex < 0) FontBox.SelectedItem = "Segoe UI";
        TextSize.Value = settings.BubbleFontSize;
        TextWidth.Value = settings.BubbleWidth;
        TextGap.Value = settings.BubbleGap;
        TextOutline.Value = settings.CaptionOutline;
        BubbleOpacity.Value = settings.BubbleOpacity;
        TextColor.Text = settings.TextColor;
        AccentColor.Text = settings.AccentColor;
        FillColor.Text = settings.FillColor;
        BubbleInk.Text = settings.BubbleInk ?? settings.TextColor;
        BubbleBorder.Text = settings.BubbleBorder ?? settings.AccentColor;
        NeuroAccent.Text = settings.NeuroAccent;
        EvilAccent.Text = settings.EvilAccent;
        TutelAccent.Text = settings.TutelAccent;
        _tracks = tracks?.ToArray() ?? [];
        BirthdaySong.ItemsSource = _tracks.Select(path => System.IO.Path.GetFileNameWithoutExtension(path)).Prepend("No song").ToArray();
        BirthdaySong.SelectedIndex = Array.IndexOf(_tracks, settings.BirthdayTrack) + 1;
        SoloBox.IsChecked = settings.SingAlone;
        SoloSource.Items.Add("All local songs");
        SoloSource.Items.Add("Favourites");
        foreach (var list in settings.Playlists.Lists) SoloSource.Items.Add(list);
        if (settings.Playlists.Find(settings.Playlists.Source) is { } selected) SoloSource.SelectedItem = selected;
        else SoloSource.SelectedIndex = settings.SingFavourites ? 1 : 0;
        SoloInterval.Value = settings.SingAloneMinutes;
        AutoMusic.IsEnabled = persist;
        BirthdayBox.Text = settings.Birthday;
        SharedDesktop.IsEnabled = BirthdayCake.IsEnabled = NewYearBox.IsEnabled = QuoteBox.IsEnabled = persist;
        BirthdayCake.IsChecked = settings.ShowBirthdayCake;
        NewYearBox.IsChecked = settings.NewYearCountdown;
        QuoteBox.Text = settings.OwnQuotes;
        FileDropBox.IsChecked = settings.FileDrop;
        ReplayBox.IsChecked = settings.ReplayEnabled;
        PerformanceBox.IsChecked = settings.PerformanceMode;
        SmoothRenderingBox.IsChecked = settings.SmoothRendering;
        MuteBox.IsChecked = settings.Muted;
        LockBox.IsChecked = settings.RestWhenLocked;
        WeatherBox.IsChecked = settings.WeatherEnabled;
        WeatherTown.Text = settings.WeatherTown;
        ColdAt.Value = settings.WeatherCold;
        ScreenBox.ItemsSource = _screens.Select((s, i) => $"Screen {i+1} · {s.Bounds.Width} × {s.Bounds.Height}" +
            (s.Primary ? " (primary)" : "")).Prepend("Any screen").ToArray();
        _initialScreen = MonitorLayout.Find(settings.StayOnMonitor, Array.ConvertAll(_screens, MonitorLayout.From)) + 1;
        ScreenBox.SelectedIndex = _initialScreen;
        MultiscreenBox.IsChecked = settings.Multiscreen;
        MultiscreenBox.IsEnabled = ScreenBox.IsEnabled = persist;
        BedBox.ItemsSource = Enumerable.Range(0, 24).Select(h => $"{h:00}:00").Prepend("Off").ToArray();
        BedBox.SelectedIndex = Math.Clamp(settings.BedHour + 1, 0, 24);
        BedBox.IsEnabled = BirthdayBox.IsEnabled = persist;
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var micMode = _persist && MicAccessBox.SelectedIndex == 1 && MicrophoneModeBox.SelectedIndex is >= 0 and <= 4
            ? (MicrophoneMode)MicrophoneModeBox.SelectedIndex : MicrophoneMode.PushToTalk;
        if (_persist && micMode != MicrophoneMode.PushToTalk &&
            (micMode != _settings.MicMode || _settings.MicrophoneAccess != MicrophoneConsent.Allowed))
        {
            var detail = micMode == MicrophoneMode.ChatAutoSend
                ? "Recognized speech can send automatically to the focused chat, including its configured model provider. Existing typed drafts are never sent automatically."
                : micMode == MicrophoneMode.AlwaysUnslothAutoSend
                    ? "Listening continues while Evil Pet runs. Each recognized utterance is sent automatically only to the saved local Unsloth Studio model at 127.0.0.1:8888, even when no chat is open. Do not use this mode around people who have not agreed to be heard."
                : micMode == MicrophoneMode.AlwaysReview
                    ? "Listening continues while Evil Pet runs, even when no chat is open. Recognized speech opens a draft for review; it is not sent automatically."
                    : "Listening continues only while a chat is open and recognized speech is inserted for review.";
            if (System.Windows.MessageBox.Show(this,
                "Enable hands-free microphone listening? " + detail + " Audio is transcribed by local Whisper. A visible Stop mic control lets you switch off listening. Listening stops when Windows locks or the pet exits.",
                "Hands-free microphone", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        }
        int port = 0, textMinutes = 0, visionMinutes = 0;
        string? server = "";
        if (!string.IsNullOrWhiteSpace(OllamaPort.Text) && !int.TryParse(OllamaPort.Text, out port))
            server = ServiceAddress.Parse(OllamaPort.Text, true);
        if (_persist && (server == null || port is < 0 or > 65535 ||
                (port == 0 && server == "" && !string.IsNullOrWhiteSpace(OllamaPort.Text)) ||
            !int.TryParse(TextMinutesBox.Text, out textMinutes) || textMinutes is < 0 or > 1440 ||
            !int.TryParse(VisionMinutesBox.Text, out visionMinutes) || visionMinutes is < 0 or > 1440))
        {
            OllamaGroup.IsExpanded = true;
            System.Windows.MessageBox.Show(this, "In Chat, choose a port (1–65535), an HTTPS URL or a private network IP. Leave blank for automatic selection. Use 0 to 1440 minutes.");
            return;
        }
        if (_persist && WeatherBox.IsChecked == true && string.IsNullOrWhiteSpace(WeatherTown.Text))
        {
            System.Windows.MessageBox.Show(this, "Enter a town for weather outfits or turn weather off.");
            Pages.SelectedIndex = 5;
            WeatherTown.Focus();
            return;
        }
        string? birthday = PetEvents.Birthday(BirthdayBox.Text);
        if (birthday == null)
        {
            System.Windows.MessageBox.Show(this, "Enter a valid birthday as MM-DD or YYYY-MM-DD, or leave it blank.");
            Pages.SelectedIndex = 0;
            BirthdayBox.Focus();
            return;
        }
        foreach (var box in new[] { TextColor, AccentColor, FillColor, BubbleInk, BubbleBorder, NeuroAccent, EvilAccent, TutelAccent })
        {
            if (string.IsNullOrWhiteSpace(box.Text) || System.Text.RegularExpressions.Regex.IsMatch(box.Text.Trim(), "^#[0-9a-fA-F]{6}$")) continue;
            Pages.SelectedIndex = 2;
            System.Windows.MessageBox.Show(this, "Use a color such as #712B52 or leave the field blank.");
            box.Focus();
            return;
        }
        if (_persist)
        {
            int.TryParse(NeoIdle.Text, out int idle);
            var voice = new VoiceServices(EarPath.Text.Trim(), NeoPath.Text.Trim(), NeoUrlBox.Text.Trim(),
                NeoExe.Text.Trim(), NeoArgs.Text.Trim(), NeoWork.Text.Trim(), idle, BusyClipBox.IsChecked == true);
            if (voice.Validate() is string error)
            {
                Pages.SelectedIndex = 3;
                VoiceServicesGroup.IsExpanded = true;
                System.Windows.MessageBox.Show(this, error);
                return;
            }
            if (server is { Length: > 0 } && !ServerApproval.Confirm(this, "Ollama", server)) return;
            if (!ServerApproval.Confirm(this, "NeoTTS", ServiceAddress.Parse(voice.NeoUrl)!)) return;
            if (voice.Executable.Length > 0 && !NeoService.Approved(voice))
            {
                if (!System.IO.File.Exists(voice.Executable) || voice.WorkDir.Length > 0 && !System.IO.Directory.Exists(voice.WorkDir))
                {
                    System.Windows.MessageBox.Show(this, "Check the NeoTTS executable and working folder.");
                    return;
                }
                if (System.Windows.MessageBox.Show(this, $"Allow Evil Pet to start this program for speech?\n\n{voice.Executable}\n{voice.Arguments}\n{voice.WorkDir}",
                    "NeoTTS startup", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                try { NeoService.Approve(voice); }
                catch (Exception ex) { System.Windows.MessageBox.Show(this, ex.Message); return; }
            }
            _settings.Model = new((ModelSource)ModelSourceBox.SelectedIndex, (int)ModelChance.Value,
                PaidIdleBox.IsChecked == true, TitleShareBox.IsChecked == true, ModelNoticeBox.IsChecked == true,
                ScreenLookBox.IsChecked == true);
            _settings.Services = voice;
        }
        if (_persist) _settings.Ollama = new(port, TextGpuBox.IsChecked == true, textMinutes,
            VisionGpuBox.IsChecked == true, visionMinutes, server ?? "");
        if (_persist) _settings.TransientEffects = EffectsBox.IsChecked == true;
        if (_persist) _settings.Throwing = ThrowingBox.IsChecked == true;
        _settings.AutoSkits = AutoSkitsBox.IsChecked == true;
        _settings.AutoSplit = AutoSplitBox.IsChecked == true;
        _settings.AutoTransform = AutoTransformBox.IsChecked == true;
        _settings.OriginalDurations = OriginalDurationsBox.IsChecked == true;
        if (_persist && ActivityLevelBox.SelectedIndex is >= 0 and <= 2)
            _settings.ActivityLevel = (ActivityLevel)ActivityLevelBox.SelectedIndex;
        _settings.Frames = (FrameMode)FrameModeBox.SelectedIndex;
        _settings.CaptionStyle = CaptionBox.IsChecked == true;
        _settings.RoleColors = RoleColorBox.IsChecked == true;
        _settings.CaptionShadow = ShadowBox.IsChecked == true;
        _settings.BubbleFont = FontBox.SelectedItem as string ?? "Segoe UI";
        _settings.BubbleFontSize = (int)TextSize.Value;
        _settings.BubbleWidth = (int)TextWidth.Value;
        _settings.BubbleGap = (int)TextGap.Value;
        _settings.CaptionOutline = (int)TextOutline.Value;
        _settings.BubbleOpacity = (int)BubbleOpacity.Value;
        _settings.TextColor = TextColor.Text.Trim();
        _settings.AccentColor = AccentColor.Text.Trim();
        _settings.FillColor = FillColor.Text.Trim();
        _settings.BubbleInk = BubbleInk.Text.Trim();
        _settings.BubbleBorder = BubbleBorder.Text.Trim();
        _settings.NeuroAccent = NeuroAccent.Text.Trim();
        _settings.EvilAccent = EvilAccent.Text.Trim();
        _settings.TutelAccent = TutelAccent.Text.Trim();
        _settings.Birthday = birthday;
        _settings.BedHour = BedBox.SelectedIndex - 1;
        _settings.Typewriter = TypewriterBox.IsChecked == true;
        _settings.VoiceEngine = EngineBox.SelectedIndex switch { 1 => "CPU", 2 => "NeoTTS", 3 => "GPUWaveform", _ => "Windows" };
        _settings.UseWindowsVoiceFallback = VoiceFallbackBox.IsChecked == true;
        if (_persist) _settings.MicrophoneAccess = MicAccessBox.SelectedIndex switch
            { 1 => MicrophoneConsent.Allowed, 2 => MicrophoneConsent.Denied, _ => MicrophoneConsent.Ask };
        if (_persist) _settings.MicMode = micMode;
        if (_persist) _settings.DictationKey = DictationShortcut.Normalize(DictationKeyBox.SelectedItem as string);
        if (_persist) _settings.DesktopDictation = _settings.MicMode == MicrophoneMode.PushToTalk && _settings.MicrophoneAccess == MicrophoneConsent.Allowed &&
            DictationShortcut.VirtualKey(_settings.DictationKey) != 0 && DesktopDictationBox.IsChecked == true;
        _settings.Character = (string)((ComboBoxItem)CharacterBox.SelectedItem).Content!;
        _settings.RememberPositions = RememberBox.IsChecked == true;
        if (_persist) _settings.ChoosePetsOnStartup = ChoosePetsBox.IsChecked == true;
        _settings.SmoothScaling = SmoothScaleBox.SelectedIndex == 1;
        _settings.HqxScaling = SmoothScaleBox.SelectedIndex == 2;
        if (_persist)
        {
            _settings.AutoHeadRide = AutoHeadRideBox.IsChecked == true;
            _settings.AutoRps = AutoRpsBox.IsChecked == true;
            _settings.AutoLonelyDance = AutoLonelyBox.IsChecked == true;
        }
        _settings.AutoPlay = AutoPlayBox.IsChecked == true;
        if (_persist) _settings.ShellSlide = ShellBox.IsChecked == true;
        if (_persist) _settings.ThrowCollision = ThrowCollisionBox.IsChecked == true;
        _settings.Hearts = HeartsBox.IsChecked == true;
        _settings.EncoreCard = EncoreCardBox.IsChecked == true;
        _settings.SongSway = SongSwayBox.IsChecked == true;
        _settings.GlowSticks = GlowSticksBox.IsChecked == true;
        _settings.SongRide = SongRideBox.IsChecked == true;
        if (_persist) _settings.ConcertEffects = ConcertEffectsBox.IsChecked == true;
        _settings.ShowLamps = ShowLampsBox.IsChecked == true;
        _settings.MovingLights = MovingLightsBox.IsChecked == true;
        if (_persist) _settings.EvilPyrotechnics = PyroBox.IsChecked == true;
        _settings.Audience = AudienceBox.IsChecked == true;
        _settings.AutoQuiet = AutoQuietBox.IsChecked == true;
        _settings.QuietCpuPercent = (int)QuietCpuSlider.Value;
        _settings.QuietApplications = string.Join(", ", QuietRules.Names(QuietAppsBox.Text));
        if (_persist)
        {
            _settings.QuietFullscreen = FullscreenBox.IsChecked == true;
            _settings.QuietDefaultMinutes = (int)QuietMinutes.Value;
            _settings.ShutUpCooldownSeconds = (int)DismissSeconds.Value;
            _settings.LifeEnabled = LifeEnabledBox.IsChecked == true;
            _settings.TemporaryClones = ClonesBox.IsChecked == true;
            _settings.KeepSplits = KeepSplitsBox.IsChecked == true;
            _settings.CloneSeconds = (int)CloneSecondsSlider.Value;
            _settings.MaxClones = (int)MaxClonesSlider.Value;
            _settings.LonelyMinutes = (int)LonelyMinutesSlider.Value;
            _settings.SulkThrows = (int)SulkThrowsSlider.Value;
            _settings.SulkWindowSeconds = (int)SulkWindowSecondsSlider.Value;
            _settings.SulkSeconds = (int)SulkSecondsSlider.Value;
            _settings.SquabblePerHour = (int)SquabblePerHourSlider.Value;
            _settings.AwayMinutes = (int)AwayMinutesSlider.Value;
            _settings.DetectBusy = DetectBusyBox.IsChecked == true;
            _settings.CheckBusyApps = CheckAppsBox.IsChecked == true;
            _settings.CheckBusyPorts = CheckPortsBox.IsChecked == true;
            _settings.IgnoredBusyApps = string.Join(", ", QuietRules.Names(IgnoredAppsBox.Text));
            _settings.QuietServicePorts = string.Join(", ", QuietRules.ServicePorts(ServicePortsBox.Text));
            _settings.AutoGpuQuiet = AutoGpuQuietBox.IsChecked == true;
            _settings.QuietGpuPercent = (int)QuietGpuSlider.Value;
            _settings.QuietRunningApplications = string.Join(", ", QuietRules.Names(QuietRunningAppsBox.Text));
        }
        _settings.MusicDance = MusicDanceBox.IsChecked == true;
        _settings.MilestoneCards = MilestoneBox.IsChecked == true;
        if (_persist)
        {
            _settings.DiaryEnabled = DiaryEnabledBox.IsChecked == true;
            _settings.CookieBankEnabled = CookieBankEnabledBox.IsChecked == true;
            _settings.CookiesEnabled = CookiesEnabledBox.IsChecked == true;
        }
        _settings.AwayGreetings = AwayBox.IsChecked == true;
        _settings.SocialChatter = SocialBox.IsChecked == true;
        if (_persist) _settings.SocialReplyChance = (int)SocialChanceSlider.Value;
        _settings.PokeReactions = PokeBox.IsChecked == true;
        _settings.SwitchReactions = SwitchBox.IsChecked == true;
        _settings.TopicChance = (int)TopicSlider.Value;
        _settings.ExcludedTitles = ExcludeBox.Text.Trim();
        _settings.WindowComments = WindowCommentsBox.IsChecked == true;
        if (_persist)
        {
            _settings.SitOnUi = LedgesBox.IsChecked == true;
            _settings.SitInGames = GameEdgesBox.IsChecked == true;
            _settings.SitInWindows = WindowEdgesBox.IsChecked == true;
            _settings.RemindersEnabled = RemindersBox.IsChecked == true;
            _settings.RemindSound = ChimeBox.IsChecked == true;
        }
        _settings.Scale = ScaleBox.SelectedIndex switch { 0 => 0.75, 1 => 1.0, 2 => 1.5, 3 => 2.0, _ => 1.0 };
        _settings.Speed = SpeedBox.SelectedIndex switch { 0 => 0.5, 1 => 1.0, 2 => 1.5, 3 => 2.0, _ => 1.0 };
        _settings.DialogueBubbles = DialogueBubblesBox.IsChecked == true;
        if (_persist) _settings.SpeechEnabled = SpeechEnabledBox.IsChecked == true;
        _settings.IdleChatter = IdleChatterBox.IsChecked == true;
        _settings.IdleTalkIntervalSeconds = IdleIntervalBox.SelectedIndex switch { 1 => 60, 2 => 120, _ => 25 };
        _settings.BubbleSeconds = BubbleDurationBox.SelectedIndex switch { 1 => 8, 2 => 12, _ => 4 };
        _settings.SongPlace = StagePosition.SelectedIndex;
        _settings.MusicVolume = (int)MusicVolumeSlider.Value;
        _settings.VoiceEnabled = VoiceBox.IsChecked == true;
        _settings.VoiceVolume = (int)VoiceVolumeSlider.Value;
        _settings.TutelSqueak = TutelSqueakBox.IsChecked == true;
        _settings.NeoTtsVoiceNeuron = string.IsNullOrWhiteSpace(NeoNeuronBox.Text) ? "neuro" : NeoNeuronBox.Text.Trim();
        _settings.NeoTtsVoiceEviling = string.IsNullOrWhiteSpace(NeoEvilBox.Text) ? "evil" : NeoEvilBox.Text.Trim();
        _settings.UseRecordings = RecordingsBox.IsChecked == true;
        _settings.Personality = PersonalityBox.Text.Trim();
        if (_persist)
        {
            _settings.AddressStyle = (AddressStyle)Math.Clamp(AddressStyleBox.SelectedIndex, 0, (int)AddressStyle.Custom);
            _settings.CustomAddress = AddressPreferences.Clean(CustomAddressBox.Text);
        }
        if (_persist)
        {
            _settings.Karaoke = CatalogBox.IsChecked == true;
            _settings.KaraokeChat = _settings.Karaoke && CatalogChatBox.IsChecked == true;
            _settings.KaraokeManualDownload = _settings.Karaoke && CatalogDownloadBox.IsChecked == true;
            _settings.KaraokeDelete = CleanupBox.IsChecked == true;
            _settings.SongCounts = SongCountsBox.IsChecked == true;
            _settings.SongOffers = SongOffersBox.IsChecked == true;
            _settings.SingAlone = SoloBox.IsChecked == true;
            _settings.SingAloneMinutes = (int)SoloInterval.Value;
            _settings.SingFavourites = SoloSource.SelectedIndex == 1;
            _settings.Playlists.Source = (SoloSource.SelectedItem as SongList)?.Name ?? "";
            _settings.BirthdayTrack = BirthdaySong.SelectedIndex > 0 ? _tracks[BirthdaySong.SelectedIndex - 1] : "";
            _settings.Muted = MuteBox.IsChecked == true;
            _settings.FileDrop = FileDropBox.IsChecked == true;
            _settings.ReplayEnabled = ReplayBox.IsChecked == true;
            _settings.PerformanceMode = PerformanceBox.IsChecked == true;
            _settings.SmoothRendering = SmoothRenderingBox.IsChecked == true;
            _settings.RestWhenLocked = LockBox.IsChecked == true;
            // Saving unrelated preferences while unplugged must not erase a secondary pin.
            if (ScreenBox.SelectedIndex != _initialScreen)
                _settings.StayOnMonitor = ScreenBox.SelectedIndex > 0 ? MonitorLayout.From(_screens[ScreenBox.SelectedIndex - 1]).Key : "";
            _settings.Multiscreen = MultiscreenBox.IsChecked == true;
            _settings.WeatherEnabled = WeatherBox.IsChecked == true;
            _settings.WeatherTown = WeatherTown.Text.Trim();
            _settings.WeatherCold = (int)ColdAt.Value;
            _settings.OwnQuotes = QuoteBox.Text.Trim();
            _settings.NewYearCountdown = NewYearBox.IsChecked == true;
            _settings.ShowBirthdayCake = BirthdayCake.IsChecked == true;
            StoreProfile();
            _settings.Personas = _profiles;
            _settings.SharedFacts = FactsText.Text.Trim();
        }
        if (_persist) _settings.Save();
        _onSave(_settings);
        Close();
    }

    private async void OnCheckVoiceService(object sender, RoutedEventArgs e)
    {
        if (EngineBox.SelectedIndex is not (1 or 2 or 3))
        {
            VoiceServiceStatus.Text = "Windows speech is not a Neuro or Evil character voice. Recorded lines can still be used.";
            return;
        }
        bool cpu = EngineBox.SelectedIndex is 1 or 3;
        VoiceCheckButton.IsEnabled = false;
        VoiceServiceStatus.Text = "Checking the selected local service...";
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(cpu ? 95 : 4));
            if (!cpu && ServiceAddress.Parse(NeoUrlBox.Text) is string address &&
                !ServerApproval.Confirm(this, "NeoTTS", address)) return;
            var voices = cpu ? await SpeechServices.EnsureCpuReady(timeout.Token) :
                await SpeechServices.AvailableVoices(false, timeout.Token, address: NeoUrlBox.Text);
            var selected = cpu ? new[] { "neuro", "evil" } : new[] {
                string.IsNullOrWhiteSpace(NeoNeuronBox.Text) ? "neuro" : NeoNeuronBox.Text.Trim(),
                string.IsNullOrWhiteSpace(NeoEvilBox.Text) ? "evil" : NeoEvilBox.Text.Trim() };
            var missing = selected.Distinct(StringComparer.OrdinalIgnoreCase).Where(n => !voices.Contains(n, StringComparer.OrdinalIgnoreCase)).ToArray();
            VoiceServiceStatus.Text = missing.Length == 0 ? EngineBox.SelectedIndex == 3
                ? "Character voices available. GPU waveform uses a free NVIDIA GPU when supported; otherwise CPU."
                : "Both character voice names are available. Sound quality has not been tested."
                : $"Missing voice(s): {string.Join(", ", missing)}. Check the optional service installation.";
        }
        catch
        {
            VoiceServiceStatus.Text = "Check the selected local voice address and make sure the service is running.";
        }
        finally { VoiceCheckButton.IsEnabled = true; }
    }

    private void OnOpenMicrophoneSettings(object sender, RoutedEventArgs e) => SpeechServices.OpenMicrophoneSettings(this);

    private void OnCancel(object sender, RoutedEventArgs e) => Close();
}
