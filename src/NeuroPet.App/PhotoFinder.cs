using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Brushes = System.Windows.Media.Brushes;
using Point = System.Windows.Point;
using Pen = System.Windows.Media.Pen;

namespace NeuroPet.App;

internal sealed class PhotoFinder : Window
{
    [DllImport("user32.dll")] private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(nint window, int index, int value);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);

    internal static void BringForward(Window pet)
    {
        // HWND_TOP, no move, no size and no activation. Keep the turtle in front of both sisters.
        SetWindowPos(new WindowInteropHelper(pet).Handle, 0, 0, 0, 0, 0, 0x13);
    }

    private readonly SolidColorBrush _flash = new(Colors.White) { Opacity = 0 };

    public PhotoFinder(Window owner, Rect frame)
    {
        Title = "Photo viewfinder";
        Owner = owner;
        Background = Brushes.Transparent;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        IsHitTestVisible = false;
        Width = frame.Width;
        Height = frame.Height;
        Left = frame.Left;
        Top = frame.Top;
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            const int exStyle = -20, transparent = 0x20, noActivate = 0x08000000;
            SetWindowLong(handle, exStyle, GetWindowLong(handle, exStyle) | transparent | noActivate);
        };
    }

    public void Shutter()
    {
        _flash.BeginAnimation(System.Windows.Media.Brush.OpacityProperty,
            new DoubleAnimation(225d / 255, 0, TimeSpan.FromMilliseconds(320)));
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (Width <= 10 || Height <= 10) return;
        dc.DrawRoundedRectangle(_flash, null, new Rect(4, 4, Width - 8, Height - 8), 7, 7);
        double arm = Math.Min(Math.Max(12, Math.Floor(Height / 8)), (Math.Min(Width, Height) - 10) / 2);
        var shadow = new SolidColorBrush(System.Windows.Media.Color.FromArgb(150, 40, 30, 54));
        var pens = new[] { new Pen(shadow, 5), new Pen(Brushes.White, 2.6) };
        foreach (var pen in pens) pen.StartLineCap = pen.EndLineCap = PenLineCap.Round;
        foreach (int sx in new[] { 1, -1 })
        foreach (int sy in new[] { 1, -1 })
        {
            var corner = new Point(sx > 0 ? 5 : Width - 5, sy > 0 ? 5 : Height - 5);
            foreach (var pen in pens)
            {
                dc.DrawLine(pen, corner, corner + new Vector(sx * arm, 0));
                dc.DrawLine(pen, corner, corner + new Vector(0, sy * arm));
            }
        }
    }
}
