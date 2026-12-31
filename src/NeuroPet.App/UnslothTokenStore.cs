using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace NeuroPet.App;

// Local Unsloth endpoint only. The token is encrypted for the current Windows user.
internal static class UnslothTokenStore
{
    internal static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "unsloth.dpapi");
    private static readonly byte[] Purpose = Encoding.UTF8.GetBytes("EvilPet.Unsloth.127.0.0.1:8888.v1");

    internal static void Save(string path, string token)
    {
        if (string.IsNullOrWhiteSpace(token)) throw new ArgumentException("Enter a token before saving.");
        byte[] plain = Encoding.UTF8.GetBytes(token);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var encrypted = ProtectedData.Protect(plain, Purpose, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(temporary, encrypted);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    internal static string? Load(string path)
    {
        if (!File.Exists(path)) return null;
        byte[] plain = ProtectedData.Unprotect(File.ReadAllBytes(path), Purpose, DataProtectionScope.CurrentUser);
        try { return Encoding.UTF8.GetString(plain); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    internal static void Forget(string path) => File.Delete(path);
}
