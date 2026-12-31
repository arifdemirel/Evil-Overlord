namespace NeuroPet.Core;

/// <summary>Opt-in foreground application names and a stable CPU quiet rule.
/// Match executable basenames only; never record windows, titles or paths.</summary>
public static class QuietRules
{
    public static string[] EnabledApps(PetSettings settings, bool foreground)
    {
        if (!settings.DetectBusy || !settings.CheckBusyApps) return [];
        var names = Names(foreground ? settings.QuietApplications : settings.QuietRunningApplications);
        return string.IsNullOrWhiteSpace(settings.IgnoredBusyApps) ? names :
            names.Except(Names(settings.IgnoredBusyApps), StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static int[] EnabledPorts(PetSettings settings) =>
        settings.DetectBusy && settings.CheckBusyPorts ? ServicePorts(settings.QuietServicePorts) : [];

    public static string[] Names(string? text) => (text ?? "").Split(new[] { ',', ';', '\r', '\n' },
        StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(Name).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    private static string Name(string? value)
    {
        string name = (value ?? "").Trim();
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        if (name.Length == 0 || name.IndexOfAny(new[] { '<', '>', ':', '"', '/', '\\', '|', '?', '*' }) >= 0 ||
            name.Any(char.IsControl)) return "";
        return name;
    }

    public static bool Matches(string? foregroundName, IEnumerable<string> configuredNames)
    {
        string name = Name(foregroundName);
        return name.Length > 0 && configuredNames.Contains(name, StringComparer.OrdinalIgnoreCase);
    }

    public static int[] ServicePorts(string? text) =>
        (text ?? "").Split([',', ';', ' ', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => int.TryParse(s, out int n) ? n : 0).Where(n => n is > 0 and <= 65535)
            .Distinct().ToArray();

    public static int? ActiveService(int[] ports, IEnumerable<System.Net.IPEndPoint> listeners)
    {
        foreach (var endpoint in listeners)
            if (ports.Contains(endpoint.Port) && (System.Net.IPAddress.IsLoopback(endpoint.Address) ||
                endpoint.Address.Equals(System.Net.IPAddress.Any) || endpoint.Address.Equals(System.Net.IPAddress.IPv6Any)))
                return endpoint.Port;
        return null;
    }

    public static bool CpuBusy(double cpu, int thresholdPercent, bool wasBusy)
    {
        double threshold = Math.Clamp(thresholdPercent, 50, 100) / 100d;
        return double.IsFinite(cpu) && cpu >= threshold - (wasBusy ? .08 : 0);
    }
}
