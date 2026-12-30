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

    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(Native.POINT pt, uint flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);

    /// <summary>Turns Windows' drag-to-top bar off while snap zones are on, and back to the user's value when off.</summary>
    private void ApplySnapBar()
    {
        try
        {
            if (S.SnapZones)
            {
                if (S.SnapBarOriginal == WindowsSnapBar.NotSaved) { S.SnapBarOriginal = WindowsSnapBar.Disable(); SaveSettings(); Log.Info("Windows drag-to-top snap layouts off (SpectraDock snap zones on)"); }
                else if (WindowsSnapBar.Read() != 0) WindowsSnapBar.Disable(); // turned back on elsewhere; keep the saved original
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
        _zoneArea = SnapLayouts.FreeArea(work, dock, DockEdge, Math.Clamp(S.NudgeGap, 0, 32));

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
        if (layout < 0) { _zoneTarget = Box.Empty; _zonePreview?.Hide(); return; }
        _zoneTarget = SnapLayouts.Zone(_zoneArea, layout, zone);
        _zonePreview ??= new SnapZonePreview(_primary, Palette.LightMode);
        _zonePreview.ShowAt(_zoneTarget);
        _zoneBar.Raise(); // keep the bar above the preview
    }

    private void HideZones()
    {
        _zoneTarget = Box.Empty;
        _zoneBar?.Conceal();
        _zonePreview?.Hide();
    }

    /// <summary>Ends the drag. Returns true when the window was dropped on a zone and placed there.</summary>
    private bool EndZoneDrag(IntPtr h)
    {
        _zoneTimer.Stop();
        var target = _zoneTarget;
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
            if (!VisibleBounds(h, out var visible, out var outer)) return;
            // Fill the zone with the visible frame (the invisible resize borders go outside it).
            var to = new Box(target.X - (visible.X - outer.X), target.Y - (visible.Y - outer.Y),
                target.Width + (outer.Width - visible.Width), target.Height + (outer.Height - visible.Height));
            PlaceWindow(h, to);
            Log.Info($"Snap zone: window placed at {target}");
        }), DispatcherPriority.Background);
        return true;
    }

    private uint DockEdge => S.Vertical ? (S.VerticalEdge == "Left" ? 0u : 2u) : (S.HorizontalEdge == "Top" ? 1u : 3u);
}
