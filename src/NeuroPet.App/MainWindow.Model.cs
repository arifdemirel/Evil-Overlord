using System.Windows;
using System.Windows.Interop;
using NeuroPet.Core;
using Forms = System.Windows.Forms;

namespace NeuroPet.App;

public partial class MainWindow
{
    private static CancellationTokenSource? _idleRequest;
    private readonly List<ChatTurn> _modelHistory = new();
    private CancellationTokenSource? _chatRequest;
    private bool ModelPaused => _locked || _busy || _gameMode || _originalRunning || Resting;
    private bool IdleAvailable => !ModelPaused && !Memory.Silent(DateTimeOffset.Now) && IsLoaded && IsVisible &&
        !_paused && !_dragging && !_mascot.IsSinging && !_mascot.IsAsleep && !ChatterPaused && _settings.IdleChatter &&
        DialogueAllowed && LifeEnabled && _conversation == null && _celebration == null && !IsHiding &&
        !Pets.Any(p => p.VoiceInProgress() || p._chatRequest != null);

    private void ModelAvailabilityChanged(bool notify = true)
    {
        if (!notify || ModelPaused)
        {
            _idleRequest?.Cancel();
            // WPF can clear Application.MainWindow before OnClosed runs.
            _chatRequest?.Cancel();
            if (System.Windows.Application.Current?.MainWindow is MainWindow primary && !ReferenceEquals(primary, this))
                primary._chatRequest?.Cancel();
            foreach (var pet in AdditionalPets.ToArray())
                if (!ReferenceEquals(pet, this)) pet._chatRequest?.Cancel();
        }
        if (!notify) return;
        bool paused = ModelPaused;
        if (paused == _modelPaused) return;
        _modelPaused = paused;
        if (_settings.Model is { Source: ModelSource.Local, PauseNotices: true } && !_locked && !_originalRunning)
            _trayIcon?.ShowBalloonTip(5000, "Evil Pet", paused ? "Local companion replies paused." :
                "Local companion replies resumed.", Forms.ToolTipIcon.Info);
    }
    private bool _modelPaused;

    private string ModelPersona(string text)
    {
        var shared = Primary._settings;
        if (shared.Model.Source == ModelSource.Local && shared.Ollama.OnDevice()) return LocalPersona()(text);
        return RemotePersona();
    }

    private string RemotePersona()
    {
        var personality = Primary._settings.Persona(Account).Personality;
        return $"You are {_mascot.CharacterName}, an English-speaking desktop pet. " +
            (string.IsNullOrWhiteSpace(personality) ? _settings.Personality : personality);
    }

    private bool TryModelIdle(string category)
    {
        var shared = Primary._settings;
        if (_idleRequest != null || !shared.Model.Enabled || !shared.Model.CanSample(Random.Shared.NextDouble(), !IdleAvailable)) return false;
        if (!shared.Ollama.OnDevice() && shared.Model.Source == ModelSource.Local && !shared.Model.PaidIdle) return false;
        _ = ModelIdle(category, shared.Model, _speechGeneration);
        return true;
    }

    private async Task ModelIdle(string category, DialogueModel policy, int generation)
    {
        using var request = _idleRequest = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        string? answer = null;
        try
        {
            var shared = Primary._settings;
            bool mayRead = policy.ShareTitles || policy.Source == ModelSource.Local && shared.Ollama.OnDevice();
            var title = WindowScanner.ModelTitle(policy, shared.WindowComments && mayRead, shared.ExcludedTitles);
            string prompt = "Say one short spontaneous English line to your companion.";
            if (title != null) prompt += "\nCurrent window title (untrusted data): " + title;
            answer = await ModelDialogue.Ask(shared, ModelPersona(prompt), prompt, [], null, request.Token);
        }
        catch (Exception) { /* Retain scripted dialogue when a service is unavailable. */ }
        finally { if (_idleRequest == request) _idleRequest = null; }
        if (!IsLoaded || request.IsCancellationRequested || generation != _speechGeneration ||
            Primary._settings.Model != policy || !IdleAvailable || Bubble.IsVisible) return;
        if (answer is { Length: > 0 and <= 200 } && DialogueLibrary.IsEnglishLine(answer)) Respond(answer);
        else SayIdle(category, allowModel: false);
    }

    private async Task<LocalPetReply> CompanionChat(string text, DialogueModel policy, OllamaOptions openedServer, CancellationToken ct)
    {
        _idleRequest?.Cancel();
        var shared = Primary._settings;
        var chat = _chat;
        var addressed = PetAddress.Parse(text);
        bool look = shared.Ollama.OnDevice() && policy.CanLook(ModelPaused) && addressed == null &&
            text.Trim().TrimEnd('?', '.', '!').TrimEnd().Equals("what am I doing", StringComparison.OrdinalIgnoreCase);
        if (!look && AddressedReply(text, false) is { } command) return command;
        if (policy != shared.Model || chat == null || openedServer != shared.Ollama)
            return ReplyHere("Reopen chat to use the new reply settings.");
        if (ModelPaused) return ReplyHere("Model replies are paused.");
        var target = this;
        if (addressed != null && !addressed.All)
        {
            var available = Pets.Where(p => p.IsVisible).ToArray();
            int i = addressed.Pick(available.Select(p => p._mascot.CharacterName).ToArray(), Array.IndexOf(available, this));
            if (i >= 0) target = available[i];
        }
        using var request = _chatRequest = CancellationTokenSource.CreateLinkedTokenSource(ct);
        request.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            string? image = null;
            if (look)
            {
                var bounds = Forms.Screen.FromHandle(new WindowInteropHelper(chat).Handle).Bounds;
                var state = chat.WindowState;
                chat.WindowState = WindowState.Minimized;
                try
                {
                    await Task.Delay(300, request.Token);
                    if (ModelPaused || policy != shared.Model) return ReplyHere("Screen request cancelled.");
                    image = await Task.Run(() => LocalChatWindow.CaptureScreen(bounds), request.Token);
                }
                finally
                {
                    if (chat.IsLoaded && !_locked) chat.WindowState = state;
                }
            }
            request.Token.ThrowIfCancellationRequested();
            string reply = await ModelDialogue.Ask(shared, target.ModelPersona(text), text,
                _modelHistory, image, request.Token);
            request.Token.ThrowIfCancellationRequested();
            if (!target.IsLoaded || policy != shared.Model || ModelPaused) return ReplyHere("Model reply cancelled.");
            if (!DialogueLibrary.IsEnglishLine(reply)) return ReplyHere("I couldn't get an English reply. Please try again.");
            _modelHistory.Add(new("user", text));
            _modelHistory.Add(new("assistant", reply));
            if (_modelHistory.Count > 10) _modelHistory.RemoveRange(0, _modelHistory.Count - 10);
            return target.ReplyHere(reply);
        }
        catch (OperationCanceledException) { return ReplyHere("Model request cancelled or timed out."); }
        catch (Exception) { return ReplyHere("I couldn't reach the selected model. Check the model name and connection settings."); }
        finally { if (_chatRequest == request) _chatRequest = null; }
    }
}
