using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NexusDock.Interop;
using NexusDock.Models;
using NexusDock.Services;

namespace NexusDock.Views
{
    /// <summary>
    /// Dock styles:
    ///  * Glass   — frosted acrylic with the neon border (the original look).
    ///  * Frosted — "frosted neon": the whole glass is lit, by SignalRGB's glass zone when it's streaming,
    ///              otherwise by the dock's own colors. A small color grid is blended into a smooth field.
    ///  * Flat    — no blur, border or neon; a flat panel tinted from the wallpaper behind the dock, so it
    ///              looks built into the desktop. Underglow and gauge rings still follow SignalRGB.
    /// </summary>
    public partial class DockWindow
    {
        private const int BackdropNone = 1;
        private static readonly Brush EdgeLine = MakeFrozen(Color.FromArgb(0x30, 255, 255, 255));

        private WriteableBitmap _frostBmp;
        private byte[] _frostPixels;
        private double[] _frostSmooth;
        private long _frostLastMs, _frostSmoothMs;

        private string EffectiveStyle => DockSurfaces.Effective(S.DockStyle, S.SignalRgbEnabled && S.ZoneGlass);
        private bool Modern => DockSurfaces.ModernStyle(S.DockStyle);
        private bool Pale => DockSurfaces.Light(S.DockStyle);
        private bool Raised => DockSurfaces.Raised(S.DockStyle);

        internal Brush SurfaceFinish { get; private set; } = FinishBrush;
        /// <summary>The design values of the current modern surface (Spatial Dark when a classic style is chosen).</summary>
        internal SurfacePalette Palette { get; private set; } = SurfacePalette.For("Spatial Dark");
        internal Brush SurfaceRim => Modern ? MakeFrozen(Palette.Rim) : EdgeLine;

        private static Brush Vertical(Color top, Color bottom)
        {
            var b = new LinearGradientBrush(top, bottom, new Point(0, 0), new Point(0, 1));
            b.Freeze();
            return b;
        }
        private static Brush Diagonal(Color from, Color to)
        {
            var b = new LinearGradientBrush(from, to, new Point(0, 0), new Point(1, 1));
            b.Freeze();
            return b;
        }
        internal static System.Windows.Media.Effects.DropShadowEffect SoftShadow(Color color, bool dark, double depth = 4, double blur = 10)
        {
            var e = new System.Windows.Media.Effects.DropShadowEffect
            {
                Color = color, Direction = dark ? 315 : 135, ShadowDepth = depth, BlurRadius = blur,
                Opacity = 1, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance
            };
            e.Freeze();
            return e;
        }

        /// <summary>
        /// On the light surfaces, bright palette colors (cyan, yellow, mint) are too faint for icons, borders and
        /// state marks, so they're darkened just enough to reach 3:1 contrast with the surface. Dark surfaces and
        /// the classic styles keep the colors exactly as chosen.
        /// </summary>
        internal Color Readable(Color c)
        {
            if (!Modern || !Palette.LightMode) return c;
            var bg = Palette.Base;
            for (int i = 0; i < 14 && Contrast(c, bg) < 3.0; i++)
                c = Color.FromRgb((byte)(c.R * .88), (byte)(c.G * .88), (byte)(c.B * .88));
            return c;
        }
        private static double Luminance(Color c)
        {
            static double L(byte v) { double s = v / 255d; return s <= .03928 ? s / 12.92 : Math.Pow((s + .055) / 1.055, 2.4); }
            return .2126 * L(c.R) + .7152 * L(c.G) + .0722 * L(c.B);
        }
        private static double Contrast(Color a, Color b)
        {
            double la = Luminance(a), lb = Luminance(b);
            return (Math.Max(la, lb) + .05) / (Math.Min(la, lb) + .05);
        }

