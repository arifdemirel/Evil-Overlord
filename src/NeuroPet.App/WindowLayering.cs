using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace NeuroPet.App;

internal static class WindowLayering
{
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint handle, nint after, int x, int y, int width, int height, uint flags);

    // Do not activate the pets or move their owners. Raise lights first so all
    // pet sprites stay in front of the effects when a foreground app changes.
    internal static void Raise(IEnumerable<Window> lights, IEnumerable<Window> pets)
    {
        const uint noMoveSizeActivateOrOwner = 0x0001 | 0x0002 | 0x0010 | 0x0200;
        foreach (var window in lights.Concat(pets))
        {
            if (!window.IsVisible) continue;
            nint handle = new WindowInteropHelper(window).Handle;
            if (handle != 0) SetWindowPos(handle, new nint(-1), 0, 0, 0, 0, noMoveSizeActivateOrOwner);
        }
    }
}
