namespace NeuroPet.Core;

public static class DictationShortcut
{
    public static IReadOnlyList<string> Choices { get; } = Array.AsReadOnly(new[] { "F8", "F9", "F10", "F6", "Pause", "Scroll Lock", "Right Ctrl", "Off" });
    public static string Normalize(string? value) => value == null ? "F8" :
        Choices.FirstOrDefault(x => x.Replace(" ", "").Equals(value.Trim().Replace(" ", ""), StringComparison.OrdinalIgnoreCase)) ?? "Off";
    public static bool HoldKey(int key) => key is 0x13 or 0xA3;

    public static int VirtualKey(string? value) => Normalize(value) switch
    {
        "F6" => 0x75, "F8" => 0x77, "F9" => 0x78, "F10" => 0x79, "Scroll Lock" => 0x91, "Pause" => 0x13, "Right Ctrl" => 0xA3, _ => 0
    };
}
