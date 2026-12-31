using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;

namespace NeuroPet.App;

// A copied profile cannot silently redirect requests to a new server.
internal static class ServerApproval
{
    private static string FileName(string service) => Path.Combine(AppContext.BaseDirectory, service + "-address.dpapi");
    internal static bool Allowed(string service, string address)
    {
        if (new Uri(address).IsLoopback) return true;
        try
        {
            return ProtectedData.Unprotect(File.ReadAllBytes(FileName(service)), null, DataProtectionScope.CurrentUser)
                .AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(service + "|" + address));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException) { return false; }
    }

    internal static bool Confirm(Window owner, string service, string address)
    {
        if (Allowed(service, address)) return true;
        string content = service == "Ollama" ? "chat messages and character descriptions" : "text for speech";
        string warning = address.StartsWith("http:") ? "\nThis address uses unencrypted HTTP. Use a trusted network." : "";
        if (System.Windows.MessageBox.Show(owner,
            $"Allow Evil Pet to send {content} to this server?\n\n{address}\n\nScreenshots are restricted to this computer.{warning}",
            service + " server", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return false;
        try
        {
            File.WriteAllBytes(FileName(service), ProtectedData.Protect(Encoding.UTF8.GetBytes(service + "|" + address),
                null, DataProtectionScope.CurrentUser));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException)
        { System.Windows.MessageBox.Show(owner, "Could not save this server preference."); return false; }
    }
}
