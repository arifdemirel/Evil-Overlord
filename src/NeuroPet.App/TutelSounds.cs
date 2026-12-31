using System.Diagnostics;
using System.IO;
using System.Windows;

namespace NeuroPet.App;

internal static class TutelSounds
{
    internal static string Folder => Path.Combine(AppContext.BaseDirectory, "assets", "NeuroPet", "voice", "Tuteling");

    internal static string[] Candidates(string folder, string? previous, Random random, CancellationToken token)
    {
        try
        {
            var clips = new List<string>();
            var options = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Directory };
            foreach (string path in Directory.EnumerateFiles(folder, "*", options))
            {
                token.ThrowIfCancellationRequested();
                if (Path.GetExtension(path).ToLowerInvariant() is ".wav" or ".mp3" or ".m4a")
                    clips.Add(path);
            }
            var files = clips.ToArray();
            random.Shuffle(files);
            int index = Array.FindIndex(files, f => string.Equals(f, previous, StringComparison.OrdinalIgnoreCase));
            if (index >= 0) (files[index], files[^1]) = (files[^1], files[index]);
            return files;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }
}

public partial class SettingsWindow
{
    private void OnOpenTutelFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(TutelSounds.Folder);
            Process.Start(new ProcessStartInfo(TutelSounds.Folder) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) { VoiceServiceStatus.Text = $"Could not open the sound folder. {ex.Message}"; }
    }
}

public partial class MainWindow
{
    private static string? _lastTutelClip;

    private async void PlayTutelSound()
    {
        using var source = _speech = new CancellationTokenSource();
        string[] clips;
        string? previous = _lastTutelClip;
        try
        {
            clips = await Task.Run(() => TutelSounds.Candidates(TutelSounds.Folder, previous, Random.Shared, source.Token));
            source.Token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) { return; }
        finally { if (_speech == source) _speech = null; }

        int index = 0;
        void Next()
        {
            if (!VoiceAllowed || !_settings.TutelSqueak) return;
            while (index < clips.Length)
            {
                string clip = clips[index++];
                if (TryPlayRecording(clip, null, Next, () => _lastTutelClip = clip)) return;
            }
            try
            {
                var bytes = PetVoiceEffects.TurtleSqueak(Random.Shared.Next(1, 4), Random.Shared);
                PlayVoiceWave(bytes, WaveVolume.Scale(bytes, _settings.VoiceVolume));
            }
            catch { StopVoice(); }
        }
        Next();
    }
}
