using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NeuroPet.Core;
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using Image = System.Windows.Controls.Image;
using Point = System.Windows.Point;
using Brushes = System.Windows.Media.Brushes;
using Key = System.Windows.Input.Key;
using ModifierKeys = System.Windows.Input.ModifierKeys;

namespace NeuroPet.App;

internal sealed class PhotoStudio : Window
{
    private readonly Canvas _scene = new() { ClipToBounds = true, Width = 1280, Height = 720 };
    private readonly Image _back = new() { Stretch = Stretch.Fill };
    private readonly List<Image> _stickers = new();
    private Image? _selected;
    private bool _saving, _arranging = true, _edited;
    private readonly IReadOnlyList<string> _names;
    private readonly Func<int, char, BitmapSource> _portrait;
    private readonly Dictionary<(int Pet, char Pose), BitmapSource> _poses = new();
    private readonly Dictionary<Image, (int Pet, char Pose)> _models = new();
    private BitmapSource Portrait(int pet, char pose)
    {
        var key = (pet, pose);
        if (!_poses.TryGetValue(key, out var art)) _poses[key] = art = StickerBorder.Apply(_portrait(pet, pose));
        return art;
    }
    private readonly Slider _size = new() { Minimum = 5, Maximum = 140, Value = 46, Width = 120 };
    private readonly TextBlock _status = new() { Margin = new Thickness(4), TextWrapping = TextWrapping.Wrap };

    internal PhotoStudio(string output, IReadOnlyList<string> names, Func<int, char, BitmapSource> portrait,
        int activeCount, Action<string, BitmapSource> saved)
    {
        _portrait = portrait;
        _names = names;
        Title = "Photo studio";
        Width = Math.Min(1180, SystemParameters.WorkArea.Width * .8);
        Height = Math.Min(760, SystemParameters.WorkArea.Height * .84);
        MinWidth = 415; MinHeight = 375;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var panel = new DockPanel { Margin = new Thickness(16) };
        var toolbar = new WrapPanel();
        var tools = new WrapPanel();
        DockPanel.SetDock(toolbar, Dock.Top); DockPanel.SetDock(tools, Dock.Top);
        DockPanel.SetDock(_status, Dock.Bottom);
        panel.Children.Add(toolbar); panel.Children.Add(tools); panel.Children.Add(_status);
        var preview = new Viewbox { Child = _scene, Stretch = Stretch.Uniform };
        panel.Children.Add(new Border { Background = Brushes.LightSlateGray, Child = preview, Margin = new Thickness(0,8,0,0) });
        Content = panel;
        _scene.Children.Add(_back);
        AllowDrop = true;
        DragOver += (_, e) =>
        {
            e.Handled = true;
            e.Effects = DroppedImage(e) != null ? System.Windows.DragDropEffects.Copy : System.Windows.DragDropEffects.None;
        };
        Drop += async (_, e) =>
        {
            e.Handled = true;
            e.Effects = System.Windows.DragDropEffects.None;
            if (DroppedImage(e) is not { } path) return;
            e.Effects = System.Windows.DragDropEffects.Copy;
            await LoadImage(path);
        };
        void Run(Action action)
        {
            try { action(); }
            catch (Exception e) { _status.Text = e.Message; }
        }
        void Paste() => BackgroundImage(System.Windows.Clipboard.GetImage()
            ?? throw new InvalidOperationException("Copy a picture first."));
        async void Save()
        {
            if (_saving) return;
            _saving = true;
            try
            {
                var snapshot = RenderPicture();
                snapshot.Freeze();
                _status.Text = "Saving PNG…";
                string path = await Task.Run(() => PetPhoto.SavePng(output, snapshot));
                _status.Text = path;
                saved(path, snapshot);
            }
            catch (Exception ex) { _status.Text = ex.Message; }
            finally { _saving = false; }
        }
        PreviewKeyDown += (_, e) =>
        {
            var keys = System.Windows.Input.Keyboard.Modifiers;
            Action? command = (keys, e.Key) switch
            {
                (ModifierKeys.Control, Key.V) => Paste,
                (ModifierKeys.Control, Key.S) => Save,
                (ModifierKeys.None, Key.Delete) => RemoveSelected,
                (ModifierKeys.None, Key.Escape) => Close,
                _ => null
            };
            if (command == null) return;
            e.Handled = true;
            if (!e.IsRepeat) Run(command);
        };
        void Add(WrapPanel bar, string label, Action action)
        {
            var b = new Button { Content = label, Padding = new Thickness(10,5,10,5), Margin = new Thickness(0,3,6,3) };
            b.Click += (_, _) => Run(action);
            bar.Children.Add(b);
        }
        Add(toolbar,"Open image…",() =>
        {
            var picker = new Microsoft.Win32.OpenFileDialog { Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp" };
            if (picker.ShowDialog(this) != true) return;
            _ = LoadImage(picker.FileName);
        });
        Add(toolbar,"Paste image",Paste);
        Add(toolbar,"Transparent",() => BackgroundImage(null));
        Add(toolbar,"Copy",() => { System.Windows.Clipboard.SetImage(RenderPicture()); _status.Text = "Copied."; });
        Add(toolbar,"Save PNG",Save);
        var pet = new ComboBox { ItemsSource = names, SelectedIndex = 0, MinWidth = 118, Margin = new Thickness(0,3,6,3) };
        var pose = new ComboBox { ItemsSource = new[] { "Pose A", "Pose B", "Pose C" }, SelectedIndex = 0, Margin = new Thickness(0,3,6,3) };
        tools.Children.Add(pet); tools.Children.Add(pose);
        Add(tools,"Add pet",() => AddSticker(pet.SelectedIndex, (char)('a' + pose.SelectedIndex)));
        Add(tools,"Next pose",CyclePose);
        Add(tools,"Flip",FlipSelected);
        Add(tools,"Remove",RemoveSelected);
        tools.Children.Add(new TextBlock { Text = "Size", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5) });
        tools.Children.Add(_size);
        _size.ValueChanged += (_, _) =>
        {
            if (_selected == null || _arranging) return;
            _edited = true;
            double x = Canvas.GetLeft(_selected) + _selected.Width / 2;
            double y = Canvas.GetTop(_selected) + _selected.Height / 2;
            ResizeSticker(_selected, x, y);
        };
        foreach (var (name, index) in names.Take(activeCount).Select((name, index) => (name, index)).DistinctBy(p => PetResources.Speaker(p.name)))
        {
            AddSticker(index, 'a');
            if (PetResources.Speaker(name) == "Eviling") FlipSelected();
        }
        ArrangeStickers();
        _arranging = false;
        _status.Text = "Drop a picture or paste with Ctrl+V. Drag to move, double-click for a new pose, right-click to flip, and scroll to resize. Delete removes a sticker. Ctrl+S saves a PNG.";
    }

