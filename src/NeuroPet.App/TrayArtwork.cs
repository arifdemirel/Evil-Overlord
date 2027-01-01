using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace NeuroPet.App;

internal static class TrayArtwork
{
    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);

    // The curated pack intentionally has no .ico. Render its Evil sprite at
    // notification-area size, with an app-owned visible fallback during setup.
    internal static Icon Create(string pack)
    {
        using var image = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(image))
        {
            graphics.Clear(Color.Transparent);
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            string sprite = Path.Combine(pack, "img", "Eviling", "shime1.png");
            try
            {
                using var source = System.Drawing.Image.FromFile(sprite);
                graphics.DrawImage(source, 0, 0, 32, 32);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.ExternalException)
            {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using var outer = new SolidBrush(Color.FromArgb(111, 35, 76));
                using var face = new SolidBrush(Color.FromArgb(255, 223, 212));
                using var eyes = new SolidBrush(Color.FromArgb(124, 24, 53));
                graphics.FillEllipse(outer, 1, 1, 30, 30);
                graphics.FillEllipse(face, 5, 5, 22, 22);
                graphics.FillEllipse(eyes, 9, 13, 4, 5);
                graphics.FillEllipse(eyes, 19, 13, 4, 5);
            }
        }
        IntPtr handle = image.GetHicon();
        try { using var borrowed = Icon.FromHandle(handle); return (Icon)borrowed.Clone(); }
        finally { DestroyIcon(handle); }
    }
}
