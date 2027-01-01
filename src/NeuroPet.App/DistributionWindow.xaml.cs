using System.IO;
using System.Windows;
using NeuroPet.Core.Deployment;
using DragEventArgs = System.Windows.DragEventArgs;
using DragDropEffects = System.Windows.DragDropEffects;

namespace NeuroPet.App;

internal partial class DistributionWindow : Window
{
    private readonly UpdateHost? _updates;
    private readonly bool _firstRunExtras;
    private CancellationTokenSource? _import;

    internal DistributionWindow(UpdateHost? updates, bool firstRunExtras = false)
    {
        InitializeComponent();
        MaxHeight = Math.Max(320, SystemParameters.WorkArea.Height - 24);
        _updates = updates;
        _firstRunExtras = firstRunExtras;
        if (firstRunExtras)
        {
            Heading.Text = "Add six more characters?";
            Description.Text = "Your English asset pack is ready. You can add these pets for personal use or continue with the base pack.";
            Description.Margin = new Thickness(0, 0, 0, 14);
            DownloadAssets.Visibility = DropArea.Visibility = Visibility.Collapsed;
            ExtraSection.Visibility = LaterHint.Visibility = Visibility.Visible;
            ExtrasTitle.Text = "Optional characters";
            ExtrasDescription.Text = "Broken Neuron, Neuroling, Evil Neuroling, Eviling Classic, Neuron Classic and Weuron Classic.\n\nDownload about 6 MB from the original NeuroPet release on GitHub or choose your own NeuroPet_lite.zip.";
            GetCharacters.Background = Choose.Background;
            GetCharacters.Foreground = System.Windows.Media.Brushes.White;
        }
        else if (updates != null)
        {
            Title = "Evil Pet updates";
            Heading.Text = "Updates and assets";
            Build.Text = "App version " + UpdateHost.Version;
            AppSection.Visibility = Visibility.Visible;
            ExtraSection.Visibility = Visibility.Visible;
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
        ExtraSection.IsEnabled = DropArea.IsEnabled = _import == null && !pending;
        DownloadAssets.IsEnabled = _import == null && !pending;
        Cancel.Content = _import != null ? "Cancel" : _firstRunExtras ? "Skip for now" : _updates != null ? "Close" : "Cancel";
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

    private string ExtrasNotice => _firstRunExtras
        ? "The characters will be ready when setup finishes. Any previous artwork for these six sets will be backed up."
        : "Existing versions of these six sets will be backed up and replaced at restart.";

    private async void GetExtras(object sender, RoutedEventArgs args)
    {
        if (System.Windows.MessageBox.Show(this,
            "Download six characters directly from Weiwei1129/NeuroPet on GitHub? Evil Pet requests the ZIP index, artwork and credits only (about 6 MB).\n\n" +
            "Only continue if you have permission to use these files. " + ExtrasNotice,
            "Get optional characters", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)
            == MessageBoxResult.Yes) await InstallPack(null, optional: true);
    }

    private async void PickExtras(object sender, RoutedEventArgs args)
    {
        var picker = new Microsoft.Win32.OpenFileDialog { Filter = "NeuroPet ZIP (*.zip)|*.zip",
            Title = "Choose the original NeuroPet_lite.zip" };
        if (picker.ShowDialog(this) == true) await ImportExtras(picker.FileName);
    }

    private Task ImportExtras(string path)
    {
        if (System.Windows.MessageBox.Show(this,
            "Import the six optional characters and their notices from this ZIP? " + ExtrasNotice,
            "Import optional characters", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)
            != MessageBoxResult.Yes) return Task.CompletedTask;
        return InstallPack(path, optional: true);
    }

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

    internal Task Import(string path) =>
        Path.GetFileName(path).StartsWith("NeuroPet_lite", StringComparison.OrdinalIgnoreCase)
            ? _updates != null ? ImportExtras(path) : ExplainBasePack()
            : InstallPack(path);

    private Task ExplainBasePack()
    {
        Result.Text = "Install the English asset pack first. You can import six optional characters in the next step.";
        return Task.CompletedTask;
    }

    internal async Task InstallPack(string? path, Addon.Part? source = null, System.Net.Http.HttpClient? client = null,
        bool optional = false)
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
            if (optional)
            {
                Result.Text = path == null ? "Checking and downloading optional characters…" : "Checking the NeuroPet ZIP…";
                bool staged = await Task.Run(() => UpstreamCharacters.Stage(AppContext.BaseDirectory, path,
                    progress, cancel.Token, client), cancel.Token);
                if (!staged) Result.Text = "All six optional characters are already installed.";
                return;
            }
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
        catch (OperationCanceledException) { Result.Text = cancel.IsCancellationRequested ?
            "Installation cancelled. Your current files are unchanged." : "The download timed out. Try again or choose a local ZIP."; }
        catch (System.Net.Http.HttpRequestException) when (optional)
        {
            Result.Text = "Could not reach the original NeuroPet release on GitHub. Try again or choose a local ZIP.";
        }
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
