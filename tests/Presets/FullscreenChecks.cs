using System.Runtime.InteropServices;
using NexusDock.Interop;
using NexusDock.Services;

internal static class FullscreenChecks
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(int ex, string cls, string title, uint style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    internal static void Run()
    {
        uint pid = (uint)Environment.ProcessId;
        IntPtr Make(int width) => CreateWindowEx(Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW,
            "STATIC", "", 0x80000000u, 0, 0, width, GetSystemMetrics(1), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        void Expect(IntPtr hwnd, bool expected, string label)
        {
            if (FullscreenWindow.CoversMonitor(hwnd, pid) != expected)
                throw new Exception("Fullscreen check failed for " + label);
        }
        var first = Make(GetSystemMetrics(0));
        var second = Make(GetSystemMetrics(0));
        var small = Make(100);
        try
        {
            if (first == IntPtr.Zero || second == IntPtr.Zero || small == IntPtr.Zero) throw new Exception("Test window creation failed");
            Expect(first, false, "hidden window");
            Native.ShowWindow(first, Native.SW_SHOWNA);
            Expect(first, true, "borderless fullscreen");
            if (FullscreenWindow.IsPresent(first, pid + 1)) throw new Exception("Wrong window owner accepted");
            Native.ShowWindow(first, 7); // SW_SHOWMINNOACTIVE
            Expect(first, false, "minimized window");
            Native.ShowWindow(second, Native.SW_SHOWNA);
            Expect(second, true, "second fullscreen window");
            Native.ShowWindow(second, Native.SW_HIDE);
            Expect(second, false, "close to tray");
            Native.ShowWindow(second, Native.SW_SHOWNA);
            if (!DestroyWindow(second)) throw new Exception("Could not destroy test window");
            Expect(second, false, "window destroyed with owner process alive");
            second = IntPtr.Zero;
            Native.ShowWindow(small, Native.SW_SHOWNA);
            Expect(small, false, "ordinary desktop window");
            Console.WriteLine("Windows fullscreen visibility, minimize, close-to-tray and window destruction checks passed.");
        }
        finally
        {
            if (first != IntPtr.Zero) DestroyWindow(first);
            if (second != IntPtr.Zero) DestroyWindow(second);
            if (small != IntPtr.Zero) DestroyWindow(small);
        }
    }
}
