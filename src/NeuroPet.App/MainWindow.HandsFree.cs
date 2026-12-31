using NeuroPet.Core;

namespace NeuroPet.App;

public partial class MainWindow
{
    private HandsFreeMic? _handsFree;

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
                UpdateDictationKey();
            });
    }
}
