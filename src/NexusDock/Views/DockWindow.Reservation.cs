using System;
using System.Runtime.InteropServices;
using NexusDock.Interop;
using Box = System.Drawing.Rectangle;

namespace NexusDock.Views;

public partial class DockWindow
{
    private const int ReservationMessage = 0x8000 + 395;
    private bool _reserved, _reserving;
    private Box _lastBand;
    private uint _lastEdge;

    private Native.APPBARDATA ReservationData() => new()
    {
        cbSize = Marshal.SizeOf<Native.APPBARDATA>(), hWnd = _hwnd,
        uCallbackMessage = ReservationMessage
    };

    private void ReleaseReservation()
    {
        if (!_reserved) return;
        _reserved = false;
        _lastBand = default;
        var data = ReservationData();
        Native.SHAppBarMessage(1, ref data); // ABM_REMOVE
    }

    // Register the main edge with Explorer, without writing a global work-area setting.
    private Box ReservedArea(System.Windows.Forms.Screen screen, Box fallback, double scale)
    {
        if (_reserving) return _lastBand.IsEmpty ? fallback : _lastBand;
        if (_hiddenByUser || _windowsStopped || !IsVisible || S.SwitchMode != "Reserved Space")
        {
            bool wasReserved = _reserved;
            ReleaseReservation();
            if (wasReserved && !S.AutoHideTaskbar)
                Dispatcher.BeginInvoke(new Action(Reposition));
            return fallback;
        }
        _reserving = true;
        try
        {
            var data = ReservationData();
            if (!_reserved)
            {
                if (Native.SHAppBarMessage(0,ref data) == UIntPtr.Zero) return fallback;
                _reserved = true;
                _lastBand = default;
            }
            uint edge = S.Vertical ? (S.VerticalEdge == "Left" ? 0u : 2u) : (S.HorizontalEdge == "Top" ? 1u : 3u);
            int size = (int)Math.Ceiling(((S.Vertical ? ActualWidth : ActualHeight)+8)*scale) + Math.Clamp(S.NudgeGap,0,32);
            var b = screen.Bounds;
            data.uEdge = edge;
            data.rc = new Native.RECT { Left=b.Left, Top=b.Top, Right=b.Right, Bottom=b.Bottom };
            void Trim(ref Native.RECT r)
            {
                switch (edge)
                {
                    case 0: r.Right = r.Left + size; break;
                    case 1: r.Bottom = r.Top + size; break;
                    case 2: r.Left = r.Right - size; break;
                    case 3: r.Top = r.Bottom - size; break;
                }
            }
            Trim(ref data.rc);
            Native.SHAppBarMessage(2,ref data); // ABM_QUERYPOS
            Trim(ref data.rc);
            if (BoundsOf(data.rc) != _lastBand || edge != _lastEdge)
            {
                Native.SHAppBarMessage(3,ref data); // ABM_SETPOS
                _lastBand = BoundsOf(data.rc);
                _lastEdge = edge;
            }
            return _lastBand;
        }
        finally { _reserving = false; }
    }
}
