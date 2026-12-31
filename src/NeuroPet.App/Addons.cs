using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Button = System.Windows.Controls.Button;

namespace NeuroPet.App;

internal partial record Addon(string Name, string Folder, string Executable, string[] Parts, int Port)
{
    internal static readonly Addon Chat = new("Ollama · Qwen 2.5 1.5B", "ai", "ollama.exe", ["MODEL"], 11436);
    internal static readonly Addon Voice = new("Live Voice · CPU", "voice_engine", "python/python.exe", ["VOICE"], 18601);
    internal static readonly Addon Ear = new("Whisper · F8 dictation", "ear", "app/whisper-server.exe", ["EAR_PROGRAM", "EAR_MODEL"], 18633);
    internal static IEnumerable<Addon> All => [Chat, Voice, Ear];
    internal static readonly string Pack = Path.Combine(AppContext.BaseDirectory, "assets", "NeuroPet");
    internal static readonly string Storage = Path.Combine(AppContext.BaseDirectory, "addons");
    internal static NeuroPet.Core.VoiceServices Services { get; set; } = new();
    internal bool ExternalEar => ReferenceEquals(this, Ear) && !string.IsNullOrWhiteSpace(Services.EarFolder);
    internal string Location => ExternalEar ? Services.EarFolder : Path.Combine(Storage, Folder);
    internal bool Installed => File.Exists(Path.Combine(Location, Executable));
    private Process? _process;
    internal bool Running => _process is { HasExited: false };
    internal static string OllamaUrl => Chat.Running ? "http://127.0.0.1:11436" : "http://127.0.0.1:11434";

    internal ProcessStartInfo LaunchInfo()
    {
        var info = new ProcessStartInfo(Path.Combine(Location, Executable))
        {
            WorkingDirectory = Location, UseShellExecute = false, CreateNoWindow = true
        };
        string[] args;
        if (this == Chat)
        {
            args = ["serve"];
            foreach (var key in info.Environment.Keys.Where(k => k.StartsWith("OLLAMA_", StringComparison.OrdinalIgnoreCase)).ToArray())
                info.Environment.Remove(key);
            info.Environment["OLLAMA_HOST"] = "127.0.0.1:11436";
            info.Environment["OLLAMA_MODELS"] = Path.Combine(Location, "models");
            info.Environment["OLLAMA_NO_CLOUD"] = info.Environment["OLLAMA_NOPRUNE"] = "1";
            info.Environment["OLLAMA_NUM_PARALLEL"] = info.Environment["OLLAMA_MAX_LOADED_MODELS"] = "1";
        }
        else if (this == Voice)
        {
            string service = Path.Combine(AppContext.BaseDirectory, "voice-server", "server.py");
            if (!File.Exists(service)) service = Path.Combine(Pack, "tts", "server.py");
            args = ["-I", "-u", "-B", service, "--port", "18601",
                "--parent", Environment.ProcessId.ToString(), "--idle", Services.IdleMinutes.ToString()];

            var root = string.IsNullOrWhiteSpace(Services.NeoFolder) ? Location : Services.NeoFolder;
            info.Environment["CPU_VOICE_DATA"] = Path.Combine(root, "cpu_voice");
            info.Environment["EVILPET_GPU_RUNTIME"] = Path.Combine(Location, "gpu_runtime");
            info.Environment["NEOTTS_ROOT"] = Path.Combine(root, "neo-tts");
        }
        else args = ["-m", Path.Combine(Location, "ggml-small-q5_1.bin"), "--host", "127.0.0.1",
            "--port", "18633", "-t", Math.Clamp(Environment.ProcessorCount / 2, 2, 6).ToString(), "-nt"];
        foreach (string argument in args) info.ArgumentList.Add(argument);
        return info;
    }

    internal void Start()
    {
        if (Running) return;
        if (!Installed) throw new IOException("Install this component first.");
        _process?.Dispose();
        _process = Process.Start(LaunchInfo()) ?? throw new IOException("Could not start service.");
    }
    internal void Stop()
    {
        if (Running) _process!.Kill(entireProcessTree: true);
        _process?.Dispose();
        _process = null;
    }

