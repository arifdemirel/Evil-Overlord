using System.Diagnostics;
using System.IO;

namespace NeuroPet.Core;

public sealed record VoiceServices(string EarFolder = "", string NeoFolder = "", string NeoUrl = "http://127.0.0.1:18600",
    string Executable = "", string Arguments = "", string WorkDir = "", int IdleMinutes = 10, bool ClipsWhenBusy = false)
{
    public bool CanPlayClip(bool busy, bool game, bool quiet, bool muted, bool resting) =>
        !muted && !quiet && !resting && (ClipsWhenBusy || !busy && !game);

    public static bool LocalFolder(string? value) => string.IsNullOrWhiteSpace(value) ||
        Path.IsPathFullyQualified(value) && char.IsAsciiLetter(value[0]) && value[1] == ':' &&
        value.IndexOfAny(Path.GetInvalidPathChars()) < 0;

    public static string? LocalAddress(string? raw)
    {
        if (!Uri.TryCreate(raw?.Trim(), UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https") || !uri.IsLoopback || uri.Port < 1 ||
            uri.UserInfo.Length + uri.Query.Length + uri.Fragment.Length != 0 ||
            uri.Host is not ("127.0.0.1" or "localhost" or "[::1]")) return null;
        return uri.AbsoluteUri.TrimEnd('/');
    }

    public string? Validate()
    {
        if (ServiceAddress.Parse(NeoUrl) == null) return "Use an HTTPS server, localhost or a private network IP for NeoTTS.";
        if (LocalAddress(NeoUrl) == null && !string.IsNullOrEmpty(Executable)) return "Automatic NeoTTS startup requires a local server.";
        if (IdleMinutes is < 1 or > 240) return "Use an idle timeout from 1 to 240 minutes.";
        if (!LocalFolder(EarFolder) || !LocalFolder(NeoFolder) || !LocalFolder(WorkDir))
            return "Use full drive paths for local service folders, or leave them blank.";
        if (!string.IsNullOrEmpty(Executable) && (!LocalFolder(Executable) || !Executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
            return "Select a local NeoTTS .exe using its full path, or leave it blank.";
        return null;
    }

    public ProcessStartInfo Launch()
    {
        if (Validate() != null || string.IsNullOrEmpty(Executable)) throw new InvalidOperationException("No local NeoTTS launch configured.");
        return new ProcessStartInfo(Executable)
        {
            Arguments = Arguments ?? "", WorkingDirectory = string.IsNullOrWhiteSpace(WorkDir) ? Path.GetDirectoryName(Executable)! : WorkDir,
            UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden
        };
    }
}
