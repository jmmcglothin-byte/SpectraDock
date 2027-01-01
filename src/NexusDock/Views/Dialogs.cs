using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using NexusDock.Interop;

namespace NexusDock.Views
{
    internal static class Ui
    {
        // The colors of Settings and every dialog. ApplyTheme swaps them for the dock's surface: XAML styles pick up
        // the change through their resource keys, and code-built windows rebuild on ThemeChanged.
        public static SolidColorBrush Text => Get("UiText");
        public static SolidColorBrush Dim => Get("UiDim");
        public static SolidColorBrush Danger => Get("UiDanger");
        public static SolidColorBrush Panel => Get("UiPanel");
        public static SolidColorBrush Line => Get("UiLine");
        public static SolidColorBrush Window => Get("UiWindow");
        public static SolidColorBrush Sidebar => Get("UiSidebar");
        public static SolidColorBrush Control => Get("UiControl");
        public static SolidColorBrush ControlHover => Get("UiControlHover");
        public static SolidColorBrush ControlPress => Get("UiControlPress");
        public static SolidColorBrush Edge => Get("UiEdge");
        public static SolidColorBrush Field => Get("UiField");
        public static SolidColorBrush Track => Get("UiTrack");
        public static SolidColorBrush TrackEdge => Get("UiTrackEdge");
        public static SolidColorBrush Accent => Get("UiAccent");
        public static SolidColorBrush AccentSoft => Get("UiAccentSoft");
        public static SolidColorBrush AccentEdge => Get("UiAccentEdge");
        public static SolidColorBrush AccentText => Get("UiAccentText");
        public static SolidColorBrush OnAccent => Get("UiOnAccent");
        public static SolidColorBrush Knob => Get("UiKnob");
        public static SolidColorBrush Coffee => Get("UiCoffee");
        /// <summary>True while a light surface is chosen (title bars follow it).</summary>
        public static bool LightTheme { get; private set; }
        public static event Action ThemeChanged;
        private static bool _changed, _lightBefore;

        private static readonly System.Collections.Generic.Dictionary<string, SolidColorBrush> _brushes = new();
        private static readonly System.Collections.Generic.Dictionary<string, Color> _defaults = new()
        {
            ["UiText"] = Color.FromRgb(234, 255, 251),
            ["UiDim"] = Color.FromRgb(150, 180, 178),
            ["UiDanger"] = Color.FromRgb(255, 138, 128),
            ["UiPanel"] = Color.FromArgb(250, 14, 30, 34),
            ["UiLine"] = Color.FromArgb(60, 255, 255, 255),
            ["UiWindow"] = Color.FromArgb(226, 12, 21, 30),
            ["UiSidebar"] = Color.FromArgb(40, 0, 0, 0),
            ["UiControl"] = Color.FromArgb(0x14, 255, 255, 255),
            ["UiControlHover"] = Color.FromArgb(0x26, 255, 255, 255),
            ["UiControlPress"] = Color.FromArgb(0x36, 255, 255, 255),
            ["UiEdge"] = Color.FromArgb(0x3C, 255, 255, 255),
            ["UiField"] = Color.FromArgb(40, 255, 255, 255),
            ["UiTrack"] = Color.FromArgb(0x40, 255, 255, 255),
            ["UiTrackEdge"] = Color.FromArgb(0x60, 255, 255, 255),
            ["UiAccent"] = Color.FromRgb(46, 230, 201),
            ["UiAccentSoft"] = Color.FromArgb(25, 46, 230, 201),
            ["UiAccentEdge"] = Color.FromArgb(110, 46, 230, 201),
            ["UiAccentText"] = Color.FromRgb(124, 250, 226),
            ["UiOnAccent"] = Color.FromRgb(10, 26, 31),
            ["UiKnob"] = Color.FromRgb(242, 255, 253),
            ["UiCoffee"] = Color.FromRgb(255, 214, 10),
        };
        private static SolidColorBrush Get(string key)
        {
            if (_brushes.TryGetValue(key, out var b)) return b;
            Set(key, _defaults[key]);
            return _brushes[key];
        }
        private static void Set(string key, Color c)
        {
            if (_brushes.TryGetValue(key, out var old) && old.Color == c) return;
            _changed |= old != null;
            var b = new SolidColorBrush(c);
            b.Freeze();
            _brushes[key] = b;
            try { if (Application.Current != null) Application.Current.Resources[key] = b; } catch { }
        }
        /// <summary>Puts the default brushes into the app resources (before any window uses the styles).</summary>
        public static void InitTheme()
        {
            foreach (var k in _defaults.Keys)
            {
                var b = Get(k);
                try { if (Application.Current != null && !ReferenceEquals(Application.Current.Resources[k], b)) Application.Current.Resources[k] = b; } catch { }
            }
        }