    private void RemoveSelected()
    {
        if (_selected is not { } image) return;
        _edited = true;
        if (image.IsMouseCaptured) image.ReleaseMouseCapture();
        _scene.Children.Remove(image);
        _stickers.Remove(image);
        _models.Remove(image);
        _selected = _stickers.LastOrDefault();
        if (_selected != null) _size.Value = _selected.Height * 100 / _scene.Height;
    }

    private void ArrangeStickers()
    {
        _arranging = true;
        foreach (var sticker in _stickers)
        {
            string role = PetResources.Speaker(_names[_models[sticker].Pet]);
            var slot = PhotoFormation.Sticker(role, _scene.Width, _scene.Height);
            sticker.Height = slot.Height;
            sticker.Width = slot.Height * sticker.Source.Width / sticker.Source.Height;
            Place(sticker, slot.X, slot.Bottom - slot.Height / 2);
        }
        if (_selected != null) _size.Value = _selected.Height * 100 / _scene.Height;
        _arranging = false;
    }

    private int _imageRequest;
    private static string? DroppedImage(System.Windows.DragEventArgs e) =>
        (e.AllowedEffects & System.Windows.DragDropEffects.Copy) != 0 &&
        e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop, false) &&
        e.Data.GetData(System.Windows.DataFormats.FileDrop, false) is string[] { Length: 1 } paths &&
        Path.GetExtension(paths[0]).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".bmp" ? paths[0] : null;

    internal async Task LoadImage(string path)
    {
        int id = ++_imageRequest;
        _status.Text = "Loading picture…";
        try
        {
            var bitmap = await Task.Run(() =>
            {
                using var file = File.OpenRead(path);
                var frame = BitmapDecoder.Create(file, BitmapCreateOptions.DelayCreation, BitmapCacheOption.OnDemand).Frames[0];
                if ((long)frame.PixelWidth * frame.PixelHeight > 32000000)
                    throw new InvalidOperationException("Use an image under 32 megapixels.");
                var copy = new WriteableBitmap(frame);
                copy.Freeze();
                return copy;
            });
            if (id != _imageRequest || !IsLoaded) return;
            BackgroundImage(bitmap);
        }
        catch (Exception ex) { if (id == _imageRequest) _status.Text = ex.Message; }
    }

    internal void BackgroundImage(BitmapSource? image)
    {
        if (image != null && (long)image.PixelWidth * image.PixelHeight > 32000000)
            throw new InvalidOperationException("Use an image under 32 megapixels.");
        _imageRequest++;
        _status.Text = image == null ? "Gray shows transparent space." : "Picture loaded. Save PNG creates a new file.";
        double width = image?.PixelWidth ?? 1280, height = image?.PixelHeight ?? 720;
        double ratioX = width / _scene.Width, ratioY = height / _scene.Height;
        _scene.Width = _back.Width = width;
        _scene.Height = _back.Height = height;
        _back.Source = image;
        if (!_edited) { ArrangeStickers(); return; }
        foreach (var sticker in _stickers)
        {
            double cx = (Canvas.GetLeft(sticker) + sticker.Width / 2) * ratioX;
            double cy = (Canvas.GetTop(sticker) + sticker.Height / 2) * ratioY;
            sticker.Width *= ratioY; sticker.Height *= ratioY;
            Place(sticker, cx, cy);
        }
    }

    private void Place(Image image, double x, double y)
    {
        Canvas.SetLeft(image, Math.Clamp(x, 0, _scene.Width) - image.Width / 2);
        Canvas.SetTop(image, Math.Clamp(y, 0, _scene.Height) - image.Height / 2);
    }
    private void ResizeSticker(Image image, double x, double y)
    {
        image.Height = _scene.Height * _size.Value / 100;
        image.Width = image.Height * image.Source.Width / image.Source.Height;
        Place(image, x, y);
    }
    private void SelectSticker(Image image)
    {
        _selected = image;
        _stickers.Remove(image);
        _stickers.Add(image);
        for (int i = 0; i < _stickers.Count; i++) System.Windows.Controls.Panel.SetZIndex(_stickers[i], i + 1);
        _size.Value = image.Height * 100 / _scene.Height;
    }

    private void FlipSelected()
    {
        if (!_arranging) _edited = true;
        if (_selected is { } image)
            image.RenderTransform = image.RenderTransform is ScaleTransform ? Transform.Identity : new ScaleTransform(-1,1);
    }

    private void CyclePose()
    {
        if (_selected is not { } image) return;
        _edited = true;
        var (pet, pose) = _models[image];
        char next = pose == 'c' ? 'a' : (char)(pose + 1);
        double x = Canvas.GetLeft(image) + image.Width / 2;
        double y = Canvas.GetTop(image) + image.Height / 2;
        image.Source = Portrait(pet, next);
        _models[image] = (pet, next);
        ResizeSticker(image, x, y);
    }

    private void AddSticker(int pet, char pose)
    {
        if (!_arranging) _edited = true;
        var image = new Image { Source = Portrait(pet, pose), RenderTransformOrigin = new Point(.5,.5),
            Cursor = System.Windows.Input.Cursors.Hand };
        _models[image] = (pet, pose);
        Point offset = default;
        image.MouseLeftButtonDown += (_, e) =>
        {
            SelectSticker(image);
            if (e.ClickCount == 2) { CyclePose(); e.Handled = true; return; }
            var mouse = e.GetPosition(_scene);
            offset = new Point(mouse.X - Canvas.GetLeft(image) - image.Width / 2, mouse.Y - Canvas.GetTop(image) - image.Height / 2);
            image.CaptureMouse();
        };
        image.MouseMove += (_, e) =>
        {
            if (!image.IsMouseCaptured) return;
            _edited = true;
            var mouse = e.GetPosition(_scene);
            Place(image, mouse.X - offset.X, mouse.Y - offset.Y);
        };
        image.MouseLeftButtonUp += (_, _) => image.ReleaseMouseCapture();
        image.MouseRightButtonDown += (_, e) => { SelectSticker(image); FlipSelected(); e.Handled = true; };
        image.MouseWheel += (_, e) =>
        {
            SelectSticker(image);
            _size.Value = Math.Clamp(_size.Value * Math.Pow(.94, -e.Delta / 120d), _size.Minimum, _size.Maximum);
            e.Handled = true;
        };
        _stickers.Add(image); _scene.Children.Add(image); _selected = image;
        System.Windows.Controls.Panel.SetZIndex(image, _stickers.Count);
        ResizeSticker(image, _scene.Width * (.5 + ((_stickers.Count-1) % 3) * .13), _scene.Height * .55);
    }

    internal BitmapSource RenderPicture()
    {
        var output = new RenderTargetBitmap((int)_scene.Width, (int)_scene.Height, 96,96, PixelFormats.Pbgra32);
        _scene.UpdateLayout();
        output.Render(_scene);
        return output;
    }
}

