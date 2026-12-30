using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using NexusDock.Interop;
using NexusDock.Models;
using NexusDock.Services;

namespace NexusDock.Views;

/// <summary>Shared setup for the snap overlays: topmost, never activated, invisible to the mouse.</summary>
internal abstract class SnapOverlay : Window
{
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowPos")]
    private static extern bool SetPos(IntPtr h, IntPtr after, int x, int y, int w, int height, uint flags);

    protected SnapOverlay()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        ResizeMode = ResizeMode.NoResize;
        Left = -32000; Top = -32000;
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            int ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE);
            Native.SetWindowLong(h, Native.GWL_EXSTYLE, ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT);
        };
    }

    internal IntPtr Handle => new WindowInteropHelper(this).EnsureHandle();

    /// <summary>Brings the overlay to the top of the topmost windows without moving or activating it.</summary>
    internal void Raise() => SetPos(Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x0013u);

    /// <summary>Places the overlay in screen pixels (topmost, without activating it).</summary>
    protected void PlacePixels(int x, int y, int w, int h, bool size) =>
        SetPos(Handle, (IntPtr)(-1), x, y, w, h, 0x0010u | 0x0040u | (size ? 0u : 0x0001u)); // NOACTIVATE | SHOWWINDOW (| NOSIZE)
}

/// <summary>The row of layout cards that slides in at the top of the screen while a window is being dragged.</summary>
internal sealed class SnapZoneBar : SnapOverlay
{
    private const double CardWidth = 92, CardHeight = 58, CardGap = 10, Inset = 5, ZoneGap = 3;
    private readonly List<(Border zone, int layout, int index)> _zones = new();
    private readonly Brush _zoneFill, _zoneHot, _zoneEdge;
    private (int layout, int zone) _hot = (-1, -1);
    private readonly TranslateTransform _slide = new();

