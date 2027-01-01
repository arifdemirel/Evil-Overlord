using System.IO;
using System.Windows;
using System.Windows.Controls;
using MenuItem = System.Windows.Controls.MenuItem;
using System.Windows.Media;
using NeuroPet.Core;
using NeuroPet.Core.Image;
using Point = System.Windows.Point;
using WinForms = System.Windows.Forms;

namespace NeuroPet.App;

public partial class MainWindow
{
    private static readonly Wardrobe Clothes = new(Pack);
    private static readonly ScaleTransform Flip = new(-1, 1);
    private string? _lastOutfit, _lastGuestOutfit, _lastRiderPose, _lastRiderOutfit;
    private bool _lastUmbrella;
    private ImagePair? _lastPair;
    private Task? _waitingForSprite;
    private ImagePair? _requestedSprite;
    private string _automatic = "none";
    private DateTime _nextHolidayCheck;
    private string SelectedAccessory => _settings.Accessory == "auto"
        ? (_mascot.IsAsleep || (Primary._bedtime.Begun && Account is "Neuron" or "Eviling") ? "nightcap" : _automatic) : _settings.Accessory;

    private readonly List<(System.Windows.Controls.Image Glyph, long Born, HeartMotion Motion)> _hearts = new();
    private long _lastHeart;
    private void Heart()
    {
        long now = Environment.TickCount64;
        if (now - _lastHeart < 180 || _gameMode || _busy || !_settings.Hearts) return;
        _lastHeart = now;
        var glyph = new System.Windows.Controls.Image
        {
            Source = HeartMotion.Art(Account), Width = 20, Height = 20,
            RenderTransform = new MatrixTransform()
        };
        Hearts.Children.Add(glyph);
        _hearts.Add((glyph, now, HeartMotion.Create(Random.Shared)));
    }

    private void DrawHearts(double middle, double above, double width, double height, bool mirror)
    {
        long now = Environment.TickCount64;
        var head = PetData.Head(_mascot.CharacterName, _lastPair!.Name).Bounds;
        var origin = HeartMotion.Origin(head, width, height, _scale, mirror);
        middle += origin.X - width / 2;
        above += origin.Y;
        for (int i = _hearts.Count - 1; i >= 0; i--)
        {
            var (glyph, born, motion) = _hearts[i];
            var pose = motion.At(now - born);
            if (pose.Opacity <= 0 || !_settings.Hearts) { Hearts.Children.Remove(glyph); _hearts.RemoveAt(i); continue; }
            glyph.Opacity = pose.Opacity;
            var m = Matrix.Identity;
            m.Translate(-10, -10);
            m.Scale(pose.Size, pose.Size);
            m.Rotate(pose.Angle);
            m.Translate(middle + pose.X, above + pose.Y);
            ((MatrixTransform)glyph.RenderTransform).Matrix = m;
        }
    }

    // Repaint a cold pose when the shared decode or filter finishes. Waiting
    // for the next animation tick can cost the pose its entire 40 ms lifetime.
    // Only the UI thread changes the request. Never advance the simulation here.
    private void RefreshWhenReady(ImagePair pair, Task? pending)
    {
        // Hiding and riding apply their own clipping and offsets after rendering.
        if (pending != null && (!IsVisible || _hiding != null || _mount != null)) pending = null;
        _requestedSprite = pending != null ? pair : null;
        if (_waitingForSprite == pending) return;
        _waitingForSprite = pending;
        if (pending == null) return;
        _ = pending.ContinueWith(completed =>
        {
            if (Dispatcher.HasShutdownStarted) return;
            Dispatcher.InvokeAsync(() =>
            {
                if (_waitingForSprite != completed) return;
                _waitingForSprite = null;
                var current = _requestedSprite;
                _requestedSprite = null;
                if (current != null && completed.IsCompletedSuccessfully && IsVisible && !Resting &&
                    !_originalRunning && _sceneHost == null && _mount == null && _hiding == null)
                    RenderSprite(current);
            }, System.Windows.Threading.DispatcherPriority.Background);
        }, TaskScheduler.Default);
    }

