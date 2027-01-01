using System.IO;
using System.Net;
using System.Net.Http;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Threading;
using NeuroPet.App;
using NeuroPet.Core.Deployment;

static partial class Program
{
    private static void VerifyFirstRunCharacters(string baseline, string upstream)
    {
        string dir = AppContext.BaseDirectory;
        string settings = NeuroPet.Core.PetSettings.DefaultPath;
        string marker = Path.Combine(dir, ".first-run-characters");
        if (!File.Exists(Path.Combine(dir, "setup-test-only")) || Directory.Exists(Path.Combine(dir, "assets")) ||
            File.Exists(settings)) throw new InvalidOperationException("Use a fresh isolated test folder.");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        int offers = 0;
        Exception? failure = null;
        static void Click(System.Windows.Controls.Button button) =>
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        EventManager.RegisterClassHandler(typeof(DistributionWindow), FrameworkElement.LoadedEvent,
            new RoutedEventHandler(async (sender, args) =>
            {
                var window = (DistributionWindow)sender;
                if (!ReferenceEquals(args.OriginalSource, window)) return;
                try
                {
                    if (!window.ExtraSection.IsVisible)
                    {
                        Check(!AssetPack.Ready(dir) && window.DropArea.IsVisible, "base picker precedes optional setup");
                        await window.Import(baseline);
                        return;
                    }
                    offers++;
                    Check(AssetPack.Ready(dir) && !window.DropArea.IsVisible && window.GetCharacters.IsEnabled &&
                        window.LaterHint.IsVisible && !window.Restart.IsVisible && window.Cancel.Content.Equals("Skip for now"),
                        "first-run offer shows download, local import and skip after the base pack");
                    if (offers == 1)
                    {
                        Click(window.Cancel);
                        return;
                    }
                    if (offers != 2) throw new Exception("Repeated character offer.");
                    using var offline = new HttpClient(new DownloadFixture(_ => throw new HttpRequestException("offline")));
                    await window.InstallPack(null, client: offline, optional: true);
                    Check(window.IsVisible && window.GetCharacters.IsEnabled && window.Result.Text.Contains("GitHub") &&
                        !AssetPack.Pending(dir), "offline failure allows retry or skip");
                    using var slow = new HttpClient(new WaitingForCancel());
                    var attempt = window.InstallPack(null, client: slow, optional: true);
                    Click(window.Cancel);
                    await attempt;
                    Check(window.IsVisible && window.Cancel.Content.Equals("Skip for now") && !AssetPack.Pending(dir) &&
                        window.Result.Text.Contains("cancelled"), "cancel returns to the optional step with the base pack intact");
                    await window.InstallPack(upstream, optional: true);
                }
                catch (Exception error) { failure = error; }
                finally { if (window.IsVisible) window.Close(); }
            }));
        var picker = new DistributionWindow(null) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        bool accepted = picker.ShowDialog() == true;
        if (failure != null) throw failure;
        Check(accepted && AssetPack.Pending(dir), "local base ZIP stages in first-run setup");
        AssetPack.Apply(dir);
        NeuroPet.App.App.FinishCharacterSetup(true);
        if (failure != null) throw failure;
        Check(offers == 1 && AssetPack.Ready(dir) && !AssetPack.Pending(dir) && !UpstreamCharacters.Installed(dir, default),
            "skip keeps the base pack ready without a download");
        NeuroPet.App.App.FinishCharacterSetup(false);
        Check(offers == 1, "ordinary launch does not repeat the offer");
        File.WriteAllText(settings, "{}");
        File.WriteAllText(marker, "1");
        NeuroPet.App.App.FinishCharacterSetup(false);
        Check(offers == 1 && !File.Exists(marker), "standalone upgrade skips the offer for existing users");
        File.Delete(settings);
        File.WriteAllText(marker, "1");
        NeuroPet.App.App.FinishCharacterSetup(false);
        if (failure != null) throw failure;
        Check(offers == 2 && !File.Exists(marker) && !AssetPack.Pending(dir) && UpstreamCharacters.Installed(dir, default)
            && CuratedAssets.IsCurrent(dir, default), "standalone setup installs verified extras immediately without a restart");
        NeuroPet.App.App.FinishCharacterSetup(true);
        if (failure != null) throw failure;
        Check(offers == 2, "a complete ten-character pack skips the offer");
        app.Shutdown();
    }

