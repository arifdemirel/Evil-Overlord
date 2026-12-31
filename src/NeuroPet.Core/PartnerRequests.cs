namespace NeuroPet.Core;

public static class PartnerRequests
{
    public static IEnumerable<string> Choices(string role, string action, string partner, bool throwing, bool hurlFirst)
    {
        if (role == "Tuteling")
        {
            if (throwing && action is "throw" or "play") yield return "AskToBeThrown";
            yield break;
        }
        if (action == "hurl")
        {
            if (throwing && role == "Neuron") yield return "HurlEvil";
            yield break;
        }
        if (action == "hug" || action == "play" && partner != "turtle")
        {
            bool hurl = action == "play" && role == "Neuron" && throwing;
            if (hurl && hurlFirst) yield return "HurlEvil";
            yield return role == "Neuron" ? "HugEvil" : "HugNeuro";
            if (hurl && !hurlFirst) yield return "HurlEvil";
            if (action == "hug" || role == "Eviling") yield return "AskForHugs";
        }
        if (throwing && (action == "throw" || action == "play" && partner == "")) yield return "ThrowTutel";
        else if (throwing && action == "play" && partner == "turtle") yield return "ThrowTutel";
    }
}
