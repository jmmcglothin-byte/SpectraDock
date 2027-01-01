using System;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using NexusDock.Interop;
using NexusDock.Services;
using Box = System.Drawing.Rectangle;

namespace NexusDock.Views;

/// <summary>
/// SpectraDock snap zones: drag a window toward the top of a screen and a row of layouts slides in; drop it on a
/// zone and the window fills that zone of the space beside the dock. Replaces Windows' drag-to-top Snap Layouts,
/// whose slots don't know about the dock (that mismatch is what made snapped windows and the nudge fight).
/// </summary>
public partial class DockWindow
{
    private readonly DispatcherTimer _zoneTimer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
    private SnapZoneBar _zoneBar;
    private SnapZonePreview _zonePreview;
    private IntPtr _zoneWindow;
    private System.Drawing.Size _zoneStartSize;
    private Box _zoneArea, _zoneTarget;
    private bool _zoneWasMaximized;
    /// <summary>Windows placed in a snap zone, with the zone they fill. Zones already sit beside the dock, so
    /// Smart Nudge and Reserved Space leave these windows alone while they stay in their zone.</summary>
    private readonly System.Collections.Generic.Dictionary<IntPtr, Box> _zoned = new();

    /// <summary>True while a window still fills the zone it was snapped into (moving or resizing it ends that).</summary>
    private bool InItsZone(IntPtr h, Box visible)
    {
        if (!_zoned.TryGetValue(h, out var zone)) return false;
        bool same = Math.Abs(visible.Left - zone.Left) <= 3 && Math.Abs(visible.Top - zone.Top) <= 3 &&
                    Math.Abs(visible.Right - zone.Right) <= 3 && Math.Abs(visible.Bottom - zone.Bottom) <= 3;
        if (!same) _zoned.Remove(h);
        return same;
    }

    private int ZoneGap => Math.Clamp(S.NudgeGap, 0, 32);

    /// <summary>The space zones divide: beside the dock, and above (or beside) floating panels along the screen edges.</summary>
    private Box ZoneArea(Box work, Box dock, IntPtr monitor)
    {
        var area = SnapLayouts.FreeArea(work, dock, DockEdge, ZoneGap);
        var panels = new System.Collections.Generic.List<Box>();
        foreach (var f in FloatingPanels)
            if (f.IsVisible && f.Handle != IntPtr.Zero && Native.MonitorFromWindow(f.Handle, 2) == monitor && Native.GetWindowRect(f.Handle, out var fr))
                panels.Add(BoundsOf(fr));
        return SnapLayouts.AvoidPanels(area, panels, ZoneGap);
    }

    /// <summary>Puts a window's visible frame exactly in a zone, then checks it twice and corrects it: some apps
    /// change their invisible borders after being restored, round their size (terminals), or won't shrink below a
    /// minimum (those are kept against the outer edges so they don't spill off screen).</summary>
    private bool PlaceInZone(IntPtr h, Box zone, Box area)
    {
        if (!VisibleBounds(h, out var visible, out var outer)) return false;
        PlaceWindow(h, Outer(zone, visible, outer));
        RememberZone(h, zone);
        int pass = 0;
        var check = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        check.Tick += (_, _) =>
        {
            pass++;
            if (!_zoned.ContainsKey(h) || !VisibleBounds(h, out var v, out var o)) { check.Stop(); return; }
            if (pass >= 3)
            {
                // Settled: remember where it really is (a few pixels off for apps that round their size).
                check.Stop();
                if (v.IntersectsWith(zone)) _zoned[h] = v;
                return;
            }
            if (Close(v, zone)) { check.Stop(); return; }
            var want = zone;
            if (v.Width > zone.Width + 2 || v.Height > zone.Height + 2)
            {
                // It won't shrink that far. Keep its own size (at least as small as it got) and tuck it in.
                want = SnapLayouts.FitOversize(zone, area, new System.Drawing.Size(Math.Max(v.Width, zone.Width), Math.Max(v.Height, zone.Height)));
                if (pass == 1) Log.Info($"Snap zone: {Native.ClassOf(h)} keeps a minimum size {v.Width}x{v.Height} (zone {zone.Width}x{zone.Height})");
            }
            PlaceWindow(h, Outer(want, v, o));
            _zoned[h] = want;
            check.Interval = TimeSpan.FromMilliseconds(420);
        };
        check.Start();
        return true;
    }

