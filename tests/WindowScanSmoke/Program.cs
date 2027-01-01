using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using NeuroPet.Core;

internal static class Program
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? cls, string title);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out NativeRect r);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int size);
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--child") { var app = new Application(); var window = new Window { Title = args[1], ShowActivated = false, Width = 500, Height = 300, Left = 120, Top = 120, WindowStartupLocation = WindowStartupLocation.Manual }; window.SourceInitialized += (_, _) => System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(window).Handle).AddHook((IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) => { if (msg == 0x8001) { int value = wParam.ToInt32(); handled = true; return new IntPtr(DwmSetWindowAttribute(hwnd, 13, ref value, sizeof(int))); } return IntPtr.Zero; }); app.Run(window); return 0; }
        string title = "NeuroPetScanSmoke-" + Guid.NewGuid().ToString("N");
        using var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--child " + title) { UseShellExecute = false, CreateNoWindow = true })!;
        IntPtr h = IntPtr.Zero;
        try
        {
            for (int i = 0; i < 100 && h == IntPtr.Zero; i++) { Thread.Sleep(100); h = FindWindow(null, title); }
            Thread.Sleep(500);
            if (h == IntPtr.Zero || !GetWindowRect(h, out var r)) throw new Exception("Test window was not found");
            var target = new Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
            if (!WindowScanner.Scan().Contains(target)) throw new Exception("Visible test window was not scanned");
            if (!WindowScanner.Windows().Any(w => w.Handle == h && w.Bounds == target)) throw new Exception("Missing hiding place handle");
            var captured = PlayWindow.Capture(h) ?? throw new Exception("Could not capture test window");
            // Only the child window with this run's unique title is moved.
            var destination = args is ["--destination", var x, var y]
                ? new Point(int.Parse(x), int.Parse(y)) : new Point(target.Left + 40, target.Top + 15);
            if (!captured.Move(destination, 1, 1)) throw new Exception("Window move failed");
            if (!SpinWait.SpinUntil(() => GetWindowRect(h, out var moved) && moved.Left == destination.X && moved.Top == destination.Y &&
                moved.Right-moved.Left == target.Width && moved.Bottom-moved.Top == target.Height, 2000))
                throw new Exception("Unexpected window position or size");
            if (!captured.Restore() || !SpinWait.SpinUntil(() => GetWindowRect(h, out var original) &&
                original.Left == target.Left && original.Top == target.Top, 2000)) throw new Exception("Window did not restore");
            Console.WriteLine($"PASS isolated test window moved from {target.Location} to {destination} without resizing and was restored");
            int value = 1;
            if (!PostMessage(h, 0x8001, new IntPtr(value), IntPtr.Zero)) throw new Exception("Could not request test-window cloaking");
            Thread.Sleep(500);
            if (DwmGetWindowAttribute(h, 14, out int cloaked, sizeof(int)) != 0 || cloaked == 0) throw new Exception("DWM did not report test window as cloaked");
            if (captured.Unchanged() || PlayWindow.Capture(h) != null || WindowScanner.Scan().Contains(target) || WindowScanner.Windows().Any(w => w.Handle == h)) throw new Exception("Cloaked test window was scanned");
            value = 0;
            if (!PostMessage(h, 0x8001, new IntPtr(value), IntPtr.Zero)) throw new Exception("Could not request test-window uncloaking");
            Thread.Sleep(500);
            if (!WindowScanner.Scan().Contains(target)) throw new Exception("Uncloaked test window was not scanned");
            Console.WriteLine("PASS: visible, cloaked and uncloaked window scanning");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally { if (h != IntPtr.Zero) PostMessage(h, 0x10, IntPtr.Zero, IntPtr.Zero); if (!child.WaitForExit(3000)) child.Kill(); }
    }
}
