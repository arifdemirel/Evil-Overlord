using System.IO;
using System.Windows;
using NeuroPet.Core;

namespace NeuroPet.App;

public partial class MainWindow
{
    private KaraokeWindow? _karaoke;

    private void OpenKaraoke(string title, KaraokeRequests.Result? resolved = null)
    {
        if (_songPlayer == null) return;
        var songs = Path.Combine(Pack, "songs");
        if (_karaoke == null)
        {
            _karaoke = new KaraokeWindow(songs, _songPlayer, () => Primary._settings, (file, queue) =>
            {
                if (!File.Exists(file)) return false;
                if (queue) return Enqueue(file);
                int index = _songPlayer.PositionOf(file);
                if (index < 0 || _locked || _gameMode || _originalRunning) return false;
                PlaySongAt(index);
                return _songPlayer.ActiveFile == file;
            }, Account, editLists: EditSongLists, openQueue: OpenLibrary) { Owner = this };
            _karaoke.Closed += (_, _) => _karaoke = null;
            _karaoke.Show();
        }
        _karaoke.WindowState = WindowState.Normal;
        _karaoke.Activate();
        _karaoke.Prepare(title, resolved?.Page, resolved?.Connected);
        _ = _songPlayer.RefreshPlaylistAsync(songs);
    }

    private async void CleanupKaraoke(string file)
    {
        var songs = Path.Combine(Pack, "songs");
        var key = Path.GetRelativePath(songs, file).Replace('\\', '/');
        if (!KaraokeCopies.Managed(key) || !Primary._settings.KaraokeDelete) return;
        // Let stage handoffs, repeats and requested encores take possession first.
        await Task.Delay(1800);
        bool Keep() => !IsLoaded || KaraokeCopies.Keep(Primary._settings, key) ||
            string.Equals(Primary._settings.BirthdayTrack, file, StringComparison.OrdinalIgnoreCase) ||
            Pets.Any(p => string.Equals(p._songPlayer?.ActiveFile, file, StringComparison.OrdinalIgnoreCase));
        if (await KaraokeCopies.Remove(songs, key, Keep) && _songPlayer != null)
            await _songPlayer.RefreshPlaylistAsync(songs, changed: true);
    }
}
