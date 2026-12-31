using System.IO;
using System.Windows;
using System.Windows.Threading;
using NeuroPet.App;
using NeuroPet.Core.Deployment;

static partial class Program
{
    private static void SetupSmoke(string path)
    {
        var baseDir = AppContext.BaseDirectory;
        if (!File.Exists(Path.Combine(baseDir, "setup-test-only")) || Directory.Exists(Path.Combine(baseDir, "assets")))
            throw new InvalidOperationException("Use the isolated setup smoke script.");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var setup = new DistributionWindow(null);
        Exception? failure = null;
        setup.Loaded += async (_, _) =>
        {
            try
            {
                await setup.Import(Path.Combine(baseDir, "invalid.zip"));
                Check(setup.IsVisible && !AssetPack.Pending(baseDir) && setup.Choose.IsEnabled, "invalid ZIP leaves picker usable");
                await setup.Import(path);
            }
            catch (Exception ex) { failure = ex; }
            finally { if (setup.IsVisible) setup.Close(); }
        };
        var result = setup.ShowDialog();
        if (failure != null) throw failure;
        Check(result == true && AssetPack.Pending(baseDir), "real ZIP staged by first-run dialog");
        AssetPack.Apply(baseDir);
        Check(AssetPack.Ready(baseDir), "English assets installed");
        Check(!Directory.Exists(Path.Combine(AssetPack.Root(baseDir), "songs")) &&
            !Directory.Exists(Path.Combine(AssetPack.Root(baseDir), "tts")), "asset ZIP omits songs and service scripts");
        var pet = new MainWindow();
        app.MainWindow = pet;
        pet.Show();
        pet.EnableUpdates();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            try
            {
                Check(pet.PetImage.Source != null, "freshly installed pet renders");
                using var updates = new UpdateHost();
                var controls = new DistributionWindow(updates);
                controls.Show();
                Check(!updates.Configured && !controls.Check.IsEnabled && controls.DropArea.IsEnabled,
                    "offline preview keeps ZIP import enabled without a release channel");
                Check(controls.Download.Visibility == Visibility.Collapsed && controls.Skip.Visibility == Visibility.Collapsed,
                    "offline preview offers no unsigned download or skip");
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