    internal record Part(string Id, string FileName, long Bytes, string Digest, string Url);
    internal Part[] Manifest()
    {
        var rows = File.ReadLines(Path.Combine(Pack, "source", "resources", "parts.tsv"))
            .Select(l => l.Split('\t')).Where(c => c.Length == 7).ToDictionary(c => c[0]);
        return Parts.Select(id =>
        {
            string[] row = rows[id];
            string url = row[6].Trim();
            if (Path.GetFileName(row[2]) != row[2] || row[2].Contains(':') || row[1] != Folder ||
                !ValidSources(url)) throw new InvalidDataException("Invalid component manifest.");
            return new Part(id, row[2], long.Parse(row[3]), row[5], url);
        }).ToArray();
    }

    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromMinutes(30) };
    private string CachePath(string root, Part part)
    {
        if (part.Bytes <= 0 || part.Digest.Length != 64 || !part.Digest.All(Uri.IsHexDigit) ||
            Path.GetFileName(part.FileName) != part.FileName || part.FileName.Contains(':'))
            throw new InvalidDataException("Invalid component manifest.");
        string directory = Path.Combine(root, ".downloads", Folder);
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, part.Digest.ToLowerInvariant() + "-" + part.FileName + ".partial");
    }

    internal static async Task Download(Part part, string path, IProgress<string> progress,
        CancellationToken ct, HttpClient? client = null)
    {
        if (part.Bytes <= 0) throw new InvalidDataException("Unexpected file size.");
        ct.ThrowIfCancellationRequested();
        await using var output = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None, 81920, true);
        if (output.Length > part.Bytes) output.SetLength(0);
        long offset = output.Length;
        if (offset == part.Bytes) return; // caller must verify the full SHA-256
        if (!ValidSources(part.Url)) throw new InvalidDataException("Invalid component URL.");
        var sources = Sources(part.Url);
        var http = client ?? Client;
        var ranked = await RankSources(http, sources, part.Bytes, offset, progress, ct);
        int changes = 0;
        while (ranked.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var current = ranked[0];
            ranked.RemoveAt(0);
            double other = ranked.Count == 0 || changes >= 6 ? 0 : ranked[0].Rate;
            progress.Report($"Downloading {part.FileName} from {current.Url.Host}");
            try
            {
                await Transfer(part, current.Url, output, http, other, progress, ct);
                return;
            }
            catch (SlowTransfer slow) when (!ct.IsCancellationRequested && other > 0)
            {
                changes++;
                ranked.Add(new(current.Url, slow.Rate));
                ranked.Sort((a,b) => b.Rate.CompareTo(a.Rate));
            }
            catch (Exception ex) when (ranked.Count > 0 && !ct.IsCancellationRequested &&
                ex is HttpRequestException or InvalidDataException or IOException or OperationCanceledException)
            {
                progress.Report($"Trying another source for {part.FileName}.");
            }
        }
    }

    private static async Task Transfer(Part part, Uri url, FileStream output, HttpClient http,
        double other, IProgress<string> progress, CancellationToken ct)
    {
        long offset = output.Length;
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (offset > 0)
        {
            request.Headers.Range = new RangeHeaderValue(offset, null);
            progress.Report($"Resuming {part.FileName} at {offset * 100 / part.Bytes}%");
        }
        stall.CancelAfter(TimeSpan.FromSeconds(other > 0 ? 15 : 90));
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stall.Token);
        if (string.Equals(response.Content.Headers.ContentType?.MediaType, "text/html", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The download source returned a web page.");
        response.EnsureSuccessStatusCode();
        if (response.StatusCode == HttpStatusCode.PartialContent)
        {
            var range = response.Content.Headers.ContentRange;
            if (range?.Unit != "bytes" || range.From != offset || range.Length != part.Bytes ||
                range.To == null || range.To < offset || range.To >= part.Bytes)
                throw new InvalidDataException("Server returned an incompatible download range. Partial file was kept.");
        }
        else if (response.StatusCode == HttpStatusCode.OK)
        {
            // Servers may ignore Range. Never append a complete response to a partial.
            if (response.Content.Headers.ContentLength is long length && length != part.Bytes)
                throw new InvalidDataException("Unexpected component length.");
            output.SetLength(0);
            offset = 0;
        }
        else throw new InvalidDataException("Unexpected download response.");
        output.Position = offset;
        await using var source = await response.Content.ReadAsStreamAsync(stall.Token);
        long baseline = offset;
        var look = Stopwatch.StartNew();
        byte[] buffer = new byte[262144];
        int last = -1, count;
        while (true)
        {
            stall.CancelAfter(TimeSpan.FromSeconds(other > 0 ? 15 : 90));
            count = await source.ReadAsync(buffer, stall.Token);
            if (count == 0) break;
            if (count > part.Bytes - output.Position) throw new InvalidDataException("Unexpected file size.");
            await output.WriteAsync(buffer.AsMemory(0, count), ct);
            int percent = (int)(output.Position * 100 / part.Bytes);
            if (last != percent) progress.Report($"{part.FileName}   {last = percent}%");
            if (output.Position == part.Bytes) break;
            if (other > 0 && look.Elapsed.TotalSeconds >= 15)
            {
                double rate = (output.Position - baseline) / look.Elapsed.TotalSeconds;
                if (ShouldSwitch(rate, other)) throw new SlowTransfer(rate);
                baseline = output.Position;
                look.Restart();
            }
        }
        if (output.Position != part.Bytes)
            throw new IOException("Download interrupted. Select Download to resume.");
    }

    internal async Task Install(Part[] parts, string root, string? local, IProgress<string> progress, CancellationToken ct)
    {
        string destination = Path.Combine(root, Folder);
        if (Directory.Exists(destination)) throw new IOException("A component folder already exists. Your files were left intact.");
        string stage = Path.Combine(root, ".install-" + Guid.NewGuid().ToString("N"));
        string folder = Path.Combine(stage, Folder);
        Directory.CreateDirectory(folder);
        var downloaded = new List<string>();
        try
        {
            foreach (var part in parts)
            {
                string path = local == null ? CachePath(root, part) : Path.Combine(local, part.FileName);
                if (local == null)
                {
                    await Download(part, path, progress, ct);
                    downloaded.Add(path);
                }
                progress.Report("Verifying " + part.FileName);
                await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (input.Length != part.Bytes || !Convert.ToHexString(await SHA256.HashDataAsync(input, ct))
                    .Equals(part.Digest, StringComparison.OrdinalIgnoreCase))
                {
                    // Discard only the app-managed invalid download, never a user-supplied file.
                    await input.DisposeAsync();
                    if (local == null) File.Delete(path);
                    throw new InvalidDataException("Component checksum or size mismatch.");
                }
                input.Position = 0;
                progress.Report("Installing " + part.FileName);
                if (part.Id == "EAR_MODEL")
                {
                    await using var output = File.Create(Path.Combine(folder, "ggml-small-q5_1.bin"));
                    await input.CopyToAsync(output, ct);
                    continue;
                }
                using var zip = new ZipArchive(input, ZipArchiveMode.Read);
                foreach (var entry in zip.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    if (entry.Name.Length == 0) continue;
                    string name = entry.FullName.Replace('\\', '/');
                    if (part.Id == "EAR_PROGRAM")
                    {
                        if (!Regex.IsMatch(entry.Name, @"^(whisper-server\.exe|whisper\.dll|ggml(-base|-cpu(-[a-z0-9]+)?)?\.dll)$")) continue;
                        name = "ear/app/" + entry.Name;
                    }
                    if (!name.StartsWith(Folder + "/") || name.Contains(':') || name.Split('/').Any(s => s.Trim() is "." or ".." or ""))
                        throw new InvalidDataException("Unexpected archive path.");
                    string outputPath = Path.GetFullPath(Path.Combine(stage, name));
                    if (!outputPath.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Unexpected archive path.");
                    Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
                    await using var stream = entry.Open();
                    await using var output = new FileStream(outputPath, FileMode.CreateNew);
                    await stream.CopyToAsync(output, ct);
                }
            }
            ct.ThrowIfCancellationRequested();
            if (!File.Exists(Path.Combine(folder, Executable))) throw new InvalidDataException("Missing service executable.");
            Directory.Move(folder, destination);
            foreach (string cached in downloaded)
            {
                try { File.Delete(cached); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            progress.Report("Installed. Select Start when ready.");
        }
        finally { Directory.Delete(stage, true); }
    }
}

internal sealed class AddonsWindow : Window
{
    public AddonsWindow()
    {
        Title = "Optional local services";
        Width = 510; Height = 550; MinWidth = 390; MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var panel = new StackPanel { Margin = new Thickness(20) };
        Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        panel.Children.Add(new TextBlock { Text = "Download the original Windows components or choose a folder containing the listed files. Each file is checked against the bundled SHA-256 manifest. Start services here when needed. They stop on app exit.", TextWrapping = TextWrapping.Wrap });
        foreach (var addon in Addon.All)
        {
            var parts = addon.Manifest();
            panel.Children.Add(new TextBlock { Text = $"{addon.Name}   ·   {parts.Sum(p => p.Bytes)/1000000} MB",
                Margin = new Thickness(0, 18, 0, 4), FontSize = 16, FontWeight = FontWeights.SemiBold });
            var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
            panel.Children.Add(status);
            var actions = new WrapPanel();
            panel.Children.Add(actions);
            Button Add(string label)
            {
                var b = new Button { Content = label, Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 0, 6, 4) };
                actions.Children.Add(b);
                return b;
            }
            var download = Add("Download / resume");
            var local = Add("From folder…");
            var run = Add("Start");
            var cancel = Add("Cancel");
            CancellationTokenSource? job = null;
            void Refresh()
            {
                run.Content = addon.Running ? "Stop" : "Start";
                run.IsEnabled = (addon.Installed || addon.Running) && job == null;
                cancel.IsEnabled = job != null;
                if (addon.ExternalEar) { download.IsEnabled = local.IsEnabled = false; status.Text = $"Using existing installation in {addon.Location}"; }
                local.IsEnabled = download.IsEnabled = !addon.ExternalEar && !addon.Installed && job == null;
            }
            async Task Install(string? path)
            {
                using var request = job = new CancellationTokenSource();
                Refresh();
                var progress = new Progress<string>(s => status.Text = s);
                try { await Task.Run(() => addon.Install(parts, Addon.Storage, path, progress, request.Token)); }
                catch (OperationCanceledException) { status.Text = path == null ? "Cancelled. Select Download to resume." : "Cancelled."; }
                catch (Exception ex) { status.Text = ex.Message; }
                finally { job = null; Refresh(); }
            }
            download.Click += async (_, _) => await Install(null);
            local.Click += async (_, _) =>
            {
                var dialog = new Microsoft.Win32.OpenFolderDialog();
                if (dialog.ShowDialog(this) == true) await Install(dialog.FolderName);
            };
            cancel.Click += (_, _) => job?.Cancel();
            Closed += (_, _) => job?.Cancel();
            run.Click += (_, _) =>
            {
                try
                {
                    if (addon.Running) { addon.Stop(); status.Text = "Stopped."; }
                    else { addon.Start(); status.Text = $"Starting on localhost port {addon.Port}…"; }
                }
                catch (Exception e) { status.Text = e.Message; }
                Refresh();
            };
            status.Text = addon.Running ? $"Running on localhost port {addon.Port}" : addon.Installed ? "Installed" : string.Join(" + ", parts.Select(p => p.FileName));
            Refresh();
        }
    }
}