        private void SetSurface()
        {
            Color Shine(byte a) => Color.FromArgb(a, 255, 255, 255);
            if (!Modern)
            {
                // Classic Glass / Frosted / Flat keep their original look.
                Palette = SurfacePalette.For("Spatial Dark");
                Foreground = MakeFrozen(Color.FromRgb(234, 255, 251));
                SurfaceFinish = FinishBrush;
                VM.TileFill = MakeFrozen(Shine(20));
                VM.TileEdge = MakeFrozen(Shine(38));
                VM.ToolFill = Brushes.Transparent;
                VM.HoverFill = MakeFrozen(Shine(0x22));
                VM.SelectedFill = MakeFrozen(Color.FromArgb(0x1A, 0xFF, 0xD6, 0x0A));
                VM.GaugeCore = null; VM.GaugeTrack = null; VM.GaugeText = null;
                VM.MuteText = MakeFrozen(Color.FromArgb(0xA6, 234, 255, 251));
                VM.TileShadowDark = VM.TileShadowLight = null;
                VM.BadgeFill = MakeFrozen(Color.FromArgb(0xEE, 0x10, 0x23, 0x2A));
                VM.BadgeEdge = Brushes.Transparent;
                RefreshPaletteBrushes();
                return;
            }
            var p = Palette = SurfacePalette.For(S.DockStyle);
            Foreground = MakeFrozen(p.Text);
            // Spatial: a soft sheen across the top of the glass. Neumorphic: a faint light from the top left.
            SurfaceFinish = p.Soft
                ? Diagonal(Shine(p.LightMode ? (byte)0x40 : (byte)0x0C), Shine(0))
                : Vertical(Shine(p.LightMode ? (byte)0x55 : (byte)0x1E), Shine(0));
            VM.TileFill = Diagonal(p.CardTop, p.CardBottom);
            VM.TileEdge = MakeFrozen(p.CardEdge);
            VM.ToolFill = Brushes.Transparent; // tools and tabs stay flat until hovered or selected
            VM.HoverFill = MakeFrozen(p.Hover);
            VM.SelectedFill = MakeFrozen(p.Selected);
            VM.GaugeCore = MakeFrozen(p.GaugeCore);
            VM.GaugeTrack = MakeFrozen(p.GaugeTrack);
            VM.GaugeText = MakeFrozen(p.GaugeText);
            VM.MuteText = MakeFrozen(p.Mute);
            VM.TileShadowDark = p.Soft ? SoftShadow(p.ShadowDark, true) : null;
            VM.TileShadowLight = p.Soft ? SoftShadow(p.ShadowLight, false) : null;
            VM.BadgeFill = MakeFrozen(Color.FromArgb(0xF2, p.PopupTop.R, p.PopupTop.G, p.PopupTop.B));
            VM.BadgeEdge = MakeFrozen(p.Soft ? p.Line : p.Rim);
            RefreshPaletteBrushes();
        }

        /// <summary>The palette brushes depend on the surface (light surfaces darken them), so refresh on a change.</summary>
        private void RefreshPaletteBrushes()
        {
            // Hover and press fills as app-wide resources: menus and pop-ups have no window ancestor to bind to.
            Application.Current.Resources["DockHover"] = VM.HoverFill;
            Application.Current.Resources["DockPressed"] = VM.SelectedFill;
            // Settings and the dialogs follow the dock's surface and accent.
            Ui.ApplyTheme(Palette, Modern, Readable(_primary));
            var primary = Frozen(Readable(_primary));
            var accent = Frozen(Readable(_accent));
            bool changed = (VM.PrimaryBrush as SolidColorBrush)?.Color != ((SolidColorBrush)primary).Color ||
                           (VM.AccentBrush as SolidColorBrush)?.Color != ((SolidColorBrush)accent).Color;
            VM.PrimaryBrush = primary;
            VM.AccentBrush = accent;
            if (changed) RebuildTabs();
        }
        private bool IsFlat => EffectiveStyle == "Flat";
        private bool IsFrosted => Modern || EffectiveStyle == "Frosted";

        private static Brush MakeFrozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

