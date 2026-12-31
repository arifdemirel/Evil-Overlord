using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NeuroPet.Core;

public static class PetEvents
{
    public static string? Birthday(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var parts = value.Trim().Replace('/', '-').Replace('.', '-').Split('-', StringSplitOptions.TrimEntries);
        if (parts.Length is not (2 or 3)) return null;
        string full = parts.Length == 2 ? "2000-" + string.Join('-', parts) : string.Join('-', parts);
        if (!DateOnly.TryParseExact(full, "yyyy-M-d", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            || day.Year < 1900) return null;
        return day.ToString(parts.Length == 2 ? "MM-dd" : "yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    public static bool IsBirthday(string? date, DateOnly day) =>
        Birthday(date) is { Length: > 0 } normalized && normalized[^5..] == day.ToString("MM-dd", CultureInfo.InvariantCulture);

    public static int Age(string? date, int year) =>
        Birthday(date) is { Length: 10 } full && int.TryParse(full[..4], out int born) && year - born is > 0 and < 130 ? year - born : 0;

    public static string? NewYearNotice(DateTime local, int told, int near, long runningMs, uint? idleMs)
    {
        if (local.Month != 12 || local.Day != 31 || idleMs is null or > 180000) return null;
        double minutes = (local.Date.AddDays(1) - local).TotalMinutes;
        if (minutes is > 8 and < 10.5 && near != local.Year) return "eve.near";
        if (minutes is > 20 and < 360 && runningMs > 120000 && told != local.Year) return "eve.soon";
        return null;
    }

    public static bool CountsDown(int seconds, int index, int players) =>
        seconds is >= 1 and <= 10 && (seconds <= 3 || players == 1 || seconds % 2 == index);

    public static bool CloseToMidnight(DateTime local) =>
        local is { Month: 12, Day: 31, Hour: 23, Minute: >= 56 };

    public static DateTime? NewYear(DateTime local, int celebrated)
    {
        var zero = local.Month == 12 ? new DateTime(local.Year + 1, 1, 1) : new DateTime(local.Year, 1, 1);
        return zero.Year > celebrated && (zero - local).TotalSeconds is > -86400 and <= 66 ? zero : null;
    }
}

public sealed class QuoteBook
{
    private readonly List<string> _recent = new();
    public string? Pick(string? source, string character)
    {
        var speaker = PetResources.Speaker(character);
        if (speaker == "Tuteling" || string.IsNullOrWhiteSpace(source)) return null;
        var options = new HashSet<string>();
        foreach (string line in source[..Math.Min(20000, source.Length)].Split('\n', StringSplitOptions.TrimEntries))
        {
            if (line.StartsWith('#')) continue;
            var match = Regex.Match(line, @"^(evil|neuro)\s*:\s*(.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (match.Success && (speaker == "Eviling") != match.Groups[1].Value.Equals("evil", StringComparison.OrdinalIgnoreCase)) continue;
            var text = match.Success ? match.Groups[2].Value : line;
            if (text.Length is > 0 and <= 160) options.Add(text);
        }
        if (options.Count == 0) return null;
        var fresh = options.Except(_recent).ToArray();
        string choice = fresh.Length > 0 ? fresh[Random.Shared.Next(fresh.Length)] : _recent.First(options.Contains);
        _recent.Remove(choice);
        _recent.Add(choice);
        if (_recent.Count > 400) _recent.RemoveAt(0);
        return choice;
    }
}

public sealed record LocalWeather(string Town, double Celsius, int Code)
{
    public bool Rain => Code is >= 51 and <= 67 or >= 80 and <= 82 or >= 95;
    public bool Snow => Code is >= 71 and <= 77 or 85 or 86;
    public bool Scarf(int threshold) => Snow || Celsius <= threshold;
    public string Description => $"{Town}, {Celsius:0.#} °C · {(Rain ? "rain" : Snow ? "snow" : "dry")}";

    public static async Task<LocalWeather> Read(string town, HttpClient http, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(town) || town.Length > 100) throw new ArgumentException("Enter a town.");
        var query = Uri.EscapeDataString(town.Trim());
        using var places = JsonDocument.Parse(await http.GetByteArrayAsync(
            $"https://geocoding-api.open-meteo.com/v1/search?name={query}&count=1&language=en", token).ConfigureAwait(false));
        if (!places.RootElement.TryGetProperty("results", out var list) || list.GetArrayLength() == 0)
            throw new ArgumentException("Town not found.");
        var place = list[0];
        double lat = place.GetProperty("latitude").GetDouble(), lon = place.GetProperty("longitude").GetDouble();
        if (Math.Abs(lat) > 90 || Math.Abs(lon) > 180) throw new ArgumentException("Invalid location.");
        string url = FormattableString.Invariant($"https://api.open-meteo.com/v1/forecast?latitude={lat}&longitude={lon}&current=temperature_2m,weather_code");
        using var report = JsonDocument.Parse(await http.GetByteArrayAsync(url, token).ConfigureAwait(false));
        var now = report.RootElement.GetProperty("current");
        return new(place.GetProperty("name").GetString() ?? town, now.GetProperty("temperature_2m").GetDouble(),
            now.GetProperty("weather_code").GetInt32());
    }
}
