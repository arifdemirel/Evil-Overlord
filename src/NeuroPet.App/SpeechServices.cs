using System.IO;
using System.Windows.Media;
using System.Media;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using NeuroPet.Core;
using Button = System.Windows.Controls.Button;
using TextBox = System.Windows.Controls.TextBox;
using TextBlock = System.Windows.Controls.TextBlock;

namespace NeuroPet.App;

internal static class SpeechServices
{
    private static readonly HttpClient Local = new(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(35), MaxResponseContentBufferSize = 16000000 };

    internal static string Endpoint(bool cpu, string? address) => cpu ? "http://127.0.0.1:18601" :
        ServiceAddress.Parse(address ?? "http://127.0.0.1:18600") is string url && ServerApproval.Allowed("NeoTTS", url)
        ? url : throw new ArgumentException("Choose and approve a voice server in Settings.");

    // The installed CPU server intentionally exits when idle. Start it on demand and
    // wait for the model to load; do not mistake an empty voice list for readiness.
    internal static async Task<string[]> EnsureCpuReady(CancellationToken ct, HttpClient? client = null,
        Action? start = null, Func<bool>? running = null, TimeSpan? retryDelay = null)
    {
        start ??= Addon.Voice.Start;
        running ??= () => Addon.Voice.Running;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(90));
        bool started = false;
        while (true)
        {
            deadline.Token.ThrowIfCancellationRequested();
            using var probe = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
            probe.CancelAfter(TimeSpan.FromSeconds(2));
            try
            {
                var voices = await AvailableVoices(true, probe.Token, client);
                if (voices.Length > 0) return voices;
            }
            catch (HttpRequestException ex) when (ex.HttpRequestError == HttpRequestError.ConnectionError)
            {
                if (started)
                {
                    if (!running()) throw new IOException("Live Voice stopped before becoming ready.", ex);
                }
                else { start(); started = true; }
            }
            catch (OperationCanceledException) when (!deadline.IsCancellationRequested)
            {
                // A missing or blocked localhost listener can time out rather than refusing.
                // Start our installed service once, unless the app already owns it.
                if (!started && !running()) { start(); started = true; }
                else if (started && !running()) throw new IOException("Live Voice stopped before becoming ready.");
            }
            await Task.Delay(retryDelay ?? TimeSpan.FromMilliseconds(500), deadline.Token);
        }
    }

    // Split long chat replies, rather than silently dropping them.
    internal static IEnumerable<string> ReplyChunks(string text)
    {
        const int limit = 200;
        text = text.Trim();
        while (text.Length > limit)
        {
            int end = limit;
            int sentence = text.LastIndexOfAny(new[] { '.', '!', '?', '\n' }, limit - 1, limit);
            if (sentence >= limit / 2) end = sentence + 1;
            else
            {
                int space = text.LastIndexOfAny(new[] { ' ', '\t', '\n', '\r' }, limit - 1, limit);
                if (space > 0) end = space;
            }
            if (char.IsHighSurrogate(text[end - 1])) end--;
            yield return text[..end].Trim();
            text = text[end..].TrimStart();
        }
        if (text.Length > 0) yield return text;
    }

    // Record technical diagnostics only, never dialogue or private request contents.
    internal static void VoiceDiagnostic(string stage, Exception? exception = null)
    {
        try
        {
            string failure = exception == null ? "" : $" {exception.GetType().Name} HResult={exception.HResult:X8}" +
                (exception is HttpRequestException h && h.StatusCode.HasValue ? $" HTTP={(int)h.StatusCode.Value}" : "");
            File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "voice.log"), $"{DateTime.Now:HH:mm:ss.fff} {stage}{failure}\n");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    // Match the working recorded character lines' WPF playback path. The
    // URI-backed temporary WAV is unique and removed when playback stops.
    internal static async Task PlayGeneratedWave(byte[] bytes, double seconds, int volume,
        CancellationToken ct, Action? opened = null)
    {
        ct.ThrowIfCancellationRequested();
        string path = Path.Combine(Path.GetTempPath(), $"evilpet-voice-{Guid.NewGuid():N}.wav");
        MediaPlayer? player = null;
        try
        {
            await File.WriteAllBytesAsync(path, bytes, ct);
            ct.ThrowIfCancellationRequested();
            player = new MediaPlayer { Volume = Math.Clamp(volume, 0, 100) / 100d };
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            player.MediaOpened += (_, _) => { VoiceDiagnostic("playback opened"); opened?.Invoke(); };
            player.MediaEnded += (_, _) => completion.TrySetResult(true);
            player.MediaFailed += (_, e) => completion.TrySetException(e.ErrorException ?? new IOException("Voice playback failed."));
            player.Open(new Uri(path));
            player.Play();
            await completion.Task.WaitAsync(TimeSpan.FromSeconds(Math.Max(15, seconds + 15)), ct);
            VoiceDiagnostic("playback ended");
        }
        finally
        {
            player?.Close();
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal static async Task<byte[]> Speak(string text, string voice, bool cpu, CancellationToken ct, HttpClient? client = null, string? address = null, bool gpuWaveform = false)
    {
        object body = cpu ? new { input = text, voice, waveform = gpuWaveform ? "gpu" : "cpu" } : new
        {
            input = text, voice, model = "gpt-sovits-v2", response_format = "wav",
            text_lang = "en", text_split_method = "cut5"
        };
        // The bundled Python HTTP server reads Content-Length, not chunked JSON.
        using var content = new StringContent(JsonSerializer.Serialize(body), System.Text.Encoding.UTF8, "application/json");
        using var result = await (client ?? Local).PostAsync(Endpoint(cpu, address) + "/v1/audio/speech", content, ct);
        result.EnsureSuccessStatusCode();
        if (cpu && gpuWaveform)
            VoiceDiagnostic(result.Headers.TryGetValues("X-EvilPet-Waveform", out var waveform) && waveform.Contains("gpu")
                ? "GPU waveform used" : "CPU waveform fallback");
        var bytes = await result.Content.ReadAsByteArrayAsync(ct);
        if (bytes.Length < 44 || !bytes.AsSpan(0,4).SequenceEqual("RIFF"u8) || !bytes.AsSpan(8,4).SequenceEqual("WAVE"u8))
            throw new InvalidDataException("Expected WAV audio.");
        return bytes;
    }

    internal static async Task<string[]> AvailableVoices(bool cpu, CancellationToken ct, HttpClient? client = null, string? address = null)
    {
        using var result = await (client ?? Local).GetAsync(Endpoint(cpu, address) + "/v1/voices", ct);
        result.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await result.Content.ReadAsByteArrayAsync(ct));
        var list = json.RootElement;
        if (list.ValueKind == JsonValueKind.Object)
        {
            if (list.TryGetProperty("voices", out var voices)) list = voices;
            else if (list.TryGetProperty("data", out var data)) list = data;
        }
        if (list.ValueKind != JsonValueKind.Array) throw new InvalidDataException("Unexpected voice list.");
        var names = new List<string>();
        foreach (var voice in list.EnumerateArray())
        {
            if (voice.ValueKind == JsonValueKind.String && voice.GetString() is { Length: > 0 } s) names.Add(s);
            else if (voice.ValueKind == JsonValueKind.Object)
            {
                foreach (var key in new[] { "name", "id", "voice" })
                    if (voice.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String &&
                        value.GetString() is { Length: > 0 } name)
                    { names.Add(name); break; }
            }
        }
        return names.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal static async Task<string> Transcribe(byte[] wav, CancellationToken ct, HttpClient? client = null)
    {
        using var file = new ByteArrayContent(wav);
        file.Headers.ContentType = new("audio/wav");
        using var form = new MultipartFormDataContent
        {
            { new StringContent("text"), "response_format" }, { new StringContent("en"), "language" },
            { new StringContent("0.0"), "temperature" }, { new StringContent("Neuro, Evil, Tutel."), "prompt" },
            { file, "file", "a.wav" }
        };
        using var result = await (client ?? Local).PostAsync("http://127.0.0.1:18633/inference", form, ct);
        result.EnsureSuccessStatusCode();
        return (await result.Content.ReadAsStringAsync(ct)).Trim();
    }

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern int mciSendString(string command, IntPtr result, int length, IntPtr callback);

    internal static void OpenMicrophoneSettings(Window owner)
    {
        try
        {
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:privacy-microphone")
                { UseShellExecute = true });
        }
        catch
        {
            System.Windows.MessageBox.Show(owner, "Open Windows Settings > Privacy & security > Microphone and check desktop app access.");
        }
    }

    private static int _activeMicrophones;
    internal static bool Dictating => _activeMicrophones > 0;

    internal static Action BindInput(Window window, TextBox prompt, TextBlock status, Button access,
        Func<MicrophoneConsent> getConsent, Action<MicrophoneConsent> setConsent,
        Func<string, int>? recorder = null, Func<bool>? requestConsent = null,
        Action<Action, Action>? bindShortcut = null, Func<bool>? held = null, Func<string>? getKey = null)
    {
        string alias = "mic" + Guid.NewGuid().ToString("N");
        bool recording = false, busy = false;
        string KeyName() => DictationShortcut.Normalize(getKey?.Invoke());
        string recordingKey = "Off";
        string lastKey = KeyName();
        bool Matches(System.Windows.Input.KeyEventArgs e, string name) => DictationShortcut.VirtualKey(name) is int vk && vk != 0 &&
            KeyInterop.VirtualKeyFromKey(e.Key == Key.System ? e.SystemKey : e.Key) == vk;
        var release = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(45) };
        long started = 0;
        var lifetime = new CancellationTokenSource();
        CancellationTokenSource? activeRequest = null;
        int Mci(string text) => recorder != null ? recorder(text) : mciSendString(text, IntPtr.Zero, 0, IntPtr.Zero);
        void Cancel()
        {
            if (!recording) return;
            recording = false;
            _activeMicrophones--;
            release.Stop();
            Mci($"close {alias}");
            status.Text = "Recording discarded.";
        }
        void RefreshAccess()
        {
            var consent = getConsent();
            string key = KeyName();
            if (lastKey != key) { Cancel(); activeRequest?.Cancel(); lastKey = key; }
            access.Content = consent == MicrophoneConsent.Allowed ? "Revoke mic access" : "Allow microphone...";
            if (consent != MicrophoneConsent.Allowed)
            {
                Cancel();
                activeRequest?.Cancel();
                status.Text = consent == MicrophoneConsent.Ask
                    ? key == "Off" ? "Microphone shortcut disabled." : $"Microphone off. Press {key} to request access first."
                    : "Microphone disabled. Choose Allow microphone to change this.";
            }
            else if (!recording && !busy) status.Text = key == "Off" ? "Microphone shortcut disabled." : $"Mic access allowed. Hold {key} in this chat to dictate locally.";
        }
        void AskPermission()
        {
            bool granted = requestConsent != null ? requestConsent() : System.Windows.MessageBox.Show(window,
                $"Allow Evil Pet to use the microphone for dictation? It records only while you hold the selected shortcut in this chat, for up to 30 seconds. Audio goes to local Whisper on this PC. The temporary WAV is removed and you review the text before sending. No background recording.",
                "Microphone access", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
            setConsent(granted ? MicrophoneConsent.Allowed : MicrophoneConsent.Denied);
            RefreshAccess();
            if (granted) status.Text = KeyName() == "Off" ? "Microphone shortcut disabled." : $"Mic access allowed. Release {KeyName()}, then hold it again to record.";
        }
        access.Click += (_, _) =>
        {
            if (getConsent() == MicrophoneConsent.Allowed)
            {
                setConsent(MicrophoneConsent.Denied);
                RefreshAccess();
            }
            else AskPermission();
        };
        window.Closed += (_, _) => { Cancel(); activeRequest?.Cancel(); lifetime.Cancel(); lifetime.Dispose(); };
        window.Deactivated += (_, _) => Cancel();
        window.Activated += (_, _) => RefreshAccess();
        RefreshAccess();
        window.PreviewKeyDown += async (_, e) =>
        {
            if (!Matches(e, KeyName())) return;
            if (DictationShortcut.HoldKey(DictationShortcut.VirtualKey(KeyName())))
            {
                if (!e.IsRepeat && !recording && !busy)
                {
                    string choice = KeyName();
                    await Task.Delay(120);
                    if (window.IsActive && window.IsVisible && choice == KeyName() && held?.Invoke() == true)
                    {
                        Start();
                        if (recording) { started = Environment.TickCount64; release.Start(); }
                    }
                }
                return;
            }
            e.Handled = true;
            if (!e.IsRepeat) Start();
        };
        void Start()
        {
            if (busy || recording || !prompt.IsEnabled || KeyName() == "Off") return;
            if (HandsFreeMic.MicrophoneReserved) { status.Text = "Hands-free microphone active. Use Stop mic for push-to-talk."; return; }
            if (getConsent() != MicrophoneConsent.Allowed)
            {
                if (getConsent() == MicrophoneConsent.Ask) AskPermission();
                else RefreshAccess();
                return; // consent and starting a recording are separate deliberate actions
            }
            if (Mci($"open new type waveaudio alias {alias}") != 0 ||
                Mci($"set {alias} time format ms alignment 2 bitspersample 16 samplespersec 16000 channels 1 bytespersec 32000 format tag pcm") != 0 ||
                Mci($"record {alias} to 30000") != 0)
            {
                Mci($"close {alias}");
                status.Text = "Microphone unavailable. Open Windows microphone settings and enable desktop app access.";
                return;
            }
            recording = true;
            recordingKey = KeyName();
            _activeMicrophones++;
            status.Text = $"Recording up to 30 seconds. Release {recordingKey} to transcribe.";
        }
        window.PreviewKeyUp += async (_, e) =>
        {
            if (!recording || !Matches(e, recordingKey)) return;
            e.Handled = true;
            await Finish();
        };
        // Windows may route key-up to the previous foreground application.
        release.Tick += async (_, _) =>
        {
            if (!window.IsActive || !window.IsVisible || KeyName() != recordingKey) { Cancel(); return; }
            if (held?.Invoke() != true || Environment.TickCount64 - started >= 30000) await Finish();
        };
        bindShortcut?.Invoke(() =>
        {
            if (!window.IsActive || !window.IsVisible || held?.Invoke() != true ||
                getConsent() != MicrophoneConsent.Allowed || recording || KeyName() == "Off") return;
            Start();
            if (recording) { started = Environment.TickCount64; release.Start(); }
        }, Cancel);
        async Task Finish()
        {
            release.Stop();
            if (!recording) return;
            if (getConsent() != MicrophoneConsent.Allowed || recordingKey != KeyName()) { Cancel(); RefreshAccess(); return; }
            recording = false;
            _activeMicrophones--;
            busy = true;
            string path = Path.Combine(Path.GetTempPath(), alias + ".wav");
            using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            activeRequest = request;
            var token = request.Token;
            try
            {
                Mci($"stop {alias}");
                int saved = Mci($"save {alias} \"{path}\"");
                Mci($"close {alias}");
                if (saved != 0) throw new IOException();
                var audio = File.ReadAllBytes(path);
                File.Delete(path);
                status.Text = "Transcribing locally…";
                string transcript = await Transcribe(audio, token);
                token.ThrowIfCancellationRequested();
                if (getConsent() != MicrophoneConsent.Allowed || recordingKey != KeyName()) return;
                prompt.SelectedText = transcript;
                prompt.Focus();
                status.Text = $"Review the transcript before sending. Hold {KeyName()} to dictate again.";
            }
            catch (OperationCanceledException) { status.Text = "Transcription stopped or timed out."; }
            catch { status.Text = "Check microphone access and local Whisper on port 18633."; }
            finally
            {
                busy = false;
                if (activeRequest == request) activeRequest = null;
                try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                if (getConsent() != MicrophoneConsent.Allowed) RefreshAccess();
            }
        }
        return RefreshAccess;
    }
}