        /// <summary>Recolors Settings and the dialogs to match the dock's surface (or the classic dark look).</summary>
        public static void ApplyTheme(NexusDock.Models.SurfacePalette p, bool modern, Color accent)
        {
            static Color A(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);
            InitTheme();
            _changed = false;
            _lightBefore = LightTheme;
            if (!modern)
            {
                LightTheme = false;
                Set("UiText", Color.FromRgb(234, 255, 251)); Set("UiDim", Color.FromRgb(150, 180, 178));
                Set("UiDanger", Color.FromRgb(255, 138, 128)); Set("UiPanel", Color.FromArgb(250, 14, 30, 34));
                Set("UiLine", Color.FromArgb(60, 255, 255, 255)); Set("UiWindow", Color.FromArgb(226, 12, 21, 30));
                Set("UiSidebar", Color.FromArgb(40, 0, 0, 0)); Set("UiControl", Color.FromArgb(0x14, 255, 255, 255));
                Set("UiControlHover", Color.FromArgb(0x26, 255, 255, 255)); Set("UiControlPress", Color.FromArgb(0x36, 255, 255, 255));
                Set("UiEdge", Color.FromArgb(0x3C, 255, 255, 255)); Set("UiField", Color.FromArgb(40, 255, 255, 255));
                Set("UiTrack", Color.FromArgb(0x40, 255, 255, 255)); Set("UiTrackEdge", Color.FromArgb(0x60, 255, 255, 255));
                accent = Color.FromRgb(46, 230, 201);
                Set("UiAccent", accent); Set("UiAccentSoft", A(accent, 25)); Set("UiAccentEdge", A(accent, 110));
                Set("UiAccentText", Color.FromRgb(124, 250, 226)); Set("UiOnAccent", Color.FromRgb(10, 26, 31));
                Set("UiKnob", Color.FromRgb(242, 255, 253)); Set("UiCoffee", Color.FromRgb(255, 214, 10));
            }
            else
            {
                bool light = LightTheme = p.LightMode;
                Set("UiText", p.Text); Set("UiDim", p.Mute);
                Set("UiDanger", light ? Color.FromRgb(168, 26, 60) : Color.FromRgb(255, 154, 170));
                Set("UiPanel", p.PopupTop);
                Set("UiLine", p.Line);
                Set("UiWindow", A(p.PopupTop, 0xF6));
                Set("UiSidebar", p.Soft ? A(p.PopupBottom, 0xFF) : light ? Color.FromArgb(0x10, 0x1B, 0x24, 0x36) : Color.FromArgb(0x30, 0, 0, 0));
                Set("UiControl", p.Soft ? p.CardTop : light ? Color.FromArgb(0xC8, 255, 255, 255) : Color.FromArgb(0x1F, 255, 255, 255));
                Set("UiControlHover", p.Hover);
                Set("UiControlPress", p.Selected);
                Set("UiEdge", light ? Color.FromArgb(0x47, 0x1B, 0x24, 0x36) : Color.FromArgb(0x40, 255, 255, 255));
                // Text boxes: a pressed-in tone a step darker than the sidebar on soft surfaces, near-white on light glass,
                // a dark well on dark glass. All get a visible edge (UiEdge) so they never melt into the sidebar.
                static Color Shade(Color c, double f) => Color.FromRgb((byte)(c.R * f), (byte)(c.G * f), (byte)(c.B * f));
                Set("UiField", p.Soft ? Shade(p.PopupBottom, light ? .92 : .78)
                    : light ? Color.FromArgb(0xF2, 255, 255, 255) : Color.FromArgb(0x80, 0x08, 0x0B, 0x12));
                Set("UiTrack", p.GaugeTrack);
                Set("UiTrackEdge", light ? Color.FromArgb(0x40, 0x1B, 0x24, 0x36) : Color.FromArgb(0x50, 255, 255, 255));
                Set("UiAccent", accent); Set("UiAccentSoft", A(accent, light ? (byte)0x26 : (byte)0x22)); Set("UiAccentEdge", A(accent, 0x90));
                Set("UiAccentText", accent);
                // Text and knobs on an accent fill: dark on bright colors, white on dark ones.
                double lum = (.2126 * accent.R + .7152 * accent.G + .0722 * accent.B) / 255;
                Set("UiOnAccent", lum > .55 ? Color.FromRgb(10, 22, 30) : Colors.White);
                Set("UiKnob", light ? Colors.White : Color.FromRgb(242, 255, 253));
                Set("UiCoffee", light ? Color.FromRgb(140, 96, 0) : Color.FromRgb(255, 214, 10));
            }
            if (!_changed && _lightBefore == LightTheme) return;
            // Title bars of the open dialogs follow light or dark.
            foreach (System.Windows.Window w in Application.Current.Windows)
            {
                var h = new WindowInteropHelper(w).Handle;
                if (h == IntPtr.Zero || w is DockWindow || w is FloatingPanel) continue;
                int dark = LightTheme ? 0 : 1;
                Native.DwmSetWindowAttribute(h, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
            }
            try { ThemeChanged?.Invoke(); } catch (Exception ex) { NexusDock.Services.Log.Error("Theme refresh failed", ex); }
        }
        public static readonly FontFamily Glyphs = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        public static readonly FontFamily Font = new FontFamily("Segoe UI Variable Text, Segoe UI");

        private static Brush Make(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }

        public static Button Button(string text, Brush border = null, Brush fg = null)
        {
            var b = new Button
            {
                Content = text,
                Padding = new Thickness(14, 6, 14, 6),
                Margin = new Thickness(4),
                Foreground = fg ?? Text,
                BorderBrush = border ?? Line,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            var style = Application.Current.TryFindResource("DialogButton") as Style;
            if (style != null) b.Style = style;
            return b;
        }

        /// <summary>An on/off switch in the dock's style.</summary>
        public static System.Windows.Controls.Primitives.ToggleButton Switch(bool value, Action<bool> onChange, string label = null)
        {
            var toggle = new System.Windows.Controls.Primitives.ToggleButton
            {
                IsChecked = value,
                Style = (Style)Application.Current.FindResource("CompactSwitch"),
                Content = label,
                Padding = label == null ? new Thickness(0) : new Thickness(9, 0, 0, 0)
            };
            toggle.Click += (_, _) => onChange(toggle.IsChecked == true);
            return toggle;
        }

        /// <summary>Dark title bar + acrylic for any window (Windows 11 22H2+, harmless elsewhere).</summary>
        public static void Glass(Window w, bool acrylic = true)
        {
            var hwnd = new WindowInteropHelper(w).Handle;
            int dark = LightTheme ? 0 : 1, backdrop = 3, corner = Native.DWMWCP_ROUND;
            Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
            Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
            if (acrylic) Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
        }
    }

    /// <summary>"Uninstall X?" confirmation.</summary>
    public class ConfirmDialog : Window
    {
        public ConfirmDialog(string name, string publisher, string size, string note)
        {
            Title = "Uninstall " + name;
            Width = 380;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Ui.Panel;
            Foreground = Ui.Text;
            FontFamily = Ui.Font;
            ShowInTaskbar = false;
            Topmost = true;
            SourceInitialized += (s, e) => Ui.Glass(this, false);

            var root = new StackPanel { Margin = new Thickness(20) };
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
            head.Children.Add(new TextBlock { Text = "", FontFamily = Ui.Glyphs, FontSize = 22, Foreground = new SolidColorBrush(Color.FromRgb(255, 214, 10)), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
            head.Children.Add(new TextBlock { Text = "Uninstall " + name + "?", FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MaxWidth = 290, VerticalAlignment = VerticalAlignment.Center });
            root.Children.Add(head);
            root.Children.Add(Row("Publisher", publisher));
            root.Children.Add(Row("Size on disk", size));
            root.Children.Add(new TextBlock { Text = note, Foreground = Ui.Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 16), FontSize = 12 });

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = Ui.Button("Cancel");
            cancel.IsCancel = true;
            cancel.Click += (s, e) => { DialogResult = false; };
            var ok = Ui.Button("Uninstall", Ui.Danger, Ui.Danger);
            ok.Click += (s, e) => { DialogResult = true; };
            buttons.Children.Add(cancel);
            buttons.Children.Add(ok);
            root.Children.Add(buttons);
            Content = root;
        }

        private static Grid Row(string k, string v)
        {
            var g = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var a = new TextBlock { Text = k, Foreground = Ui.Dim };
            var b = new TextBlock { Text = v ?? "Unknown" };
            Grid.SetColumn(b, 1);
            g.Children.Add(a);
            g.Children.Add(b);
            return g;
        }
    }

    /// <summary>Small click-through temperature readout shown while a full-screen game is running.</summary>
    /// <summary>
    /// The in-game hardware overlay: three small ring gauges (CPU, GPU, RAM) on a pill in the dock's surface style.
    /// It never takes focus or clicks, and its values are bound to the dock's own gauges, so they update with them.
    /// </summary>
    public class MiniOverlay : Window
    {
        public IntPtr Handle { get; private set; }

        internal MiniOverlay(NexusDock.Models.SurfacePalette p, bool modern, object gauges, Action notGame = null)
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            SizeToContent = SizeToContent.WidthAndHeight;
            ResizeMode = ResizeMode.NoResize;
            DataContext = gauges;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");

            // Games are busy and bright, so the pill keeps a solid body (no blur is possible over a game).
            var top = modern ? p.PopupTop : Color.FromRgb(14, 30, 36);
            var bottom = modern ? p.PopupBottom : Color.FromRgb(8, 22, 26);
            byte alpha = modern && p.Soft ? (byte)0xFF : (byte)0xE6;
            var mute = new SolidColorBrush(modern ? p.Mute : Color.FromArgb(0xB0, 234, 255, 251));
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var (label, path) in new[] { ("CPU", "Cpu"), ("GPU", "Gpu"), ("RAM", "Ram") })
            {
                var dial = new NexusDock.Controls.RingGauge { Width = 34, Height = 34 };
                dial.SetBinding(NexusDock.Controls.RingGauge.ValueProperty, path + ".Value");
                dial.SetBinding(NexusDock.Controls.RingGauge.TextProperty, path + ".Text");
                dial.SetBinding(NexusDock.Controls.RingGauge.RingBrushProperty, path + ".Brush");
                dial.SetBinding(NexusDock.Controls.RingGauge.IsAlertProperty, path + ".IsAlert");
                if (modern)
                {
                    dial.CoreBrush = new SolidColorBrush(p.GaugeCore);
                    dial.TrackBrush = new SolidColorBrush(p.GaugeTrack);
                    dial.TextBrush = new SolidColorBrush(p.GaugeText);
                }
                var cell = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(row.Children.Count == 0 ? 0 : 14, 0, 0, 0) };
                cell.Children.Add(dial);
                cell.Children.Add(new TextBlock
                {
                    Text = label, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = mute,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7, 0, 0, 0)
                });
                row.Children.Add(cell);
            }
            var face = new Border
            {
                CornerRadius = new CornerRadius(22), Padding = new Thickness(8, 6, 14, 6), Child = row,
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(modern ? p.Rim : Color.FromArgb(90, 46, 230, 201)),
                Background = new LinearGradientBrush(Color.FromArgb(alpha, top.R, top.G, top.B), Color.FromArgb(alpha, bottom.R, bottom.G, bottom.B), 90)
            };
            // A soft shadow lifts it off the game (on its own layer, so the gauges never redraw it).
            var shadow = new Border
            {
                CornerRadius = new CornerRadius(22), Background = new SolidColorBrush(bottom), IsHitTestVisible = false,
                CacheMode = new BitmapCache(),
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                { Color = modern && p.Soft ? p.ShadowDark : Colors.Black, Direction = 270, ShadowDepth = 3, BlurRadius = 14, Opacity = .55 }
            };
            var root = new Grid { Margin = new Thickness(12) };
            root.Children.Add(shadow);
            root.Children.Add(face);
            // Move mode: a dashed outline in the accent color and a hint under the pill.
            _moveFrame = new System.Windows.Shapes.Rectangle
            {
                RadiusX = 22, RadiusY = 22, StrokeThickness = 2, StrokeDashArray = new DoubleCollection { 3, 2 },
                Stroke = new SolidColorBrush(modern ? p.Rim : Color.FromRgb(46, 230, 201)), Margin = new Thickness(-4),
                IsHitTestVisible = false, Visibility = Visibility.Collapsed
            };
            root.Children.Add(_moveFrame);
            _moveHint = new TextBlock
            {
                Text = "Drag to move  ·  Ctrl+Alt+O when done", FontSize = 11, Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { ShadowDepth = 0, BlurRadius = 4, Opacity = 1 }
            };
            var stack = new StackPanel();
            stack.Children.Add(root);
            stack.Children.Add(_moveHint);
            // In move mode during a full-screen app: one click says it isn't a game, and the overlay goes away for it.
            if (notGame != null)
            {
                _notGame = Ui.Button("Not a game · hide overlay for this app");
                _notGame.HorizontalAlignment = HorizontalAlignment.Center;
                _notGame.Margin = new Thickness(0, 6, 0, 0);
                _notGame.Padding = new Thickness(10, 4, 10, 4);
                _notGame.FontSize = 11.5;
                _notGame.Background = new SolidColorBrush(Color.FromArgb(0xE6, bottom.R, bottom.G, bottom.B));
                _notGame.Foreground = new SolidColorBrush(modern ? p.Text : Color.FromRgb(234, 255, 251));
                _notGame.Visibility = Visibility.Collapsed;
                _notGame.Click += (_, _) => notGame();
                stack.Children.Add(_notGame);
            }
            Content = stack;
            MouseLeftButtonDown += (_, e) =>
            {
                if (!MoveMode) return;
                try { DragMove(); } catch { }
                if (Handle != IntPtr.Zero && Native.GetWindowRect(Handle, out var r)) Moved?.Invoke(r.Left, r.Top);
                e.Handled = true;
            };
            SourceInitialized += (s, e) =>
            {
                Handle = new WindowInteropHelper(this).Handle;
                int ex = Native.GetWindowLong(Handle, Native.GWL_EXSTYLE);
                Native.SetWindowLong(Handle, Native.GWL_EXSTYLE,
                    ex | Native.WS_EX_TRANSPARENT | Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
            };
        }


        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

