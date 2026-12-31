using System.Diagnostics;
using System.IO;
using System.Windows;

namespace NeuroPet.App;

public partial class MainWindow
{
    private static bool _originalRunning;

    internal static ProcessStartInfo OriginalStartInfo(string pack)
    {
        string java = Path.Combine(pack, "jre", "bin", "javaw.exe");
        foreach (string file in new[] { java, Path.Combine(pack, "Neurolings.jar"), Path.Combine(pack, "conf", "settings.properties") })
            if (!File.Exists(file)) throw new FileNotFoundException($"Missing original NeuroPet file: {file}");
        var info = new ProcessStartInfo(java)
        {
            WorkingDirectory = pack,
            UseShellExecute = false,
            ArgumentList = { "-Xmx512m", "-Dfile.encoding=UTF-8", "-jar", "Neurolings.jar" }
        };
        info.Environment["__COMPAT_LAYER"] = "DPIUNAWARE";
        return info;
    }

    private async void OpenOriginal()
    {
        if (_originalRunning) return;
        var answer = System.Windows.MessageBox.Show(
            "Start the bundled NeuroPet Lite in its own Java runtime? Evil Pet will pause and return when you exit NeuroPet.\n\n" +
            "The original has separate settings, memory and online features, including update checks. Desktop awareness may read active window titles. Your model tokens and chat history stay here. Music playback will stop.",
            "Switch to original NeuroPet", MessageBoxButton.OKCancel, MessageBoxImage.Information);
        if (answer != MessageBoxResult.OK) return;
        try
        {
            using var process = Process.Start(OriginalStartInfo(Pack)) ?? throw new IOException("Could not start the bundled Java runtime.");
            await SuspendForOriginalAsync(process);
            if (process.ExitCode != 0) throw new IOException($"NeuroPet exited with code {process.ExitCode}. Check the files in {Pack}.");
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(ex.Message, "Original NeuroPet", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    internal async Task SuspendForOriginalAsync(Process process)
    {
        var visible = Pets.Where(p => p.IsVisible).ToArray();
        var dialogs = System.Windows.Application.Current.Windows.OfType<Window>()
            .Where(w => w is not MainWindow and not StageWindow && w.IsVisible).ToArray();
        try
        {
            _originalRunning = true;
            Primary.UpdateDictationKey();
            foreach (var dialog in dialogs) dialog.Hide();
            foreach (var pet in Pets)
            {
                pet.EndDrag("switch");
                pet.StopSong();
                pet.StopVoice();
                pet.Hide();
            }
            if (_trayIcon != null) _trayIcon.Visible = false;
            await process.WaitForExitAsync();
        }
        finally
        {
            _originalRunning = false;
            Primary.UpdateDictationKey();
            if (_trayIcon != null) _trayIcon.Visible = true;
            foreach (var pet in visible) pet.Show();
            foreach (var dialog in dialogs)
                if (System.Windows.Application.Current.Windows.Cast<Window>().Contains(dialog)) dialog.Show();
        }
    }
}
