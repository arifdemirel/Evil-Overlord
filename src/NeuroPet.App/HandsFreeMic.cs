using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using NeuroPet.Core;
using Button = System.Windows.Controls.Button;
using Brushes = System.Windows.Media.Brushes;

namespace NeuroPet.App;

// Owned by the primary pet. Only the user's selected mode and existing microphone
// consent can start capture. All inference stays at the local Whisper endpoint.
internal sealed class HandsFreeMic : IDisposable
{
    private readonly Window _owner;
    private readonly Func<MicrophoneMode> _mode;
    private readonly Func<bool> _permitted, _speaking;
    private readonly Action _openChat, _disable;
    private readonly Func<bool> _localReady;
    private readonly Func<string, CancellationToken, Task> _localChat;
    private long _localRetry;
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private HandsFreeCapture? _capture;
    private ChatInput.Target? _captureTarget;
    private MicrophoneMode _lastMode;
    private CancellationTokenSource? _transcribing;
    private long _generation, _nextCheck, _nextStart, _retryMic;
    private bool _checking, _ready, _disposed;
    private string? _pendingDraft;
    private Window? _indicator;
    private TextBlock? _status;
    internal static bool MicrophoneReserved { get; private set; }

    internal HandsFreeMic(Window owner, Func<MicrophoneMode> mode, Func<bool> permitted,
        Func<bool> speaking, Action openChat, Action disable,
        Func<bool> localReady, Func<string, CancellationToken, Task> localChat)
    {
        _owner = owner;
        _mode = mode;
        _permitted = permitted;
        _speaking = speaking;
        _openChat = openChat;
        _disable = disable;
        _localReady = localReady;
        _localChat = localChat;
        _tick.Tick += async (_, _) => await RefreshAsync();
        _tick.Start();
    }

    internal void Refresh() => _ = RefreshAsync();

