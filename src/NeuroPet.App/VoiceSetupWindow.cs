using System.IO;
using System.Windows;
using System.Windows.Controls;
using NeuroPet.Core;
using Button = System.Windows.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace NeuroPet.App;

internal sealed class VoiceSetupWindow : Window
{
    private readonly Button _install, _skip;
    private readonly TextBlock _status;
    private Func<IProgress<string>, CancellationToken, Task>? _installVoice;
    private readonly Action _selectVoice;
    private CancellationTokenSource? _job;

    internal VoiceSetupWindow(Func<IProgress<string>, CancellationToken, Task>? install = null,
        Action? select = null, bool? alreadyInstalled = null, long? downloadBytes = null)
    {
        Title = "Evil Pet voice setup";
        Width = 460; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var body = new StackPanel { Margin = new Thickness(24) };
        Content = body;
        body.Children.Add(new TextBlock { Text = "Optional character voices", FontSize = 22, FontWeight = FontWeights.SemiBold });
        bool installed = alreadyInstalled ?? Addon.Voice.Installed;
        try
        {
            var parts = install == null && !installed ? Addon.Voice.Manifest() : null;
            long bytes = downloadBytes ?? parts?.Sum(p => p.Bytes) ?? 0;
            _installVoice = install ?? (installed ? (_, _) => Task.CompletedTask :
                (progress, token) => Addon.Voice.Install(parts!, Addon.Storage, null, progress, token));
            body.Children.Add(new TextBlock { Margin = new Thickness(0, 12, 0, 8), TextWrapping = TextWrapping.Wrap,
                Text = installed ? "Live Voice is already installed. Use it for generated character speech?" :
                    $"Install Live Voice for local generated character speech? Download: {(bytes + 999999) / 1000000} MB, plus space to extract. It runs on your CPU and starts when needed. The download comes from the original project’s component sources." });
        }
        catch (Exception error)
        {
            body.Children.Add(new TextBlock { Text = "The optional voice download is unavailable: " + error.Message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 8) });
        }
        _selectVoice = select ?? (() => EnableVoice());
        body.Children.Add(new TextBlock { Text = "Skip to keep your current voice setting (Windows speech by default). You can install this later from Optional local services.", TextWrapping = TextWrapping.Wrap });
        _status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 4) };
        body.Children.Add(_status);
        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        body.Children.Add(buttons);
        _install = new Button { Content = installed ? "Use Live Voice" : "Download and install", Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 0, 8, 0), IsEnabled = _installVoice != null };
        _skip = new Button { Content = "Not now", Padding = new Thickness(12, 7, 12, 7) };
        buttons.Children.Add(_install); buttons.Children.Add(_skip);
        _install.Click += async (_, _) => await Install();
        _skip.Click += (_, _) => { if (_job != null) _job.Cancel(); else Close(); };
        Closing += (_, e) => { if (_job != null) { e.Cancel = true; _job.Cancel(); } };
    }

    internal static void EnableVoice(string? path = null)
    {
        var settings = PetSettings.Load(path);
        settings.VoiceEnabled = true;
        settings.VoiceEngine = "CPU";
        settings.Save(path);
        if (PetSettings.Load(path) is not { VoiceEnabled: true, VoiceEngine: "CPU" })
            throw new IOException("Could not save voice settings. You can select Live Voice in Settings later.");
    }

    internal string StatusMessage => _status.Text;

    internal async Task Install()
    {
        if (_job != null || _installVoice == null) return;
        using var request = _job = new();
        _install.IsEnabled = false;
        _skip.Content = "Cancel download";
        try
        {
            var progress = new Progress<string>(s => _status.Text = s);
            await Task.Run(() => _installVoice(progress, request.Token));
            _installVoice = (_, _) => Task.CompletedTask;
            _install.Content = "Use Live Voice";
            request.Token.ThrowIfCancellationRequested();
            _selectVoice();
            _job = null;
            DialogResult = true;
        }
        catch (OperationCanceledException) { _status.Text = "Download cancelled. You can resume later."; }
        catch (Exception error) { _status.Text = "Voice installation failed: " + error.Message; }
        finally { _job = null; _install.IsEnabled = true; _skip.Content = "Not now"; }
    }
}
