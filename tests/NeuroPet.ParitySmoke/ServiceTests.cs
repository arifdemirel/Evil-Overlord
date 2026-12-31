using System.IO;
using System.Net.Http;
using NeuroPet.App;
using NeuroPet.Core;

static partial class Program
{
    private static async Task TestServiceSettings()
    {
        var config = new VoiceServices(@"C:\Whisper", @"D:\Voices", "http://localhost:19520/neo/",
            @"C:\Service Files\Neo.exe", "--port 19520", @"C:\Voice Files", 14, true);
        Check(config.Validate() == null && VoiceServices.LocalAddress(config.NeoUrl) == "http://localhost:19520/neo",
            "NeoTTS local address preserves port and base path");
        Check(new[] { "file:///tmp/x", "http://user@localhost", "https://other.example", "http://127.0.0.1:8/?query=1" }
            .All(x => VoiceServices.LocalAddress(x) == null), "voice service rejects nonlocal or ambiguous destinations");
        Check((config with { Executable = "start.cmd" }).Validate() != null &&
            (config with { EarFolder = @"\\server\ear" }).Validate() != null &&
            (config with { IdleMinutes = 0 }).Validate() != null, "service configuration rejects relative programs, UNC and invalid timeouts");
        var launch = config.Launch();
        Check(!launch.UseShellExecute && launch.CreateNoWindow && launch.Arguments == config.Arguments &&
            launch.FileName == config.Executable && launch.WorkingDirectory == config.WorkDir, "managed voice program launches directly without a console");
        Check(!new VoiceServices().CanPlayClip(true, false, false, false, false) &&
            config.CanPlayClip(true, true, false, false, false) && !config.CanPlayClip(true, true, true, false, false) &&
            !config.CanPlayClip(false, false, false, true, false) && !config.CanPlayClip(true, false, false, false, true),
            "busy clip override still honors mute, quiet and rest");
        Check(ServiceAddress.Parse("localhost:11434/api/chat", true) == "http://localhost:11434" &&
            ServiceAddress.Parse("https://models.example/base/v1/", true) == "https://models.example/base" &&
            ServiceAddress.Parse("192.168.1.17:11434", true) == "http://192.168.1.17:11434",
            "Ollama supports custom addresses and normalizes common API suffixes");
        Check(ServiceAddress.Parse("http://outside.example") == null && ServiceAddress.Parse("https://key@models.example") == null &&
            ServiceAddress.Parse("https://models.example?key=token") == null && ServiceAddress.Parse("file:///C:/bad") == null,
            "remote endpoints reject public plaintext, embedded credentials, query strings and non-HTTP schemes");
        Check(!new OllamaOptions(Address: "https://models.example").OnDevice() &&
            new OllamaOptions(Address: "http://localhost:11434").OnDevice() &&
            (config with { NeoUrl = "https://voice.example" }).Validate() != null &&
            (config with { NeoUrl = "https://voice.example", Executable = "" }).Validate() == null,
            "custom voice URL cannot launch local programs and only on-device models accept screenshots");
        var original = Addon.Services;
        try
        {
            Addon.Services = config;
            var ear = Addon.Ear.LaunchInfo();
            var voice = Addon.Voice.LaunchInfo();
            Check(ear.WorkingDirectory == config.EarFolder && ear.ArgumentList.Contains(Path.Combine(config.EarFolder, "ggml-small-q5_1.bin")),
                "custom Whisper folder supplies both server and model");
            Check(voice.ArgumentList.Last() == "14" && voice.Environment["NEOTTS_ROOT"] == @"D:\Voices\neo-tts" &&
                voice.Environment["CPU_VOICE_DATA"] == @"D:\Voices\cpu_voice", "CPU voice respects data folder and idle setting");
        }
        finally { Addon.Services = original; }
        using var http = new HttpClient(new DownloadFixture(request =>
        {
            Check(request.RequestUri!.AbsoluteUri == "http://localhost:19520/neo/v1/voices", "service check uses configured endpoint");
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("[\"evil\"]") };
        }));
        Check((await SpeechServices.AvailableVoices(false, default, http, config.NeoUrl)).Single() == "evil" &&
            SpeechServices.Endpoint(true, config.NeoUrl) == "http://127.0.0.1:18601", "CPU voice stays independent of NeoTTS");
        var file = Path.GetTempFileName();
        try { new PetSettings { Services = config }.Save(file); Check(PetSettings.Load(file).Services == config, "service preferences round trip"); }
        finally { File.Delete(file); }
    }
}
