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

/// <summary>
/// Keeps app windows clear of the dock in Smart Nudge and Reserved Space. Windows events (an app coming to the
/// front, a drag or resize ending, a window moving itself) are checked at once, and an overlapping window is slid
/// just clear of the dock and stays there. In Reserved Space, Windows itself fits maximized windows to the free
/// area, the way it does for the taskbar; this clears the windows it leaves alone.
/// </summary>
public partial class DockWindow
{
    private delegate void WinEventProc(IntPtr hook, uint evt, IntPtr hwnd, int obj, int child, uint thread, uint time);
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out Native.RECT value, int size);

    private const uint EvForeground = 0x0003, EvMoveSizeStart = 0x000A, EvMoveSizeEnd = 0x000B,
        EvMinimizeEnd = 0x0017, EvLocationChange = 0x800B;
    private const uint OutOfContext = 0x0000, SkipOwnProcess = 0x0002;

    private readonly List<IntPtr> _clearHooks = new();
    private WinEventProc _clearProc;                    // kept in a field so it isn't garbage-collected while hooked
    private readonly DispatcherTimer _clearTimer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private readonly DispatcherTimer _slideTimer = new() { Interval = TimeSpan.FromMilliseconds(15) };
    private IntPtr _clearPending, _windowDragged, _sliding;
    private Box _slideFrom, _slideTo, _slideSent, _slidePrev;
    private long _slideStart;
    private readonly Dictionary<IntPtr, (int count, long since)> _clearTries = new();

    private bool KeepsWindowsClear => S.SwitchMode is "Smart Nudge" or "Reserved Space";

    /// <summary>Hooks the window events while Smart Nudge or Reserved Space is chosen, and unhooks otherwise.</summary>
    private void ApplyClearance()
    {
        if ((KeepsWindowsClear || S.SnapZones) && _clearHooks.Count == 0 && _hwnd != IntPtr.Zero)
        {
            _clearProc = OnWindowEvent;
            foreach (var (min, max) in new[] { (EvForeground, EvForeground), (EvMoveSizeStart, EvMoveSizeEnd),
                                              (EvMinimizeEnd, EvMinimizeEnd), (EvLocationChange, EvLocationChange) })
            {
                var hook = SetWinEventHook(min, max, IntPtr.Zero, _clearProc, 0, 0, OutOfContext | SkipOwnProcess);
                if (hook != IntPtr.Zero) _clearHooks.Add(hook);
            }
            _clearTimer.Tick -= ClearTick;
            _clearTimer.Tick += ClearTick;
            _slideTimer.Tick -= SlideTick;
            _slideTimer.Tick += SlideTick;
            Log.Info("Window clearance on (" + S.SwitchMode + ")");
            ClearSoon(GetForegroundWindow(), 40);
        }
        else if (!KeepsWindowsClear && !S.SnapZones) StopClearance();
    }

    private void StopClearance()
    {
        EndZoneDrag(IntPtr.Zero);
        foreach (var hook in _clearHooks) UnhookWinEvent(hook);
        _clearHooks.Clear();
        _clearTimer.Stop();
        _slideTimer.Stop();
        _sliding = _clearPending = _windowDragged = IntPtr.Zero;
    }

    private void OnWindowEvent(IntPtr hook, uint evt, IntPtr hwnd, int obj, int child, uint thread, uint time)
    {
        if (hwnd == IntPtr.Zero || obj != 0 || child != 0) return; // only whole windows
        switch (evt)
        {
            case EvMoveSizeStart:
                _windowDragged = hwnd;
                if (_sliding == hwnd) _slideTimer.Stop();
                StartZoneDrag(hwnd);
                break;
            case EvMoveSizeEnd:
                _windowDragged = IntPtr.Zero;
                if (EndZoneDrag(hwnd)) break; // dropped on a snap zone: it's placed beside the dock already
                if (KeepsWindowsClear) ClearSoon(hwnd, 250); // let a snap (edge snap) finish its animation first
                break;
            case EvForeground:
                _fill?.End(); // another app came to the front: SpectraFill is over (our own picker doesn't raise this)
                if (KeepsWindowsClear) ClearSoon(hwnd, 30);
                break;
            case EvMinimizeEnd:
                if (KeepsWindowsClear) ClearSoon(hwnd, 30);
                break;
            case EvLocationChange:
                // Apps that move or resize themselves (or Win+arrow keys). Only the window in front, never mid-drag,
                // and not our own slide.
                if (hwnd == _windowDragged || (hwnd == _sliding && _slideTimer.IsEnabled)) return;
                if (!KeepsWindowsClear || hwnd != GetForegroundWindow()) return;
                ClearSoon(hwnd, 120);
                break;
        }
    }

    private void ClearSoon(IntPtr hwnd, int delayMs)
    {
        if (hwnd == IntPtr.Zero) return;
        _clearPending = hwnd;
        _clearTimer.Stop();
        _clearTimer.Interval = TimeSpan.FromMilliseconds(delayMs);
        _clearTimer.Start();
    }

    private IntPtr _settleWindow;
    private Box _settleBounds;
    private int _settleChecks;

    private void ClearTick(object sender, EventArgs e)
    {
        _clearTimer.Stop();
        var h = _clearPending;
        _clearPending = IntPtr.Zero;
        // Only act on a window that has stopped moving: snapping and app animations move a window over several
        // frames, and moving it mid-way would knock it out of its snap slot.
        if (VisibleBounds(h, out var now, out _))
        {
            if (h != _settleWindow) { _settleWindow = h; _settleChecks = 0; _settleBounds = Box.Empty; }
            if (now != _settleBounds && _settleChecks++ < 12) { _settleBounds = now; ClearSoon(h, 120); return; }
        }
        _settleWindow = IntPtr.Zero;
        if (h == _windowDragged || ButtonDown()) { if (h != _windowDragged) ClearSoon(h, 150); return; }
        ClearWindow(h);
    }

    /// <summary>Visible bounds without the invisible resize borders Windows adds around most windows.</summary>
    private static bool VisibleBounds(IntPtr h, out Box visible, out Box outer)
    {
        visible = outer = default;
        if (!Native.GetWindowRect(h, out var r)) return false;
        outer = BoundsOf(r);
        const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
        visible = DwmGetWindowAttribute(h, DWMWA_EXTENDED_FRAME_BOUNDS, out var f, Marshal.SizeOf<Native.RECT>()) == 0
            ? BoundsOf(f) : outer;
        if (visible.Width <= 0 || visible.Height <= 0) visible = outer;
        return true;
    }

    [DllImport("user32.dll")] private static extern bool IsWindowArranged(IntPtr hwnd);
    private static bool _noArrangedApi;

    /// <summary>True for a window snapped by Snap Layouts / Snap Assist or dragged to an edge (Windows 10 1903+).</summary>
    private static bool Arranged(IntPtr h)
    {
        if (_noArrangedApi) return false;
        try { return IsWindowArranged(h); }
        catch (EntryPointNotFoundException) { _noArrangedApi = true; return false; }
    }

    private bool Clearable(IntPtr h, out uint pid, bool allowMaximized = false)
    {
        pid = 0;
        if (h == IntPtr.Zero || h == _hwnd || FloatingPanels.Any(p => p.Handle == h)) return false;
        Native.GetWindowThreadProcessId(h, out pid);
        if (pid == 0 || pid == Environment.ProcessId || !FullscreenWindow.IsPresent(h, pid) || (!allowMaximized && IsZoomed(h))) return false;
        int style = Native.GetWindowLong(h, -16), ex = Native.GetWindowLong(h, -20);
        const int child = 0x40000000, caption = 0x00C00000, thickFrame = 0x00040000;
        if ((style & child) != 0 || (style & (caption | thickFrame)) == 0) return false;      // real app windows only
        if ((ex & 0x08000088) != 0) return false;                       // tool, topmost and no-activate windows
        if (Native.GetWindow(h, 4) != IntPtr.Zero) return false;        // owned pop-ups and dialogs follow their app
        if (Native.ClassOf(h) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "#32770"
            or "MultitaskingViewFrame" or "TaskSwitcherWnd" or "XamlExplorerHostIslandWindow" or "Windows.UI.Core.CoreWindow")
            return false;
        if (FullscreenWindow.CoversMonitor(h, pid)) return false;       // games and full-screen video stay untouched
        try
        {
            using var process = Process.GetProcessById((int)pid);
            if (NudgePlan.Excluded(S.NudgeExclusions, process.ProcessName)) return false;
        }
        catch { return false; }
        return true;
    }

    private void ClearWindow(IntPtr h)
    {
        if (!KeepsWindowsClear || _hiddenByUser || _windowsStopped || _editMode || _game.Active) return;
        if (!Clearable(h, out _) || !VisibleBounds(h, out var visible, out var outer)) return;
        if (InItsZone(h, visible)) return; // snapped into a SpectraDock zone: it already sits beside the dock

        var monitor = Native.MonitorFromWindow(h, Native.MONITOR_DEFAULTTONEAREST);
        var info = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };
        if (!Native.GetMonitorInfo(monitor, ref info)) return;
        var work = BoundsOf(info.rcWork);

        int gap = Math.Clamp(S.NudgeGap, 0, 32);
        var obstacles = new List<Box>();
        bool reserve = S.SwitchMode == "Reserved Space";
        if (IsVisible && Native.MonitorFromWindow(_hwnd, 2) == monitor && Native.GetWindowRect(_hwnd, out var dr))
        {
            var main = BoundsOf(dr);
            main.Inflate(gap, gap);
            // Reserved Space: Windows has already taken the band out of the work area; keep floating windows out too.
            if (reserve && !_lastBand.IsEmpty) main = Box.Union(main, _lastBand);
            obstacles.Add(main);
        }
        if (S.NudgePanels)
            foreach (var f in FloatingPanels.Where(p => p.IsVisible && p.Handle != IntPtr.Zero))
                if (Native.MonitorFromWindow(f.Handle, 2) == monitor && Native.GetWindowRect(f.Handle, out var fr))
                {
                    var box = BoundsOf(fr);
                    box.Inflate(gap, gap);
                    obstacles.Add(box);
                }
        if (obstacles.Count == 0 || !obstacles.Any(visible.IntersectsWith)) return;

        // Room to move: the monitor's work area (plus the reserved band, which the window may be partly inside).
        var room = work;
        if (reserve && !_lastBand.IsEmpty) room = Box.Union(work, Box.Intersect(_lastBand, BoundsOf(info.rcMonitor)));
        // A window Windows has snapped or arranged into a layout: in Reserved Space the snap slots already sit
        // beside the dock, so leave it exactly where Windows put it. In Smart Nudge only trim the overlapping edge,
        // never slide it out of its slot.
        bool arranged = Arranged(h);
        if (arranged && reserve) return;
        var target = arranged ? NudgePlan.Trim(visible, obstacles, out _) : NudgePlan.Resolve(visible, room, obstacles);
        if (target == visible || obstacles.Any(target.IntersectsWith)) return;

        // Give up on a window that keeps putting itself back (it would be a tug of war).
        long now = Environment.TickCount64;
        if (_clearTries.TryGetValue(h, out var tries) && now - tries.since < 4000)
        {
            if (tries.count >= 3) return;
            _clearTries[h] = (tries.count + 1, tries.since);
        }
        else _clearTries[h] = (1, now);
        if (_clearTries.Count > 64)
            foreach (var old in _clearTries.Where(t => now - t.Value.since > 10000).Select(t => t.Key).ToList()) _clearTries.Remove(old);

        // Back to whole-window coordinates (keeping the invisible borders around the visible frame).
        var to = new Box(target.X - (visible.X - outer.X), target.Y - (visible.Y - outer.Y),
            target.Width + (outer.Width - visible.Width), target.Height + (outer.Height - visible.Height));
        int duration = System.Windows.SystemParameters.ClientAreaAnimation ? Math.Clamp(S.NudgeMotionMs, 0, 250) : 0;
        if (to.Size != outer.Size || duration == 0)
        {
            PlaceWindow(h, to);   // resizing is applied in one step; animating size makes apps redraw every frame
            return;
        }
        _sliding = h;
        _slideFrom = _slideSent = _slidePrev = outer;
        _slideTo = to;
        _slideStart = now;
        _slideTimer.Start();
    }

    private void SlideTick(object sender, EventArgs e)
    {
        var h = _sliding;
        if (h == IntPtr.Zero || h == _windowDragged || !Native.GetWindowRect(h, out var r)) { _slideTimer.Stop(); return; }
        var current = BoundsOf(r);
        // Requests are asynchronous, so the window may still be at the previous step; anything else means the user
        // or the app took over.
        if (current.Location != _slideSent.Location && current.Location != _slidePrev.Location) { _slideTimer.Stop(); return; }
        int duration = Math.Clamp(S.NudgeMotionMs, 1, 250);
        double t = Math.Clamp((Environment.TickCount64 - _slideStart) / (double)duration, 0, 1);
        double k = 1 - Math.Pow(1 - t, 3);
        var next = _slideFrom;
        next.Offset((int)Math.Round((_slideTo.X - _slideFrom.X) * k), (int)Math.Round((_slideTo.Y - _slideFrom.Y) * k));
        if (next.Location != _slideSent.Location) { PlaceWindow(h, new Box(next.X, next.Y, current.Width, current.Height), moveOnly: true); _slidePrev = _slideSent; _slideSent = next; }
        if (t >= 1) _slideTimer.Stop();
    }

    // NOOWNERZORDER | NOACTIVATE | NOZORDER (+ NOSIZE when only moving); ASYNCWINDOWPOS so a busy app can't stall the dock.
    private static void PlaceWindow(IntPtr h, Box b, bool moveOnly = false) =>
        SlideWindow(h, IntPtr.Zero, b.X, b.Y, b.Width, b.Height, 0x4214u | (moveOnly ? 0x0001u : 0u));
}
