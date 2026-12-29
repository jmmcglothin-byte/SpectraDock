using System;
using System.Linq;
using System.Runtime.InteropServices;

using System.Windows;
using NexusDock.Services;

namespace NexusDock.Views
{
    /// <summary>
    /// Shows the dock while the Alt+Tab switcher is open. A low-level keyboard hook watches only for Tab pressed
    /// with Alt held and for Alt being released; no other keys are looked at or recorded.
    /// When Alt is let go, the dock goes back to how it was: behind the app you picked (behind-windows mode), or
    /// hidden again if a full-screen game is still in front.
    /// </summary>
    public partial class DockWindow
    {
        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);
        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr extra; }
        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int id, LowLevelKeyboardProc proc, IntPtr mod, uint thread);
        [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105;
        private const uint VK_TAB = 0x09, VK_MENU = 0x12, VK_LMENU = 0xA4, VK_RMENU = 0xA5, LLKHF_ALTDOWN = 0x20;


        private IntPtr _kbHook;
        private LowLevelKeyboardProc _kbProc;   // kept in a field so it isn't garbage-collected while hooked
        private bool _altTabOn;

        private void ApplyAltTab()
        {
            if (_switchHold) FinishSwitch();
            if (S.ShowOnAltTab && _kbHook == IntPtr.Zero)
            {
                _kbProc = KeyboardProc;
                _kbHook = SetWindowsHookEx(WH_KEYBOARD_LL, _kbProc, GetModuleHandle(null), 0);
                if (_kbHook == IntPtr.Zero) Log.Info("Alt+Tab: couldn't watch the keyboard (error " + Marshal.GetLastWin32Error() + ")");
            }
            else if (!S.ShowOnAltTab && _kbHook != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_kbHook);
                _kbHook = IntPtr.Zero;
                _altTabOn = false;
                EndAltTab();
            }
        }

        private void RemoveAltTabHook()
        {
            CancelSwitch();
            StopClearance();
            ReleaseReservation();
            if (_kbHook != IntPtr.Zero) { UnhookWindowsHookEx(_kbHook); _kbHook = IntPtr.Zero; }
        }

        private IntPtr KeyboardProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            // Must return quickly: Windows drops slow hooks. Only Tab-with-Alt and Alt-up matter; work is queued.
            if (nCode >= 0)
            {
                var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                int msg = (int)wParam;
                if (k.vkCode == VK_TAB && (msg == WM_SYSKEYDOWN || msg == WM_KEYDOWN) && (k.flags & LLKHF_ALTDOWN) != 0)
                {
                    if (!_altTabOn) { _altTabOn = true; Dispatcher.BeginInvoke(new Action(BeginAltTab)); }
                }
                else if (_altTabOn && (k.vkCode == VK_MENU || k.vkCode == VK_LMENU || k.vkCode == VK_RMENU) && (msg == WM_KEYUP || msg == WM_SYSKEYUP))
                {
                    _altTabOn = false;
                    Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(EndAltTab));
                }
            }
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);
        }

        private void BeginAltTab()
        {
            if (!_altTabOn || _hiddenByUser || _editMode || _windowsStopped) return;
            CancelSwitch();
            RevealForSwitch();
        }

        private void RevealForSwitch()
        {
            if (!IsVisible && S.Panels.First(p => p.IsMain).Modules.Count > 0) Show();
            SetFloatsVisible(true);
            Topmost = true;
            foreach (var f in FloatingPanels) f.Topmost = true;
        }

        private void EndAltTab()
        {
            if (_altTabOn) return;
            if (_windowsStopped) return;
            HoldAfterSwitch();
            if (!_switchHold) FinishSwitch();
        }

        internal void OnPanelDeactivated()
        {
            if (S.DockOnTop || _altTabOn || _switchHold || _editMode || _hiddenByUser || _windowsStopped) return;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(() =>
            {
                if (_windowsStopped || IsActive || FloatingPanels.Any(f => f.IsActive)) return;
                RestoreDockLayer();
            }));
        }

        /// <summary>Reserved Space keeps the main dock above apps, like the taskbar, except while a game is full screen.</summary>
        private bool PinnedOnTop => S.DockOnTop || (S.SwitchMode == "Reserved Space" && !_game.Active);

        private void RestoreDockLayer()
        {
            if (_altTabOn || _switchHold || _editMode || _windowsStopped) return;
            Topmost = PinnedOnTop;
            foreach (var panel in FloatingPanels) panel.Topmost = S.DockOnTop;
            if (S.DockOnTop || _hiddenByUser) return;
            var fg = GetForegroundWindow();
            if ((fg != IntPtr.Zero && fg == _hwnd) || FloatingPanels.Any(p => p.Handle != IntPtr.Zero && p.Handle == fg)) return;
            if (IsVisible && !PinnedOnTop) DockLayer.Lower(_hwnd);
            foreach (var panel in FloatingPanels)
                if (panel.IsVisible) DockLayer.Lower(panel.Handle);
        }
    }
}
