using NeuroPet.Core;

static partial class Program
{
    private static void TestDictationShortcut()
    {
        Check(new PetSettings().DictationKey == "F8" && DictationShortcut.VirtualKey(null) == 0x77,
            "legacy profiles default to F8");
        Check(DictationShortcut.Normalize(" f9 ") == "F9" && DictationShortcut.VirtualKey("F9") == 0x78 &&
            DictationShortcut.VirtualKey("F6") == 0x75 && DictationShortcut.VirtualKey("F10") == 0x79 &&
            DictationShortcut.VirtualKey("Scroll Lock") == 0x91, "supported dictation keys map to Windows virtual keys");
        Check(DictationShortcut.VirtualKey("Off") == 0 && DictationShortcut.VirtualKey("Right Ctrl") == 0xA3 &&
            DictationShortcut.VirtualKey("unknown") == 0, "off and unrecognized keys cannot register a global shortcut");
        Check(DictationShortcut.VirtualKey("RightCtrl") == 0xA3 && DictationShortcut.VirtualKey("Pause") == 0x13 &&
            DictationShortcut.VirtualKey("ScrollLock") == 0x91, "Java hold shortcuts include Pause and the right control key only");
        var hold = new ShortcutHold();
        Check(!hold.Update(true, 1) && !hold.Update(false, 80) && !hold.Update(true, 90) &&
            !hold.Update(true, 209) && hold.Update(true, 210) && !hold.Update(true, 255),
            "short taps never arm dictation and sustained press fires once");
        hold.Reset();
        Check(!hold.Update(true, 800) && !hold.Update(false, 850) && !hold.Update(true, 880) &&
            hold.Update(true, 1000), "consent or shortcut reset waits for a fresh key press");
        var settings = System.Text.Json.JsonSerializer.Deserialize<PetSettings>("{\"DictationKey\":\"F9\"}")!;
        Check(settings.DictationKey == "F9" && settings.MicrophoneAccess == MicrophoneConsent.Ask && !settings.DesktopDictation,
            "changing the shortcut never enables microphone permission or global dictation");
    }
}
