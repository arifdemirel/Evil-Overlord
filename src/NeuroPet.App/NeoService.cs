using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NeuroPet.Core;

namespace NeuroPet.App;

// Only a launch command approved in Settings by this Windows user may run automatically.
internal static class NeoService
{
    private static Process? _owned;
    private static long _lastUse;
    private static long _retry;
    private static readonly string Approval = Path.Combine(AppContext.BaseDirectory, "neo-launch.dpapi");
    private static byte[] Identity(VoiceServices s) =>
        JsonSerializer.SerializeToUtf8Bytes(new[] { s.Executable, s.Arguments, s.WorkDir, s.NeoUrl });

    internal static bool Approved(VoiceServices s)
    {
        if (string.IsNullOrEmpty(s.Executable) || s.Validate() != null) return false;
        try
        {
            return ProtectedData.Unprotect(File.ReadAllBytes(Approval), null, DataProtectionScope.CurrentUser)
                .AsSpan().SequenceEqual(Identity(s));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException) { return false; }
    }

    internal static void Approve(VoiceServices s)
    {
        File.WriteAllBytes(Approval, ProtectedData.Protect(Identity(s), null, DataProtectionScope.CurrentUser));
    }

    internal static async Task EnsureStarted(VoiceServices s, CancellationToken ct)
    {
        _lastUse = Environment.TickCount64;
        if (string.IsNullOrEmpty(s.Executable)) return;
        try
        {
            using var probe = CancellationTokenSource.CreateLinkedTokenSource(ct);
            probe.CancelAfter(TimeSpan.FromSeconds(2));
            await SpeechServices.AvailableVoices(false, probe.Token, address: s.NeoUrl);
            return;
        }
        catch (HttpRequestException e) when (e.HttpRequestError == HttpRequestError.ConnectionError) { }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return; }
        catch (Exception) when (!ct.IsCancellationRequested) { return; } // Existing service with a different voices response.
        ct.ThrowIfCancellationRequested();
        if (_owned is not { HasExited: false })
        {
            if (Environment.TickCount64 < _retry || !Approved(s)) return;
            _retry = Environment.TickCount64 + 60000;
            _owned?.Dispose();
            _owned = Process.Start(s.Launch());
        }
        for (int i = 0; i < 40 && _owned is { HasExited: false }; i++)
        {
            await Task.Delay(500, ct);
            try { await SpeechServices.AvailableVoices(false, ct, address: s.NeoUrl); break; }
            catch (HttpRequestException e) when (e.HttpRequestError == HttpRequestError.ConnectionError) { }
        }
        _lastUse = Environment.TickCount64;
    }

    internal static void CheckIdle(int minutes)
    {
        if (Environment.TickCount64 - _lastUse >= Math.Clamp(minutes, 1, 240) * 60000L) Stop();
    }

    internal static void Stop()
    {
        if (_owned == null) return;
        try
        {
            if (!_owned.HasExited) _owned.Kill(entireProcessTree: true);
            _owned.Dispose();
            _owned = null;
            _retry = 0;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }
}
