using System.IO;
using System.Net.Http;
using System.Text;
using System.Windows.Input;
using NeuroPet.App;

static partial class Program
{
    private static async Task TestChatConveniences()
    {
        var path = Path.Combine(Path.GetTempPath(), "evilpet-unsloth-test-" + Guid.NewGuid().ToString("N") + ".dpapi");
        const string fixture = "synthetic-local-token-not-a-real-secret";
        try
        {
            Check(UnslothTokenStore.Load(path) == null, "missing Unsloth token stays session only");
            UnslothTokenStore.Save(path, fixture);
            Check(UnslothTokenStore.Load(path) == fixture &&
                !Encoding.UTF8.GetString(File.ReadAllBytes(path)).Contains(fixture, StringComparison.Ordinal),
                "Unsloth token round-trips in Windows-protected storage, never plaintext");
            UnslothTokenStore.Save(path, fixture + "-changed");
            Check(UnslothTokenStore.Load(path) == fixture + "-changed", "Unsloth token can be rotated");
            UnslothTokenStore.Forget(path);
            Check(!File.Exists(path) && UnslothTokenStore.Load(path) == null, "forget removes saved Unsloth token");
        }
        finally { File.Delete(path); }

        Check(ChatInput.IsSendKey(Key.Enter, ModifierKeys.None) &&
            !ChatInput.IsSendKey(Key.Enter, ModifierKeys.Shift) &&
            !ChatInput.IsSendKey(Key.Enter, ModifierKeys.Control) &&
            !ChatInput.IsSendKey(Key.Space, ModifierKeys.None),
            "plain Enter sends, Shift+Enter and other keys retain editing behavior");

        const string line = "I will dominate the world.";
        string reply = string.Join(" ", Enumerable.Repeat(line, 30));
        var chunks = SpeechServices.ReplyChunks(reply).ToArray();
        Check(chunks.Length > 3 && chunks.All(c => c.Length <= 200) && string.Join(" ", chunks) == reply,
            "long replies are spoken in bounded sentence chunks without losing words");
        string hard = new string('a', 199) + "\U0001F603" + new string('b', 210);
        var hardChunks = SpeechServices.ReplyChunks(hard).ToArray();
        Check(string.Concat(hardChunks) == hard && hardChunks.All(c => c.Length <= 200 && !char.IsHighSurrogate(c[^1])),
            "speech chunking keeps long words and surrogate pairs intact");
        Check(SpeechServices.ReplyChunks(line).Single() == line, "short responses and exact test phrase remain intact");

        Check(HandsFreeUnsloth.SpokenPersona("Be Evil").Contains("first person") &&
            HandsFreeUnsloth.SpokenPersona("Be Evil").Contains("Be Evil") &&
            HandsFreeUnsloth.SpokenPersona("Be Evil").Contains("stage directions"),
            "Unsloth keeps the selected personality but requests first-person spoken dialogue");
        Check(HandsFreeUnsloth.SpokenReply("*Eviling grins* I'm here, and I'm *very* excited.") ==
            "I'm here, and I'm *very* excited.", "Unsloth strips obvious third-person stage directions without deleting spoken emphasis");
        Check(HandsFreeUnsloth.SpokenPersona("Be Evil").Contains("not a topic restriction") &&
            HandsFreeUnsloth.SpokenPersona("Be Evil").Contains("mature subjects") &&
            HandsFreeUnsloth.SpokenPersona("Be Evil").Contains("normal boundaries"),
            "first-person style preserves personality and appropriate mature discussion");
        int localRequests = 0;
        using var unslothHttp = new HttpClient(new DownloadFixture(request =>
        {
            Check(request.RequestUri!.ToString() == "http://127.0.0.1:8888/v1/chat/completions" &&
                request.Headers.Authorization?.Parameter == fixture, "hands-free chat sends only to fixed local Unsloth with synthetic token");
            using var body = System.Text.Json.JsonDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
            var messages = body.RootElement.GetProperty("messages");
            Check(messages.GetArrayLength() == (++localRequests == 2 ? 4 : 2), "hands-free local history follows the selected model");
            Check(!body.RootElement.GetRawText().Contains("image_url"), "automatic local chat never sends a screen capture");
            Check(messages[0].GetProperty("content").GetString()!.Contains("first person"), "automatic Unsloth uses first-person speech instructions");
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                { Content = new StringContent("""{"choices":[{"message":{"content":"Test response"}}]}""") };
        }));
        var handsFree = new HandsFreeUnsloth(unslothHttp);
        Check(await handsFree.Ask("local-a", fixture, "Test pet", "Synthetic hello", default) == "Test response",
            "hands-free transcript gets a real reply without a chat window");
        await handsFree.Ask("local-a", fixture, "Test pet", "Synthetic follow-up", default);
        await handsFree.Ask("local-b", fixture, "Test pet", "Synthetic model change", default);
        handsFree.Clear();
        await handsFree.Ask("local-b", fixture, "Test pet", "Synthetic reset", default);
        Check(localRequests == 4, "hands-free chat can clear history and change models");

        using var gpu = new HttpClient(new DownloadFixture(request =>
        {
            using var json = System.Text.Json.JsonDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
            Check(request.RequestUri!.Host == "127.0.0.1" && request.RequestUri.Port == 18601 &&
                json.RootElement.GetProperty("waveform").GetString() == "gpu", "GPU waveform preference stays on the local voice API");
            byte[] wave = new byte[44];
            "RIFF"u8.CopyTo(wave); "WAVE"u8.CopyTo(wave.AsSpan(8));
            var result = new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(wave) };
            result.Headers.Add("X-EvilPet-Waveform", "cpu");
            return result;
        }));
        Check((await SpeechServices.Speak("Test", "evil", true, default, gpu, gpuWaveform: true)).Length == 44,
            "GPU preference accepts a valid CPU fallback response");

        int probes = 0, starts = 0;
        using var cold = new HttpClient(new DownloadFixture(request =>
        {
            Check(request.RequestUri!.ToString() == "http://127.0.0.1:18601/v1/voices",
                "voice readiness stays on the local CPU endpoint");
            if (++probes == 1) throw new HttpRequestException(HttpRequestError.ConnectionError, "fixture stopped");
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(probes == 2 ? "[]" : """[{"name":"evil"},{"name":"neuro"}]""")
            };
        }));
        var ready = await SpeechServices.EnsureCpuReady(default, cold, () => starts++, () => starts > 0, TimeSpan.Zero);
        Check(starts == 1 && probes == 3 && ready.SequenceEqual(new[] { "evil", "neuro" }),
            "stopped Live Voice restarts once and waits for actual models to load");
        int timedProbes = 0, timedStarts = 0;
        using var timeout = new HttpClient(new DownloadFixture(_ =>
        {
            if (++timedProbes == 1) throw new TaskCanceledException("fixture probe timeout");
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                { Content = new StringContent("""[{"name":"evil"}]""") };
        }));
        Check((await SpeechServices.EnsureCpuReady(default, timeout, () => timedStarts++, () => timedStarts > 0,
            TimeSpan.Zero)).Single() == "evil" && timedStarts == 1,
            "a timed-out localhost readiness probe also starts the installed voice server once");
        using var warm = new HttpClient(new DownloadFixture(_ => new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            { Content = new StringContent("""[{"name":"evil"}]""") }));
        Check((await SpeechServices.EnsureCpuReady(default, warm, () => starts++, () => true, TimeSpan.Zero)).Single() == "evil" &&
            starts == 1, "already-ready Live Voice is reused without launching a duplicate");
    }
}