    internal SnapZoneBar(SurfacePalette p, Color accent, Brush cardFill, Brush cardEdge)
    {
        SizeToContent = SizeToContent.WidthAndHeight;
        _zoneFill = Frozen(p.LightMode ? Color.FromArgb(0x30, 0x1B, 0x24, 0x36) : Color.FromArgb(0x38, 255, 255, 255));
        _zoneEdge = Frozen(p.LightMode ? Color.FromArgb(0x40, 0x1B, 0x24, 0x36) : Color.FromArgb(0x50, 255, 255, 255));
        _zoneHot = Frozen(accent);

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 12, 14, 12) };
        for (int l = 0; l < SnapLayouts.All.Length; l++)
        {
            var card = new Grid { Width = CardWidth, Height = CardHeight, Margin = new Thickness(l == 0 ? 0 : CardGap, 0, 0, 0) };
            card.Children.Add(new Border { CornerRadius = new CornerRadius(11), Background = cardFill, BorderBrush = cardEdge, BorderThickness = new Thickness(1) });
            var canvas = new Canvas();
            var inner = new System.Drawing.Rectangle(0, 0, (int)((CardWidth - Inset * 2) * 10), (int)((CardHeight - Inset * 2) * 10));
            for (int z = 0; z < SnapLayouts.All[l].Length; z++)
            {
                var r = SnapLayouts.Zone(inner, l, z); // tenths of a DIP, so small cards keep exact proportions
                var zone = new Border
                {
                    Width = Math.Max(4, r.Width / 10d - ZoneGap), Height = Math.Max(4, r.Height / 10d - ZoneGap),
                    CornerRadius = new CornerRadius(5), Background = _zoneFill, BorderBrush = _zoneEdge, BorderThickness = new Thickness(1)
                };
                Canvas.SetLeft(zone, Inset + r.Left / 10d + ZoneGap / 2);
                Canvas.SetTop(zone, Inset + r.Top / 10d + ZoneGap / 2);
                canvas.Children.Add(zone);
                _zones.Add((zone, l, z));
            }
            card.Children.Add(canvas);
            row.Children.Add(card);
        }

        var face = new Border
        {
            CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(1), BorderBrush = Frozen(p.Rim), Child = row,
            Background = Frozen(Color.FromArgb(p.Soft ? (byte)255 : (byte)0xEE, p.PopupTop.R, p.PopupTop.G, p.PopupTop.B))
        };
        var shadow = new Border
        {
            CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(2), IsHitTestVisible = false,
            BorderBrush = Frozen(Color.FromRgb(p.PopupBottom.R, p.PopupBottom.G, p.PopupBottom.B)),
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            { Color = p.Soft ? p.ShadowDark : Colors.Black, Direction = 270, ShadowDepth = 5, BlurRadius = 22, Opacity = p.LightMode ? .35 : .6 }
        };
        var root = new Grid { Margin = new Thickness(20, 6, 20, 24), RenderTransform = _slide };
        root.Children.Add(shadow);
        root.Children.Add(face);
        Content = root;
    }

    private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    /// <summary>Shows the bar centred over the free area's top edge (pixels).</summary>
    internal void Reveal(System.Drawing.Rectangle area)
    {
        bool wasVisible = IsVisible;
        if (!wasVisible)
        {
            Show();
            UpdateLayout();
        }
        var size = PixelSize();
        int x = area.Left + (area.Width - size.Width) / 2, y = area.Top;
        if (!Native.GetWindowRect(Handle, out var r) || r.Left != x || r.Top != y) PlacePixels(x, y, 0, 0, false);
        if (!wasVisible && SystemParameters.ClientAreaAnimation)
            _slide.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(-24, 0, TimeSpan.FromMilliseconds(160)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    internal System.Drawing.Size PixelSize()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        return new System.Drawing.Size((int)Math.Ceiling(ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY));
    }

    /// <summary>The bar's bottom edge in screen pixels (for deciding when the pointer has left it).</summary>
    internal int BottomPixels => Native.GetWindowRect(Handle, out var r) ? r.Bottom : int.MinValue;

    /// <summary>Which zone (if any) is under the pointer, given in screen pixels. Lights that zone.</summary>
    internal (int layout, int zone) HitTest(System.Drawing.Point screen)
    {
        var hot = (-1, -1);
        if (IsVisible)
        {
            var p = PointFromScreen(new Point(screen.X, screen.Y));
            foreach (var (zone, layout, index) in _zones)
            {
                var topLeft = zone.TranslatePoint(new Point(0, 0), this);
                // A little extra reach around each zone, so the gaps between zones don't flicker.
                if (new Rect(topLeft.X - ZoneGap, topLeft.Y - ZoneGap, zone.ActualWidth + ZoneGap * 2, zone.ActualHeight + ZoneGap * 2).Contains(p))
                { hot = (layout, index); break; }
            }
        }
        if (hot != _hot)
        {
            foreach (var (zone, layout, index) in _zones)
                zone.Background = (layout, index) == hot ? _zoneHot : _zoneFill;
            _hot = hot;
        }
        return hot;
    }

    internal void Conceal()
    {
        _hot = (-1, -1);
        foreach (var (zone, _, _) in _zones) zone.Background = _zoneFill;
        Hide();
    }
}

/// <summary>The see-through rectangle showing where the window will land.</summary>
internal sealed class SnapZonePreview : SnapOverlay
{
    private readonly Border _face;

    internal SnapZonePreview(Color accent, bool lightMode)
    {
        _face = new Border
        {
            CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(2), Margin = new Thickness(4),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0xD0, accent.R, accent.G, accent.B)),
            Background = new SolidColorBrush(Color.FromArgb(lightMode ? (byte)0x40 : (byte)0x33, accent.R, accent.G, accent.B))
        };
        Content = _face;
    }

    internal void ShowAt(System.Drawing.Rectangle zone)
    {
        if (!IsVisible) Show();
        PlacePixels(zone.X, zone.Y, zone.Width, zone.Height, true);
    }
}