    internal void RenderSprite(ImagePair pair)
    {
        if (DateTime.Now >= _nextHolidayCheck)
        {
            _automatic = PetEvents.IsBirthday(Primary._settings.Birthday, DateOnly.FromDateTime(DateTime.Today)) ? "party" : Wardrobe.Automatic(DateTime.Now, false);
            _nextHolidayCheck = DateTime.Now.AddMinutes(1);
        }
        if (pair.ReadyFrame(_mascot.LookRight, out var decode) is not { } image)
        {
            RefreshWhenReady(pair, decode);
            return;
        }
        string item = SelectedAccessory;
        var shared = Primary._settings;
        var forecast = Primary._weather;
        bool umbrella = shared.Umbrella ?? forecast?.Rain ?? false;
        if (item == "none" && _settings.Accessory == "auto" && forecast?.Scarf(shared.WeatherCold) == true) item = "scarf";
        string? guestItem = _sceneGuest?.SelectedAccessory;
        string? riderPose = null, riderItem = null;
        if (_rider?.Sprite.Visibility == Visibility.Hidden && _rideFrames != null && (pair.Name.StartsWith("sing_") || _mascot.IsCarrying))
        {
            string prefix = _mascot.CharacterName switch { "Eviling" => "e", "Weuron" => "w", _ => "n" };
            string phase = _mascot.IsCarrying
                ? pair.Name.StartsWith("carry_l") ? pair.Name[6..] :
                    (pair.Name.StartsWith("carry_a") ? pair.Name[6..] : "a00") + "_0"
                : HeadRide.RiderPhase(pair.Name, _songPlayer?.RiderMouth ?? 0);
            var pose = _rideFrames.Named("ride_" + prefix + "_" + phase)
                ?? _rideFrames.Named("ride_" + prefix + "_a00_0");
            if (pose?.ReadyFrame(false) is { } mount)
            {
                item = "none";
                umbrella = false;
                riderPose = pose.Name;
                riderItem = _rider.SelectedAccessory;
                Rider.Source = SpriteFilter.Resolve(mount.Source, _settings.HqxScaling, _scale, _settings.SmoothScaling);
                Rider.Width = mount.Width * _scale;
                Rider.Height = mount.Height * _scale;
                double seat = prefix switch { "e" => 97, "w" => 123, _ => 99 };
                Canvas.SetLeft(Rider, (image.Width / 2d - (prefix == "w" ? 4 : 1) - 56) * _scale);
                Canvas.SetTop(Rider, (image.Height - seat - 60) * _scale);
            }
        }
        if (riderPose == null) Rider.Source = null;
        var pixels = SpriteFilter.Resolve(image.Source, _settings.HqxScaling, _scale, _settings.SmoothScaling, out var filter);
        RefreshWhenReady(pair, filter);
        if (_lastPair != pair || _lastUmbrella != umbrella || _lastOutfit != item || _lastGuestOutfit != guestItem ||
            _lastRiderPose != riderPose || _lastRiderOutfit != riderItem || !ReferenceEquals(PetImage.Source, pixels))
        {
            PetImage.Source = pixels;
            _lastUmbrella = umbrella;
            Parasol.Source = umbrella ? Clothes.Umbrella(_mascot.CharacterName, pair.Name) : null;
            Outfit.Source = riderPose == null ? Clothes.Overlay(_mascot.CharacterName, pair.Name, item, guestItem)
                : Clothes.Overlay("Tuteling", riderPose, riderItem!);
            _lastGuestOutfit = guestItem;
            _lastRiderPose = riderPose;
            _lastRiderOutfit = riderItem;
            _lastPair = pair;
            _lastOutfit = item;
        }
        var outfitBounds = (Outfit.Source as DrawingImage)?.Drawing.Bounds ?? new Rect();
        if (riderPose != null && Outfit.Source != null)
            outfitBounds.Offset(Canvas.GetLeft(Rider) / _scale, Canvas.GetTop(Rider) / _scale);
        var art = outfitBounds;
        if (Parasol.Source is DrawingImage canopy)
        {
            Rect b = canopy.Drawing.Bounds;
            Parasol.Width = b.Width * _scale;
            Parasol.Height = b.Height * _scale;
            Canvas.SetLeft(Parasol, b.X * _scale);
            Canvas.SetTop(Parasol, b.Y * _scale);
            art.Union(b);
        }
        // Match Java Math.round for odd-sized sprites at fractional zoom.
        double w = Math.Floor(image.Width * _scale + .5), h = Math.Floor(image.Height * _scale + .5);
        if (Sprite.Width != w) PetImage.Width = Sprite.Width = w;
        if (Sprite.Height != h) PetImage.Height = Sprite.Height = h;
        PlaceTreat(w, h);
        if (Outfit.Source != null)
        {
            Outfit.Width = outfitBounds.Width * _scale;
            Outfit.Height = outfitBounds.Height * _scale;
            Canvas.SetLeft(Outfit, outfitBounds.X * _scale);
            Canvas.SetTop(Outfit, outfitBounds.Y * _scale);
        }
        var mirror = pair.RightIsMirror && _mascot.LookRight;
        if (_mascot.IsTipsyWalking && !_mascot.CanPerform("Drunk") && !_dragging)
        {
            var sway = new TransformGroup();
            if (mirror) sway.Children.Add(Flip);
            sway.Children.Add(new RotateTransform(8 * Math.Sin(Environment.TickCount64 / 240d)));
            Sprite.RenderTransform = sway;
        }
        else if (mirror ? Sprite.RenderTransform != Flip : Sprite.RenderTransform is { Value.IsIdentity: false })
            Sprite.RenderTransform = mirror ? Flip : Transform.Identity;
        // Keep the feet fixed as clothing, facing direction and bubble size change.
        double side = Math.Max(0, Math.Max(-art.X, art.Right - image.Width)) * _scale;
        double above = Math.Max(0, -art.Y * _scale);
        if (Rider.Source != null) above = Math.Max(above, -Canvas.GetTop(Rider));
        if (_mascot.IsAsleep) above = Math.Max(above, 112 * _scale - h);
        bool paper = DropPaper.Visibility == Visibility.Visible;
        double paperBottom = (Account == "Tuteling" ? 8 : 30) * _scale;
        if (paper) above = Math.Max(above, paperBottom + 122 * _scale - h);
        if (_hearts.Count > 0) above = Math.Max(above, 86 - (int)h / 8);
        double below = Math.Max(0, art.Bottom * _scale - h);
        bool bubble = Bubble.Visibility == Visibility.Visible;
        double caption = bubble ? Bubble.DesiredSize.Height : 0;
        double contentWidth = Math.Max(w + 2 * side, paper ? 180 * _scale : 0);
        if (_hearts.Count > 0) contentWidth = Math.Max(contentWidth, 150);
        double windowWidth = Math.Max(contentWidth, bubble ? BubbleText.MaxWidth + 34 : 0);
        if (Width != windowWidth) Width = windowWidth;
        double baseHeight = h + above + below + caption;

        Rect area = _mascot.WorkArea;
        double center = _mascot.Anchor.X;
        double feet = _mascot.Anchor.Y;
        // Combined poses can be asymmetric and change dimensions mid-hug.
        // Mirror the anchor as well as the pixels, as ImagePairLoader does.
        if (_mascot.SharedPoseAnchor(pair) is { } anchor)
        {
            double x = Math.Floor(anchor.X * _scale + .5);
            center += w / 2 - (mirror ? w - x : x);
            feet += h - Math.Floor(anchor.Y * _scale + .5);
        }
        center = Math.Clamp(center, area.Left + w / 2, Math.Max(area.Left + w / 2, area.Right - w / 2));
        if (_mascot.IsDangling && feet < area.Bottom - 20 * _scale) feet += 19 * _scale;
        double left = Math.Clamp(center - Width / 2, area.Left, Math.Max(area.Left, area.Right - Width));
        if (Left != left) Left = left;
        double head = feet - h - above;
        bool under = bubble && CaptionBelow(head, feet + below, caption, area);
        if (bubble && (Grid.GetRow(Bubble) == 2) != under)
        {
            Grid.SetRow(Bubble, under ? 2 : 0);
            var margin = Bubble.Margin;
            Bubble.Margin = new Thickness(margin.Left, margin.Bottom, margin.Right, margin.Top);
        }
        double top = Math.Clamp(head - (under ? 0 : caption), area.Top, Math.Max(area.Top, area.Bottom - baseHeight));
        double clearance = 0;
        if (bubble && AdditionalPets.Count > 0)
        {
            double width = Bubble.DesiredSize.Width;
            var bounds = new Rect(Left + (Width - width) / 2, top + (under ? baseHeight - caption : 0), width, caption);
            _captionBounds = ClearEarlierCaptions(bounds, area, under);
            clearance = Math.Abs(_captionBounds.Top - bounds.Top);
        }
        else _captionBounds = Rect.Empty;
        // Reserve the gap inside the transparent window, leaving the feet anchored.
        var inset = under ? new Thickness(0, 0, 0, clearance) : new Thickness(0, clearance, 0, 0);
        if (PetStage.Margin != inset) PetStage.Margin = inset;
        if (Height != baseHeight + clearance) Height = baseHeight + clearance;
        double windowTop = under ? top : top - clearance;
        if (Top != windowTop) Top = windowTop;
        double offset = center - Left - w / 2;
        if (Canvas.GetLeft(Sprite) != offset) Canvas.SetLeft(Sprite, offset);
        if (Canvas.GetTop(Sprite) != above) Canvas.SetTop(Sprite, above);
        if (paper)
        {
            double x = DropReceipt.Position(center, area.Left, area.Right, _scale, Account == "Tuteling");
            Canvas.SetLeft(DropPaper, x - Left - DropPaper.Width / 2);
            Canvas.SetTop(DropPaper, above + h - paperBottom - DropPaper.Height);
        }
        if (_hearts.Count != 0) DrawHearts(center - Left, above, w, h, mirror);
        DrawSleepMarks(center - Left, above, h);
    }

