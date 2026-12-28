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
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(IntPtr h, ref Placement placement);
    [StructLayout(LayoutKind.Sequential)]
    private struct Placement
    {
        internal int length, flags, show, minX, minY, maxX, maxY;
        internal Native.RECT normal;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiInfo
    {
        public int size, flags;
        public IntPtr active, focus, capture, menu, moveSize, caret;
        public Native.RECT caretRect;
    }
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GuiInfo info);
    private bool UserMoving()
    {
        var info = new GuiInfo { size = Marshal.SizeOf<GuiInfo>() };
        uint thread = Native.GetWindowThreadProcessId(_moved, out _);
        return thread != 0 && GetGUIThreadInfo(thread, ref info) && info.moveSize == _moved;
    }

    private readonly DispatcherTimer _switchTimer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private bool _switchHold, _settling;
    private long _returnAt, _settleAt, _slideAt;
    private IntPtr _moved;
    private uint _movedPid;
    private Box _origin, _destination, _sent, _previous;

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
            if (S.SwitchMode == "Smart Nudge" && _returnAt - now > 100) TryNudge(h, pid);
        }
        if (_moved == IntPtr.Zero)
        {
            if (!_settling) _switchTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1,_returnAt-now));
            return;
        }
        if (GetForegroundWindow() != _moved) { FinishSwitch(); return; }
        if (!ReadMoved(out var current) || UserMoving()) { _moved = IntPtr.Zero; return; }
        if (current != _sent)
        {
            // At most one asynchronous request in flight. Never fight an app's own layout.
            if (current != _previous) _moved = IntPtr.Zero;
            return;
        }
        if (current == _destination || ButtonDown()) return;
        int duration = System.Windows.SystemParameters.ClientAreaAnimation ? Math.Clamp(S.NudgeMotionMs, 0, 250) : 0;
        double t = duration == 0 ? 1 : Math.Clamp((now - _slideAt) / (double)duration, 0, 1);
        double k = 1 - Math.Pow(1-t, 3);
        var next = _origin;
        next.Offset((int)Math.Round((_destination.X-_origin.X)*k), (int)Math.Round((_destination.Y-_origin.Y)*k));
        if (next != current && MoveWithoutFocus(next)) { _previous = current; _sent = next; }
    }

    private void TryNudge(IntPtr h, uint pid)
    {
        if (pid == Environment.ProcessId || ButtonDown() || !FullscreenWindow.IsPresent(h,pid) ||
            IsZoomed(h) || Native.GetWindow(h,4) != IntPtr.Zero ||
            (Native.GetWindowLong(h,-20) & 0x08000088) != 0 ||
            (Native.GetWindowLong(h,-16) & 0x00C00000) != 0x00C00000 ||
            !Native.GetWindowRect(h,out var raw)) return;
        if (Native.ClassOf(h) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "#32770") return;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            if (NudgePlan.Excluded(S.NudgeExclusions,process.ProcessName)) return;
        }
        catch { return; }
        var monitor = Native.MonitorFromWindow(h,Native.MONITOR_DEFAULTTONEAREST);
        var info = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };
        if (!Native.GetMonitorInfo(monitor,ref info)) return;
        var work = BoundsOf(info.rcWork);
        var source = BoundsOf(raw);
        var placement = new Placement { length = Marshal.SizeOf<Placement>() };
        if (!GetWindowPlacement(h,ref placement) || placement.show != 1) return;
        var normal = BoundsOf(placement.normal);
        normal.Offset(work.Left-info.rcMonitor.Left, work.Top-info.rcMonitor.Top);
        // Snapped windows often report their pre-snap restore rectangle. Also protect
        // edge-aligned halves and quarters when the restore rect matches.
        if (normal != source || !work.Contains(source) ||
            ((source.Left-work.Left <= 2 || work.Right-source.Right <= 2) &&
             (source.Top-work.Top <= 2 || work.Bottom-source.Bottom <= 2))) return;
        int gap = Math.Clamp(S.NudgeGap,0,32);
        var obstacles = new List<Box>();
        void Add(IntPtr panel)
        {
            if (panel == IntPtr.Zero || Native.MonitorFromWindow(panel,2) != monitor ||
                !Native.GetWindowRect(panel,out var rect)) return;
            var box = BoundsOf(rect);
            box.Inflate(gap,gap);
            obstacles.Add(box);
        }
        if (IsVisible) Add(_hwnd);
        if (S.NudgePanels)
            foreach (var f in FloatingPanels.Where(p => p.IsVisible)) Add(f.Handle);
        var target = NudgePlan.Place(source,work,obstacles);
        if (target == source) return;
        _origin = _sent = _previous = source;
        _destination = target;
        _moved = h;
        _movedPid = pid;
        _slideAt = Environment.TickCount64;
    }

    private bool ReadMoved(out Box box)
    {
        box = default;
        if (!FullscreenWindow.IsPresent(_moved,_movedPid) || IsZoomed(_moved) ||
            !Native.GetWindowRect(_moved,out var r)) return false;
        box = BoundsOf(r);
        return box == _sent || box == _previous;
    }

    // ASYNCWINDOWPOS | NOOWNERZORDER | NOACTIVATE | NOZORDER | NOSIZE
    private bool MoveWithoutFocus(Box box) =>
        SlideWindow(_moved,IntPtr.Zero,box.X,box.Y,0,0,0x4215);

    private void CancelSwitch()
    {
        _switchTimer.Stop();
        _switchHold = false;
        if (_moved != IntPtr.Zero && ReadMoved(out _) && !UserMoving()) MoveWithoutFocus(_origin);
        _moved = IntPtr.Zero;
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
