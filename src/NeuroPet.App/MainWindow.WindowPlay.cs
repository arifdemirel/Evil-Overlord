using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NeuroPet.Core;
using MenuItem = System.Windows.Controls.MenuItem;

namespace NeuroPet.App;

public partial class MainWindow
{
    private PlayWindow? _playingWindow;
    private Rect _throwArea;
    private DpiScale _throwDpi;
    private bool _autoToss;
    private static readonly Dictionary<nint, PlayWindow> PlayedWindows = new();
    private static long _nextToss;

    private void UpdateActivePlatform()
    {
        if (_settings.PerformanceMode || _gameMode || _busy) return;
        nint active = GetForegroundWindow();
        Rect? platform = null;
        if (active != 0 && active != GetShellWindow() && GetWindowThreadProcessId(active, out uint owner) != 0 &&
            owner != Environment.ProcessId && GetWindowRect(active, out var rect) &&
            rect.Right > rect.Left && rect.Bottom > rect.Top)
            platform = new Rect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
        foreach (var pet in Pets)
        {
            var m = pet._mascot;
            m.ActiveWindow = m.ScanWindows && platform is Rect w
                ? Rect.Intersect(new Rect(w.X / m.DpiX, w.Y / m.DpiY, w.Width / m.DpiX, w.Height / m.DpiY), m.WorkArea) : null;
        }
    }

    private void AddWindowPlay(MenuItem movement)
    {
        foreach (bool run in new[] { false, true })
        {
            var choices = new MenuItem { Header = run ? "Run and throw a window" : "Carry and throw a window" };
            movement.Items.Add(choices);
            choices.Items.Add(new MenuItem { Header = "Looking for windows…", IsEnabled = false });
            choices.SubmenuOpened += async (_, e) =>
            {
                if (e.OriginalSource != choices) return;
                choices.Items.Clear();
                choices.Items.Add(new MenuItem { Header = "Looking for windows…", IsEnabled = false });
                var targets = await Task.Run(() => WindowScanner.Windows().Select(w => PlayWindow.Capture(w.Handle))
                    .OfType<PlayWindow>().ToList());
                if (!choices.IsSubmenuOpen || !IsLoaded) return;
                choices.Items.Clear();
                var dpi = VisualTreeHelper.GetDpi(this);
                foreach (var target in targets)
                {
                    if (!WindowToss.Fits(_mascot.WorkArea, target.Original(dpi.DpiScaleX, dpi.DpiScaleY), _scale)) continue;
                    string title = target.Label.Length <= 55 ? target.Label : target.Label[..54] + "…";
                    var item = new MenuItem { Header = title.Replace("_","__"), ToolTip = "Move this window across the desktop" };
                    item.Click += (_, _) =>
                    {
                        if (!PlayWithWindow(target, run, false)) ShowBubble("I can't pick up that window right now.");
                    };
                    choices.Items.Add(item);
                }
                if (choices.Items.Count == 0)
                    choices.Items.Add(new MenuItem { Header = "Leave space below a smaller window.", IsEnabled = false });
            };
            movement.SubmenuOpened += (_, _) => choices.IsEnabled = Primary._settings.Throwing && _mascot.CanToss && _playingWindow == null;
        }
        var restore = new MenuItem { Header = "Restore moved windows" };
        restore.Click += (_, _) => RestorePlayedWindows();
        movement.Items.Add(restore);
        var auto = new MenuItem
        {
            Header = "Allow automatic window throws",
            ToolTip = "Allow the pet to move an active, non-maximized app window. Restore positions from the tray."
        };
        auto.Click += (_, _) =>
        {
            var options = Primary._settings;
            options.AutoWindowThrows = !options.AutoWindowThrows;
            options.Save();
            if (!options.AutoWindowThrows) RestorePlayedWindows();
            else _nextToss = Environment.TickCount64 + 60000;
        };
        movement.SubmenuOpened += (_, _) =>
        {
            auto.IsEnabled = Primary._settings.Throwing;
            auto.IsChecked = Primary._settings.AutoWindowThrows;
        };
        movement.Items.Add(auto);
    }

    private bool PlayWithWindow(PlayWindow target, bool run, bool automatic) =>
        Primary._settings.Throwing && StartWindowPlay(target, run, automatic);

    private bool StartWindowPlay(PlayWindow target, bool run, bool automatic)
    {
        if (!AvailableForPair || Resting || _gameMode || _busy || _playingWindow != null || _mascot.Meeting ||
            Pets.Any(p => p._playingWindow != null) || !target.Unchanged()) return false;
        if (PlayedWindows.TryGetValue(target.Handle, out var earlier))
        {
            if (earlier.Unchanged()) { ShowBubble("Restore this window before another throw."); return false; }
            PlayedWindows.Remove(target.Handle);
        }
        _throwDpi = VisualTreeHelper.GetDpi(this);
        _throwArea = _mascot.WorkArea;
        if (!_mascot.BeginToss(target.Original(_throwDpi.DpiScaleX,_throwDpi.DpiScaleY), _scale, run)) return false;
        _playingWindow = target;
        _autoToss = automatic;
        _nextToss = Environment.TickCount64 + 120000;
        return true;
    }

    private void AdvanceWindowPlay()
    {
        if (_playingWindow is not { } target) return;
        if (_mascot.TossFrame is not { } state || _throwArea != _mascot.WorkArea ||
            _autoToss && GetForegroundWindow() != target.Handle ||
            System.Windows.Input.Mouse.LeftButton == System.Windows.Input.MouseButtonState.Pressed ||
            !target.Move(state.Window, _throwDpi.DpiScaleX, _throwDpi.DpiScaleY))
        {
            StopWindowPlay(true);
            return;
        }
        if (state.Finished)
        {
            PlayedWindows[target.Handle] = target;
            _playingWindow = null;
        }
    }

    private void StopWindowPlay(bool restore)
    {
        if (_playingWindow == null) return;
        if (restore) _playingWindow.Restore();
        _playingWindow = null;
        if (_mascot.TossFrame != null) _mascot.ReleaseDrag();
    }

    private static void RestorePlayedWindows()
    {
        // WPF clears Application.MainWindow before it raises Closed.
        if (System.Windows.Application.Current?.MainWindow is MainWindow primary) primary.StopWindowPlay(true);
        foreach (var pet in AdditionalPets) pet.StopWindowPlay(true);
        foreach (var target in PlayedWindows.Values) target.Restore();
        PlayedWindows.Clear();
    }
}
