using System.IO;
using System.Windows;
using NeuroPet.Core;
using System.Windows.Media;
using Color = System.Windows.Media.Color;

namespace NeuroPet.App;

internal readonly record struct DropReceipt(string Topic, string Label)
{
    internal static DropReceipt Classify(IReadOnlyList<string> paths, bool folder = false)
    {
        if (paths.Count >= 4) return new("drop.many", $"x{paths.Count}");
        if (paths.Count == 0) return new("drop.other", "");
        if (folder || Path.EndsInDirectorySeparator(paths[0])) return new("drop.folder", "");
        string ext = Path.GetExtension(paths[0]).TrimStart('.');
        return new(DialogueLibrary.DropTopic(paths),
            ext.Length is > 0 and <= 5 && ext.All(char.IsAsciiLetterOrDigit) ? ext.ToUpperInvariant() : "");
    }

    internal static bool IsLocalDirectory(string path)
    {
        // Explorer usually omits the trailing slash. Skip UNC paths, virtual
        // items and network drives. Only inspect attributes, never file data.
        if (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' ||
            !Path.IsPathFullyQualified(path)) return false;
        try { return new DriveInfo(path[..1]).DriveType == DriveType.Fixed && Directory.Exists(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    internal Color BandColor => Topic switch
    {
        "drop.us" or "drop.picture" => Color.FromRgb(240, 124, 166),
        "drop.music" => Color.FromRgb(154, 124, 230),
        "drop.video" => Color.FromRgb(224, 90, 90),
        "drop.sheet" => Color.FromRgb(76, 176, 122),
        "drop.slides" => Color.FromRgb(232, 144, 72),
        "drop.code" => Color.FromRgb(60, 74, 102),
        "drop.many" or "drop.zip" => Color.FromRgb(200, 154, 74),
        "drop.program" => Color.FromRgb(90, 106, 134),
        "drop.link" => Color.FromRgb(74, 166, 200),
        _ => Color.FromRgb(90, 134, 216)
    };

    internal static (double Lift, double Opacity) Motion(long ms)
    {
        double t = Math.Clamp(ms, 0, 3400);
        if (t < 380)
        {
            double f = t / 380;
            return (46 * (1 - f) * (1 - f), Math.Min(1, f * 1.6));
        }
        if (t > 2850)
        {
            double f = (t - 2850) / 550;
            return (70 * f * f, Math.Max(0, 1 - f * 1.15));
        }
        return (Math.Sin((t - 380) / 310) * 2.2, 1);
    }

    internal static double Position(double center, double left, double right, double scale, bool turtle)
    {
        double distance = scale * (turtle ? 62 : 68);
        double x = center + (center + 90 * scale > right ? -distance : distance);
        return Math.Clamp(x, left + 22 * scale, Math.Max(left + 22 * scale, right - 22 * scale));
    }
}

public partial class MainWindow
{
    private long _paperStart;
    private string? _paperTopic;
    private int _dropVersion;

    private async Task HandleDropAsync(string[] paths)
    {
        if (paths.Length == 0 || _locked || !Primary._settings.FileDrop) return;
        int version = ++_dropVersion;
        bool folder = false;
        if (paths.Length < 4 && !Path.EndsInDirectorySeparator(paths[0]))
        {
            try
            {
                string first = paths[0];
                folder = await Task.Run(() => DropReceipt.IsLocalDirectory(first)).WaitAsync(TimeSpan.FromMilliseconds(250));
            }
            catch (TimeoutException) { /* Use the filename-only fallback. */ }
        }
        if (version == _dropVersion && IsLoaded) ReceiveFiles(paths, folder);
    }

    // The only retained data are a category and a short extension or count.
    internal void ReceiveFiles(IReadOnlyList<string> paths, bool folder = false)
    {
        if (!Primary._settings.FileDrop || paths.Count == 0 || _locked) return;
        var receipt = DropReceipt.Classify(paths, folder);
        string topic = receipt.Topic;
        FolderIcon.Visibility = topic == "drop.folder" ? Visibility.Visible : Visibility.Collapsed;
        PageIcon.Visibility = topic == "drop.folder" ? Visibility.Collapsed : Visibility.Visible;
        PaperType.Text = receipt.Label;
        PaperType.FontSize = PaperType.Text.Length switch { > 4 => 8, 4 => 9.4, _ => 11 };
        PaperStack.Visibility = paths.Count >= 4 ? Visibility.Visible : Visibility.Hidden;
        PaperBand.Background = new SolidColorBrush(receipt.BandColor);
        _life.Touch();
        Journal.Count("File drops");
        if (_mascot.IsFree && _mascot.CurrentOnGround && Account != "Tuteling") _mascot.Sit();
        _paperStart = Environment.TickCount64;
        _paperTopic = topic;
        DropPaper.Visibility = Visibility.Visible;
        UpdatePaper();
    }

    private void UpdatePaper()
    {
        long t = Environment.TickCount64 - _paperStart;
        if (t >= 3400 || !Primary._settings.FileDrop || _locked || IsHiding || _sceneHost != null)
        {
            DropPaper.Visibility = Visibility.Collapsed;
            _paperTopic = null;
            return;
        }
        if (t >= 550 && _paperTopic is { } topic)
        {
            _paperTopic = null;
            if (!Memory.Silent(DateTimeOffset.Now) && !_busy && !_gameMode) SayCategory(topic);
        }
        var (lift, fade) = DropReceipt.Motion(t);
        DropPaper.Width = 44 * _scale;
        DropPaper.Height = 52 * _scale;
        DropPaper.Opacity = fade;
        PaperMotion.Y = -lift * _scale;
    }
}
