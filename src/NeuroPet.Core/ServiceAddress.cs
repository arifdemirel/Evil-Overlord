using System.Net;
using System.Text.RegularExpressions;

namespace NeuroPet.Core;

public static class ServiceAddress
{
    public static string? Parse(string? input, bool ollama = false)
    {
        var text = input?.Trim().TrimEnd('/');
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (!text.Contains("://")) text = "http://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") ||
            uri.UserInfo.Length + uri.Fragment.Length + uri.Query.Length != 0 || uri.Port < 1 ||
            text.Contains('\\') || uri.Host is "0.0.0.0" or "[::]") return null;
        if (uri.Scheme == "http" && !uri.IsLoopback)
        {
            if (!IPAddress.TryParse(uri.Host, out var address)) return null;
            var b = address.GetAddressBytes();
            if (b.Length != 4 || !(b[0] == 10 || b[0] == 192 && b[1] == 168 ||
                b[0] == 172 && b[1] is >= 16 and <= 31)) return null;
        }
        string normalized = uri.AbsoluteUri.TrimEnd('/');
        return ollama ? uri.GetLeftPart(UriPartial.Authority) +
            Regex.Replace(uri.AbsolutePath.TrimEnd('/'), "/(api|v1)(/.*)?$", "", RegexOptions.IgnoreCase) : normalized;
    }
}
