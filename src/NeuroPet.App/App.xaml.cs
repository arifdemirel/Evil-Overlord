using System.Windows;
using NeuroPet.Core.Deployment;
using Application = System.Windows.Application;
using System.IO;

namespace NeuroPet.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (UpdateHost.RelaunchIfPending()) { Shutdown(); return; }
        var app = AppContext.BaseDirectory;
        var voiceOffer = Path.Combine(app, ".first-run-voice");
        try
        {
            AssetPack.Apply(app);
            if (!AssetPack.Ready(app))
            {
                var setup = new DistributionWindow(null);
                if (setup.ShowDialog() != true) { Shutdown(); return; }
                File.WriteAllText(voiceOffer, "1");
                AssetPack.Apply(app);
            }
            if (File.Exists(voiceOffer))
            {
                new VoiceSetupWindow().ShowDialog();
                File.Delete(voiceOffer);
            }
            StartPet();
        }
        catch (Exception error)
        {
            System.Windows.MessageBox.Show(error.Message, "Evil Pet startup", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown(1);
        }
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

