namespace NeuroPet.Core;

public enum ModelSource { Scripted, Local, Hosted }

public sealed record DialogueModel(ModelSource Source = ModelSource.Scripted, int Chance = 30, bool PaidIdle = false,
    bool ShareTitles = false, bool PauseNotices = true, bool ScreenLook = false)
{
    public bool Enabled => Source is ModelSource.Local or ModelSource.Hosted;
    public bool CanSample(double roll, bool blocked) => Enabled && !blocked &&
        (Source == ModelSource.Local || PaidIdle) && roll >= 0 && roll < Math.Clamp(Chance, 0, 100) / 100d;
    public bool CanLook(bool blocked) => Source == ModelSource.Local && ScreenLook && !blocked;
    public bool CanReadTitle(bool windowComments) => Enabled && windowComments && (Source == ModelSource.Local || ShareTitles);

    public string? FilterTitle(string title, string exclusions, bool windowComments) =>
        CanReadTitle(windowComments) && title.Length < 512 && LedgeDetector.EligibleTitle(title) &&
        !DialogueLibrary.PrivateTitle(title, exclusions) ? title.Trim() : null;
}
