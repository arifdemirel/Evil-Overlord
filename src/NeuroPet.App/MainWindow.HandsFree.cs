using NeuroPet.Core;

namespace NeuroPet.App;

public partial class MainWindow
{
    private HandsFreeMic? _handsFree;
    private readonly HandsFreeUnsloth _handsFreeUnsloth = new();

    private void StartHandsFreeMic()
    {
        if (!_isPrimary || _handsFree != null) return;
        _handsFree = new HandsFreeMic(this, () => _settings.MicMode,
            () => _settings.MicrophoneAccess == MicrophoneConsent.Allowed && !_locked && !_gameMode && !_originalRunning,
            () => Pets.Any(p => p != null && (p.VoiceInProgress() || p._mascot.IsSinging)),
            OpenChat,
            () =>
            {
                _settings.MicMode = MicrophoneMode.PushToTalk;
                _settings.Save();
                _handsFreeUnsloth.Clear();
                UpdateDictationKey();
            },
            () => !string.IsNullOrWhiteSpace(_settings.UnslothModelName) && System.IO.File.Exists(UnslothTokenStore.DefaultPath),
            async (text, ct) =>
            {
                string model = _settings.UnslothModelName.Trim();
                string? token = UnslothTokenStore.Load(UnslothTokenStore.DefaultPath);
                if (string.IsNullOrWhiteSpace(token)) throw new InvalidOperationException("Remember the local Unsloth token first.");
                string reply = await _handsFreeUnsloth.Ask(model, token, LocalPersona()(text), text, ct);
                ct.ThrowIfCancellationRequested();
                if (_settings.MicMode == MicrophoneMode.AlwaysUnslothAutoSend &&
                    _settings.MicrophoneAccess == MicrophoneConsent.Allowed && !_locked && !_gameMode && !_originalRunning &&
                    model == _settings.UnslothModelName.Trim() && DialogueLibrary.IsEnglishLine(reply))
                    Respond(reply);
            });
    }
}
