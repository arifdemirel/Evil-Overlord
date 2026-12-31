using NeuroPet.Core;

static partial class Program
{
    private static void TestVisionPreferences()
    {
        var defaults = new OllamaOptions();
        System.Text.Json.JsonElement Request(OllamaOptions config, bool vision) =>
            System.Text.Json.JsonSerializer.SerializeToElement(config.ChatBody("test", [new { role = "user", content = "example" }], vision));
        var textRequest = Request(defaults, false);
        var screenRequest = Request(defaults, true);
        Check(textRequest.GetProperty("keep_alive").GetInt32() == 180 &&
            textRequest.GetProperty("options").GetProperty("num_gpu").GetInt32() == 0,
            "text requests default to CPU with three minutes of residency");
        Check(screenRequest.GetProperty("keep_alive").GetInt32() == 60 &&
            !screenRequest.GetProperty("options").TryGetProperty("num_gpu", out _),
            "explicit screen requests allow GPU selection with one minute of residency");
        var custom = new OllamaOptions(15155, true, 0, false, 15);
        var cpuVision = Request(custom, true);
        Check(cpuVision.GetProperty("options").GetProperty("num_gpu").GetInt32() == 0 &&
            cpuVision.GetProperty("keep_alive").GetInt32() == 900 &&
            Request(custom, false).GetProperty("keep_alive").GetInt32() == 0 &&
            !Request(custom, false).GetProperty("options").TryGetProperty("num_gpu", out _),
            "independent accelerators and immediate unloading apply to the intended request only");
        Check(custom.Endpoint("http://127.0.0.1:11436") == "http://127.0.0.1:15155" &&
            defaults.Endpoint("http://127.0.0.1:11436") == "http://127.0.0.1:11436" &&
            new OllamaOptions(65536, false, -10, true, 50000).Normalize() == new OllamaOptions(0, false, 0, true, 1440),
            "custom ports stay on loopback and invalid profile values are bounded");
        var profile = System.Text.Json.JsonSerializer.Serialize(new PetSettings { Ollama = custom });
        Check(System.Text.Json.JsonSerializer.Deserialize<PetSettings>(profile)?.Ollama == custom,
            "Ollama resource preferences survive profile serialization");
        var old = System.Text.Json.JsonSerializer.Deserialize<PetSettings>("{\"LocalModelName\":\"text:model\"}")!;
        Check(old.VisionModelName == "" && PetSettings.SelectLocalRequestModel(old.LocalModelName, old.VisionModelName, true) == "text:model", "legacy profile uses same model when explicitly including screen");
        old.VisionModelName = " vision:model ";
        Check(PetSettings.SelectLocalRequestModel(old.LocalModelName, old.VisionModelName, false) == "text:model", "ordinary local chat keeps text model");
        Check(PetSettings.SelectLocalRequestModel(old.LocalModelName, old.VisionModelName, true) == "vision:model", "explicit screen request selects independent vision model");
        Check(PetSettings.SelectLocalRequestModel(null, "vision:model", true) == "vision:model" && PetSettings.SelectLocalRequestModel(null, "vision:model", false) == "", "vision choice does not silently substitute for missing text model");
        Check(PetSettings.SelectLocalRequestModel(" text:model ", "  ", true) == "text:model", "blank vision preference falls back to text model");
        var loaded = System.Text.Json.JsonSerializer.Deserialize<PetSettings>(System.Text.Json.JsonSerializer.Serialize(old))!;
        Check(loaded.LocalModelName == old.LocalModelName && loaded.VisionModelName == old.VisionModelName, "independent vision model roundtrips in settings");
    }

    private static void TestAddressPreferences()
    {
        var memory = new Companion { Nickname = "Alex" };
        const string text = "Hello, human! Our human is here. The human brain.";
        var settings = new PetSettings();
        Check(memory.Address(text, settings) == "Hello, Alex! Alex is here. The human brain.", "address preference defaults to remembered nickname");
        settings.AddressStyle = AddressStyle.Swarm;
        Check(memory.Address(text, settings) == "Hello, swarm! The swarm is here. The human brain.", "swarm addressing preserves normal human adjectives");
        settings.AddressStyle = AddressStyle.Boss;
        Check(memory.Address("Hey Human, our human is here.", settings) == "Hey Boss, the boss is here.", "boss address preserves capitalization and sentence grammar");
        Check(memory.Interpret("hello", DateTimeOffset.Now, "", settings) == new PetCommand("reply", "Hi, boss!"), "direct chat greeting follows explicit address preset");
        settings.AddressStyle = AddressStyle.Human;
        Check(memory.Address(text, settings) == text, "human preset bypasses the remembered name");
        settings.AddressStyle = AddressStyle.Original;
        Check(memory.Address(text, settings) == text, "English original preset preserves authored wording");
        settings.AddressStyle = AddressStyle.Custom; settings.CustomAddress = "<Captain> ";
        Check(memory.Address(text, settings) == "Hello, Captain! Captain is here. The human brain.", "custom address cleans markup and uses exact chosen title");
        memory.RememberFacts = false;
        Check(memory.Address(text, settings).Contains("Captain") && memory.Address(text) == text, "explicit address preference is separate from paused personal memory");
        settings.CustomAddress = "  ";
        Check(memory.Address(text, settings) == text, "blank custom address uses original wording");
        Check(AddressPreferences.Clean("12345678901234567890") == "1234567890123456" &&
            AddressPreferences.Clean(" Boss\n{}<> ") == "Boss", "custom titles are bounded and control characters removed");
        var result = System.Text.Json.JsonSerializer.Deserialize<PetSettings>(System.Text.Json.JsonSerializer.Serialize(settings))!;
        Check(result.AddressStyle == AddressStyle.Custom && result.CustomAddress == "  ", "address preference roundtrips independently of stored memories");
    }
}
