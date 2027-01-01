using System.Windows;
using NeuroPet.Core.Deployment;
using Application = System.Windows.Application;
using System.IO;

namespace NeuroPet.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // Keep .NET resources and exception messages in English on localized
        // Windows installations. Preserve regional date and number formatting.
        var english = System.Globalization.CultureInfo.GetCultureInfo("en-US");
        System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = english;
        System.Globalization.CultureInfo.CurrentUICulture = english;
        base.OnStartup(e);
        if (UpdateHost.RelaunchIfPending()) { Shutdown(); return; }
        var app = AppContext.BaseDirectory;
        var voiceOffer = Path.Combine(app, ".first-run-voice");
        try
        {
            AssetPack.Apply(app);
            bool needsBase = !AssetPack.Ready(app);
            if (needsBase)
            {
                var setup = new DistributionWindow(null);
                if (setup.ShowDialog() != true) { Shutdown(); return; }
                File.WriteAllText(voiceOffer, "1");
                AssetPack.Apply(app);
            }
            bool bundledSetup = File.Exists(Path.Combine(app, ".first-run-characters")) &&
                                !File.Exists(NeuroPet.Core.PetSettings.DefaultPath);
            FinishCharacterSetup(needsBase);
            if (bundledSetup || File.Exists(voiceOffer))
            {
                new VoiceSetupWindow().ShowDialog();
                if (File.Exists(voiceOffer)) File.Delete(voiceOffer);
            }
            StartPet();
        }
        catch (Exception error)
        {
            System.Windows.MessageBox.Show(error.Message, "Evil Pet startup", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown(1);
        }
    }

    internal static void FinishCharacterSetup(bool installedBase)
    {
        string app = AppContext.BaseDirectory;
        // A standalone installer ships the base pack. Consume its marker once,
        // including on upgrades where an existing profile needs no setup.
        string marker = Path.Combine(app, ".first-run-characters");
        bool packaged = File.Exists(marker);
        if (!installedBase && !packaged) return;
        try
        {
            if (packaged) File.Delete(marker);
            if (!installedBase && File.Exists(NeuroPet.Core.PetSettings.DefaultPath)) return;
            if (!AssetPack.Ready(app) || UpstreamCharacters.Installed(app, default)) return;
        }
        // A read-only installation or locked optional file must not block startup.
        catch (IOException) { return; }
        catch (UnauthorizedAccessException) { return; }
        var offer = new DistributionWindow(null, firstRunExtras: true);
        if (offer.ShowDialog() == true) AssetPack.Apply(app);
    }

    // MainWindow has static dialogue and placement caches. Do not load them before ZIP setup.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private void StartPet()
    {
        var settings = NeuroPet.Core.PetSettings.Load();
        // The updater needs a responsive pet window within its startup deadline.
        if (settings.ChoosePetsOnStartup && string.IsNullOrEmpty(Environment.GetEnvironmentVariable(StartupCheck.Variable))
            && !NeuroPet.App.MainWindow.ChooseStartupPets(settings)) { Shutdown(); return; }
        var pet = new NeuroPet.App.MainWindow(null, true, settings);
        MainWindow = pet;
        pet.Show();
        pet.EnableUpdates();
    }
}

