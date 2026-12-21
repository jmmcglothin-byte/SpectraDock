using System;
using System.Runtime.InteropServices;
using NexusDock.Interop;

namespace NexusDock.Services;

internal static class FullscreenWindow
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);

    // A background process may outlive any number of top-level windows.
    internal static bool IsPresent(IntPtr hwnd, uint expectedPid)
    {
        if (hwnd == IntPtr.Zero || expectedPid == 0 ||
            Native.GetWindowThreadProcessId(hwnd, out uint actual) == 0 || actual != expectedPid ||
            !Native.IsWindowVisible(hwnd) || Native.IsIconic(hwnd)) return false;
        const int DWMWA_CLOAKED = 14;
        return DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) != 0 || cloaked == 0;
    }

    internal static bool CoversMonitor(IntPtr hwnd, uint pid)
    {
        if (!IsPresent(hwnd, pid) || !Native.GetWindowRect(hwnd, out var r)) return false;
        var mi = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };
        if (!Native.GetMonitorInfo(Native.MonitorFromWindow(hwnd, Native.MONITOR_DEFAULTTONEAREST), ref mi)) return false;
        // Maximized captioned windows can overhang every edge when the taskbar auto-hides.
        const int caption = 0x00C00000, maximize = 0x01000000;
        if ((Native.GetWindowLong(hwnd, -16) & (caption | maximize)) == (caption | maximize)) return false;
        var m = mi.rcMonitor;
        return r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom;
    }
}