    private sealed class WaitingForCancel : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            await Task.Delay(Timeout.Infinite, token);
            throw new InvalidOperationException();
        }
    }

    private static void VerifyOptionalCharacters(string baseline, string source)
    {
        string app = AppContext.BaseDirectory, pack = AssetPack.Root(app);
        if (!File.Exists(Path.Combine(app, "setup-test-only")) || Directory.Exists(Path.Combine(app, "assets")) ||
            File.Exists(NeuroPet.Core.PetSettings.DefaultPath)) throw new InvalidOperationException("Use a fresh test folder.");
        AssetPack.Stage(app, baseline, null, default);
        AssetPack.Apply(app);
        string old = Path.Combine(pack, "img", "Neuroling", "custom.png");
        Directory.CreateDirectory(Path.GetDirectoryName(old)!);
        File.WriteAllText(old, "old");
        string voice = Path.Combine(pack, "voice", "en", "personal.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(voice)!);
        File.WriteAllText(voice, "keep");
        bool Stage(string? path, HttpClient? http = null, CancellationToken ct = default) =>
            UpstreamCharacters.Stage(app, path, null, ct, http).GetAwaiter().GetResult();
        void Reject(Action action, string label)
        {
            try { action(); }
            catch (Exception ex) when (ex is InvalidDataException or OperationCanceledException)
            {
                Check(!AssetPack.Pending(app) && File.Exists(old), label);
                return;
            }
            throw new Exception(label);
        }
        using var whole = new HttpClient(new DownloadFixture(_ => new(HttpStatusCode.OK)));
        Reject(() => Stage(null, whole), "refuses a full ZIP response");
        Reject(() => Stage(baseline), "a different local ZIP cannot stage an optional install");
        Reject(() => Stage(null, whole, new CancellationToken(true)), "cancelled import keeps installed files");
        if (source == "github")
            Check(Stage(null), "live upstream ranges verified");
        else if (source.StartsWith("ranges:", StringComparison.Ordinal))
        {
            using var input = File.OpenRead(source[7..]);
            long total = 0;
            bool corrupt = true;
            using var ranged = new HttpClient(new DownloadFixture(req =>
            {
                var range = req.Headers.Range!.Ranges.Single();
                long start = range.From!.Value, stop = range.To!.Value;
                input.Position = start;
                byte[] data = new byte[stop - start + 1];
                input.ReadExactly(data);
                total += data.Length;
                if (corrupt && total > 4000000) data[^1] ^= 1;
                var content = new ByteArrayContent(data);
                content.Headers.ContentRange = new(start, stop, input.Length);
                return new(HttpStatusCode.PartialContent) { Content = content };
            }));
            Reject(() => Stage(null, ranged), "altered sprite download cannot stage any files");
            corrupt = false;
            total = 0;
            Check(Stage(null, ranged) && total < 7000000, $"ZIP range import read {total} bytes");
        }
        else Check(Stage(source), "original local ZIP verified");
        Check(AssetPack.Pending(app) && File.Exists(old) && !UpstreamCharacters.Installed(app, default),
            "installation waits for a restart");
        AssetPack.Apply(app);
        Check(Directory.EnumerateFiles(Path.Combine(app, ".asset-import"), "custom.png", SearchOption.AllDirectories).Any(),
            "prior artwork is backed up");
        Check(UpstreamCharacters.Installed(app, default) && CuratedAssets.IsCurrent(app, default) &&
            File.ReadAllText(voice) == "keep", "all 347 sprites, both notices, base assets and personal data verified");
        Check(!Stage(null, whole) && !AssetPack.Pending(app), "already installed skips the HTTP request and restart");
        VerifyCharacterMenus();
    }

    private static void VerifyCharacterPack(string archive)
    {
        string appDir = AppContext.BaseDirectory;
        if (!File.Exists(Path.Combine(appDir, "setup-test-only")) || Directory.Exists(Path.Combine(appDir, "assets")) ||
            File.Exists(NeuroPet.Core.PetSettings.DefaultPath))
            throw new InvalidOperationException("Use a fresh isolated test folder.");
        AssetPack.Stage(appDir, archive, null, default);
        AssetPack.Apply(appDir);
        Check(CuratedAssets.IsCurrent(appDir, default), "all reviewed base files still match their manifest");
        VerifyCharacterMenus();
    }

    // Do not initialize WPF's static art caches until the test ZIP is installed.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void VerifyCharacterMenus()
    {
        string[] names = ["Broken Neuron", "Evil Neuroling", "Eviling", "Eviling Classic", "Neuroling",
            "Neuron", "Neuron Classic", "Tuteling", "Weuron", "Weuron Classic"];
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var settings = new NeuroPet.Core.PetSettings { Muted = true, VoiceEnabled = false, LifeEnabled = false,
            AutoPlay = false, WeatherEnabled = false, IdleChatter = false };
        var pet = new MainWindow(null, true, settings, attachDesktop: false);
        app.MainWindow = pet;
        try
        {
            static System.Windows.Controls.MenuItem Row(System.Windows.Controls.ItemsControl parent, string title) =>
                parent.Items.OfType<System.Windows.Controls.MenuItem>().Single(m => (string)m.Header == title);
            var pets = Row(pet.ContextMenu, "Pets");
            var choices = Row(pets, "Character");
            var add = Row(pets, "Add pet");
            Check(choices.Items.Count == names.Length && add.Items.Count == names.Length, "both menus have ten choices");
            Check(!Directory.Exists(Path.Combine(AssetPack.Root(AppContext.BaseDirectory), "img", "Vedaling")),
                "retired character absent after installation");
            foreach (string name in names)
            {
                var command = Row(choices, name);
                Check(command.IsEnabled && Row(add, name).IsEnabled, $"both commands enabled for {name}");
                command.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
                var pair = pet.Actor.CurrentFramePair() ?? throw new InvalidDataException($"No initial pose for {name}");
                var sprite = pair.Get(pet.Actor.LookRight).Source;
                pet.RenderSprite(pair);
                Check(pet.Actor.CharacterName == name && pet.PetImage.Source != null &&
                    Path.GetFileName(Path.GetDirectoryName(sprite.UriSource.LocalPath)) == name &&
                    sprite.PixelWidth > 0 && sprite.PixelHeight > 0, $"{name} selects its own decoded sprite");
            }
        }
        finally { pet.Close(); app.Shutdown(); }
    }

    private static void SetupSmoke(string path)
    {
        var baseDir = AppContext.BaseDirectory;
        if (!File.Exists(Path.Combine(baseDir, "setup-test-only")) || Directory.Exists(Path.Combine(baseDir, "assets")))
            throw new InvalidOperationException("Use the isolated setup smoke script.");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var setup = new DistributionWindow(null);
        string? importedVoice = null;
        Exception? failure = null;
        setup.Loaded += async (_, _) =>
        {
            try
            {
                await setup.Import(Path.Combine(baseDir, "invalid.zip"));
                Check(setup.IsVisible && !AssetPack.Pending(baseDir) && setup.Choose.IsEnabled, "invalid ZIP leaves picker usable");
                using var http = new HttpClient(new DownloadFixture(_ => new HttpResponseMessage(HttpStatusCode.OK)
                    { Content = new StreamContent(File.OpenRead(path)) }));
                var bad = CuratedAssets.Part with { Digest = new string('0', 64) };
                await setup.InstallPack(null, bad, http);
                Check(setup.IsVisible && !AssetPack.Pending(baseDir) && setup.Choose.IsEnabled,
                    "download with the wrong checksum leaves first-run setup usable");
                await setup.InstallPack(null, CuratedAssets.Part,
                    Environment.GetEnvironmentVariable("EVILPET_SETUP_LIVE") == "1" ? null : http);
            }
            catch (Exception ex) { failure = ex; }
            finally { if (setup.IsVisible) setup.Close(); }
        };
        var result = setup.ShowDialog();
        if (failure != null) throw failure;
        Check(result == true && AssetPack.Pending(baseDir), "real ZIP staged by first-run dialog");
        AssetPack.Apply(baseDir);
        Check(AssetPack.Ready(baseDir), "English assets installed");
        Check(CuratedAssets.IsCurrent(baseDir, CancellationToken.None), "previously installed curated files are recognized without a marker");
        string checkDir = Path.Combine(baseDir, "asset-check-fixture");
        Directory.CreateDirectory(checkDir);
        File.WriteAllText(Path.Combine(checkDir, "example.txt"), "expected");
        string expectedHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(checkDir, "example.txt"))));
        string fixtureManifest = $"{expectedHash}\t8\texample.txt\n";
        Check(CuratedAssets.Matches(checkDir, new StringReader(fixtureManifest), CancellationToken.None),
            "content check recognizes matching files");
        File.WriteAllText(Path.Combine(checkDir, "example.txt"), "modified");
        Check(!CuratedAssets.Matches(checkDir, new StringReader(fixtureManifest), CancellationToken.None),
            "content check detects changed files even when their size is unchanged");
        using (var icon = TrayArtwork.Create(AssetPack.Root(baseDir)))
        using (var bitmap = icon.ToBitmap())
            Check(bitmap.GetPixel(16, 16).A != 0, "tray icon contains the curated character artwork");
        using (var icon = TrayArtwork.Create(checkDir))
        using (var bitmap = icon.ToBitmap())
            Check(bitmap.GetPixel(16, 16).A != 0, "tray icon fallback remains visible without assets");
        Check(!Directory.Exists(Path.Combine(AssetPack.Root(baseDir), "songs")) &&
            !Directory.Exists(Path.Combine(AssetPack.Root(baseDir), "tts")), "asset ZIP omits songs and service scripts");
        bool selected = false;
        var skipVoice = new VoiceSetupWindow((_, _) => Task.CompletedTask, () => selected = true, false, 100);
        skipVoice.Loaded += (_, _) => skipVoice.Close();
        skipVoice.ShowDialog();
        Check(!selected, "skipping optional voice leaves the voice selection unchanged");
        var cancelledVoice = new VoiceSetupWindow((_, _) => Task.FromCanceled(new CancellationToken(true)),
            () => selected = true, false, 100);
        cancelledVoice.Loaded += async (_, _) =>
        {
            await cancelledVoice.Install();
            Check(cancelledVoice.IsVisible && cancelledVoice.StatusMessage.Contains("cancelled"),
                "cancelled voice download leaves setup usable");
            cancelledVoice.Close();
        };
        cancelledVoice.ShowDialog();
        Check(!selected, "cancelling the voice download does not change settings");
        string settings = Path.Combine(baseDir, "voice-test.json");
        new NeuroPet.Core.PetSettings { Muted = true }.Save(settings);
        int attempts = 0;
        var voice = new VoiceSetupWindow((_, _) => ++attempts == 1 ? Task.FromException(new IOException("fixture failure")) : Task.CompletedTask,
            () => VoiceSetupWindow.EnableVoice(settings), false, 100);
        voice.Loaded += async (_, _) =>
        {
            await voice.Install();
            Check(voice.IsVisible && voice.StatusMessage.Contains("fixture failure"), "voice failure leaves retry and skip available");
            await voice.Install();
        };
        Check(voice.ShowDialog() == true && attempts == 2, "optional voice installer can retry and complete");
        var saved = NeuroPet.Core.PetSettings.Load(settings);
        Check(saved.VoiceEngine == "CPU" && saved.VoiceEnabled && saved.Muted, "voice choice preserves other settings");
        int installs = 0, saves = 0;
        var retrySelection = new VoiceSetupWindow((_, _) => { installs++; return Task.CompletedTask; },
            () => { if (++saves == 1) throw new IOException("settings unavailable"); }, false, 100);
        retrySelection.Loaded += async (_, _) =>
        {
            await retrySelection.Install();
            Check(retrySelection.IsVisible && retrySelection.StatusMessage.Contains("settings unavailable"),
                "settings failure allows the installed voice to be selected again");
            await retrySelection.Install();
        };
        Check(retrySelection.ShowDialog() == true && installs == 1 && saves == 2,
            "retrying voice selection does not download an installed component again");
        string fixtureFolder = Path.Combine(baseDir, "voice-fixture");
        Directory.CreateDirectory(fixtureFolder);
        string fixtureZip = Path.Combine(fixtureFolder, "voice.zip");
        using (var zip = ZipFile.Open(fixtureZip, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(zip.CreateEntry("voice_engine/python/python.exe").Open())) writer.Write("fixture");
        var part = new Addon.Part("VOICE", "voice.zip", new FileInfo(fixtureZip).Length,
            Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(fixtureZip))), "https://example.test/voice.zip");
        Task.Run(() => Addon.Voice.Install([part], Path.Combine(baseDir, "test-addons"), fixtureFolder,
            new Progress<string>(_ => { }), CancellationToken.None)).GetAwaiter().GetResult();
        Check(File.ReadAllText(Path.Combine(baseDir, "test-addons/voice_engine/python/python.exe")) == "fixture",
            "verified voice component installs into its own folder");
        if (Environment.GetEnvironmentVariable("EVILPET_VOICE_LIVE") == "1")
        {
            string liveRoot = Path.Combine(baseDir, "live-addons");
            Task.Run(() => Addon.Voice.Install(Addon.Voice.Manifest(), liveRoot, null,
                new Progress<string>(Console.WriteLine), CancellationToken.None)).GetAwaiter().GetResult();
            Check(File.Exists(Path.Combine(liveRoot, "voice_engine/python/python.exe")) &&
                Directory.Exists(Path.Combine(liveRoot, "voice_engine/cpu_voice")), "original voice component downloads, verifies and installs");
        }
        if (Environment.GetEnvironmentVariable("EVILPET_TEST_VOICE_PACK") is { Length: > 0 } voicePack)
        {
            using var existing = new UpdateHost();
            var import = new DistributionWindow(existing);
            Exception? voiceFailure = null;
            import.Loaded += async (_, _) =>
            {
                try { await import.Import(voicePack); }
                catch (Exception ex) { voiceFailure = ex; }
                finally { import.Close(); }
            };
            import.ShowDialog();
            if (voiceFailure != null) throw voiceFailure;
            Check(AssetPack.Pending(baseDir), "voice-only ZIP staged in the asset dialog");
            AssetPack.Apply(baseDir);
            string manifest = Path.Combine(AssetPack.Root(baseDir), "voice", "en", "manifest.tsv");
            string[] row = File.ReadLines(manifest).First().Split('\t');
            var resources = new NeuroPet.Core.PetResources(AssetPack.Root(baseDir));
            Check(row.Length == 3 && resources.Recording(row[0], row[1]) is { } clip && File.Exists(clip),
                "installed generated dialogue is found by the app's recording lookup");
            importedVoice = resources.Recording(row[0], row[1]);
        }
        var pet = new MainWindow();
        app.MainWindow = pet;
        pet.Show();
        pet.EnableUpdates();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += async (_, _) =>
        {
            timer.Stop();
            try
            {
                Check(pet.PetImage.Source != null, "freshly installed pet renders");
                if (importedVoice != null)
                {
                    var player = new System.Windows.Media.MediaPlayer { Volume = 0 };
                    var opened = new TaskCompletionSource<bool>();
                    player.MediaOpened += (_, _) => opened.TrySetResult(true);
                    player.MediaFailed += (_, _) => opened.TrySetResult(false);
                    player.Open(new Uri(importedVoice));
                    bool ready = await Task.WhenAny(opened.Task, Task.Delay(5000)) == opened.Task && await opened.Task;
                    Check(ready && player.NaturalDuration.HasTimeSpan, "generated voice opens in the app's media player");
                    player.Play();
                    await Task.Delay(200);
                    player.Close();
                    const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                    var settingsField = typeof(MainWindow).GetField("_settings", flags)!;
                    var petSettings = (NeuroPet.Core.PetSettings)settingsField.GetValue(pet)!;
                    petSettings.Typewriter = true;
                    petSettings.VoiceVolume = 0;
                    typeof(MainWindow).GetMethod("ShowBubble", flags)!.Invoke(pet, ["Testing synchronized recorded speech.", false]);
                    var caption = (CaptionTiming)typeof(MainWindow).GetField("_captionTiming", flags)!.GetValue(pet)!;
                    bool started = (bool)typeof(MainWindow).GetMethod("TryPlayRecording", flags)!
                        .Invoke(pet, [importedVoice, caption, (Action)(() => { }), null])!;
                    Check(started && caption.Progress(Environment.TickCount64) == 0,
                        "recorded speech holds the typewriter until playback opens");
                    var livePlayer = (System.Windows.Media.MediaPlayer)typeof(MainWindow).GetField("_recording", flags)!.GetValue(pet)!;
                    var begun = new TaskCompletionSource<bool>();
                    livePlayer.MediaOpened += (_, _) => begun.TrySetResult(true);
                    livePlayer.MediaFailed += (_, _) => begun.TrySetResult(false);
                    bool openedInApp = await Task.WhenAny(begun.Task, Task.Delay(5000)) == begun.Task && await begun.Task;
                    await Task.Delay(200);
                    Check(openedInApp && caption.Progress(Environment.TickCount64) > 0 &&
                        pet.Bubble.Visibility == Visibility.Visible && livePlayer.Position > TimeSpan.Zero,
                        "recorded speech plays while the bubble text reveals");
                    typeof(MainWindow).GetMethod("StopVoice", flags)!.Invoke(pet, null);
                }
                using var updates = new UpdateHost();
                var controls = new DistributionWindow(updates);
                controls.Show();
                int requests = 0;
                using var noDownload = new HttpClient(new DownloadFixture(_ => { requests++; throw new IOException("unexpected download"); }));
                await controls.InstallPack(null, client: noDownload);
                Check(requests == 0 && controls.Result.Text.Contains("already up to date") && !AssetPack.Pending(baseDir),
                    "current curated assets skip the download and stay installed");
                Check(controls.Check.IsEnabled == updates.Configured && controls.DropArea.IsEnabled,
                    "asset import remains available with or without a signed release channel");
                Check(controls.Download.Visibility == Visibility.Collapsed && controls.Skip.Visibility == Visibility.Collapsed,
                    "update actions stay hidden until a release is offered");
                controls.Close();
                var now = DateTimeOffset.UtcNow;
                Check(UpdateHost.Due(null, now) && !UpdateHost.Due(now.AddHours(-23), now) &&
                    UpdateHost.Due(now.AddDays(-1), now), "daily check persists across restarts");
            }
            catch (Exception ex) { failure = ex; }
            finally { app.Shutdown(); }
        };
        timer.Start();
        app.Run();
        if (failure != null) throw failure;
    }
}
