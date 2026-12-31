using System.Globalization;
using System.Text.RegularExpressions;

namespace NeuroPet.Core;

public static class AddressPreferences
{
    public static string Clean(string? value)
    {
        string safe = Regex.Replace(value ?? "", "[\\p{C}{}<>\\\"|\\\\]", "").Trim();
        var text = new StringInfo(safe);
        return text.LengthInTextElements <= 16 ? safe : text.SubstringByTextElements(0, 16).Trim();
    }
}