    private static bool Close(Box a, Box b) =>
        Math.Abs(a.Left - b.Left) <= 2 && Math.Abs(a.Top - b.Top) <= 2 && Math.Abs(a.Right - b.Right) <= 2 && Math.Abs(a.Bottom - b.Bottom) <= 2;

    /// <summary>The whole-window rectangle whose visible frame is `frame` (the invisible resize borders go outside).</summary>
    private static Box Outer(Box frame, Box visible, Box outer) =>
        new(frame.X - (visible.X - outer.X), frame.Y - (visible.Y - outer.Y),
            frame.Width + (outer.Width - visible.Width), frame.Height + (outer.Height - visible.Height));

    private void RememberZone(IntPtr h, Box zone)
    {
        _zoned[h] = zone;
        if (_zoned.Count > 48)
            foreach (var gone in System.Linq.Enumerable.ToList(System.Linq.Enumerable.Where(_zoned.Keys, k => !IsWindowAlive(k)))) _zoned.Remove(gone);
    }

    [DllImport("user32.dll", EntryPoint = "IsWindow")] private static extern bool IsWindowAlive(IntPtr h);
    private int _zoneLayout = -1, _zoneIndex = -1;

    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(Native.POINT pt, uint flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);

    /// <summary>Turns Windows' drag-to-top bar off while snap zones are on, and back to the user's value when off.</summary>
    private bool _snapBarChecked;

    private void ApplySnapBar()
    {
        try
        {
            if (S.SnapZones)
            {
                if (S.SnapBarOriginal == WindowsSnapBar.NotSaved) { S.SnapBarOriginal = WindowsSnapBar.Disable(); SaveSettings(); Log.Info("Windows drag-to-top snap layouts off (SpectraDock snap zones on)"); }
                // Turned back on elsewhere: switch it off again once per run, not on every settings change.
                else if (!_snapBarChecked && WindowsSnapBar.Read() != 0) WindowsSnapBar.Disable();
                _snapBarChecked = true;
            }
            else if (S.SnapBarOriginal != WindowsSnapBar.NotSaved)
            {
                WindowsSnapBar.Restore(S.SnapBarOriginal);
                S.SnapBarOriginal = WindowsSnapBar.NotSaved;
                SaveSettings();
                Log.Info("Windows drag-to-top snap layouts restored");
            }
        }
        catch (Exception ex) { Log.Error("Snap bar setting", ex); }
    }

    private void StartZoneDrag(IntPtr h)
    {
        EndZoneDrag(IntPtr.Zero);
        if (!S.SnapZones || _game.Active || _windowsStopped || !Clearable(h, out _, allowMaximized: true)) return;
        if (!Native.GetWindowRect(h, out var r)) return;
        _zoneWindow = h;
        _zoneStartSize = new System.Drawing.Size(r.Right - r.Left, r.Bottom - r.Top);
        _zoneWasMaximized = IsZoomed(h);
        _zoneTimer.Tick -= ZoneTick;
        _zoneTimer.Tick += ZoneTick;
        _zoneTimer.Start();
    }

    private void ZoneTick(object sender, EventArgs e)
    {
        var h = _zoneWindow;
        if (h == IntPtr.Zero || !Native.GetWindowRect(h, out var r)) { EndZoneDrag(IntPtr.Zero); return; }
        var size = new System.Drawing.Size(r.Right - r.Left, r.Bottom - r.Top);
        if (size != _zoneStartSize)
        {
            // Dragging a maximized window restores it once (one size change, then it holds). Any other size change
            // means the user is resizing, not moving: no zones for that.
            if (_zoneWasMaximized && !IsZoomed(h)) { _zoneWasMaximized = false; _zoneStartSize = size; }
            else { EndZoneDrag(IntPtr.Zero); return; }
        }

        Native.GetCursorPos(out var cursor);
        var monitor = MonitorFromPoint(cursor, 2);
        var info = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };
        if (!Native.GetMonitorInfo(monitor, ref info)) return;
        double scale = GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 ? dpi / 96d : 1;

