using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using NexusDock.Interop;
using NexusDock.Services;
using Box = System.Drawing.Rectangle;

namespace NexusDock.Views;

public partial class DockWindow
{
    [DllImport("user32.dll", EntryPoint="SetWindowPos")]
    private static extern bool SlideWindow(IntPtr h, IntPtr after, int x, int y, int w, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    private readonly DispatcherTimer _switchTimer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private bool _switchHold, _settling;
    private long _returnAt, _settleAt;

    private static Box BoundsOf(Native.RECT r) => Box.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
    private static bool ButtonDown() => GetAsyncKeyState(1) < 0 || GetAsyncKeyState(2) < 0;

    private void HoldAfterSwitch()
    {
        CancelSwitch();
        if (_hiddenByUser || _editMode || _windowsStopped || !S.ShowOnAltTab) return;
        int delay = Math.Clamp(S.NudgeDelayMs, 0, 5000);
        if (delay == 0) return;
        _switchHold = true;
        _returnAt = Environment.TickCount64 + delay;
        _settleAt = Environment.TickCount64 + 65;
        _settling = true;
        _switchTimer.Tick -= SwitchTick;
        _switchTimer.Tick += SwitchTick;
        _switchTimer.Interval = TimeSpan.FromMilliseconds(16);
        _switchTimer.Start();
        RevealForSwitch();
    }

    private void SwitchTick(object sender, EventArgs args)
    {
        long now = Environment.TickCount64;
        if (_hiddenByUser || _windowsStopped || _editMode || now >= _returnAt)
        {
            FinishSwitch();
            return;
        }
        if (_settling && now >= _settleAt)
        {
            var h = GetForegroundWindow();
            if (h == IntPtr.Zero || Native.ClassOf(h) is "MultitaskingViewFrame" or "TaskSwitcherWnd")
            {
                if (now - _settleAt < 200) return;
                FinishSwitch();
                return;
            }
            _settling = false;
            Native.GetWindowThreadProcessId(h, out uint pid);
            if (FullscreenWindow.CoversMonitor(h, pid)) { FinishSwitch(); return; }
            // Smart Nudge / Reserved Space: the app you switched to moves clear of the dock right away and stays there.
            if (KeepsWindowsClear) ClearWindow(h);
        }
        if (!_settling) _switchTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, _returnAt - now));
    }

    private void CancelSwitch()
    {
        _switchTimer.Stop();
        _switchHold = false;
    }

    private void FinishSwitch()
    {
        CancelSwitch();
        if (_windowsStopped || _altTabOn) return;
        _game.Refresh();
        RestoreDockLayer();
        if (S.DockOnTop && _game.Active && !_editMode) { Hide(); SetFloatsVisible(false); }
    }
}
