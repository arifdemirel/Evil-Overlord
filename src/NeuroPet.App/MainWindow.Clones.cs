using NeuroPet.Core;

namespace NeuroPet.App;

public partial class MainWindow
{
    private CloneVisit? _clone;
    private DateTimeOffset? _cloneUntil => _clone?.Expires;
    private bool Leaving => _clone?.Leaving == true;
    private bool CloneOccupied => _menuPressed || ContextMenu.IsOpen || _dragging || _paused || _locked ||
        _originalRunning || _sceneHost != null || _sceneGuest != null || _mount != null || _rider != null ||
        _playingWindow != null || _mascot.IsChanging || _mascot.InTurtleFlight || _mascot.IsRps ||
        _mascot.IsSinging || _mascot.PosingForPhoto || _mascot.Meal != null || _mascot.Tasting != null ||
        _mascot.Meeting || _mascot.IsLonely || IsHiding || HasAudienceRole || HasConversation ||
        HasQueuedInterjection || _chat?.IsVisible == true;

    private bool CloneCanSpeak(DateTimeOffset now, string category) =>
        DialogueAllowed && !_busy && !_gameMode && !Memory.Silent(now) && (_settings.DialogueBubbles || VoiceAllowed) &&
        Dialogue.HasCategory(Account + "." + category) &&
        !Pets.Any(p => p != this && (p.Leaving || p.Bubble.IsVisible || p.VoiceInProgress()));

    private void TickClone(DateTimeOffset now)
    {
        if (_clone is not { Leaving: false } visit || CloneOccupied || VoiceInProgress() || Bubble.IsVisible) return;
        if (now < visit.Expires)
        {
            if (visit.GreetingDue(now) && CloneCanSpeak(now, "clone.hi"))
            {
                visit.Greeted();
                SayCategory("clone.hi");
            }
            return;
        }
        if (visit.BeginExit(Environment.TickCount64, CloneCanSpeak(now, "clone.bye"))) SayCategory("clone.bye");
    }

    private bool AdvanceCloneExit()
    {
        var visit = _clone!;
        bool finished = visit.FinishExit(Environment.TickCount64, CloneOccupied, VoiceInProgress());
        if (Opacity != visit.Opacity) Opacity = visit.Opacity;
        if (!visit.Leaving) return false;
        if (visit.Opacity < 1) Bubble.Visibility = System.Windows.Visibility.Collapsed;
        if (finished)
        {
            int gained = visit.TransferGain();
            if (gained > 0 && Pets.FirstOrDefault(p => p._clone == null && p.Account == Account) is { } original)
            {
                original.AdjustAffinity(gained);
                SaveMemory();
            }
            RemovePet();
            _refreshRoster?.Invoke();
        }
        return true;
    }
}
