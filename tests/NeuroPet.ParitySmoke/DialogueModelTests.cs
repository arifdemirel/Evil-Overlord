using System.Net.Http;
using System.Text.Json;
using NeuroPet.App;
using NeuroPet.Core;

static partial class Program
{
    private sealed class LocalModelFixture : HttpMessageHandler
    {
        public int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var body = json.RootElement;
            var messages = body.GetProperty("messages");
            bool screen = messages[messages.GetArrayLength()-1].TryGetProperty("images", out _);
            Check(request.RequestUri!.IsLoopback && request.RequestUri.AbsolutePath == "/api/chat" &&
                body.GetProperty("model").GetString() == (screen ? "local-vision" : "text") &&
                messages.GetArrayLength() == 12 && messages[0].GetProperty("role").GetString() == "system",
                "local companion routes bounded history and " + (screen ? "vision" : "ordinary text") + " to the selected model");
            return new() { Content = new StringContent("{\"message\":{\"content\":\"hello\"}}") };
        }
    }

    static async Task TestDialogueModel()
    {
        var off = new PetSettings().Model;
        var local = new DialogueModel(ModelSource.Local);
        var hosted = new DialogueModel(ModelSource.Hosted);
        Check(!off.Enabled && !off.CanSample(0, false) && !off.CanReadTitle(true) &&
            !off.CanLook(false), "legacy chat stays scripted with no automatic requests");
        Check(local.CanSample(.29, false) && !local.CanSample(.3, false) && !local.CanSample(0, true) &&
            !(local with { Chance = 0 }).CanSample(0, false), "idle model chance and activity pause apply before requesting");
        Check(!hosted.CanSample(0, false) && !hosted.CanReadTitle(true) && !hosted.CanLook(false) &&
            (hosted with { PaidIdle = true }).CanSample(0, false), "paid requests and titles are independently opt-in");
        var titles = hosted with { ShareTitles = true };
        Check(titles.FilterTitle("News - Browser", "", true) == "News - Browser" &&
            titles.FilterTitle("Private window", "", true) == null && titles.FilterTitle("News", "news", true) == null &&
            titles.FilterTitle("News", "", false) == null && !titles.CanSample(0, false), "shared title honors exclusions, private titles and master switch");
        var settings = new PetSettings { Model = local with { ScreenLook = true }, LocalModelName = "text", VisionModelName = "local-vision" };
        var turns = Enumerable.Range(0, 12).Select(i => new ChatTurn(i % 2 == 0 ? "user" : "assistant", "turn")).ToArray();
        var handler = new LocalModelFixture();
        using var http = new HttpClient(handler);
        Check(await ModelDialogue.Ask(settings, "role", "test", turns, null, default, http) == "hello" &&
            await ModelDialogue.Ask(settings, "role", "test", turns, "fixture", default, http) == "hello",
            "integrated local chat handles text and explicit screen replies");
        settings.Model = hosted with { ScreenLook = true };
        bool rejected = false;
        try { await ModelDialogue.Ask(settings, "role", "test", turns, "fixture", default, http); }
        catch (InvalidOperationException) { rejected = true; }
        Check(rejected && handler.Calls == 2, "screen content cannot be sent to a hosted provider");
        using var online = new HttpClient(new Fixture());
        Check(await ModelDialogue.Ask(settings, "role", "hello", [], null, default, online,
            new ProviderProfile("OpenAI", HostedChat.Providers["OpenAI"], "test", "fixture")) == "ok",
            "hosted dialogue uses the saved provider protocol in an offline fixture");
        var json = JsonSerializer.Serialize(settings);
        Check(JsonSerializer.Deserialize<PetSettings>(json)?.Model == settings.Model, "dialogue model preferences persist independently");
        Check(Companion.GroupAction("throw turtle")?.Action == "throw" && Companion.GroupAction("throw Evil")?.Action == "hurl",
            "group throws distinguish a turtle from a sister");
        Check(PartnerRequests.Choices("Neuron", "play", "", true, false).SequenceEqual(["HugEvil", "HurlEvil", "ThrowTutel"]) &&
            PartnerRequests.Choices("Neuron", "play", "sister", true, true).SequenceEqual(["HurlEvil", "HugEvil"]),
            "Neuro can try either sister action first and only falls back to a turtle when unspecified");
        Check(PartnerRequests.Choices("Eviling", "play", "sister", true, false).SequenceEqual(["HugNeuro", "AskForHugs"]) &&
            PartnerRequests.Choices("Tuteling", "throw", "", true, false).Single() == "AskToBeThrown" &&
            PartnerRequests.Choices("Neuron", "play", "turtle", true, false).Single() == "ThrowTutel",
            "partner choices follow named roles");
        Check(!PartnerRequests.Choices("Tuteling", "throw", "", false, false).Any() &&
            PartnerRequests.Choices("Neuron", "play", "", false, true).Single() == "HugEvil" &&
            PartnerRequests.Choices("Eviling", "hug", "", false, true).SequenceEqual(["HugNeuro", "AskForHugs"]),
            "disabling throws keeps hugs and nonthrowing play available");
    }
}
