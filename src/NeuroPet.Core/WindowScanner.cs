using System.Runtime.InteropServices;
using System.Windows;

namespace NeuroPet.Core;

/// <summary>ScanMove-style platform scan: top edges of real top-level windows,
/// so the pet can land on / walk along window tops, not only the screen floor.</summary>
public static class WindowScanner
{
    private delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr h, int attribute, out int value, int size);
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr handle, System.Text.StringBuilder buffer, int size);

    // Only when enabled. Keep the title local to this call and return a category.
    public static string? ForegroundTopic(DialogueLibrary lines, string exclusions = "") =>
        ForegroundTopic(lines, exclusions, out _);

    public static string? ForegroundTopic(DialogueLibrary lines, string exclusions, out bool ownWindow)
    {
        ownWindow = false;
        var handle = GetForegroundWindow();
        if (handle == IntPtr.Zero) return null;
        GetWindowThreadProcessId(handle, out uint id);
        ownWindow = id == Environment.ProcessId;
        if (ownWindow) return null;
        var text = new System.Text.StringBuilder(512);
        return GetWindowText(handle, text, text.Capacity) > 0 ? lines.WindowTopic(text.ToString(), exclusions) : null;
    }

    public static string? ModelTitle(DialogueModel policy, bool enabled, string exclusions)
    {
        if (!policy.CanReadTitle(enabled)) return null;
        var handle = GetForegroundWindow();
        if (handle == 0) return null;
        GetWindowThreadProcessId(handle, out uint pid);
        if (pid == Environment.ProcessId) return null;
        var text = new System.Text.StringBuilder(512);
        int length = GetWindowText(handle, text, text.Capacity);
        return length > 0 && length < text.Capacity - 1 && handle == GetForegroundWindow()
            ? policy.FilterTitle(text.ToString(), exclusions, enabled) : null;
    }

    public static int PlaybackHint(string exclusions)
    {
        var handle = GetForegroundWindow();
        if (handle == 0) return 0;
        GetWindowThreadProcessId(handle, out uint pid);
        if (pid == Environment.ProcessId) return 0;
        var text = new System.Text.StringBuilder(512);
        return GetWindowText(handle, text, text.Capacity) > 0 ? PlaybackSource.Hint(text.ToString(), exclusions) : 0;
    }

    private static readonly WindowGeometryCache Recent = new();
    public static IReadOnlyList<Rect> ScanShared() => Recent.Get(Environment.TickCount64, Scan);

    public static List<Rect> Scan() => Windows().Select(w => w.Bounds).ToList();

    public static List<(nint Handle, Rect Bounds)> Windows() => Enumerate(200, 100);
    public static List<(nint Handle, Rect Bounds)> HidingWindows() => Enumerate(30, 30);

    private static List<(nint Handle, Rect Bounds)> Enumerate(int minWidth, int minHeight)
    {
        var result = new List<(nint, Rect)>();
        uint self = (uint)Environment.ProcessId;
        EnumWindows((h, _) =>
        {
            if (IsWindowVisible(h) && !IsIconic(h) && (DwmGetWindowAttribute(h, 14, out int cloaked, sizeof(int)) != 0 || cloaked == 0) && GetWindowRect(h, out var r)) // DWMWA_CLOAKED
            {
                GetWindowThreadProcessId(h, out var pid);
                double w = r.Right - r.Left, hgt = r.Bottom - r.Top;
                if (pid != self && w >= minWidth && hgt >= minHeight)
                    result.Add((h, new Rect(r.Left, r.Top, w, hgt)));
            }
            return true;
        }, IntPtr.Zero);
        return result;
    }
}
