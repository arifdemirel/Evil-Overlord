namespace NeuroPet.Core;

/// <summary>Combine per-process engine utilization by physical engine and take the busiest engine.</summary>
public static class GpuLoad
{
    public static double? Peak(IEnumerable<(string Instance, double Percent)> entries)
    {
        var engines = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (instance, percent) in entries)
        {
            if (instance == null || !double.IsFinite(percent) || percent < 0) continue;
            int offset = instance.IndexOf("_luid_", StringComparison.OrdinalIgnoreCase);
            if (!instance.StartsWith("pid_", StringComparison.OrdinalIgnoreCase) || offset < 0) continue;
            string engine = instance[(offset + 1)..].Split('#')[0];
            if (!engine.Contains("_phys_", StringComparison.OrdinalIgnoreCase) ||
                !engine.Contains("_eng_", StringComparison.OrdinalIgnoreCase)) continue;
            engines[engine] = Math.Min(100, engines.GetValueOrDefault(engine) + Math.Min(100, percent));
        }
        return engines.Count == 0 ? null : engines.Values.Max() / 100;
    }
}