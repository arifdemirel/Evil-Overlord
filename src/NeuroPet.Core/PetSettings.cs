// Persisted locally (settings.json next to the executable). Strictly local.
using System.IO;
using System.Text.Json;

namespace NeuroPet.Core;

public enum FrameMode { Smooth, WalkingOnly, Original }

public enum MicrophoneConsent { Ask, Allowed, Denied }
public enum MicrophoneMode { PushToTalk, ChatReview, ChatAutoSend, AlwaysReview, AlwaysUnslothAutoSend }
public enum AddressStyle { RememberedName, Original, Swarm, Boss, Human, Custom }

public sealed record PetPlace(string Character, string Monitor, double X, double Y, string Accessory, bool Climbing);

public sealed class PetSettings
{
    public string Character { get; set; } = "Eviling";
    public double Scale { get; set; } = 1.0;
    public double Speed { get; set; } = 1.0;
    public ActivityLevel ActivityLevel { get; set; } = ActivityLevel.Normal;
    public bool ThrowCollision { get; set; } = true;
    public List<string> AdditionalCharacters { get; set; } = new();
    public bool IdleChatter { get; set; } = true;
    public bool SpeechEnabled { get; set; } = true;
    public bool LifeEnabled { get; set; } = true;
    public bool DialogueBubbles { get; set; } = true;
    public int IdleTalkIntervalSeconds { get; set; } = 25;
    public int BubbleSeconds { get; set; } = 4;
    public int MusicVolume { get; set; } = 100;
    public bool VoiceEnabled { get; set; } = true;
    // One-time migration marker: installs saved before the VoiceEnabled default
    // flipped to true keep the old false in settings.json, which the installer
    // deliberately preserves on upgrade. Flip it once, then respect user choice.
    public bool VoiceDefaultMigrated { get; set; }
    public int VoiceVolume { get; set; } = 80;
    public bool TutelSqueak { get; set; } = true;
    public string NeoTtsVoiceNeuron { get; set; } = "neuro";
    public string NeoTtsVoiceEviling { get; set; } = "evil";
    public string VoiceName(string character, bool cpu)
    {
        bool evil = PetResources.Speaker(character) == "Eviling";
        string fallback = evil ? "evil" : "neuro";
        string? configured = evil ? NeoTtsVoiceEviling : NeoTtsVoiceNeuron;
        return cpu || string.IsNullOrWhiteSpace(configured) ? fallback : configured.Trim();
    }
    public VoiceServices Services { get; set; } = new();
    public bool UseRecordings { get; set; } = true;
    public bool NewYearCountdown { get; set; } = true;
    public int LastNewYear { get; set; }
    public int NewYearTold { get; set; }
    public bool ShowBirthdayCake { get; set; } = true;
    public int LastCakeYear { get; set; }
    public bool Muted { get; set; }
    public bool PerformanceMode { get; set; }
    public bool SmoothRendering { get; set; } = true;
    public string NewsSeen { get; set; } = "";
    public bool FileDrop { get; set; } = true;
    public bool ReplayEnabled { get; set; } = true;
    public bool RestWhenLocked { get; set; } = true;
    public string StayOnMonitor { get; set; } = "";
    public bool Multiscreen { get; set; } = true;
    public string OwnQuotes { get; set; } = "";
    public bool WeatherEnabled { get; set; }
    public string WeatherTown { get; set; } = "";
    public int WeatherCold { get; set; } = 14;
    public bool? Umbrella { get; set; }
    public string Birthday { get; set; } = "";
    public int BedHour { get; set; } = -1;
    public bool Typewriter { get; set; }
    public FrameMode Frames { get; set; }
    public bool CaptionStyle { get; set; }
    public bool RoleColors { get; set; } = true;
    public bool CaptionShadow { get; set; } = true;
    public string BubbleFont { get; set; } = "Segoe UI";
    public int BubbleFontSize { get; set; } = 13;
    public int BubbleWidth { get; set; } = 212;
    public int BubbleGap { get; set; } = 4;
    public int CaptionOutline { get; set; } = 3;
    public int BubbleOpacity { get; set; } = 100;
    public string TextColor { get; set; } = "";
    public string AccentColor { get; set; } = "";
    public string FillColor { get; set; } = "";
    public string? BubbleInk { get; set; }
    public string? BubbleBorder { get; set; }
    public string NeuroAccent { get; set; } = "";
    public string EvilAccent { get; set; } = "";
    public string TutelAccent { get; set; } = "";
    public string VoiceEngine { get; set; } = "Windows";
    public bool UseWindowsVoiceFallback { get; set; } = true;
    public bool DesktopDictation { get; set; }
    public string DictationKey { get; set; } = "F8";
    public MicrophoneConsent MicrophoneAccess { get; set; } = MicrophoneConsent.Ask;
    public MicrophoneMode MicMode { get; set; } = MicrophoneMode.PushToTalk;
    public string Personality { get; set; } = "";
    public AddressStyle AddressStyle { get; set; }
    public string CustomAddress { get; set; } = "";
    public Dictionary<string, PetPersona> Personas { get; set; } = new();
    public string SharedFacts { get; set; } = "";
    public PetPersona Persona(string name) => Personas?.GetValueOrDefault(PetResources.Speaker(name)) ?? new();
    public string Accessory { get; set; } = "auto";
    public bool TransientEffects { get; set; } = true;
    public bool Throwing { get; set; } = true;
    public bool AutoWindowThrows { get; set; }
    public bool Climbing { get; set; } = true;
    public List<PetPlace> Places { get; set; } = new();
    public bool RememberPositions { get; set; } = true;
    public int QuietDefaultMinutes { get; set; } = 30;
    public int ShutUpCooldownSeconds { get; set; } = 30;
    public bool PokeReactions { get; set; } = true;
    public bool SwitchReactions { get; set; }
    public int TopicChance { get; set; } = 25;
    public string ExcludedTitles { get; set; } = "";
    public bool WindowComments { get; set; }
    public bool SitOnUi { get; set; }
    public bool SitInGames { get; set; }
    public bool SitInWindows { get; set; }
    public bool ClickThrough { get; set; }
    public bool GameMode { get; set; }
    public bool ChoosePetsOnStartup { get; set; }
    public bool HqxScaling { get; set; }
    public bool SmoothScaling { get; set; }

