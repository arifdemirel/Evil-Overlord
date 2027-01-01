using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Windows.Threading;
using NeuroPet.Core.Deployment;

namespace NeuroPet.App;

internal sealed class UpdateHost : IDisposable
{
    private static string AppFolder => Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
    private static readonly bool Standalone = File.Exists(Path.Combine(AppFolder, "tools", "standalone_update.ps1")) &&
        File.Exists(Path.Combine(AppFolder, "coreclr.dll"));
    private static string Root => Standalone ? AppFolder : Path.GetDirectoryName(AppFolder)!;
    private static string Script => Path.Combine(Root, "tools", Standalone ? "standalone_update.ps1" : "native_update.ps1");
    private static readonly string UpdateArea = AppRelease.UpdateDirectory(AppFolder, Standalone);
    private static bool Waiting => File.Exists(Path.Combine(UpdateArea, "ready.txt")) ||
        File.Exists(Path.Combine(UpdateArea, "transaction.txt"));
    private static string StatePath => Path.Combine(AppFolder, "update-preferences.json");
    private static bool CanRestart => Standalone || Path.GetFileName(AppFolder).Equals("native", StringComparison.OrdinalIgnoreCase) &&
        File.Exists(Script) && File.Exists(Path.Combine(Root, "quick_start.bat"));
    private static readonly Assembly Assembly = typeof(UpdateHost).Assembly;
    private static string Metadata(string name) =>
        Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(x => x.Key == name)?.Value ?? "";
    internal static readonly string Repository = Metadata("UpdateRepository");
    internal static readonly string Version = Assembly.GetName().Version!.ToString(3);
    private readonly HttpClient _http = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(20) };
    private readonly AppRelease? _release;
    private UpdatePreferences _prefs = new();
    internal string? OfferedVersion { get; private set; }
    internal string? SkippedVersion => _prefs.SkippedVersion;
    internal bool Automatic => _prefs.Automatic;
    internal bool Configured => _release != null;
    internal bool Pending => CanRestart && Waiting;
    internal bool Checking { get; private set; }
    internal string Status { get; private set; } = "This local build has no GitHub release channel.";
    internal event Action? Changed;
    internal event Action<string>? Downloaded;
    internal event Action<string>? Offered;

    internal UpdateHost()
    {
        try
        {
            if (File.Exists(StatePath))
                _prefs = JsonSerializer.Deserialize<UpdatePreferences>(File.ReadAllBytes(StatePath)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        if (Pending) Status = "App update ready. Restart to install.";
        if (!CanRestart || !AppRelease.ValidRepository(Repository) || Metadata("UpdatePublicKey") is not { Length: > 0 } key) return;
        _release = new(Repository, key, Version, AppFolder, _http, Standalone);
        if (!Pending) Status = _prefs.LastCheck is { } last ? $"Last check on {last.LocalDateTime:g}." : "Ready to check GitHub.";
        _timer.Tick += async (_, _) =>
        {
            _timer.Interval = TimeSpan.FromHours(1);
            if (Automatic && !Pending && Due(_prefs.LastCheck, DateTimeOffset.UtcNow)) await CheckAsync();
        };
        if (Automatic) _timer.Start();
    }

    internal static bool Due(DateTimeOffset? last, DateTimeOffset now) =>
        last == null || last > now || now - last >= TimeSpan.FromHours(24);

    private void Save(UpdatePreferences preferences)
    {
        string temp = StatePath + ".tmp";
        File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(preferences));
        File.Move(temp, StatePath, true);
        _prefs = preferences;
    }

    internal void SetAutomatic(bool on)
    {
        Save(_prefs with { Automatic = on });
        if (!on) _timer.Stop();
        else if (Configured) { _timer.Interval = TimeSpan.FromSeconds(20); _timer.Start(); }
        Changed?.Invoke();
    }

    internal async Task CheckAsync()
    {
        if (_release == null || Checking || Pending || _lifetime.IsCancellationRequested) return;
        Checking = true;
        Status = "Checking GitHub and verifying signed updates…";
        Changed?.Invoke();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        try
        {
            var release = await Task.Run(() => _release.FindLatest(timeout.Token), timeout.Token);
            if (_lifetime.IsCancellationRequested) return;
            string? version = release?.Version;
            string? previous = OfferedVersion;
            OfferedVersion = version != null && !_prefs.IsSkipped(version) ? version : null;
            Status = version == null ? "You have the latest version." : OfferedVersion == null
                ? $"Version {version} is skipped. Newer releases will still be offered."
                : $"Version {version} is available. Download it or skip this release.";
            try { Save(_prefs with { LastCheck = DateTimeOffset.UtcNow }); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Status += " Could not save the check time."; }
            if (OfferedVersion is { } offered && offered != previous) Offered?.Invoke(offered);
        }
        catch (OperationCanceledException) { Status = "The check was cancelled or timed out. Try again later."; }
        catch (Exception error) { Status = "Update unavailable. " + error.Message; }
        finally { Checking = false; Changed?.Invoke(); }
    }

    internal void SkipOffered()
    {
        if (Checking || Pending || OfferedVersion is not { } version) return;
        Save(_prefs.Skip(version));
        OfferedVersion = null;
        Status = $"Version {version} is skipped. Newer releases will still be offered.";
        Changed?.Invoke();
    }

    internal void ClearSkip()
    {
        if (Checking || _prefs.SkippedVersion == null) return;
        Save(_prefs with { SkippedVersion = null, LastCheck = null });
        Status = Pending ? "App update ready. Restart to install." : "Skip cleared. Check again for available updates.";
        Changed?.Invoke();
    }

    internal async Task DownloadAsync()
    {
        if (_release == null || Checking || Pending || _lifetime.IsCancellationRequested || OfferedVersion is not { } expected) return;
        Checking = true;
        Status = "Downloading and verifying the selected release...";
        Changed?.Invoke();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        try
        {
            var version = await Task.Run(() => _release.CheckAndStage(timeout.Token, expected), timeout.Token);
            if (_lifetime.IsCancellationRequested) return;
            OfferedVersion = null;
            Status = $"Version {version} is ready. Restart to install.";
            if (version != null) Downloaded?.Invoke(version);
        }
        catch (OperationCanceledException) { Status = "The download was cancelled or timed out. Try again later."; }
        catch (Exception error) { OfferedVersion = null; Status = "Update unavailable. " + error.Message; }
        finally { Checking = false; Changed?.Invoke(); }
    }

    internal static bool RelaunchIfPending()
    {
        if (!CanRestart || Environment.GetEnvironmentVariable(StartupCheck.Variable) != null ||
            (!Waiting && !File.Exists(Path.Combine(UpdateArea, "startup.txt")))) return false;
        try { Restart(); return true; }
        catch (Exception e)
        {
            System.Windows.MessageBox.Show("Update deferred. Reopen Evil Pet to retry.\n" + e.Message, "Evil Pet");
            return false;
        }
    }

    internal static void Restart()
    {
        if (!CanRestart) throw new IOException("Exit and open the app again to finish setup.");
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Root
        };
        foreach (string value in new[] { "-NoProfile", "-File", Script, "-Action", "Restart", "-WaitForId", Environment.ProcessId.ToString() })
            info.ArgumentList.Add(value);
        using var launcher = Process.Start(info) ?? throw new IOException("Could not start the updater.");
    }

    public void Dispose()
    {
        _timer.Stop();
        _lifetime.Cancel();
        _http.Dispose();
        _lifetime.Dispose();
    }
}

public partial class MainWindow
{
    private UpdateHost? _updates;
    private DistributionWindow? _distribution;

    internal void EnableUpdates()
    {
        _updates = new UpdateHost();
        _updates.Offered += version =>
        {
            if (!_locked && !_gameMode && !_busy && !Memory.Silent(DateTimeOffset.Now))
                ShowBubble($"Evil Pet {version} is available. Open Updates and assets to download or skip it.");
        };
        _updates.Downloaded += version =>
        {
            if (!_locked && !_gameMode && !_busy && !Memory.Silent(DateTimeOffset.Now))
                ShowBubble($"Evil Pet {version} is ready. Restart to update.");
        };
    }

    private void OpenDistribution()
    {
        if (_distribution is { IsVisible: true }) { _distribution.Activate(); return; }
        _updates ??= new UpdateHost();
        _distribution = new DistributionWindow(_updates);
        _distribution.Closed += (_, _) => _distribution = null;
        _distribution.Show();
    }

    internal static void RestartAfterUpdate()
    {
        UpdateHost.Restart();
        ExitPets();
    }
}
