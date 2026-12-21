using System;
using System.Runtime.InteropServices;

namespace NexusDock.Services;

internal static class DockLayer
{
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);

    // Use the bottom of the normal window stack. Placing after the foreground HWND
    // can promote the dock to topmost or cover a maximized app behind a dialog.
    internal static bool Lower(IntPtr hwnd)
    {
        const uint NoSize = 1, NoMove = 2, NoActivate = 0x10, NoOwnerZOrder = 0x200;
        return hwnd != IntPtr.Zero && SetWindowPos(hwnd, new IntPtr(1), 0, 0, 0, 0,
            NoSize | NoMove | NoActivate | NoOwnerZOrder);
    }
}