    public List<string> StartupRoster(IReadOnlyList<string> available)
    {
        var names = available.ToDictionary(name => name, StringComparer.OrdinalIgnoreCase);
        var chosen = new List<string>();
        foreach (var role in new[] { Character }.Concat(AdditionalCharacters ?? []))
            if (role != null && names.TryGetValue(role, out var name)) chosen.Add(name);
        if (chosen.Count == 0 && available.Count != 0) chosen.Add(available[0]);
        return chosen;
    }
    public bool RemindersEnabled { get; set; } = true;
    public bool RemindSound { get; set; } = true;

    public bool CanChime(bool blocked) => RemindSound && !Muted && !blocked;
    public bool SocialChatter { get; set; } = true;
    public int SocialReplyChance { get; set; } = 40;
    public int SongPlace { get; set; }
    public bool ShellSlide { get; set; } = true;
    public bool Hearts { get; set; } = true;
    public bool TemporaryClones { get; set; } = true;
    public bool KeepSplits { get; set; }
    public int CloneSeconds { get; set; } = 60;
    public int MaxClones { get; set; } = 3;
    public int LonelyMinutes { get; set; } = 10;
    public int SulkThrows { get; set; } = 3;
    public int SulkWindowSeconds { get; set; } = 120;
    public int SulkSeconds { get; set; } = 90;
    public int SquabblePerHour { get; set; } = 3;
    public int AwayMinutes { get; set; } = 5;
    public int LonelySeconds => Math.Clamp(LonelyMinutes, 1, 60) * 60;
    public bool AutoSkits { get; set; } = true;
    public bool AutoSplit { get; set; }
    public bool AutoTransform { get; set; }
    public bool OriginalDurations { get; set; }
    public bool AutoLonelyDance { get; set; } = true;
    public bool AutoHeadRide { get; set; } = true;
    public bool AutoRps { get; set; } = true;
    public bool AutoPlay { get; set; } = true;
    public bool Karaoke { get; set; }
    public bool KaraokeChat { get; set; }
    public bool KaraokeManualDownload { get; set; }
    public bool KaraokeDelete { get; set; }
    public bool SongCounts { get; set; } = true;
    public bool SongOffers { get; set; } = true;
    public bool EncoreCard { get; set; } = true;
    public bool SongSway { get; set; } = true;
    public bool ShowLamps { get; set; } = true;
    public bool MovingLights { get; set; } = true;
    public bool EvilPyrotechnics { get; set; } = true;
    public bool GlowSticks { get; set; } = true;
    public bool SongRide { get; set; } = true;
    public bool Audience { get; set; } = true;
    public bool DetectBusy { get; set; } = true;
    public bool CheckBusyApps { get; set; } = true;
    public bool CheckBusyPorts { get; set; } = true;
    public string IgnoredBusyApps { get; set; } = "";
    public bool AutoQuiet { get; set; }
    public bool? QuietFullscreen { get; set; }
    public string QuietServicePorts { get; set; } = "";
    public int QuietCpuPercent { get; set; } = 85;
    public string QuietApplications { get; set; } = "";
    public bool AutoGpuQuiet { get; set; }
    public int QuietGpuPercent { get; set; } = 90;
    public string QuietRunningApplications { get; set; } = "";
    public bool SingAlone { get; set; }
    public bool SingFavourites { get; set; }
    public LocalPlaylists Playlists { get; set; } = new();
    public int SingAloneMinutes { get; set; } = 45;
    public string BirthdayTrack { get; set; } = "";
    public bool MusicDance { get; set; }
    public bool DiaryEnabled { get; set; } = true;
    public bool CookieBankEnabled { get; set; } = true;
    public bool CookiesEnabled { get; set; } = true;
    public bool MilestoneCards { get; set; } = true;
    public bool AwayGreetings { get; set; } = true;
    public bool ConcertEffects { get; set; } = true;
    public bool StageLights { get; set; } = true;
    public bool Captions { get; set; } = true;
    public bool Shuffle { get; set; }
    public int RepeatMode { get; set; }
    public string LocalModelName { get; set; } = "";
    public DialogueModel Model { get; set; } = new();
    public OllamaOptions Ollama { get; set; } = new();
    public string VisionModelName { get; set; } = "";

