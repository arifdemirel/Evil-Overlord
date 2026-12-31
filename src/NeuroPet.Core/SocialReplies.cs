namespace NeuroPet.Core;

/// <summary>Original authored reaction families, selected by the speaker
/// and audience. All decisions are local; no provider is called.</summary>
public static class SocialReplies
{
    public static bool ShouldQueue(int chancePercent, double roll) =>
        double.IsFinite(roll) && roll >= 0 && roll < Math.Clamp(chancePercent, 0, 100) / 100d;

    public static string Category(string speaker, bool toUser, double genericRoll) =>
        genericRoll < .25 ? "interject" : speaker == "Tuteling" ? "interject.tutel" :
        toUser ? "interject.user" : "interject.self";

    public static TimeSpan Delay(string line, int bubbleSeconds) =>
        TimeSpan.FromSeconds(Math.Clamp(Math.Max(bubbleSeconds, 1.6 + line.Length * .055), 2, 7));
}