using NeuroPet.Core;

namespace NeuroPet.App;

public partial class MainWindow : ILonelyDancer
{
    private static LonelyRoutine? _lonely;
    private static long _lastLonely = Environment.TickCount64;

    Mascot ILonelyDancer.Pet => _mascot;
    bool ILonelyDancer.Speaking => VoiceInProgress();
    bool ILonelyDancer.Available => FreeForDance(false);
    void ILonelyDancer.Say(string category) => SayCategory(category);
    void ILonelyDancer.Reward() => _life.Touch(6);

    private bool FreeForDance(bool requested) =>
        IsLoaded && IsVisible && !IsHiding && !_paused && !_dragging && _cloneUntil == null &&
        _sceneHost == null && _sceneGuest == null && _mount == null && _rider == null &&
        _skit == null && _meetingWith == null && _waitingFor == null &&
        _playingWindow == null && _transformTo == null && !HasAudienceRole && !HasConversation &&
        !HasQueuedInterjection && !_mascot.PursuingSnack && !_mascot.IsOnErrand &&
        (_mascot.IsLonely || (requested || !_menuPressed && !ContextMenu.IsOpen && !VoiceInProgress()) &&
            (_mascot.IsFree || requested && _mascot.BorderPhase != null) && !_mascot.IsFollowing);

    private static bool DanceBlocked => _gameMode || _busy || _locked || _originalRunning ||
        _celebration != null || Memory.Silent(DateTimeOffset.Now);

    private bool StartLonely(bool automatic = false)
    {
        if (_lonely != null || DanceBlocked || _conversation != null) return false;
        var lead = this;
        if (automatic || PetResources.SocialRole(_mascot.CharacterName) == null)
        {
            string preferred = Random.Shared.NextDouble() < .65 ? "Neuron" : "Eviling";
            lead = Pets.Where(p => PetResources.SocialRole(p._mascot.CharacterName) != null &&
                p.FreeForDance(false) && (automatic || p._mascot.WorkArea == _mascot.WorkArea) &&
                (!automatic || p._settings.AutoPlay && !p._life.Sulking(DateTimeOffset.Now) &&
                    Math.Abs(p._mascot.Anchor.Y - p._mascot.WorkArea.Bottom) <= 2))
                .OrderByDescending(p => PetResources.SocialRole(p._mascot.CharacterName) == preferred).FirstOrDefault();
        }
        if (lead == null || !lead.FreeForDance(!automatic)) return false;
        _lastLonely = Environment.TickCount64;
        _lonely = new(lead, lead._scale, _lastLonely, Random.Shared.NextDouble() < .7);
        return true;
    }

    private void TryAutomaticLonely(DateTimeOffset now)
    {
        if (!_settings.AutoLonelyDance || !_settings.AutoPlay || _lonely != null ||
            Environment.TickCount64 - _lastLonely < 900000 || Random.Shared.Next(1500) != 0 ||
            Memory.FocusUntil > now || Pets.Any(p => p.VoiceInProgress() || p.Bubble.IsVisible || p._mascot.IsSinging) ||
            DesktopActivity.ForegroundFullscreen()) return;
        StartLonely(true);
    }

    private static void AdvanceLonely()
    {
        long now = Environment.TickCount64;
        if (_lonely!.Advance(now, Pets, DanceBlocked)) return;
        _lonely = null;
        _lastLonely = now;
    }
}
