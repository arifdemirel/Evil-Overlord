using System.IO;
using System.Text.Json;
using NeuroPet.Core;

static partial class Program
{
    static void CheckVoiceDefaultMigration()
    {
        string dir = Path.Combine(Path.GetTempPath(), "evilpet-voice-migration-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // Settings saved by a build whose VoiceEnabled default was false:
            // the installer preserves settings.json on upgrade, so Load must
            // flip it once instead of trusting the stale value.
            string legacy = Path.Combine(dir, "legacy.json");
            File.WriteAllText(legacy, "{\"VoiceEnabled\":false}");
            var migrated = PetSettings.Load(legacy);
            Check(migrated.VoiceEnabled && migrated.VoiceDefaultMigrated,
                "legacy settings with VoiceEnabled=false migrate to true once");
            using (var doc = JsonDocument.Parse(File.ReadAllText(legacy)))
                Check(doc.RootElement.GetProperty("VoiceEnabled").GetBoolean() &&
                      doc.RootElement.GetProperty("VoiceDefaultMigrated").GetBoolean(),
                    "migration is persisted back to settings.json");

            // A deliberate disable after migration must survive reloads.
            string disabled = Path.Combine(dir, "disabled.json");
            File.WriteAllText(disabled, "{\"VoiceEnabled\":false,\"VoiceDefaultMigrated\":true}");
            Check(!PetSettings.Load(disabled).VoiceEnabled,
                "deliberate voice disable persists after migration");

            Check(new PetSettings().VoiceEnabled, "fresh settings default to voice enabled");
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
