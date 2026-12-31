using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NeuroPet.Core;
using Image = System.Windows.Controls.Image;
using Point = System.Windows.Point;
using Button = System.Windows.Controls.Button;

namespace NeuroPet.App;

public partial class MainWindow
{
    private bool _takingPhoto;
    internal string? PhotoAbortReason { get; private set; }
    private Window? _savedPicture;

    internal async void StartPhoto(List<MainWindow> participants)
    {
        if (_takingPhoto || participants.Count == 0) return;
        _takingPhoto = true;
        PhotoAbortReason = null;
        var frames = new List<Rect>();
        var initial = participants.ToDictionary(p => p, p => (p._mascot.WorkArea, p._mascot.CharacterName, p._scale));
        var finders = new List<PhotoFinder>();
        bool Ready()
        {
            if (!IsLoaded || _gameMode || _locked || _originalRunning || _celebration != null || Memory.FocusUntil > DateTimeOffset.Now)
            { PhotoAbortReason = "app unavailable for group photo"; return false; }
            foreach (var p in participants)
            {
                if (!p.IsVisible || p._paused || p._dragging || p.IsHiding || !p._mascot.PosingForPhoto ||
                    initial[p] != (p._mascot.WorkArea, p._mascot.CharacterName, p._scale))
                {
                    PhotoAbortReason = $"{p.Account}: visible {p.IsVisible}, paused {p._paused}, dragging {p._dragging}, hiding {p.IsHiding}, pose {p._mascot.PosingForPhoto}, layout changed {initial[p] != (p._mascot.WorkArea, p._mascot.CharacterName, p._scale)}";
                    return false;
                }
            }
            return true;
        }
        async Task<bool> Hold(int duration)
        {
            long end = Environment.TickCount64 + duration;
            while (Ready())
            {
                long left = end - Environment.TickCount64;
                if (left <= 0) return true;
                await Task.Delay((int)Math.Min(left, 80));
            }
            return false;
        }
        try
        {
            _savedPicture?.Close();
            var plans = new List<(MainWindow Pet, char Pose, bool Mirror, double X)>();
            double offset = 0;
            foreach (var screen in participants.GroupBy(p => p._mascot.WorkArea))
            {
                var area = screen.Key;
                var group = screen.ToArray();
                double scale = group.Max(p => p._scale);
                var layout = PhotoFormation.Arrange(area, group.Select(p => (p.Account, p._mascot.Anchor.X)).ToArray(), scale);
                double left = layout.Slots.Min(s => s.X);
                foreach (var slot in layout.Slots)
                {
                    var pet = group[slot.Index];
                    pet._mascot.GatherForPhoto(slot.X, scale);
                    plans.Add((pet, (char)('a' + Random.Shared.Next(3)), slot.Mirror, offset + (slot.X - left) / scale));
                }
                offset += (layout.Slots.Max(s => s.X) - left) / scale + 120;
                frames.Add(layout.Finder);
            }

            long until = Environment.TickCount64 + 20000;
            while (Ready() && participants.Any(p => p._mascot.TakingStage))
            {
                if (Environment.TickCount64 > until) { PhotoAbortReason = "gathering timeout"; ShowBubble("We couldn't gather in time."); return; }
                await Task.Delay(40);
            }
            if (!Ready()) return;
            foreach (var turtle in participants.Where(p => p.Account == "Tuteling")) PhotoFinder.BringForward(turtle);
            foreach (var frame in frames)
            {
                var finder = new PhotoFinder(this, frame);
                finders.Add(finder);
                finder.Show();
            }
            if (!await Hold(500)) return;
            foreach (var plan in plans)
            {
                if (!Ready()) return;
                plan.Pet._mascot.LookRight = plan.Mirror;
                plan.Pet._mascot.Photo(plan.Pose);
                if (!await Hold(90)) return;
            }
            if (!await Hold(1300)) return;
            var models = plans.Select(p => new PetPhoto.Model(p.Pet._mascot.CharacterName, p.Pose,
                p.X, p.Mirror, p.Pet.SelectedAccessory)).ToArray();
            foreach (var finder in finders) finder.Shutter();
            if (!await Hold(320)) return;
            foreach (var finder in finders) finder.Close();
            finders.Clear();
            if (!Ready()) return;
            var result = await Task.Run(() =>
            {
                var image = PetPhoto.Compose(Pack, models);
                return (image, path: PetPhoto.SavePng(Photos, image));
            });
            if (!IsLoaded) return;
            Journal.Count("Photos");
            SaveMemory();
            if (!Ready()) return;
            ShowSavedPicture(result.path, result.image);
            ShowBubble(EventLine("photo.done", "Photo saved!"));
            if (!await Hold(1300)) return;
            foreach (var plan in plans)
                if (plan.Pet._mascot.PosingForPhoto) plan.Pet._mascot.Photo(plan.Pose, leaving: true);
            await Task.Delay(340);
        }
        catch (Exception ex) { PhotoAbortReason = ex.GetType().Name + ": " + ex.Message; if (IsLoaded) ShowBubble($"Could not save photo: {ex.Message}"); }
        finally
        {
            foreach (var finder in finders) if (finder.IsVisible) finder.Close();
            foreach (var pet in participants) pet._mascot.EndPhoto();
            _takingPhoto = false;
        }
    }

    private void ShowSavedPicture(string path, BitmapSource bitmap)
    {
        if (_gameMode || _locked || !IsLoaded) return;
        _savedPicture?.Close();
        var area = _mascot.WorkArea;
        var panel = new StackPanel { Margin = new Thickness(14) };
        var card = _savedPicture = new Window
        {
            Title = "Saved photo", Owner = this, Content = panel, ShowActivated = false, ShowInTaskbar = false,
            Topmost = true, Width = 350, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = area.Right - 366, Top = area.Top + 20
        };
        var preview = new Image { Source = bitmap, Height = 154, Stretch = Stretch.Uniform,
            Cursor = System.Windows.Input.Cursors.Hand, ToolTip = "Drag the PNG into another app" };
        panel.Children.Add(preview);
        var status = new TextBlock { Text = Path.GetFileName(path), Margin = new Thickness(0, 8, 0, 5), TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(status);
        var actions = new WrapPanel();
        actions.Children.Add(ReminderButton("Copy file", () =>
        {
            try
            {
                System.Windows.Clipboard.SetFileDropList(new System.Collections.Specialized.StringCollection { path });
                status.Text = "PNG file copied.";
            }
            catch (Exception ex) { status.Text = ex.Message; }
        }));
        actions.Children.Add(ReminderButton("Open folder", OpenPhotos));
        actions.Children.Add(ReminderButton("Close", card.Close));
        panel.Children.Add(actions);
        Point? down = null;
        preview.MouseLeftButtonDown += (_, e) => down = e.GetPosition(preview);
        preview.MouseMove += (_, e) =>
        {
            if (down is not Point start || e.LeftButton != System.Windows.Input.MouseButtonState.Pressed ||
                (e.GetPosition(preview) - start).Length < 5) return;
            down = null;
            System.Windows.DragDrop.DoDragDrop(preview, new System.Windows.DataObject(System.Windows.DataFormats.FileDrop, new[] { path }),
                System.Windows.DragDropEffects.Copy);
        };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        timer.Tick += (_, _) => { if (!card.IsMouseOver && !card.IsActive) card.Close(); };
        card.Closed += (_, _) => { timer.Stop(); if (_savedPicture == card) _savedPicture = null; };
        card.Show();
        timer.Start();
    }
}