    // Vision is only selected for the explicitly requested, single-message screen context.
    public static string SelectLocalRequestModel(string? textModel, string? visionModel, bool includeScreen) =>
        includeScreen && !string.IsNullOrWhiteSpace(visionModel) ? visionModel.Trim() : (textModel ?? "").Trim();
    public string UnslothModelName { get; set; } = "";

    public static string DefaultPath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.json");

    public static PetSettings Load(string? path = null)
    {
        try
        {
            var file = path ?? DefaultPath;
            if (File.Exists(file))
            {
                var settings = JsonSerializer.Deserialize<PetSettings>(File.ReadAllText(file)) ?? new PetSettings();
                if (Deployment.AssetPack.IsExcludedCharacter(settings.Character))
                {
                    settings.Character = "Eviling";
                    // Keep the primary slot so the other pets retain their saved positions.
                    if (settings.Places is [PetPlace first, ..] && Deployment.AssetPack.IsExcludedCharacter(first.Character))
                        settings.Places[0] = first with { Character = settings.Character };
                }
                settings.AdditionalCharacters?.RemoveAll(Deployment.AssetPack.IsExcludedCharacter);
                settings.Places?.RemoveAll(place => Deployment.AssetPack.IsExcludedCharacter(place?.Character));
                if (settings.Services == null || settings.Services.Validate() != null) settings.Services = new();
                if (settings.Model == null || !Enum.IsDefined(settings.Model.Source)) settings.Model = new();
                settings.Playlists ??= new();
                settings.Ollama = (settings.Ollama ?? new()).Normalize();
                settings.Playlists.Normalize();
                if (!settings.VoiceDefaultMigrated)
                {
                    settings.VoiceEnabled = true;
                    settings.VoiceDefaultMigrated = true;
                    settings.Save(file);
                }
                return settings;
            }
        }
        catch { /* corrupt settings -> defaults */ }
        return new PetSettings();
    }

    public void Save(string? path = null)
    {
        // Any persisted state counts as migrated, so a deliberate later
        // disable of voice is never flipped back by the one-time migration.
        VoiceDefaultMigrated = true;
        try { File.WriteAllText(path ?? DefaultPath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true })); } catch { }
    }
}