        /// <summary>Some games push their own window to the very top; put the overlay back above it (without focus).</summary>
        public void KeepOnTop()
        {
            if (Handle != IntPtr.Zero && IsVisible)
                SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 /*NOSIZE|NOMOVE|NOACTIVATE*/);
        }

        private readonly System.Windows.Shapes.Rectangle _moveFrame;
        private readonly TextBlock _moveHint;
        private readonly Button _notGame;
        /// <summary>True while a full-screen app is in front (the "Not a game" button only makes sense then).</summary>
        public bool InApp { get; set; }
        /// <summary>Raised after a drag with the overlay's new top-left corner in screen pixels.</summary>
        public event Action<int, int> Moved;
        public bool MoveMode { get; private set; }

        /// <summary>Move mode: the overlay takes the mouse (normally clicks go straight through to the game).</summary>
        public void SetMoveMode(bool on)
        {
            MoveMode = on;
            _moveFrame.Visibility = _moveHint.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (_notGame != null) _notGame.Visibility = on && InApp ? Visibility.Visible : Visibility.Collapsed;
            Cursor = on ? System.Windows.Input.Cursors.SizeAll : null;
            if (Handle == IntPtr.Zero) return;
            int ex = Native.GetWindowLong(Handle, Native.GWL_EXSTYLE);
            ex = on ? ex & ~Native.WS_EX_TRANSPARENT : ex | Native.WS_EX_TRANSPARENT;
            Native.SetWindowLong(Handle, Native.GWL_EXSTYLE, ex);
        }

