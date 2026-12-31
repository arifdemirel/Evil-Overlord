using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NeuroPet.Core;

namespace NeuroPet.App;

// Explicit opt-in. Bind both the secret and its destination to this Windows user.
internal record ProviderProfile(string Provider, string Endpoint, string Model, string Token)
{
    internal static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "online.dpapi");

    internal void Save(string path)
    {
        _ = new HostedChat(Provider, Endpoint);
        byte[] plain = JsonSerializer.SerializeToUtf8Bytes(this);
        try
        {
            byte[] encrypted = ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(path + ".tmp", encrypted);
            File.Move(path + ".tmp", path, true);
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    internal static ProviderProfile? Load(string path)
    {
        if (!File.Exists(path)) return null;
        var plain = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
        try
        {
            var saved = JsonSerializer.Deserialize<ProviderProfile>(plain);
            if (saved == null || !HostedChat.Providers.TryGetValue(saved.Provider, out var url) ||
                url.Length > 0 && url != saved.Endpoint) return null;
            _ = new HostedChat(saved.Provider, saved.Endpoint);
            return saved;
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }
}
