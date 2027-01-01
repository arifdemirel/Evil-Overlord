using Microsoft.Win32;
using NeuroPet.Core;
using System.Net.Http;
using System.Windows;
using System.Windows.Media;
using Screen = System.Windows.Forms.Screen;
using Point = System.Windows.Point;

namespace NeuroPet.App;

public partial class MainWindow
{
    private static readonly QuoteBook Quotes = new();
    private static readonly HttpClient Forecast = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 65536 };
    private LocalWeather? _weather;
    private string _town = "", _weatherNote = "Weather outfits are off.";
    private CancellationTokenSource? _lookup;
    private DateTime _nextWeather, _nextScreenCheck;
    private static bool _locked;
    private static Screen? _fixedScreen;
    private bool Resting => _locked && Primary._settings.RestWhenLocked;

    private void WatchSession()
    {
        SystemEvents.SessionSwitch += SessionChanged;
        SystemEvents.DisplaySettingsChanged += DisplaysChanged;
        Closed += (_, _) =>
        {
            SystemEvents.SessionSwitch -= SessionChanged;
            SystemEvents.DisplaySettingsChanged -= DisplaysChanged;
            _lookup?.Cancel();
        };
    }

    private void SessionChanged(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is not (SessionSwitchReason.SessionLock or SessionSwitchReason.SessionUnlock)) return;
        if (!Dispatcher.HasShutdownStarted)
            Dispatcher.InvokeAsync(() => { if (IsLoaded) SetSessionLocked(e.Reason == SessionSwitchReason.SessionLock); });
    }

    internal void SetSessionLocked(bool locked)
    {
        _locked = locked;
        Primary._handsFree?.Refresh();
        if (locked) CancelSongLookup();
        if (locked) Primary._desktop.ListenForMusic(false);
        if (locked) foreach (var pet in Pets)
        {
            pet._recentTopic.Clear();
            pet._chat?.CancelDictation?.Invoke();
        }
        UpdateDictationKey();
        ApplySharedSettings();
    }

    private string ToggleShared(bool mute)
    {
        var shared = Primary._settings;
        if (mute) shared.Muted = !shared.Muted;
        else shared.PerformanceMode = !shared.PerformanceMode;
        shared.Save();
        Primary.ApplySharedSettings();
        return mute ? (shared.Muted ? "Muted." : "Sound on.") :
            (shared.PerformanceMode ? EventLine("perf.on", "Performance mode on.") : EventLine("perf.off", "Performance mode off."));
    }

    internal void ApplySpeechPreference(bool enabled)
    {
        Primary._settings.SpeechEnabled = enabled;
        if (enabled) return;
        _conversation = null;
        _interjection = null;
        foreach (var pet in Pets)
        {
            pet._speechGeneration++;
            pet.StopVoice();
            if (pet._captionTiming?.Dialogue == true) pet.Bubble.Visibility = Visibility.Collapsed;
            if (pet._offeredPath != null) pet.CancelSongPrompt();
        }
    }

    internal void ApplyLifePreference(bool enabled)
    {
        Primary._settings.LifeEnabled = enabled;
        foreach (var pet in Pets)
        {
            if (!enabled && pet._mascot.LifeEnabled) pet._life.ClearSulk();
            pet._mascot.LifeEnabled = enabled;
        }
        if (!enabled && _conversation?.Automatic == true) _conversation = null;
    }

    internal bool DiaryRecordingEnabled => Journal.RecordingEnabled;

    internal void ApplyDiaryPreference(bool enabled)
    {
        Primary._settings.DiaryEnabled = enabled;
        if (Journal.RecordingEnabled == enabled) return;
        Memory.SetDiaryRecording(enabled, DateTimeOffset.Now);
        Primary._activeSeconds = 0;
        SaveMemory();
    }

    internal bool CookieBankEnabled => Journal.BankEnabled;

    internal void ApplyCookieBankPreference(bool enabled)
    {
        Primary._settings.CookieBankEnabled = enabled;
        Journal.BankEnabled = enabled && CookiesOn;
        if (!Journal.BankEnabled) _askedUntil = default;
    }

    private static bool CookiesOn => Primary._settings.CookiesEnabled;
    internal bool CookiesEnabled => CookiesOn;

    internal void ApplyCookiesPreference(bool enabled)
    {
        Primary._settings.CookiesEnabled = enabled;
        ApplyCookieBankPreference(Primary._settings.CookieBankEnabled);
        if (enabled)
        {
            foreach (var pet in Pets)
                if (pet._betBox != null) pet._betBox.IsEnabled = pet._waiting == null;
            return;
        }
        foreach (var pet in Pets.ToArray())
        {
            if (pet._match?.Wager == true || pet._waiting?.Wager == true) pet.CancelRps();
            pet._stakeUntil = default;
            if (pet._betBox != null) { pet._betBox.IsChecked = false; pet._betBox.IsEnabled = false; }
            pet._shareWith?.StopSnackRun();
            if (pet._meal != null || pet._mascot.Meal != null)
            {
                pet.ClearMeal();
                if (pet._mascot.Meal != null) pet._mascot.Sit();
            }
            if (pet._pursued != null) { pet._pursued = null; pet._mascot.StopCookieChase(); }
            if (!_snackClaims.Any(c => c.Value == pet && c.Key.Kind != Treat.Cookie)) pet.StopSnackRun();
        }
        foreach (var item in _snackClaims.Keys.Where(c => c.Kind == Treat.Cookie).ToArray()) _snackClaims.Remove(item);
        foreach (var cookie in LooseCookies.ToArray()) cookie.Close();
        foreach (var pile in Piles.ToArray()) pile.Close();
    }

    internal static int RenderInterval(bool smooth, bool performance, bool resting) =>
        resting ? 500 : performance || !smooth ? 40 : 16;

    internal int RenderIntervalMilliseconds => (int)_animation.Interval.TotalMilliseconds;

    internal void ApplyRenderingPreference(bool smooth)
    {
        var shared = Primary._settings;
        shared.SmoothRendering = smooth;
        var interval = TimeSpan.FromMilliseconds(RenderInterval(smooth, shared.PerformanceMode, Resting));
        foreach (var pet in Pets)
        {
            if (pet._animation.Interval == interval) continue;
            pet._animation.Interval = interval;
            pet._last = DateTime.Now;
        }
    }

    private void ApplySharedSettings()
    {
        ApplySpeechPreference(_settings.SpeechEnabled);
        ApplyLifePreference(_settings.LifeEnabled);
        ApplyDiaryPreference(_settings.DiaryEnabled);
        ApplyCookiesPreference(_settings.CookiesEnabled);
        ApplyRenderingPreference(_settings.SmoothRendering);
        bool performance = _settings.PerformanceMode;
        if (performance || !_settings.ReplayEnabled || _locked) _replay.Clear();
        if (Resting || performance || !_settings.SitOnUi) ResetLedges();
        if (Resting) { _lookup?.Cancel(); _nextWeather = default; EndCelebration(); EndAllHiding(); }
        foreach (var p in Pets)
        {
            p._mascot.ScanWindows = !Resting && !performance && !_gameMode && !_busy;
            p._last = DateTime.Now;
            if (Resting || _settings.Muted) p.StopVoice();
            if (Resting || _locked) { p.CancelClicks(); p.CancelSongPrompt(); }
            if (p._songPlayer != null) p._songPlayer.Volume = Resting || _settings.Muted ? 0 : p._settings.MusicVolume;
            if ((Resting || _settings.Muted) && p._mascot.IsSinging) p.StopSong();
            if (Resting) { p.Bubble.Visibility = Visibility.Collapsed; p._diaryCard?.Close(); }
        }
        UpdateScreen();
        UpdateWeather();
    }

    private int _displayRevision;

    private void DisplaysChanged(object? sender, EventArgs args)
    {
        if (!Dispatcher.HasShutdownStarted)
            Dispatcher.InvokeAsync(RefreshDisplayLayout);
    }

    private async void RefreshDisplayLayout()
    {
        if (!IsLoaded) return;
        int revision = ++_displayRevision;
        UpdateScreen();
        // A display event can precede the taskbar's final work area or the
        // refreshed WinForms screen list. Coalesce follow-ups during hotplug.
        for (int attempt = 0; attempt < 2; attempt++)
        {
            await Task.Delay(attempt == 0 ? 250 : 750);
            if (!IsLoaded || revision != _displayRevision || Dispatcher.HasShutdownStarted) return;
            UpdateScreen();
        }
    }

    internal void UpdateScreen() => UpdateScreen(Screen.AllScreens);

    internal void UpdateScreen(Screen[] screens)
    {
        _nextScreenCheck = DateTime.Now.AddSeconds(3);
        if (screens.Length == 0) return; // Windows can report a transient empty topology.
        _fixedScreen = MonitorLayout.Resolve(_settings.StayOnMonitor, screens);
        foreach (var pet in Pets)
        {
            if (pet._dragging) continue;
            var dpi = VisualTreeHelper.GetDpi(pet);
            var previous = pet._mascot.WorkArea;
            var screen = _fixedScreen ?? BestRemainingScreen(previous, dpi, screens);
            var area = ScreenArea(screen, dpi);
            if (previous == area) continue;
            pet.EndHiding();
            pet._mascot.WorkArea = area;
            double fraction = previous.Width > 0 ? (pet._mascot.Anchor.X - previous.Left) / previous.Width : .5;
            pet._mascot.Anchor = new Point(area.Left + area.Width * Math.Clamp(fraction, .05, .95), area.Bottom);
            if (!pet._mascot.IsSinging) pet._mascot.Sit();
        }
    }

    private static Screen BestRemainingScreen(Rect previous, DpiScale dpi, Screen[] screens)
    {
        var best = Array.Find(screens, s => s.Primary) ?? screens[0];
        double most = 0;
        foreach (var screen in screens)
        {
            var area = ScreenArea(screen, dpi);
            if (area == previous) return screen;
            var overlap = Rect.Intersect(previous, area);
            if (overlap.IsEmpty || overlap.Width * overlap.Height <= most) continue;
            most = overlap.Width * overlap.Height;
            best = screen;
        }
        return best;
    }

    private async void UpdateWeather()
    {
        string town = _settings.WeatherEnabled ? _settings.WeatherTown?.Trim() ?? "" : "";
        if (town != _town)
        {
            _lookup?.Cancel();
            _town = town;
            _weather = null;
            _weatherNote = "Weather outfits are off.";
            _nextWeather = default;
        }
        if (town.Length == 0 || Resting || DateTime.UtcNow < _nextWeather) return;
        _nextWeather = DateTime.UtcNow.AddMinutes(30);
        _weatherNote = "Checking the weather…";
        using var source = _lookup = new CancellationTokenSource();
        try
        {
            var weather = await LocalWeather.Read(town, Forecast, source.Token);
            if (source.IsCancellationRequested) return;
            string Condition(LocalWeather value) => value.Snow ? "snow" : value.Rain ? "rain" :
                value.Scarf(_settings.WeatherCold) ? "cold" : "fine";
            string? previous = _weather == null ? null : Condition(_weather);
            string current = Condition(weather);
            _weather = weather;
            if (previous != current && (current != "fine" || previous == "rain") && IsVisible &&
                !_paused && !_gameMode && !_busy && !IsHiding && !Memory.Silent(DateTimeOffset.Now))
                ShowBubble(EventLine("weather." + current, weather.Description), dialogue: true);
            _weatherNote = weather.Description + " · Open-Meteo";
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or ArgumentException
            or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            if (source.IsCancellationRequested) return;
            _weather = null;
            _weatherNote = ex is ArgumentException ? "Check your town in Settings." : "Weather unavailable. I'll retry later.";
        }
        finally { if (_lookup == source) _lookup = null; }
    }

    private string UmbrellaMode(bool? up)
    {
        Primary._settings.Umbrella = up;
        Primary._settings.Save();
        return up switch { true => "Umbrellas up!", false => "Umbrellas away.", _ => "Umbrellas follow the weather." };
    }

    private string? PickQuote() => Quotes.Pick(Primary._settings.OwnQuotes, _mascot.CharacterName);
    private void SayIdle(string category, bool allowModel = true)
    {
        if (!DialogueAllowed) return;
        if (allowModel && TryModelIdle(category)) return;
        if (TryFriendlyChat(category.StartsWith("desktop.", StringComparison.Ordinal) ? category : null)) return;
        if (Random.Shared.NextDouble() < .12 && TryOfferSong()) return;
        if (Random.Shared.NextDouble() < .14 && PickQuote() is string quote) Respond(quote);
        else
        {
            string? today = _life.Sulking(DateTimeOffset.Now) ? null :
                Occasions.Idle(DateTime.Now, Primary._settings.Birthday, Affinity, Random.Shared.NextDouble(),
                    key => Dialogue.HasCategory(Account + "." + key));
            SayCategory(today ?? category, true);
        }
    }

    private void ExtrasClock(DateTimeOffset now)
    {
        if (DateTime.Now >= _nextScreenCheck) UpdateScreen();
        UpdateWeather();
        UpdateHiding();
        UpdateActivePlatform();
        CheckCalendar(now.LocalDateTime);
        if (_celebration == null && _welcome == null && !(_settings.NewYearCountdown && PetEvents.CloseToMidnight(now.LocalDateTime)))
            MaybeSing();
    }
}
