using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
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
        // Move only when it is clearly somewhere else (DPI rounding can differ by a pixel and caused jitter).
        if (!Native.GetWindowRect(Handle, out var r) || Math.Abs(r.Left - x) > 2 || Math.Abs(r.Top - y) > 2) PlacePixels(x, y, 0, 0, false);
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

    /// <summary>Lights one zone directly (for the preview in Settings).</summary>
    internal void Highlight(int layout, int zone)
    {
        foreach (var (z, l, i) in _zones) z.Background = (l, i) == (layout, zone) ? _zoneHot : _zoneFill;
        _hot = (layout, zone);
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

/// <summary>
/// SpectraFill: after a window is snapped into a layout, this picker sits in the next empty zone and shows live
/// previews of your other windows. Pick one and it fills that zone; the picker moves on to the next empty zone.
/// Esc, or clicking anywhere else, ends it.
/// </summary>
internal sealed class SpectraFillPicker : Window
{
    [StructLayout(LayoutKind.Sequential)] private struct TRECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct THUMBPROPS
    {
        public uint dwFlags; public TRECT rcDestination; public TRECT rcSource; public byte opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool fVisible;
        [MarshalAs(UnmanagedType.Bool)] public bool fSourceClientAreaOnly;
    }
    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(IntPtr thumb);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref THUMBPROPS props);
    [DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out System.Drawing.Size size);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr h, int attribute, ref int value, int size);
    [DllImport("user32.dll", EntryPoint = "SetWindowPos")] private static extern bool SetPos(IntPtr h, IntPtr after, int x, int y, int w, int height, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int max);

    private readonly SurfacePalette _p;
    private readonly Color _accent;
    private readonly Brush _cardFill, _cardEdge, _hover;
    private readonly WrapPanel _cards = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _title;
    private readonly List<(IntPtr thumb, Border slot, IntPtr source)> _thumbs = new();
    private bool _closing;

    /// <summary>Raised when a window is picked for the current zone.</summary>
    internal event Action<IntPtr> Picked;

    internal SpectraFillPicker(SurfacePalette p, Color accent, Brush cardFill, Brush cardEdge, Brush hover)
    {
        _p = p; _accent = accent; _cardFill = cardFill; _cardEdge = cardEdge; _hover = hover;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Title = "SpectraFill";
        // Live previews need a normal (not layered) window, so the face is solid.
        Background = new SolidColorBrush(Color.FromRgb(p.PopupTop.R, p.PopupTop.G, p.PopupTop.B));
        BorderBrush = new SolidColorBrush(p.Rim.A > 0 ? p.Rim : accent);
        BorderThickness = new Thickness(1);
        Left = -32000; Top = -32000; Width = 400; Height = 300;

        _title = new TextBlock
        {
            Text = "Fill this zone", FontSize = 17, FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(p.Head), Margin = new Thickness(0, 0, 0, 2), HorizontalAlignment = HorizontalAlignment.Center
        };
        var hint = new TextBlock
        {
            Text = "Pick a window, or press Esc to leave the rest empty", FontSize = 12,
            Foreground = new SolidColorBrush(p.Mute), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 14)
        };
        var stack = new StackPanel { Margin = new Thickness(18), VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(_title);
        stack.Children.Add(hint);
        stack.Children.Add(new ScrollViewer { Content = _cards, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        Content = stack;
        System.Windows.Documents.TextElement.SetFontFamily(this, new FontFamily("Segoe UI Variable Text, Segoe UI"));

        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            int round = 2, dark = p.LightMode ? 0 : 1;
            DwmSetWindowAttribute(h, 33, ref round, sizeof(int)); // rounded corners
            DwmSetWindowAttribute(h, 20, ref dark, sizeof(int));
            int ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE);
            Native.SetWindowLong(h, Native.GWL_EXSTYLE, ex | Native.WS_EX_TOOLWINDOW);
        };
        KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) End(); };
        Deactivated += (_, _) => End();   // clicking anywhere else ends SpectraFill
        LayoutUpdated += (_, _) => UpdateThumbs();
        Closed += (_, _) => ClearThumbs();
    }

    internal void End()
    {
        if (_closing) return;
        _closing = true;
        Dispatcher.BeginInvoke(new Action(Close));
    }

    private IntPtr Handle => new WindowInteropHelper(this).EnsureHandle();

    /// <summary>Moves the picker over a zone (pixels, slightly inset) and lists the windows that can fill it.</summary>
    internal void ShowFor(System.Drawing.Rectangle zone, int zoneNumber, int zoneCount, IReadOnlyList<IntPtr> windows)
    {
        ClearThumbs();
        _cards.Children.Clear();
        _title.Text = zoneCount > 1 ? $"Fill zone {zoneNumber} of {zoneCount}" : "Fill this zone";
        foreach (var h in windows) _cards.Children.Add(Card(h));
        if (!IsVisible) Show();
        int inset = 6;
        SetPos(Handle, (IntPtr)(-1), zone.X + inset, zone.Y + inset, zone.Width - inset * 2, zone.Height - inset * 2, 0x0040);
        Activate();
        Focus();
        UpdateLayout();
        foreach (Border card in _cards.Children)
        {
            var (slot, source) = ((Border, IntPtr))card.Tag;
            if (DwmRegisterThumbnail(Handle, source, out var thumb) == 0) _thumbs.Add((thumb, slot, source));
        }
        UpdateThumbs();
    }

    private Border Card(IntPtr h)
    {
        var text = new System.Text.StringBuilder(256);
        GetWindowText(h, text, text.Capacity);
        var slot = new Border { Width = 220, Height = 132, CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)) };
        var name = new TextBlock
        {
            Text = text.Length > 0 ? text.ToString() : "Window", FontSize = 12.5, FontWeight = FontWeights.Medium, Width = 220,
            TextTrimming = TextTrimming.CharacterEllipsis, Foreground = new SolidColorBrush(_p.Text), Margin = new Thickness(0, 8, 0, 0)
        };
        var body = new StackPanel();
        body.Children.Add(slot);
        body.Children.Add(name);
        var card = new Border
        {
            Child = body, Padding = new Thickness(10), Margin = new Thickness(6), CornerRadius = new CornerRadius(14),
            Background = _cardFill, BorderBrush = _cardEdge, BorderThickness = new Thickness(1), Cursor = System.Windows.Input.Cursors.Hand,
            Tag = (slot, h)
        };
        card.MouseEnter += (_, _) => { card.Background = _hover; card.BorderBrush = new SolidColorBrush(_accent); };
        card.MouseLeave += (_, _) => { card.Background = _cardFill; card.BorderBrush = _cardEdge; };
        card.MouseLeftButtonUp += (_, _) => Picked?.Invoke(h);
        return card;
    }

    private void UpdateThumbs()
    {
        if (_thumbs.Count == 0 || !IsVisible) return;
        double k = VisualTreeHelper.GetDpi(this).DpiScaleX;
        foreach (var (thumb, slot, _) in _thumbs)
        {
            if (!slot.IsVisible || slot.ActualWidth <= 0) continue;
            var at = slot.TransformToAncestor(this).Transform(new Point(0, 0));
            // Keep the window's shape: fit the source inside the slot, centred.
            double w = slot.ActualWidth, h = slot.ActualHeight;
            if (DwmQueryThumbnailSourceSize(thumb, out var src) == 0 && src.Width > 0 && src.Height > 0)
            {
                double f = Math.Min(w / src.Width, h / src.Height);
                double dw = src.Width * f, dh = src.Height * f;
                at = new Point(at.X + (w - dw) / 2, at.Y + (h - dh) / 2);
                w = dw; h = dh;
            }
            // Hide previews scrolled out of view (they'd be drawn over the header).
            var view = _cards.Parent as ScrollViewer;
            var top = view?.TransformToAncestor(this).Transform(new Point(0, 0)).Y ?? 0;
            bool inView = view == null || (at.Y >= top - 1 && at.Y + h <= top + view.ActualHeight + 1);
            var props = new THUMBPROPS
            {
                dwFlags = 0x1 | 0x4 | 0x8 | 0x10, opacity = 255, fVisible = inView, fSourceClientAreaOnly = false,
                rcDestination = new TRECT { Left = (int)Math.Round(at.X * k), Top = (int)Math.Round(at.Y * k), Right = (int)Math.Round((at.X + w) * k), Bottom = (int)Math.Round((at.Y + h) * k) }
            };
            DwmUpdateThumbnailProperties(thumb, ref props);
        }
    }

    private void ClearThumbs()
    {
        foreach (var t in _thumbs) DwmUnregisterThumbnail(t.thumb);
        _thumbs.Clear();
    }
}
