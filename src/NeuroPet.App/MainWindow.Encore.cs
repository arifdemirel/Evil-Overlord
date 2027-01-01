using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using NeuroPet.Core;
using Color = System.Windows.Media.Color;

namespace NeuroPet.App;

public partial class MainWindow
{
    private bool _chosenSong;
    private bool? _requestedEncore;
    private int _songGeneration, _encoreCount;
    private long _lastEncore;
    private Window? _songCard;
    private string? _offeredPath;
    private long _answerUntil;
    private long _nextSongOffer = Environment.TickCount64 + 20 * 60000;
    internal bool EncorePending => _requestedEncore.HasValue;
    private bool SongCardAllowed => IsLoaded && IsVisible && !_busy && !_gameMode && !_locked && !_originalRunning &&
        !_paused && !Primary.NoticeWaiting && !Memory.Silent(DateTimeOffset.Now) && !DesktopActivity.ForegroundFullscreen();

    private void FinishChoice()
    {
        if (!_chosenSong) return;
        _chosenSong = false;
        // WPF may clear Application.MainWindow before closing a playing singer.
        if (_songPlayer?.CurrentTitle is { } title && (Primary?._settings ?? _settings).SongCounts &&
            Journal.RecordChoice(title, _songPlayer.FractionHeard, DateTimeOffset.UtcNow)) SaveMemory();
    }

    private void CancelSongPrompt()
    {
        _songGeneration++;
        _requestedEncore = null;
        _offeredPath = null;
        _songCard?.Close();
    }

    internal string RequestEncore(bool same)
    {
        if (_duetLeader != null) return _duetLeader.RequestEncore(same);
        if (_songPlayer == null || _songPlayer.Playlist.Count == 0) return "No local songs found.";
        if (_songPlayer.CurrentTitle != null)
        {
            _requestedEncore = same;
            return same ? "I'll sing this one again when it ends." : "One more after this song!";
        }
        int current = _songPlayer.CurrentIndex;
        if (same && current < 0) return "Play a song first.";
        int index = current;
        if (!same)
        {
            var choices = Enumerable.Range(0, _songPlayer.Playlist.Count).Where(i => i != current).ToArray();
            var own = choices.Where(i => ForSinger(_songPlayer.Playlist[i])).ToArray();
            if (own.Length > 0) choices = own;
            if (choices.Length > 0) index = choices[Random.Shared.Next(choices.Length)];
        }
        if (index < 0) return "No local songs found.";
        PlaySongAt(index, chosen: same);
        if (_songPlayer.CurrentTitle == null) return "Unable to play song.";
        long now = Environment.TickCount64;
        if (now - _lastEncore > 300000) _encoreCount = 0;
        _lastEncore = now;
        if (++_encoreCount >= 3)
        {
            _encoreCount = 0;
            if (Account != "Tuteling") return EventLine("encore.last", "Last one for now!");
        }
        return EventLine("encore.yes", "One more song!");
    }

    private async void PlayAfterApplause(bool same)
    {
        int generation = _songGeneration;
        await Task.Delay(1200);
        if (!IsLoaded || !IsVisible || _songGeneration != generation || _locked || _gameMode || _originalRunning ||
            _paused || Memory.Silent(DateTimeOffset.Now) || Pets.Any(p => p._songPlayer?.CurrentTitle != null)) return;
        Respond(RequestEncore(same));
    }

    private bool ForSinger(string path)
    {
        string artist = Path.GetFileNameWithoutExtension(path).Split(" - ", 2)[0];
        return artist.Contains(Account switch { "Eviling" => "evil", "Tuteling" => "vedal", _ => "neuro" },
            StringComparison.OrdinalIgnoreCase);
    }

    private bool TryOfferSong()
    {
        long now = Environment.TickCount64;
        if (!DialogueAllowed || !Primary._settings.SongCounts || !Primary._settings.SongOffers || Primary._nextSongOffer > now ||
            _songPlayer == null || Account == "Tuteling" || !SongCardAllowed || Primary._settings.Muted ||
            Pets.Any(p => p._mascot.IsSinging || p._songCard != null || p._upNext.Count > 0)) return false;
        var files = _songPlayer.Playlist.Where(ForSinger).ToArray();
        var title = Journal.OfferSong(files.Select(f => Path.GetFileNameWithoutExtension(f)), DateTimeOffset.UtcNow, Random.Shared);
        if (title == null) return false;
        _offeredPath = files.First(f => Path.GetFileNameWithoutExtension(f) == title);
        _answerUntil = now + 120000;
        Primary._nextSongOffer = now + 3 * 3600000;
        ShowBubble(EventLine("song.offer", "Want me to sing {x}?").Replace("{x}", title), dialogue: true);
        ShowSongCard(true, title);
        return true;
    }

    private string AnswerSongOffer(bool accept)
    {
        var path = _offeredPath;
        CancelSongPrompt();
        if (!accept) return "Maybe later.";
        if (_songPlayer == null || Environment.TickCount64 >= _answerUntil || path == null) return "That offer has expired.";
        int index = _songPlayer.Playlist.ToList().IndexOf(path);
        if (index < 0 || !File.Exists(path)) return "That song is no longer in the local library.";
        PlaySongAt(index);
        return _songPlayer.CurrentTitle ?? "Unable to play song.";
    }

    internal void ShowSongCard(bool offer, string title)
    {
        _songCard?.Close();
        var area = _mascot.WorkArea;
        var body = new StackPanel { Margin = new Thickness(17, 13, 17, 9) };
        var card = _songCard = new Window
        {
            Title = offer ? "Song suggestion" : "Encore", Owner = this, Content = body,
            Topmost = true, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize, Width = Math.Min(328, area.Width), SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.Manual, Background = new SolidColorBrush(Color.FromRgb(252, 246, 251))
        };
        card.SizeChanged += (_, _) =>
        {
            card.Left = Math.Max(area.Left, area.Right - card.ActualWidth - 16);
            card.Top = Math.Max(area.Top, area.Bottom - card.ActualHeight - 16);
        };
        body.Children.Add(new TextBlock { Text = offer ? "Sing a favourite?" : "One more song?", FontWeight = FontWeights.SemiBold, FontSize = 17 });
        body.Children.Add(new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap, MaxHeight = 60, Margin = new Thickness(0, 5, 0, 5) });
        var buttons = new WrapPanel();
        body.Children.Add(buttons);
        buttons.Children.Add(ReminderButton(offer ? "Sing it" : "Encore", () =>
        {
            card.Close();
            Respond(offer ? AnswerSongOffer(true) : RequestEncore(false));
        }));
        if (!offer) buttons.Children.Add(ReminderButton("Same song", () => { card.Close(); Respond(RequestEncore(true)); }));
        buttons.Children.Add(ReminderButton("No thanks", CancelSongPrompt));
        var dismiss = new DispatcherTimer { Interval = TimeSpan.FromSeconds(offer ? 40 : 11) };
        dismiss.Tick += (_, _) => card.Close();
        card.Closed += (_, _) => { dismiss.Stop(); if (_songCard == card) _songCard = null; };
        card.Show();
        dismiss.Start();
    }
}