    private async Task RefreshAsync()
    {
        if (_disposed) return;
        var mode = _mode();
        if (mode == MicrophoneMode.PushToTalk || !Enum.IsDefined(mode) || !_permitted())
        {
            StopCapture();
            _pendingDraft = null;
            _ready = false;
            HideIndicator();
            _lastMode = mode;
            return;
        }
        if (mode != _lastMode)
        {
            StopCapture();
            _pendingDraft = null;
            _ready = false;
            _lastMode = mode;
        }
        var target = ChatInput.Current;
        bool always = mode is MicrophoneMode.AlwaysReview or MicrophoneMode.AlwaysUnslothAutoSend;
        if (mode == MicrophoneMode.AlwaysUnslothAutoSend && !_localReady())
        {
            StopCapture();
            SetStatus("Hands-free Unsloth: choose a model and remember its token once");
            return;
        }
        if (mode == MicrophoneMode.AlwaysUnslothAutoSend && Environment.TickCount64 < _localRetry)
        {
            if (_capture != null) _capture.Suppressed = true;
            SetStatus("Hands-free Unsloth: model unavailable; check Studio");
            return;
        }
        if (!always && target == null)
        {
            StopCapture();
            SetStatus("Hands-free mic: open a chat to listen");
            return;
        }
        if (!always && _capture != null && !ReferenceEquals(target, _captureTarget))
            StopCapture();
        if (_pendingDraft is { } pending && target != null && target.Prompt.IsEnabled)
        {
            ChatInput.InsertTranscript(target, pending, autoSend: false);
            _pendingDraft = null;
        }
        if (!_ready)
        {
            SetStatus("Hands-free mic: waiting for local Whisper");
            if (!_checking && Environment.TickCount64 >= _nextCheck)
            {
                _checking = true;
                _nextCheck = Environment.TickCount64 + 1000;
                long generation = _generation;
                try
                {
                    using var probe = new TcpClient();
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                    try
                    {
                        await probe.ConnectAsync(IPAddress.Loopback, 18633, timeout.Token);
                        if (!_disposed && generation == _generation && _permitted()) _ready = true;
                    }
                    catch (Exception ex) when (ex is SocketException or OperationCanceledException)
                    {
                        if (!_disposed && generation == _generation && _permitted() &&
                            _mode() != MicrophoneMode.PushToTalk && Environment.TickCount64 >= _nextStart)
                        {
                            _nextStart = Environment.TickCount64 + 30000;
                            if (Addon.Ear.Installed) Addon.Ear.Start();
                            else SetStatus("Hands-free mic: install Whisper in Optional services");
                        }
                    }
                }
                catch (Exception) { SetStatus("Hands-free mic: local Whisper unavailable"); }
                finally { _checking = false; }
            }
            return;
        }
        if (_capture is { Finished: true })
        {
            StopCapture();
            _retryMic = Environment.TickCount64 + 20000;
        }
        if (_capture == null)
        {
            if (Environment.TickCount64 < _retryMic)
            { SetStatus("Hands-free mic: microphone unavailable"); return; }
            if (SpeechServices.Dictating)
            { SetStatus("Hands-free mic: waiting for push-to-talk"); return; }
            long generation = _generation;
            _captureTarget = target;
            MicrophoneReserved = true;
            _capture = new HandsFreeCapture(
                wave => _owner.Dispatcher.BeginInvoke(new Action(() => Recognize(wave, generation))),
                () => _owner.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_disposed || generation != _generation) return;
                    _retryMic = Environment.TickCount64 + 20000;
                    StopCapture();
                    SetStatus("Hands-free mic: microphone unavailable");
                })));
        }
        bool paused = _speaking() || SpeechServices.Dictating || _transcribing != null || _pendingDraft != null ||
            (!always && target?.Prompt.IsEnabled != true);
        _capture.Suppressed = paused;
        SetStatus(_transcribing != null ? "Hands-free mic: transcribing locally" :
            _pendingDraft != null ? "Hands-free mic: draft waiting for chat" :
            paused ? "Hands-free mic: paused during playback" :
            _capture.Capturing ? (mode == MicrophoneMode.AlwaysUnslothAutoSend ? "Hands-free Unsloth: listening (auto-send)" : "Hands-free mic: listening") : "Hands-free mic: starting");
    }

    private async void Recognize(byte[] wave, long generation)
    {
        var mode = _mode();
        if (_disposed || generation != _generation || !_permitted() || _transcribing != null ||
            _pendingDraft != null || _speaking() || mode == MicrophoneMode.PushToTalk) return;
        var target = ChatInput.Current;
        bool always = mode is MicrophoneMode.AlwaysReview or MicrophoneMode.AlwaysUnslothAutoSend;
        if (!always && (target == null || !ReferenceEquals(target, _captureTarget))) return;
        bool maySend = mode == MicrophoneMode.ChatAutoSend && target?.Owner.IsActive == true &&
            string.IsNullOrWhiteSpace(target.Prompt.Text);
        using var request = _transcribing = new CancellationTokenSource();
        if (_capture != null) _capture.Suppressed = true;
        SetStatus("Hands-free mic: transcribing locally");
        try
        {
            var text = await SpeechServices.Transcribe(wave, request.Token);
            if (_disposed || request.IsCancellationRequested || generation != _generation || !_permitted() || _mode() != mode)
                return;
            if (string.IsNullOrWhiteSpace(text) || text.Equals("[BLANK_AUDIO]", StringComparison.OrdinalIgnoreCase)) return;
            if (mode == MicrophoneMode.AlwaysUnslothAutoSend)
            {
                if (!_localReady()) return;
                SetStatus("Hands-free Unsloth: waiting for the local model");
                try { await _localChat(text, request.Token); }
                catch (OperationCanceledException) when (request.IsCancellationRequested) { }
                catch
                {
                    // Never retry or forward a transcript to an alternate provider.
                    _localRetry = Environment.TickCount64 + 15000;
                    SetStatus("Hands-free Unsloth: model unavailable; check Studio");
                }
                return;
            }
            if (!always && !ReferenceEquals(target, ChatInput.Current)) return;
            if (target == null || !target.Owner.IsVisible)
            {
                if (!always) return;
                _pendingDraft = text;
                _openChat();
                return;
            }
            if (!target.Prompt.IsEnabled)
            {
                if (always) _pendingDraft = text;
                else SetStatus("Hands-free mic: chat busy; speech not sent");
                return;
            }
            ChatInput.InsertTranscript(target, text, maySend && ReferenceEquals(ChatInput.Current, target));
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch
        {
            _ready = false;
            StopCapture();
            SetStatus("Hands-free mic: local transcription failed");
        }
        finally { if (ReferenceEquals(_transcribing, request)) _transcribing = null; }
    }

    private void StopCapture()
    {
        if (_capture == null && _transcribing == null) return;
        _generation++;
        _transcribing?.Cancel();
        _transcribing = null;
        var capture = _capture; _capture = null; _captureTarget = null;
        capture?.Dispose();
        MicrophoneReserved = false;
    }

    private void SetStatus(string text)
    {
        if (_disposed || !_owner.IsLoaded) return;
        if (_indicator == null)
        {
            var panel = new DockPanel { Margin = new Thickness(6) };
            var stop = new Button { Content = "Stop mic", Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(8, 0, 0, 0) };
            stop.Click += (_, _) => { _disable(); StopCapture(); HideIndicator(); };
            DockPanel.SetDock(stop, Dock.Right);
            panel.Children.Add(stop);
            _status = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            panel.Children.Add(_status);
            var area = SystemParameters.WorkArea;
            _indicator = new Window { Title = "Evil Pet microphone", Width = 310, SizeToContent = SizeToContent.Height,
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
                ShowActivated = false, Topmost = true, Background = Brushes.Lavender,
                Left = Math.Max(area.Left, area.Right - 320), Top = Math.Max(area.Top, area.Bottom - 85), Content = panel };
            _indicator.Show();
        }
        if (_status != null) _status.Text = text;
    }

    private void HideIndicator()
    {
        var window = _indicator; _indicator = null; _status = null;
        window?.Close();
    }

    public void Dispose()
    {
        _disposed = true;
        _tick.Stop();
        StopCapture();
        HideIndicator();
    }
}
