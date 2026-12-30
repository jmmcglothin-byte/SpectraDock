using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace NexusDock.Services;

/// <summary>
/// Windows 11's own "Show snap layouts when I drag a window to the top of my screen" (HKCU, EnableSnapBar).
/// SpectraDock turns only this one off while its own snap zones are on, and puts back the user's original value
/// when they're switched off or the dock is uninstalled. Edge snapping and Win+Arrow keys are never touched.
/// </summary>
internal static class WindowsSnapBar
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private const string Value = "EnableSnapBar";
    /// <summary>Stored in settings when the value didn't exist (Windows' default: on).</summary>
    internal const int Missing = -1, NotSaved = -2;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);

    internal static int Read()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return key?.GetValue(Value) is int v ? v : Missing;
        }
        catch { return Missing; }
    }

    /// <summary>Turns Windows' top-of-screen bar off. Returns the value to put back later.</summary>
    internal static int Disable()
    {
        int original = Read();
        Write(0);
        return original;
    }

    internal static void Restore(int original)
    {
        if (original == NotSaved) return;
        try
        {
            if (original == Missing)
            {
                using var key = Registry.CurrentUser.OpenSubKey(Key, writable: true);
                key?.DeleteValue(Value, throwOnMissingValue: false);
            }
            else Write(original);
            Notify();
        }
        catch (Exception ex) { Log.Error("Restoring Windows snap layouts", ex); }
    }

    private static void Write(int value)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(Key);
            key.SetValue(Value, value, RegistryValueKind.DWord);
            Notify();
        }
        catch (Exception ex) { Log.Error("Changing Windows snap layouts", ex); }
    }

    // Ask Explorer to re-read the setting (as the Settings app does). Some Windows builds only pick it up after
    // signing out; the setting is right either way.
    // The broadcast goes to every top-level window and can take seconds, so it never runs on the dock's UI thread.
    private static void Notify()
    {
        const uint WM_SETTINGCHANGE = 0x001A, SMTO_ABORTIFHUNG = 0x0002;
        System.Threading.Tasks.Task.Run(() =>
        {
            try { SendMessageTimeout((IntPtr)0xFFFF, WM_SETTINGCHANGE, IntPtr.Zero, "TraySettings", SMTO_ABORTIFHUNG, 200, out _); }
            catch { }
        });
    }
}