        /// <summary>Shows it at a saved spot (screen pixels, kept on whichever monitor holds that point).</summary>
        public void ShowAtPixels(int x, int y)
        {
            Show();
            UpdateLayout();
            var mon = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(x, y)).Bounds;
            Native.GetWindowRect(Handle, out var r);
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            x = Math.Clamp(x, mon.Left, Math.Max(mon.Left, mon.Right - w));
            y = Math.Clamp(y, mon.Top, Math.Max(mon.Top, mon.Bottom - h));
            SetWindowPos(Handle, new IntPtr(-1), x, y, 0, 0, 0x0001 | 0x0010 /*NOSIZE|NOACTIVATE*/);
        }

        public void ShowAt(string corner)
        {
            Show();
            UpdateLayout();
            double w = SystemParameters.PrimaryScreenWidth, h = SystemParameters.PrimaryScreenHeight, m = 4; // + the 12px shadow room
            Left = corner.EndsWith("Left") ? m : w - ActualWidth - m;
            Top = corner.StartsWith("Bottom") ? h - ActualHeight - m : m;
        }
    }

    /// <summary>Pick one or more installed apps (desktop and Microsoft Store), with search.</summary>
    public class AppPickerWindow : Window
    {
        public System.Collections.Generic.List<NexusDock.Services.InstalledApp> Picked { get; } = new System.Collections.Generic.List<NexusDock.Services.InstalledApp>();

        public AppPickerWindow(string listName)
        {
            Title = "Add apps to " + listName;
            Width = 420; Height = 560;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Ui.Panel; Foreground = Ui.Text; FontFamily = Ui.Font;
            ShowInTaskbar = false; Topmost = true;
            SourceInitialized += (s, e) => Ui.Glass(this, false);

            var root = new DockPanel { Margin = new Thickness(16) };
            var search = new TextBox { Margin = new Thickness(0, 0, 0, 10), Padding = new Thickness(8, 5, 8, 5), Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), Foreground = Ui.Text, BorderBrush = Ui.Line, CaretBrush = Ui.Text };
            var hint = new TextBlock { Text = "Loading your apps…", Foreground = Ui.Dim, Margin = new Thickness(2, 0, 0, 8) };
            var list = new ListBox { SelectionMode = SelectionMode.Multiple, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Ui.Text };
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            var cancel = Ui.Button("Cancel"); cancel.IsCancel = true;
            var add = Ui.Button("Add"); add.IsDefault = true; add.IsEnabled = false;
            buttons.Children.Add(cancel); buttons.Children.Add(add);

            DockPanel.SetDock(search, Dock.Top); DockPanel.SetDock(hint, Dock.Top); DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(search); root.Children.Add(hint); root.Children.Add(buttons); root.Children.Add(list);
            Content = root;

            System.Collections.Generic.List<NexusDock.Services.InstalledApp> all = new System.Collections.Generic.List<NexusDock.Services.InstalledApp>();
            void RefreshCount()
            {
                add.IsEnabled = Picked.Count > 0;
                add.Content = Picked.Count == 0 ? "Add" : $"Add ({Picked.Count})";
            }

            bool updating = false;
            void Fill()
            {
                updating = true;
                string q = search.Text.Trim();
                list.Items.Clear();
                foreach (var a in all)
                {
                    if (q.Length > 0 && a.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 3, 2, 3) };
                    row.Children.Add(new Image { Source = a.Icon, Width = 24, Height = 24, Margin = new Thickness(0, 0, 10, 0) });
                    row.Children.Add(new TextBlock { Text = a.Name + (a.IsStoreApp ? "   (Store app)" : ""), VerticalAlignment = VerticalAlignment.Center });
                    var item = new ListBoxItem { Content = row, Tag = a, Foreground = Ui.Text };
                    list.Items.Add(item);
                    item.IsSelected = Picked.Contains(a);
                }
                updating = false;
            }
            search.TextChanged += (s, e) => Fill();
            list.SelectionChanged += (_, e) =>
            {
                if (updating) return;
                foreach (ListBoxItem item in e.RemovedItems)
                    Picked.Remove((NexusDock.Services.InstalledApp)item.Tag);
                foreach (ListBoxItem item in e.AddedItems)
                {
                    var app = (NexusDock.Services.InstalledApp)item.Tag;
                    if (!Picked.Contains(app)) Picked.Add(app);
                }
                RefreshCount();
            };
            void Done()
            {
                if (Picked.Count > 0) DialogResult = true;
            }
            add.Click += (s, e) => Done();
            list.PreviewMouseDoubleClick += (s, e) =>
            {
                if (ItemsControl.ContainerFromElement(list, e.OriginalSource as DependencyObject) is ListBoxItem item)
                {
                    e.Handled = true;
                    item.IsSelected = true;
                    Done();
                }
            };
            cancel.Click += (s, e) => DialogResult = false;

            Loaded += async (s, e) =>
            {
                search.Focus();
                try { all = await System.Threading.Tasks.Task.Run(() => NexusDock.Services.AllAppsService.LoadAsync()); }
                catch (Exception ex) { NexusDock.Services.Log.Error("App picker", ex); }
                hint.Text = all.Count + " apps · Click to select · search keeps your picks";
                Fill();
            };
        }
    }

    /// <summary>Asks for a website address (and an optional name) to pin.</summary>
    public class WebsiteDialog : Window
    {
        public string Url { get; private set; }
        public string SiteName { get; private set; }

        public WebsiteDialog()
        {
            Title = "Add a website";
            Width = 380; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Ui.Panel; Foreground = Ui.Text; FontFamily = Ui.Font;
            ShowInTaskbar = false; Topmost = true;
            SourceInitialized += (s, e) => Ui.Glass(this, false);

            TextBox Box() => new TextBox { Margin = new Thickness(0, 4, 0, 12), Padding = new Thickness(8, 5, 8, 5), Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), Foreground = Ui.Text, BorderBrush = Ui.Line, CaretBrush = Ui.Text };
            var root = new StackPanel { Margin = new Thickness(20) };
            root.Children.Add(new TextBlock { Text = "Address", Foreground = Ui.Dim });
            var url = Box(); root.Children.Add(url);
            root.Children.Add(new TextBlock { Text = "Name (optional)", Foreground = Ui.Dim });
            var name = Box(); root.Children.Add(name);
            var error = new TextBlock { Foreground = Ui.Danger, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 8) };
            root.Children.Add(error);
            root.Children.Add(new TextBlock { Text = "Choose how to open this bookmark on the next screen. You can also drag a bookmark directly onto a LiveDock icon.", Foreground = Ui.Dim, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = Ui.Button("Cancel"); cancel.IsCancel = true; cancel.Click += (s, e) => DialogResult = false;
            var ok = Ui.Button("Add"); ok.IsDefault = true;
            ok.Click += (s, e) =>
            {
                Url = NexusDock.Services.Targets.NormalizeUrl(url.Text);
                if (Url == null) { error.Text = "That doesn't look like a web address. Try something like claude.ai"; error.Visibility = Visibility.Visible; return; }
                SiteName = string.IsNullOrWhiteSpace(name.Text) ? NexusDock.Services.Targets.WebName(Url) : name.Text.Trim();
                DialogResult = true;
            };
            buttons.Children.Add(cancel); buttons.Children.Add(ok);
            root.Children.Add(buttons);
            Content = root;
            Loaded += (s, e) => url.Focus();
        }
    }

    /// <summary>"A new build is ready" with what's new, then a progress bar while it downloads.</summary>
    public class UpdateWindow : Window
    {
        public event Action Skipped;
        public event Action<string> Downloaded;
        private readonly System.Threading.CancellationTokenSource _cancel = new System.Threading.CancellationTokenSource();

        public UpdateWindow(NexusDock.Services.UpdateInfo info, int current)
        {
            Title = "SpectraDock update";
            Width = 440; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Ui.Panel; Foreground = Ui.Text; FontFamily = Ui.Font;
            ShowInTaskbar = true; Topmost = false;   // opened by you, so it doesn't need to sit over everything
            SourceInitialized += (s, e) => Ui.Glass(this, false);
            Closing += (s, e) => _cancel.Cancel();

            var root = new StackPanel { Margin = new Thickness(20) };
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            head.Children.Add(new TextBlock { Text = "\uE895", FontFamily = Ui.Glyphs, FontSize = 22, Foreground = new SolidColorBrush(Color.FromRgb(46, 230, 201)), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
            head.Children.Add(new TextBlock { Text = (char.IsDigit((info.Version ?? "x")[0]) ? "Version " : "") + info.Version + " is ready", FontSize = 16, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            root.Children.Add(head);
            root.Children.Add(new TextBlock { Text = $"You have {NexusDock.Services.Log.BuildLabel.ToLowerInvariant()}. It downloads about {info.ExeSize / 1048576.0:0} MB, swaps itself in and restarts the dock. Your settings stay as they are.", Foreground = Ui.Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });

            string notes = System.Text.RegularExpressions.Regex.Replace(info.Notes ?? "", "<!--.*?-->", "").Split(new[] { "\n\nDownload" }, StringSplitOptions.None)[0]
                .Replace("## What's new", "").Replace("\r", "").Trim();
            if (notes.Length > 0)
            {
                root.Children.Add(new TextBlock { Text = "What's new", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
                var notesBox = new TextBlock { Text = notes.Replace("- ", "• "), TextWrapping = TextWrapping.Wrap, FontSize = 12.5 };
                root.Children.Add(new ScrollViewer { Content = notesBox, MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 0, 12) });
            }

            var bar = new ProgressBar { Height = 6, Minimum = 0, Maximum = 1, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 6),
                Foreground = new SolidColorBrush(Color.FromRgb(255, 214, 10)), Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), BorderThickness = new Thickness(0) };
            var status = new TextBlock { Foreground = Ui.Dim, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 10), TextWrapping = TextWrapping.Wrap };
            root.Children.Add(bar); root.Children.Add(status);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var skip = Ui.Button("Skip this build");
            var later = Ui.Button("Later"); later.IsCancel = true;
            var go = Ui.Button("Update and restart", new SolidColorBrush(Color.FromRgb(46, 230, 201))); go.IsDefault = true;
            skip.Click += (s, e) => { Skipped?.Invoke(); Close(); };
            later.Click += (s, e) => Close();
            go.Click += async (s, e) =>
            {
                go.IsEnabled = skip.IsEnabled = false;
                later.Content = "Cancel";
                bar.Visibility = status.Visibility = Visibility.Visible;
                status.Text = "Downloading…";
                var progress = new Progress<double>(p => { bar.Value = p; status.Text = $"Downloading… {p:P0}"; });
                try
                {
                    string exe = await NexusDock.Services.UpdateService.DownloadAsync(info, progress, _cancel.Token);
                    status.Text = "Installing and restarting…";
                    later.IsEnabled = false;
                    await System.Threading.Tasks.Task.Delay(400);
                    Downloaded?.Invoke(exe);
                    Close();
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    NexusDock.Services.Log.Error("Update download", ex);
                    status.Text = "The download failed: " + ex.Message;
                    status.Foreground = Ui.Danger;
                    go.IsEnabled = skip.IsEnabled = true;
                    go.Content = "Try again";
                    later.Content = "Later";
                }
            };
            buttons.Children.Add(skip); buttons.Children.Add(later); buttons.Children.Add(go);
            root.Children.Add(buttons);
            Content = root;
        }
    }
}
