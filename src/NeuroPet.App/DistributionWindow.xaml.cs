using System.IO;
using System.Windows;
using NeuroPet.Core.Deployment;
using DragEventArgs = System.Windows.DragEventArgs;
using DragDropEffects = System.Windows.DragDropEffects;

namespace NeuroPet.App;

internal partial class DistributionWindow : Window
{
    private readonly UpdateHost? _updates;
    private CancellationTokenSource? _import;

    internal DistributionWindow(UpdateHost? updates)
    {
        InitializeComponent();
        _updates = updates;
        if (updates != null)
        {
            Title = "Evil Pet updates";
            Heading.Text = "Updates and assets";
            Build.Text = "App version " + UpdateHost.Version;
            AppSection.Visibility = Visibility.Visible;
            Description.Text = "Install a trusted character or voice ZIP. Existing voice recordings are preserved when adding a voice-only pack. Songs, settings and memories stay in place.";
            updates.Changed += RefreshStatus;
        }
        Closing += (_, e) => { if (_import != null) { e.Cancel = true; _import.Cancel(); } };
        Closed += (_, _) => { if (updates != null) updates.Changed -= RefreshStatus; };
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        bool pending = AssetPack.Pending(AppContext.BaseDirectory);
        DropArea.IsEnabled = _import == null && !pending;
        DownloadAssets.IsEnabled = _import == null && !pending;
        Cancel.Content = _import == null && _updates != null ? "Close" : "Cancel";
        if (_updates == null) return;
        if (pending) Result.Text = "Assets ready. Restart Evil Pet to finish.";
        Automatic.IsChecked = _updates.Configured && _updates.Automatic;
        Automatic.IsEnabled = _updates.Configured && !_updates.Checking;
        Check.IsEnabled = _updates.Configured && !_updates.Pending && !_updates.Checking;
        Status.Text = _updates.Status;
        bool offered = _updates.OfferedVersion != null && !_updates.Pending;
        Download.Visibility = Skip.Visibility = offered ? Visibility.Visible : Visibility.Collapsed;
        Download.IsEnabled = Skip.IsEnabled = offered && !_updates.Checking;
        ClearSkip.Visibility = _updates.SkippedVersion != null ? Visibility.Visible : Visibility.Collapsed;
        ClearSkip.IsEnabled = !_updates.Checking;
        Restart.Visibility = pending || _updates.Pending ? Visibility.Visible : Visibility.Collapsed;
        Restart.IsEnabled = _import == null && !_updates.Checking;
    }

    private void ToggleAuto(object sender, RoutedEventArgs args)
    {
        try { _updates!.SetAutomatic(Automatic.IsChecked == true); }
        catch (Exception error) { RefreshStatus(); Result.Text = error.Message; }
    }
    private async void CheckNow(object sender, RoutedEventArgs args) => await _updates!.CheckAsync();

    private async void DownloadNow(object sender, RoutedEventArgs args) => await _updates!.DownloadAsync();
    private void SkipNow(object sender, RoutedEventArgs args)
    {
        try { _updates!.SkipOffered(); }
        catch (Exception error) { Result.Text = error.Message; }
    }
    private void ClearSkipped(object sender, RoutedEventArgs args)
    {
        try { _updates!.ClearSkip(); }
        catch (Exception error) { Result.Text = error.Message; }
    }

    private void RestartNow(object sender, RoutedEventArgs args)
    {
        if (System.Windows.MessageBox.Show(this, "Restart Evil Pet now? Unsaved chat drafts will close.",
            "Install updates", MessageBoxButton.OKCancel, MessageBoxImage.Information) != MessageBoxResult.OK) return;
        try { MainWindow.RestartAfterUpdate(); }
        catch (Exception error) { Result.Text = error.Message; }
    }

    private async void Pick(object sender, RoutedEventArgs args)
    {
        var picker = new Microsoft.Win32.OpenFileDialog { Filter = "Evil Pet asset packs (*.zip)|*.zip", Title = "Choose an Evil Pet asset or voice ZIP" };
        if (picker.ShowDialog(this) == true) await Import(picker.FileName);
    }

    private async void DownloadPack(object sender, RoutedEventArgs args) => await InstallPack(null);

    private static string? Zip(DragEventArgs args) =>
        args.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] { Length: 1 } files &&
        files[0].EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? files[0] : null;
    private void OnDragOver(object sender, DragEventArgs args)
    {
        args.Effects = Zip(args) == null ? DragDropEffects.None : DragDropEffects.Copy;
        args.Handled = true;
    }
    private async void OnDrop(object sender, DragEventArgs args)
    {
        args.Handled = true;
        if (Zip(args) is { } path) await Import(path);
    }

    internal Task Import(string path) => InstallPack(path);

    internal async Task InstallPack(string? path, Addon.Part? source = null, System.Net.Http.HttpClient? client = null)
    {
        if (_import != null) return;
        using var cancel = _import = new();
        RefreshStatus();
        Result.Text = path == null ? "Checking installed curated assets…" : "Checking and installing " + Path.GetFileName(path) + "…";
        Progress.Visibility = Visibility.Visible;
        Progress.Value = 0;
        var progress = new Progress<int>(value => Progress.Value = value);
        string? temporary = null;
        try
        {
            if (path == null)
            {
                if (source == null && await Task.Run(() => CuratedAssets.IsCurrent(AppContext.BaseDirectory, cancel.Token), cancel.Token))
                {
                    Result.Text = "The curated assets are already up to date. No download is needed.";
                    return;
                }
                if (source == null && AssetPack.Ready(AppContext.BaseDirectory) &&
                    System.Windows.MessageBox.Show(this, "Your installed character assets differ from the current curated pack. Installing it replaces the character artwork and keeps a backup; voice recordings, songs, settings and memories stay in place. Continue?",
                        "Install curated assets", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                {
                    Result.Text = "Your installed assets were not changed.";
                    return;
                }
                Result.Text = "Downloading curated assets…";
                temporary = Path.Combine(Path.GetTempPath(), "evil-pet-assets-" + Guid.NewGuid().ToString("N") + ".zip");
                var part = source ?? CuratedAssets.Part;
                var text = new Progress<string>(message => Result.Text = message);
                await Addon.Download(part, temporary, text, cancel.Token, client);
                await CuratedAssets.Verify(temporary, part, cancel.Token);
                path = temporary;
                Result.Text = "Installing curated assets…";
            }
            await Task.Run(() => AssetPack.Stage(AppContext.BaseDirectory, path, progress, cancel.Token));
        }
        catch (OperationCanceledException) { Result.Text = "Installation cancelled. Your current files are unchanged."; }
        catch (Exception error) { Result.Text = "Could not install this ZIP. " + error.Message; }
        finally
        {
            if (temporary != null) try { File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            _import = null;
            Progress.Visibility = Visibility.Collapsed;
            RefreshStatus();
            if (_updates == null && AssetPack.Pending(AppContext.BaseDirectory) && IsVisible) DialogResult = true;
        }
    }
    private void Dismiss(object sender, RoutedEventArgs args)
    {
        if (_import != null) _import.Cancel();
        else Close();
    }
}