    internal static bool CaptionBelow(double head, double bottom, double caption, Rect area) =>
        head - caption < area.Top && area.Bottom - bottom > head - area.Top;

    private Rect ClearEarlierCaptions(Rect bounds, Rect work, bool below)
    {
        // Earlier bubbles keep priority, so two moving pets cannot push each other back and forth.
        for (int pass = 0; pass < 2; pass++)
        {
            double start = bounds.Y;
            for (int i = -1; i < AdditionalPets.Count; i++)
            {
                var other = i < 0 ? Primary : AdditionalPets[i];
                if (other._captionOrder >= _captionOrder || other._captionBounds.IsEmpty || !other.Bubble.IsVisible) continue;
                bounds = ClearCaption(bounds, other._captionBounds, work, below);
            }
            if (start == bounds.Y) break;
        }
        return bounds;
    }

    internal static Rect ClearCaption(Rect bounds, Rect earlier, Rect work, bool below)
    {
        if (!bounds.IntersectsWith(earlier)) return bounds;
        bounds.Y = below ? Math.Max(bounds.Y, Math.Min(work.Bottom - bounds.Height, earlier.Bottom + 2))
            : Math.Min(bounds.Y, Math.Max(work.Top, earlier.Top - bounds.Height - 2));
        return bounds;
    }