public partial class MainWindow
{
    private CancellationTokenSource? _speech;
    private SoundPlayer? _sound;
    private MemoryStream? _audio;
    private long _waveUntil;

    private bool VoiceInProgress()
    {
        if (_speech != null || _recording != null || Environment.TickCount64 < _waveUntil) return true;
        if (_voice == null) return false;
        try { return !((dynamic)_voice).WaitUntilDone(0); }
        catch { return false; }
    }

    private void CancelSpeech()
    {
        _waveUntil = 0;
        _speech?.Cancel();
        _speech = null;
        _sound?.Stop();
        _sound?.Dispose();
        _sound = null;
        _audio?.Dispose();
        _audio = null;
    }



    private void PlayVoiceWave(byte[] bytes, double seconds, CaptionTiming? timing = null)
    {
        if (!VoiceAllowed) return;
        _audio = new MemoryStream(bytes);
        _sound = new SoundPlayer(_audio);
        _sound.Load();
        _sound.Play();
        _waveUntil = Environment.TickCount64 + (long)Math.Ceiling(seconds * 1000);
        SyncSpeech(timing, seconds);
    }

    private async void SpeakGenerated(string text, CaptionTiming? timing)
    {
        if (!VoiceAllowed) return;
        if (_settings.VoiceEngine is not ("CPU" or "GPUWaveform" or "NeoTTS")) { SpeakWindows(text); return; }
        bool gpuWaveform = _settings.VoiceEngine == "GPUWaveform";
        bool cpu = _settings.VoiceEngine == "CPU" || gpuWaveform;
        string voice = _settings.VoiceName(_mascot.CharacterName, cpu);
        using var source = _speech = new CancellationTokenSource();
        string stage = "readiness";
        try
        {
            var services = Primary._settings.Services;
            if (cpu) await SpeechServices.EnsureCpuReady(source.Token);
            else await NeoService.EnsureStarted(services, source.Token);
            source.Token.ThrowIfCancellationRequested();
            foreach (var chunk in SpeechServices.ReplyChunks(text))
            {
                source.Token.ThrowIfCancellationRequested();
                if (!VoiceAllowed) return;
                stage = "synthesis";
                var bytes = await SpeechServices.Speak(chunk, voice, cpu, source.Token, address: services.NeoUrl, gpuWaveform: gpuWaveform);
                stage = "WAV validation";
                double seconds = await Task.Run(() => WaveVolume.Scale(bytes, 100), source.Token);
                source.Token.ThrowIfCancellationRequested();
                if (!VoiceAllowed) return;
                stage = "playback";
                await SpeechServices.PlayGeneratedWave(bytes, seconds, _settings.VoiceVolume, source.Token, () =>
                {
                    if (source.IsCancellationRequested) return;
                    _waveUntil = Environment.TickCount64 + (long)Math.Ceiling(seconds * 1000);
                    SyncSpeech(timing, seconds);
                });
            }
        }
        catch (Exception) when (source.IsCancellationRequested) { }
        catch (HttpRequestException ex) when (ex.StatusCode.HasValue && !cpu)
        {
            SpeechServices.VoiceDiagnostic(stage, ex);
            try
            {
                var voices = await SpeechServices.AvailableVoices(false, source.Token, address: Primary._settings.Services.NeoUrl);
                if (!source.IsCancellationRequested && VoiceAllowed && !voices.Contains(voice, StringComparer.OrdinalIgnoreCase))
                    ShowBubble($"NeoTTS is missing the {voice} voice. Check Optional services.");
            }
            catch (Exception) { /* Preserve the configured fallback when the service is offline. */ }
            if (!source.IsCancellationRequested && _settings.UseWindowsVoiceFallback) SpeakWindows(text);
        }
        catch (Exception ex)
        {
            SpeechServices.VoiceDiagnostic(stage, ex);
            if (!source.IsCancellationRequested && _settings.UseWindowsVoiceFallback) SpeakWindows(text);
            else if (!source.IsCancellationRequested && VoiceAllowed)
                ShowBubble($"Local voice failed during {stage}. Check voice service and audio output.");
        }
        finally { if (_speech == source) { _speech = null; _waveUntil = 0; } }
    }
}
