using System.Windows;

namespace NeuroPet.App;

internal partial class NewsWindow : Window
{
    // Update this identifier together with the English notes in NewsWindow.xaml.
    internal const string Edition = "native-2026.12.30-distribution";
    internal NewsWindow()
    {
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height;
    }

    private void Dismiss(object sender, RoutedEventArgs e) => Close();
}

public partial class MainWindow
{
    private NewsWindow? _news;
    private readonly long _newsAfter = Environment.TickCount64 + 4000;

    private void CheckNews(DateTimeOffset now)
    {
        if (_settings.NewsSeen == NewsWindow.Edition || _news != null || Environment.TickCount64 < _newsAfter ||
            !IsVisible || !IsEnabled || _paused || _busy || _gameMode || _takingPhoto || _celebration != null ||
            NoticeWaiting || Memory.Silent(now) || Pets.Any(p => p._dragging || p.ContextMenu.IsOpen || p.HasConversation) ||
            _trayIcon?.ContextMenuStrip?.Visible == true || DesktopActivity.ForegroundFullscreen()) return;
        ShowNews(this);
    }

    internal void ShowNews(Window owner)
    {
        if (_news != null)
        {
            if (_news.Owner != owner) _news.Owner = owner;
            _news.Activate();
            return;
        }
        var board = _news = new NewsWindow { Owner = owner };
        board.Closed += (_, _) =>
        {
            _news = null;
            if (!IsLoaded || _settings.NewsSeen == NewsWindow.Edition) return;
            _settings.NewsSeen = NewsWindow.Edition;
            _settings.Save();
        };
        board.Show();
    }
}