public partial class MainWindow
{
    private static PhotoStudio? _studio;

    private void OpenStudio()
    {
        try
        {
            if (_studio is { IsLoaded: true } open)
            {
                if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
                open.Activate();
                return;
            }
            var group = Pets.OrderByDescending(p => p == this)
                .Select(p => (p._mascot.CharacterName, p.SelectedAccessory)).Distinct().ToList();
            int activeCount = group.Count;
            foreach (string name in new[] { "Neuron", "Eviling", "Tuteling" })
                if (!group.Any(p => p.CharacterName == name) && File.Exists(Path.Combine(Pack, "ui", "photo", name + "_a.png")))
                    group.Add((name, "none"));
            var studio = new PhotoStudio(Photos, group.Select(p => p.CharacterName).ToArray(),
                (index, pose) => PetPhoto.Render(Pack, [(group[index].CharacterName, pose)], Clothes, [group[index].SelectedAccessory]),
                activeCount, (path, picture) =>
                {
                    if (!IsLoaded) return;
                    Journal.Count("Photos");
                    SaveMemory();
                    ShowSavedPicture(path, picture);
                }) { Owner = this };
            studio.Closed += (_, _) => { if (_studio == studio) _studio = null; };
            studio.Show();
            _studio = studio;
        }
        catch (Exception e) { ShowBubble(e.Message); }
    }
}
