using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NeuroPet.Core;

public static class CatalogCaptions
{
    // The service uses either elapsed seconds or an hours/minutes/seconds clock.
    private static bool TryTime(JsonElement value, out double seconds)
    {
        seconds = 0;
        if (value.ValueKind == JsonValueKind.Number) return value.TryGetDouble(out seconds);
        if (value.ValueKind != JsonValueKind.String || value.GetString() is not { Length: <= 24 } clock) return false;
        var fields = clock.Split(':');
        if (fields.Length is not (2 or 3)) return false;
        for (int i = 0; i < fields.Length; i++)
        {
            var format = i == fields.Length - 1 ? NumberStyles.AllowDecimalPoint : NumberStyles.None;
            if (!double.TryParse(fields[i], format, CultureInfo.InvariantCulture, out var part) ||
                !double.IsFinite(part) || part < 0 || i > 0 && part >= 60) return false;
            seconds = seconds * 60 + part;
        }
        return true;
    }

    public static string? ConvertToLrc(ReadOnlyMemory<byte> json)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 12 });
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
        var output = new StringBuilder();
        bool words = false;
        foreach (var row in doc.RootElement.EnumerateArray().Take(10000))
        {
            if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("time", out var time) ||
                !TryTime(time, out double seconds) || !double.IsFinite(seconds) || seconds is < 0 or >= 86400 ||
                !row.TryGetProperty("text", out var text) || text.ValueKind != JsonValueKind.String ||
                text.GetString() is not { Length: <= 2048 } raw) continue;
            var line = Regex.Replace(raw, @"[\s\p{Cc}]+", " ").Trim().Replace('[', '(').Replace(']', ')');
            if (Regex.IsMatch(line, @"^(?:[♪♫\s]|🎵)+$")) line = "";
            words |= line.Length != 0;
            int tick = (int)Math.Round(seconds * 100, MidpointRounding.AwayFromZero);
            output.Append(CultureInfo.InvariantCulture, $"[{tick / 6000:00}:{tick / 100 % 60:00}.{tick % 100:00}]");
            output.AppendLine(line);
        }
        return words ? output.ToString() : null;
    }
}