        var work = BoundsOf(info.rcWork);
        Box dock = Box.Empty;
        bool reserved = S.SwitchMode == "Reserved Space" && !_lastBand.IsEmpty; // Windows already left the band out
        if (!reserved && IsVisible && Native.MonitorFromWindow(_hwnd, 2) == monitor && Native.GetWindowRect(_hwnd, out var dr))
            dock = BoundsOf(dr);
        _zoneArea = ZoneArea(work, dock, monitor);

        // The bar appears when the pointer comes within reach of the top of the screen, and stays while the
        // pointer is over it.
        int reach = (int)(56 * scale), linger = (int)(36 * scale);
        bool barShown = _zoneBar?.IsVisible == true;
        bool show = cursor.Y - info.rcMonitor.Top <= reach || (barShown && cursor.Y <= _zoneBar.BottomPixels + linger);
        if (!show)
        {
            HideZones();
            return;
        }
        _zoneBar ??= new SnapZoneBar(Palette, _primary, VM.TileFill, VM.TileEdge);
        _zoneBar.Reveal(_zoneArea);
        var (layout, zone) = _zoneBar.HitTest(new System.Drawing.Point(cursor.X, cursor.Y));
        if (layout < 0) { _zoneTarget = Box.Empty; if (_zonePreview?.IsVisible == true) _zonePreview.Hide(); return; }
        _zoneLayout = layout; _zoneIndex = zone;
        var target = SnapLayouts.Zone(_zoneArea, layout, zone, ZoneGap);
        // Only touch the overlays when something changed: re-placing them every frame made them blink.
        if (target == _zoneTarget && _zonePreview?.IsVisible == true) return;
        _zoneTarget = target;
        _zonePreview ??= new SnapZonePreview(_primary, Palette.LightMode);
        _zonePreview.ShowAt(_zoneTarget);
        _zoneBar.Raise(); // keep the bar above the preview
    }

    private void HideZones()
    {
        _zoneTarget = Box.Empty;
        if (_zoneBar?.IsVisible == true) _zoneBar.Conceal();
        if (_zonePreview?.IsVisible == true) _zonePreview.Hide();
    }

    /// <summary>Ends the drag. Returns true when the window was dropped on a zone and placed there.</summary>
    private bool EndZoneDrag(IntPtr h)
    {
        _zoneTimer.Stop();
        var target = _zoneTarget;
        int layout = _zoneLayout, filledZone = _zoneIndex;
        var area = _zoneArea;
        bool placed = h != IntPtr.Zero && h == _zoneWindow && !target.IsEmpty;
        _zoneWindow = IntPtr.Zero;
        // A fresh bar per drag, so it always matches the current surface style and colors.
        _zoneBar?.Close(); _zoneBar = null;
        _zonePreview?.Close(); _zonePreview = null;
        _zoneTarget = Box.Empty;
        if (!placed) return false;

        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (IsZoomed(h)) Native.ShowWindow(h, 9); // SW_RESTORE
            if (!PlaceInZone(h, target, area)) return;
            Log.Info($"Snap zone: window placed at {target}");
            StartSpectraFill(layout, filledZone, area, h);
        }), DispatcherPriority.Background);
        return true;
    }

    /// <summary>Settings → Appearance: shows the snap zone bar for a few seconds, stepping through the zones,
    /// so its look can be checked on each surface without dragging a window.</summary>
    public void PreviewSnapZones()
    {
        EndZoneDrag(IntPtr.Zero);
        var monitor = Native.MonitorFromWindow(_hwnd, 2);
        var info = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };
        if (!Native.GetMonitorInfo(monitor, ref info)) return;
        Box dock = Box.Empty;
        if (!(S.SwitchMode == "Reserved Space" && !_lastBand.IsEmpty) && Native.GetWindowRect(_hwnd, out var dr)) dock = BoundsOf(dr);
        var area = ZoneArea(BoundsOf(info.rcWork), dock, monitor);
        var bar = _zoneBar = new SnapZoneBar(Palette, _primary, VM.TileFill, VM.TileEdge);
        var preview = _zonePreview = new SnapZonePreview(_primary, Palette.LightMode);
        bar.Reveal(area);
        var steps = new System.Collections.Generic.List<(int l, int z)>();
        for (int l = 0; l < SnapLayouts.All.Length; l++) steps.Add((l, 0));
        int step = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        void Show()
        {
            var (l, z) = steps[step];
            bar.Highlight(l, z);
            preview.ShowAt(SnapLayouts.Zone(area, l, z, ZoneGap));
            bar.Raise();
        }
        timer.Tick += (_, _) =>
        {
            if (_zoneBar != bar || ++step >= steps.Count) { timer.Stop(); if (_zoneBar == bar) EndZoneDrag(IntPtr.Zero); return; }
            Show();
        };
        Show();
        timer.Start();
    }

    // ---------- SpectraFill: offer your other windows for the layout's empty zones ----------
    private SpectraFillPicker _fill;

    private void StartSpectraFill(int layout, int filledZone, Box area, IntPtr snapped)
    {
        _fill?.End();
        _fill = null;
        if (!S.SpectraFill || layout < 0 || layout >= SnapLayouts.All.Length) return;
        var empty = new System.Collections.Generic.List<int>();
        for (int z = 0; z < SnapLayouts.All[layout].Length; z++) if (z != filledZone) empty.Add(z);
        var used = new System.Collections.Generic.HashSet<IntPtr> { snapped };
        if (empty.Count == 0 || FillCandidates(used).Count == 0) return;

        var picker = _fill = new SpectraFillPicker(Palette, _primary, VM.TileFill, VM.TileEdge, VM.HoverFill);
        IntPtr last = snapped;
        int total = empty.Count, step = 0;
        void Next()
        {
            var windows = FillCandidates(used);
            if (empty.Count == 0 || windows.Count == 0) { picker.End(); return; }
            step++;
            picker.ShowFor(SnapLayouts.Zone(area, layout, empty[0], ZoneGap), step, total, windows);
        }
        picker.Picked += h =>
        {
            var zone = SnapLayouts.Zone(area, layout, empty[0], ZoneGap);
            empty.RemoveAt(0);
            used.Add(h);
            last = h;
            if (Native.IsIconic(h) || IsZoomed(h)) Native.ShowWindow(h, 9); // SW_RESTORE
            PlaceInZone(h, zone, area);
            Next();
        };
        picker.Closed += (_, _) =>
        {
            if (_fill == picker) _fill = null;
            if (last != IntPtr.Zero) Native.SetForegroundWindow(last); // the last window you placed ends up in front
        };
        Next();
        Log.Info($"SpectraFill: {total} zone(s) to fill");
    }

    /// <summary>Other app windows that could fill a zone, front to back (as Alt+Tab lists them), at most nine.</summary>
    private System.Collections.Generic.List<IntPtr> FillCandidates(System.Collections.Generic.HashSet<IntPtr> used)
    {
        var list = new System.Collections.Generic.List<IntPtr>();
        Native.EnumWindows((h, _) =>
        {
            if (list.Count >= 9) return false;
            if (!used.Contains(h) && !Native.IsIconic(h) && Native.GetWindowTextLength(h) > 0 && Clearable(h, out uint _, allowMaximized: true))
                list.Add(h);
            return true;
        }, IntPtr.Zero);
        return list;
    }

    private uint DockEdge => S.Vertical ? (S.VerticalEdge == "Left" ? 0u : 2u) : (S.HorizontalEdge == "Top" ? 1u : 3u);
}