    private double CaptionHeight => Grid.GetRow(Bubble) == 0 ? Bubble.DesiredSize.Height + PetStage.Margin.Top : 0;
    private static bool _clickThrough;
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr handle, int index);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr handle, int index, int value);
    private void ApplyMouseMode()
    {
        var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;
        const int extended = -20, transparent = 0x20;
        int flags = GetWindowLong(handle, extended);
        SetWindowLong(handle, extended, _clickThrough ? flags | transparent : flags & ~transparent);
    }
    private static void ToggleMouseMode()
    {
        _clickThrough = !_clickThrough;
        Primary._settings.ClickThrough = _clickThrough;
        Primary._settings.Save();
        foreach (var pet in Pets) pet.ApplyMouseMode();
        Primary.ShowBubble(_clickThrough ? "Click through is on. Turn it off from the tray." : "Mouse input restored.");
    }

    private void AddDesktopMenus(MenuItem movement, MenuItem outfits)
    {
        MenuItem Move(string label, Action run)
        {
            var menu = new MenuItem { Header = label };
            menu.Click += (_, _) => run();
            movement.Items.Add(menu);
            return menu;
        }
        var passthrough = Move("Click through", ToggleMouseMode);
        movement.SubmenuOpened += (_, _) => passthrough.IsChecked = _clickThrough;
        var follow = Move("Follow cursor", () => _mascot.Follow(!_mascot.IsFollowing));
        Move("Chase cursor once", () => ShowBubble(ChaseOnce()));
        var left = Move("Climb left wall", () => _mascot.Climb(false));
        var right = Move("Climb right wall", () => _mascot.Climb(true));
        var jump = Move("Jump to nearest wall", () => _mascot.JumpToWall());
        Move("Climb a window", () => { if (!_mascot.ClimbWindow()) ShowBubble("I need a window with room above and below."); });
        var windows = new MenuItem { Header = "Window tricks" };
        movement.Items.Add(windows);
        AddWindowPlay(windows);
        Move("Jump to a ledge", () => ShowBubble(TryLedge()));
        Move("Lie down", _mascot.LieDown);
        Move("Drop to floor", () => _mascot.ReleaseDrag());
        var auto = Move("Climb automatically", () =>
        {
            _mascot.AutoClimb = _settings.Climbing = !_settings.Climbing;
            if (_isPrimary) _settings.Save();
        });
        movement.SubmenuOpened += (_, _) =>
        {
            follow.IsChecked = _mascot.IsFollowing;
            auto.IsChecked = _settings.Climbing;
            left.IsEnabled = right.IsEnabled = jump.IsEnabled = auto.IsEnabled = _mascot.CanClimb;
        };

        foreach (string name in Wardrobe.Choices)
        {
            string label = name switch
            {
                "auto" => "Automatic (holidays and sleep)", "lunar" => "Lanterns",
                "heart" => "Heart headband", "party" => "Party hat", "santa" => "Santa hat",
                _ => char.ToUpperInvariant(name[0]) + name[1..]
            };
            var option = new MenuItem { Header = label };
            option.Click += (_, _) => ChooseAccessory(name);
            outfits.SubmenuOpened += (_, _) =>
            {
                option.IsChecked = name == _settings.Accessory;
                option.IsEnabled = SupportsAccessory(name);
            };
            outfits.Items.Add(option);
        }
        var umbrellaMenu = new MenuItem { Header = "Umbrella" };
        foreach (var (title, mode) in new (string, bool?)[] { ("Follow weather", null), ("Open", true), ("Close", false) })
        {
            var option = new MenuItem { Header = title };
            option.Click += (_, _) => ShowBubble(UmbrellaMode(mode));
            umbrellaMenu.SubmenuOpened += (_, _) => option.IsChecked = Primary._settings.Umbrella == mode;
            umbrellaMenu.Items.Add(option);
        }
        outfits.Items.Add(umbrellaMenu);
    }

    // Explicit pinning supersedes the per-pet cross-monitor setting.
    internal static Rect TravelArea(Rect current, Rect requested, Rect? pinned, bool multiscreen) =>
        pinned ?? (multiscreen ? requested : current);

    internal static bool CanTravel(Rect current, Rect requested, bool multiscreen) =>
        multiscreen || current == requested;

    internal static Point ClampTravelPoint(Point point, Rect area) =>
        new(Math.Clamp(point.X, area.Left, area.Right), Math.Clamp(point.Y, area.Top, area.Bottom));

    internal bool MultiscreenEnabled => Primary._settings.Multiscreen;

    internal static Rect ScreenArea(WinForms.Screen screen, DpiScale dpi) => ScreenArea(screen.WorkingArea, dpi);

    internal static Rect ScreenArea(System.Drawing.Rectangle r, DpiScale dpi) =>
        new(r.X / dpi.DpiScaleX, r.Y / dpi.DpiScaleY, r.Width / dpi.DpiScaleX, r.Height / dpi.DpiScaleY);

    internal void ApplyDisplayScale(DpiScale before, DpiScale after)
    {
        // Keep the same device pixels, including negative origins. Round the work
        // area back to whole pixels so the next screen poll sees the same bounds.
        var area = _mascot.WorkArea;
        var pixels = new System.Drawing.Rectangle((int)Math.Round(area.X * before.DpiScaleX),
            (int)Math.Round(area.Y * before.DpiScaleY), (int)Math.Round(area.Width * before.DpiScaleX),
            (int)Math.Round(area.Height * before.DpiScaleY));
        Point Map(Point p) => new(p.X * before.DpiScaleX / after.DpiScaleX,
            p.Y * before.DpiScaleY / after.DpiScaleY);
        _mascot.WorkArea = ScreenArea(pixels, after);
        _mascot.Anchor = Map(_mascot.Anchor);
        _mascot.DpiX = after.DpiScaleX;
        _mascot.DpiY = after.DpiScaleY;
        // _pressScreen is already in device pixels.
        _pressAnchor = Map(_pressAnchor);
        _lastDragPoint = Map(_lastDragPoint);
        _dragVelocity = Map(_dragVelocity);
    }

    internal void SavePositions()
    {
        if (!_isPrimary) return;
        _settings.Places = Pets.Where(p => p._cloneUntil == null).Select(p =>
        {
            var area = p._mascot.WorkArea;
            var anchor = p.IsHiding ? p._hideStart : p._mascot.Anchor;
            var screen = WinForms.Screen.FromPoint(new System.Drawing.Point(
                (int)((area.X + area.Width / 2) * p._mascot.DpiX), (int)((area.Y + area.Height / 2) * p._mascot.DpiY)));
            return new PetPlace(p._settings.Character, MonitorLayout.From(screen).Key,
                Math.Clamp((anchor.X - area.X) / area.Width, 0, 1),
                Math.Clamp((anchor.Y - area.Y) / area.Height, 0, 1),
                p._settings.Accessory, p._settings.Climbing);
        }).ToList();
        _settings.Save();
    }

    internal void RestorePlaces()
    {
        var places = _settings.Places;
        if (places == null) return;
        var screens = WinForms.Screen.AllScreens;
        int slot = 0;
        foreach (var pet in Pets)
        {
            if (slot >= places.Count) break;
            var place = places[slot++];
            if (place == null || place.Character != pet._settings.Character) continue;
            if (!pet._isPrimary)
            {
                pet._settings.Accessory = Wardrobe.Choices.Contains(place.Accessory) ? place.Accessory : "auto";
                pet._settings.Climbing = pet._mascot.AutoClimb = place.Climbing;
            }
            if (!_settings.RememberPositions) continue;
            var screen = MonitorLayout.Resolve(place.Monitor, screens);
            if (screen == null) continue;
            Rect area = ScreenArea(screen, VisualTreeHelper.GetDpi(pet));
            pet._mascot.WorkArea = area;
            pet._mascot.Anchor = new Point(area.Left + area.Width * Math.Clamp(place.X, 0, 1),
                area.Top + area.Height * Math.Clamp(place.Y, 0, 1));
        }
    }
}