        /// <summary>Applies the chosen style to the dock and every floating panel.</summary>
        internal static readonly Brush FinishBrush = CreateFinish();
        private static Brush CreateFinish()
        {
            var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(46, 255, 255, 255), 0));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(9, 255, 255, 255), 0.12));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(26, 0, 6, 16), 0.82));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(6, 0, 6, 16), 1));
            brush.Freeze();
            return brush;
        }

        private double[] _targetBuffer, _fieldBuffer;

        private void ApplyStyle()
        {
            int backdrop = IsFlat ? BackdropNone : Native.DWMSBT_TRANSIENTWINDOW;
            if (_hwnd != IntPtr.Zero && !_noBackdrop) Native.DwmSetWindowAttribute(_hwnd, Native.DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
            SetSurface();
            GlassFinish.Background = IsFlat ? null : SurfaceFinish;
            TintLayer.BorderBrush = IsFlat ? Brushes.Transparent : SurfaceRim;
            ApplyWindowTheme(_hwnd);
            foreach (var f in FloatingPanels) f.ApplyStyle(IsFlat, _noBackdrop);

            _frostBmp = null; // rebuilt on the next frame if Frosted
            if (IsFlat)
            {
                // The wallpaper strip behind the dock, darkened a little so white icons stay readable.
                string edge = S.Vertical ? S.VerticalEdge : S.HorizontalEdge;
                var c = WallpaperColors.Band(edge) ?? Color.FromRgb(8, 22, 26);
                c = Color.FromRgb((byte)(c.R * 0.7), (byte)(c.G * 0.7), (byte)(c.B * 0.7));
                double a = _noBackdrop ? 1 : Math.Clamp(S.FlatOpacity, 0.1, 0.9);
                VM.TintBrush = Frozen(Color.FromArgb((byte)(a * 255), c.R, c.G, c.B));
            }
            else if (Modern) PaintModernBase(); // the surface's own color until SignalRGB lights the body
            else ApplyTint(); // Frosted starts from the plain tint and is painted over on the next frame
        }

        // The four modern surfaces keep their own fixed look. The Frosted sliders (color strength, softness) only
        // apply to classic Frosted, so they can no longer wash a modern surface in color.
        private const int ModernSoftness = 2;
        // Neumorphic is one soft material: SignalRGB tints it lightly instead of repainting it, so tiles keep their
        // depth. Spatial glass can carry much stronger color.
        private double ModernStrength => Raised ? (Pale ? .30 : .36) : Pale ? .62 : .74;
        private Color ModernBase => Palette.Base;
        private byte ModernAlpha => _noBackdrop ? (byte)255 : Palette.DockAlpha;
        private bool _modernBasePainted;

        /// <summary>Light surfaces need Windows' light acrylic behind them; dark ones the dark acrylic.
        /// (Dark acrylic under a light surface is what made Spatial Light look grey.)</summary>
        internal void ApplyWindowTheme(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            int dark = Modern && Pale ? 0 : 1;
            Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        }

        /// <summary>A modern surface with no SignalRGB body lighting: one plain, frozen brush (no per-frame work).</summary>
        private void PaintModernBase()
        {
            var b = ModernBase;
            VM.TintBrush = Frozen(Color.FromArgb(ModernAlpha, b.R, b.G, b.B));
            _frostBmp = null;            // rebuilt and put back as soon as SignalRGB starts lighting the body
            _modernBasePainted = true;
        }

        /// <summary>For each glass column, the edge LED above it and the one below it, using the same layout rule
        /// as the add-on (LEDs evenly spaced clockwise around a 48x8 strip, 8x48 when vertical).</summary>
        private void EdgeColumns(int cols, out int[] top, out int[] bottom)
        {
            int n = _srgb.EdgeLeds;
            bool vertical = S.Vertical;
            double w = vertical ? 8 : 48, h = vertical ? 48 : 8, iw = w - 1, ih = h - 1, per = 2 * (iw + ih);
            var xs = new double[n]; var ys = new double[n];
            for (int i = 0; i < n; i++)
            {
                double d = (i + 0.5) / n * per;
                if (d < iw) { xs[i] = d; ys[i] = 0; }
                else if (d < iw + ih) { xs[i] = iw; ys[i] = d - iw; }
                else if (d < 2 * iw + ih) { xs[i] = iw - (d - iw - ih); ys[i] = ih; }
                else { xs[i] = 0; ys[i] = ih - (d - 2 * iw - ih); }
            }
            top = new int[cols]; bottom = new int[cols];
            for (int c = 0; c < cols; c++)
            {
                double along = (c + 0.5) / cols * (vertical ? ih : iw);
                double bestA = double.MaxValue, bestB = double.MaxValue;
                for (int i = 0; i < n; i++)
                {
                    // "Top" side is y=0 (x=0 when vertical); "bottom" the opposite long side.
                    double pos = vertical ? ys[i] : xs[i], cross = vertical ? xs[i] : ys[i], crossMax = vertical ? iw : ih;
                    double dA = Math.Abs(pos - along) + cross * 4, dB = Math.Abs(pos - along) + (crossMax - cross) * 4;
                    if (dA < bestA) { bestA = dA; top[c] = i; }
                    if (dB < bestB) { bestB = dB; bottom[c] = i; }
                }
            }
        }

        /// <summary>Once per dock version: if SignalRGB is running the older add-on (no Glass zone), offer the update.
        /// SignalRGB always asks you to approve add-on installs, so this opens its install prompt.</summary>
        private void CheckAddonVersion()
        {
            if (!S.SignalRgbEnabled || !_srgb.IsStreaming || _srgb.Protocol != 1) return;
            int build = UpdateService.CurrentBuild;
            if (S.AddonUpdateOffered == build && build != 0) return;
            S.AddonUpdateOffered = build;
            SaveSettings();
            // A notification, not a window in front of what you're doing.
            NotifyClick("A newer SpectraDock add-on for SignalRGB is available (it lets the whole Frosted neon glass follow SignalRGB). " +
                "Click here to update it; SignalRGB will ask you to approve.", () => SignalRgbService.OpenAddonInstall());
        }

        /// <summary>Frosted neon: paints the color field behind the icons (about 30 times a second).</summary>
        private void RenderFrost(bool streaming, Color[] frame)
        {
            if (!IsFrosted) return;
            long now = _neonClock.ElapsedMilliseconds;
            if (_frostBmp != null && now - _frostLastMs < 30) return;
            _frostLastMs = now;

            bool fromRgb = streaming && S.ZoneGlass && _srgb.GlassCols > 0 && _srgb.GlassRows > 0;
            // Older add-on (no Glass zone): light the glass from SignalRGB's edge LEDs instead, so it still follows SignalRGB.
            bool fromEdge = !fromRgb && streaming && S.ZoneGlass && _srgb.EdgeLeds > 4;
            int cols = fromRgb ? _srgb.GlassCols : 24, rows = fromRgb ? _srgb.GlassRows : 3;
            if (Modern && !fromRgb && !fromEdge)
            {
                // No body lighting: show the surface's designed color, not a primary/accent wave.
                if (!_modernBasePainted) PaintModernBase();
                return;
            }
            _modernBasePainted = false;
            int[] topLed = null, bottomLed = null;
            if (fromEdge) EdgeColumns(cols, out topLed, out bottomLed);
            int n = cols * rows;

            // Target colors, column by column.
            if (_targetBuffer == null || _targetBuffer.Length != n * 3)
            {
                _targetBuffer = new double[n * 3];
                _fieldBuffer = new double[n * 3];
            }
            var target = _targetBuffer;
            double t = _neonClock.Elapsed.TotalSeconds * 0.125 * Math.Clamp(S.NeonSpeed, 0.3, 3);
            for (int c = 0; c < cols; c++)
                for (int r = 0; r < rows; r++)
                {
                    Color col;
                    if (fromRgb) col = frame[_srgb.GlassStart + c * rows + r];
                    else if (fromEdge)
                    {
                        Color a = frame[topLed[c]], b = frame[bottomLed[c]];
                        double k = rows == 1 ? 0.5 : (double)r / (rows - 1);
                        col = Color.FromRgb((byte)(a.R + (b.R - a.R) * k), (byte)(a.G + (b.G - a.G) * k), (byte)(a.B + (b.B - a.B) * k));
                    }
                    else if (S.NeonMode == "Rainbow")
                    {
                        WallpaperColors.HsvToRgb(((double)c / cols + t + r * 0.03) % 1.0 * 360, 0.9, 1, out double rr, out double gg, out double bb);
                        col = Color.FromRgb((byte)(rr * 255), (byte)(gg * 255), (byte)(bb * 255));
                    }
                    else
                    {
                        // A slow wave between your two colors.
                        double k = (Math.Sin(2 * Math.PI * ((double)c / cols - t) + r * 0.6) + 1) / 2;
                        col = Color.FromRgb((byte)(_primary.R + (_accent.R - _primary.R) * k), (byte)(_primary.G + (_accent.G - _primary.G) * k), (byte)(_primary.B + (_accent.B - _primary.B) * k));
                    }
                    int i = (c * rows + r) * 3;
                    target[i] = col.R; target[i + 1] = col.G; target[i + 2] = col.B;
                }

            // Ease toward each new frame so motion glides.
            double dt = Math.Clamp((now - _frostSmoothMs) / 1000.0, 0, 0.2);
            _frostSmoothMs = now;
            double follow = 1 - Math.Exp(-dt / 0.06);
            if (_frostSmooth == null || _frostSmooth.Length != target.Length) { _frostSmooth = (double[])target.Clone(); follow = 1; }
            for (int i = 0; i < target.Length; i++) _frostSmooth[i] += (target[i] - _frostSmooth[i]) * follow;

            // Frost: melt neighbouring columns together, and pull the rows toward each other.
            int soft = Modern ? ModernSoftness : Math.Clamp(S.FrostSoftness, 0, 8);
            var field = _fieldBuffer;
            for (int c = 0; c < cols; c++)
                for (int r = 0; r < rows; r++)
                    for (int ch = 0; ch < 3; ch++)
                    {
                        double sum = 0; int cnt = 0;
                        for (int d = -soft; d <= soft; d++)
                        {
                            int cc = Math.Clamp(c + d, 0, cols - 1);
                            sum += _frostSmooth[(cc * rows + r) * 3 + ch]; cnt++;
                        }
                        field[(c * rows + r) * 3 + ch] = sum / cnt;
                    }
            double rowMix = soft / 10.0;
            for (int c = 0; c < cols; c++)
                for (int ch = 0; ch < 3; ch++)
                {
                    double mean = 0;
                    for (int r = 0; r < rows; r++) mean += field[(c * rows + r) * 3 + ch];
                    mean /= rows;
                    for (int r = 0; r < rows; r++) { int i = (c * rows + r) * 3 + ch; field[i] += (mean - field[i]) * rowMix; }
                }

            // Over a dark base so white icons stay readable; strength sets how much color comes through.
            double s = Math.Clamp(S.FrostStrength, 0.1, 0.9);
            byte alpha = (byte)((_noBackdrop ? 1.0 : 0.5 + 0.4 * s) * 255);
            bool modern = Modern;
            if (modern)
            {
                // Fixed per surface, strong enough that SignalRGB is clearly visible on every one of them.
                alpha = ModernAlpha;
                s = ModernStrength;
            }
            bool vertical = S.Vertical;
            int w = vertical ? rows : cols, h = vertical ? cols : rows;
            if (_frostBmp == null || _frostBmp.PixelWidth != w || _frostBmp.PixelHeight != h)
            {
                _frostBmp = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgra32, null);
                _frostPixels = new byte[w * h * 4];
                var brush = new ImageBrush(_frostBmp) { Stretch = Stretch.Fill };
                RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.Linear); // smooth blend between cells
                VM.TintBrush = brush;
            }
            for (int c = 0; c < cols; c++)
                for (int r = 0; r < rows; r++)
                {
                    int i = (c * rows + r) * 3;
                    int x = vertical ? r : c, y = vertical ? c : r;
                    int o = (y * w + x) * 4;
                    double R = 14 + (field[i] - 14) * s, G = 20 + (field[i + 1] - 20) * s, B = 24 + (field[i + 2] - 24) * s;
                    // A faint white haze makes it read as frosted rather than painted.
                    R = R * 0.92 + 255 * 0.08; G = G * 0.92 + 255 * 0.08; B = B * 0.92 + 255 * 0.08;
                    if (modern)
                    {
                        var mb = ModernBase;
                        R = mb.R * (1-s) + field[i] * s;
                        G = mb.G * (1-s) + field[i+1] * s;
                        B = mb.B * (1-s) + field[i+2] * s;
                    }
                    _frostPixels[o] = (byte)Math.Clamp(B, 0, 255);
                    _frostPixels[o + 1] = (byte)Math.Clamp(G, 0, 255);
                    _frostPixels[o + 2] = (byte)Math.Clamp(R, 0, 255);
                    _frostPixels[o + 3] = alpha;
                }
            _frostBmp.WritePixels(new Int32Rect(0, 0, w, h), _frostPixels, w * 4, 0);
        }
    }
}
