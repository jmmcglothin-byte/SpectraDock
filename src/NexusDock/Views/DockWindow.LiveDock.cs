using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using NexusDock.Models;
using NexusDock.Services;

namespace NexusDock.Views
{
    public partial class DockWindow
    {
        private Popup _livePopup;
        private LaunchButton _liveAction;

        private Color LaunchColor(Color[] frame)
        {
            if (!_liveAction.Sync || frame == null) return _primary;
            // Sample the center of the glass, or an edge LED with the older add-on.
            int rows = _srgb.GlassRows, cols = _srgb.GlassCols;
            int index = rows > 0 && cols > 0
                ? _srgb.GlassStart + cols / 2 * rows + rows / 2
                : _srgb.EdgeLeds / 2;
            return (uint)index < frame.Length && frame[index].A != 0 ? frame[index] : _primary;
        }

        private sealed class LaunchButton : Button
        {
            public bool Sync { get; init; }
            private readonly SolidColorBrush _fill = new();
            private Color _base;

            public LaunchButton() => Background = _fill;

            public void SetColor(Color value)
            {
                if (_base == value && _fill.Color.A == 255) return;
                _base = value;
                Paint();
            }

            protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
            {
                base.OnPropertyChanged(e);
                if (e.Property == IsPressedProperty || e.Property == IsMouseOverProperty)
                    Paint();
            }

            private void Paint()
            {
                byte Shade(byte c) => IsPressed ? (byte)(c * .82) :
                    IsMouseOver ? (byte)Math.Round(c + (255 - c) * .16) : c;
                var color = Color.FromRgb(Shade(_base.R), Shade(_base.G), Shade(_base.B));
                _fill.Color = color;
                // WPF ScRGB channels are linear. Choose the higher-contrast foreground.
                double luminance = .2126 * color.ScR + .7152 * color.ScG + .0722 * color.ScB;
                var ink = luminance > .17913 ? Brushes.Black : Brushes.White;
                if (Foreground != ink) Foreground = ink;
            }
        }

        private bool _launchingGroup;
        private readonly Dictionary<(string Path, string Args), long> _recentStarts = new();

        private void CloseLiveDock()
        {
            if (_livePopup != null) _livePopup.IsOpen = false;
        }

        private static TextBlock LiveText(string value, double size, Brush color = null) => new()
        {
            Text = value, FontSize = size, Foreground = color ?? Ui.Text,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
        };

        private static void AnimatePanel(FrameworkElement panel, PlacementMode side)
        {
            if (!SystemParameters.ClientAreaAnimation) return;
            panel.RenderTransformOrigin = side switch
            {
                PlacementMode.Right => new Point(0, .5),
                PlacementMode.Left => new Point(1, .5),
                PlacementMode.Bottom => new Point(.5, 0),
                _ => new Point(.5, 1)
            };
            var scale = new ScaleTransform();
            panel.RenderTransform = scale;
            var grow = new DoubleAnimation(.86, 1, TimeSpan.FromMilliseconds(175))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        }

        private Popup OpenDockPopup(FrameworkElement anchor, out PlacementMode side)
        {
            CloseLiveDock();
            CloseRecentPopup();
            var popup = NewPopup(anchor);
            _livePopup = popup;
            if (!SystemParameters.ClientAreaAnimation) popup.PopupAnimation = PopupAnimation.None;
            popup.Closed += (_, _) => { if (_livePopup == popup) { _livePopup = null; _liveAction = null; } };
            side = popup.Placement;
            var edge = side;
            bool lateral = side == PlacementMode.Right || side == PlacementMode.Left;
            // Center on the clicked tab along the dock, but clear the entire host across it.
            // The host root includes dock padding and the widest module (or detached panel).
            var host = Window.GetWindow(anchor)?.Content as FrameworkElement ?? anchor;
            var center = anchor.TranslatePoint(new Point(anchor.ActualWidth / 2, anchor.ActualHeight / 2), host);
            popup.PlacementTarget = host;
            popup.HorizontalOffset = popup.VerticalOffset = 0;
            popup.Placement = PlacementMode.Custom;
            popup.CustomPopupPlacementCallback = (size, target, offset) =>
            {
                const double gap = 12;
                double sx = target.Width / Math.Max(1, host.ActualWidth);
                double sy = target.Height / Math.Max(1, host.ActualHeight);
                double x = center.X * sx - size.Width / 2, y = center.Y * sy - size.Height / 2;
                double left = -size.Width - gap * sx, right = target.Width + gap * sx;
                double top = -size.Height - gap * sy, bottom = target.Height + gap * sy;
                if (lateral)
                {
                    bool toRight = edge == PlacementMode.Right;
                    return new[] {
                        new CustomPopupPlacement(new Point(toRight ? right : left, y), PopupPrimaryAxis.Vertical),
                        new CustomPopupPlacement(new Point(toRight ? left : right, y), PopupPrimaryAxis.Vertical)
                    };
                }
                bool above = edge == PlacementMode.Top;
                return new[] {
                    new CustomPopupPlacement(new Point(x, above ? top : bottom), PopupPrimaryAxis.Horizontal),
                    new CustomPopupPlacement(new Point(x, above ? bottom : top), PopupPrimaryAxis.Horizontal)
                };
            };

            return popup;
        }

        private Border DockPopupShell(Popup popup, UIElement panel, bool mini = false)
        {
            var glass = new Border
            {
                Padding = new Thickness(1.5), CornerRadius = new CornerRadius(13),
                Child = new Border { Background = mini && Modern ? SurfaceFinish :
                    Frozen(Color.FromArgb(Pale ? (byte)203 : (byte)85, 3, 10, 25)), CornerRadius = new CornerRadius(12), Child = panel }
            };
            // Share the dock's live glass bitmap, including the SignalRGB glass zone.
            if (IsFrosted || IsFlat)
                glass.SetBinding(Border.BackgroundProperty, new Binding("TintBrush") { Source = VM });
            else
                glass.Background = new LinearGradientBrush(_primary, _accent, 32) { Opacity = .34 };
            var layers = new Grid();
            layers.Children.Add(glass);
            layers.Children.Add(NeonGlow.Mirror(13));
            layers.Children.Add(NeonCore.Mirror(13));
            var shell = new Border { UseLayoutRounding = true, SnapsToDevicePixels = true, Background = Frozen(Color.FromRgb(9, 19, 35)), CornerRadius = new CornerRadius(13), Child = layers };
            shell.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) popup.IsOpen = false; };
            System.Windows.Documents.TextElement.SetFontFamily(shell, Ui.Font);
            System.Windows.Documents.TextElement.SetFontSize(shell, 13);
            return shell;
        }

        private void OpenLiveDock(FrameworkElement anchor, AppList group)
        {
            var popup = OpenDockPopup(anchor, out var side);
            int count = group.Apps.Count;
            var layout = new PopoutLayout(group, S);
            var screenPoint = anchor.PointToScreen(new Point(0, 0));
            var work = System.Windows.Forms.Screen.FromPoint(
                new System.Drawing.Point((int)screenPoint.X, (int)screenPoint.Y)).WorkingArea;
            var dpi = VisualTreeHelper.GetDpi(anchor);
            double cellWidth = layout.Size + (group.ShowTileNames ? 48 : 34);
            double width = Math.Max(296, layout.Columns * cellWidth);
            if (layout.Rows > 2) width += SystemParameters.VerticalScrollBarWidth;
            width = Math.Min(width, Math.Max(240, work.Width / dpi.DpiScaleX - 64));
            var panel = new StackPanel { Width = width, Margin = new Thickness(18, 12, 18, 18) };

            void Edit()
            {
                popup.IsOpen = false;
                OpenMiniSettings(group);
            }

            var header = new DockPanel();
            var gear = Ui.Button("\uE713");
            gear.FontFamily = Ui.Glyphs;
            gear.FontSize = 18;
            gear.Margin = new Thickness(0);
            gear.Padding = new Thickness(7);
            gear.Foreground = Foreground;
            gear.Background = VM.ToolFill;
            gear.BorderBrush = Brushes.Transparent;
            gear.ToolTip = "Edit " + group.Name;
            System.Windows.Automation.AutomationProperties.SetName(gear, "Edit " + group.Name);
            gear.Click += (_, _) => Edit();
            DockPanel.SetDock(gear, Dock.Right);
            header.Children.Add(gear);
            var title = LiveText(group.Name, 21, Foreground);
            title.FontWeight = FontWeights.SemiBold;
            title.ToolTip = group.Name;
            title.Margin = new Thickness(0, 0, 10, 0);
            header.Children.Add(title);
            panel.Children.Add(header);
            panel.Children.Add(new Border { Height = 1, Background = Ui.Line, Margin = new Thickness(0, 9, 0, 10) });

            var primary = group.Primary();
            int rowHeight = layout.Size + (group.ShowTileNames ? 52 : 30);
            double viewportHeight = Math.Min(2 * rowHeight, Math.Max(100, work.Height / dpi.DpiScaleY - 220));
            double bar = layout.Rows * rowHeight > viewportHeight ? SystemParameters.VerticalScrollBarWidth : 0;
            var tiles = new Grid { Width = Math.Max(layout.Columns * (layout.Size + 30), width + 12 - bar) };
            for (int col = 0; col < layout.Columns; col++) tiles.ColumnDefinitions.Add(new ColumnDefinition());
            for (int row = 0; row < layout.Rows; row++)
                tiles.RowDefinitions.Add(new RowDefinition { Height = new GridLength(rowHeight) });
            int index = 0;
            foreach (var app in layout.DisplayOrder(group))
            {
                var cell = layout.Cell(index++);
                var logo = new Controls.MiniDockImage { Width = cell.Pixels, Height = cell.Pixels };
                RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
                var tile = new StackPanel();
                tile.Children.Add(logo);
                string name = EntryName(app);
                if (group.ShowTileNames)
                {
                    var caption = LiveText(name, 13, Foreground);
                    caption.Margin = new Thickness(0, 9, 0, 0);
                    caption.TextAlignment = TextAlignment.Center;
                    caption.FontWeight = FontWeights.SemiBold;
                    tile.Children.Add(caption);
                }
                var button = Ui.Button("");
                button.Content = tile;
                Grid.SetColumn(button, cell.Column);
                Grid.SetRow(button, cell.Row);
                Grid.SetColumnSpan(button, cell.ColumnSpan);
                Grid.SetRowSpan(button, cell.RowSpan);
                button.Height = cell.RowSpan * rowHeight - 12;
                button.Margin = new Thickness(6);
                button.Padding = new Thickness(7, 4, 7, 4);
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.Background = Modern ? VM.TileFill : Frozen(Color.FromArgb(35, 185, 220, 250));
                if (Modern) button.BorderBrush = VM.TileEdge;
                bool launchGroup = app == primary && group.LaunchAll && count > 1;
                button.ToolTip = name + (launchGroup ? " · Launch all" : app == primary ? " · Primary" : "");
                System.Windows.Automation.AutomationProperties.SetName(button, (string)button.ToolTip);
                if (Targets.IsWeb(app.Path))
                {
                    button.ToolTip += " · Right-click for browser options";
                    button.PreviewMouseRightButtonUp += (_, e) =>
                    {
                        e.Handled = true;
                        popup.IsOpen = false;
                        ShowBookmarkMenu(anchor, app);
                    };
                }
                else
                {
                    button.ToolTip += " · Right-click to change icon";
                    button.PreviewMouseRightButtonUp += (_, e) =>
                    {
                        e.Handled = true;
                        popup.IsOpen = false;
                        ShowTileMenu(anchor, app);
                    };
                }
                button.Click += async (_, _) =>
                {
                    popup.IsOpen = false;
                    await LaunchGroupAsync(group, launchGroup ? group.Apps : new[] { app });
                };
                if (S.AnimateIcons && SystemParameters.ClientAreaAnimation)
                {
                    var lift = new TranslateTransform();
                    logo.RenderTransform = lift;
                    void Hover(double y) => lift.BeginAnimation(TranslateTransform.YProperty,
                        new DoubleAnimation(y, TimeSpan.FromMilliseconds(100)));
                    button.MouseEnter += (_, _) => Hover(-3);
                    button.MouseLeave += (_, _) => Hover(0);
                }
                button.Loaded += async (_, _) =>
                {
                    try
                    {
                        logo.Fallback = await Task.Run(() => AppCatalog.EntryIcon(app));
                        await AnimateArtwork(logo, app.Path, app);
                    }
                    catch (Exception ex) { Log.Error("LiveDock icon", ex); }
                    if (logo.Source == null)
                    {
                        var initial = LiveText(string.IsNullOrWhiteSpace(name) ? "?" :
                            System.Globalization.StringInfo.GetNextTextElement(name), cell.Pixels * .58, Foreground);
                        initial.TextAlignment = TextAlignment.Center;
                        initial.Height = cell.Pixels;
                        tile.Children.Remove(logo);
                        tile.Children.Insert(0, initial);
                    }
                };
                if (Raised)
                {
                    // Offset highlights and shadows avoid a live blur effect on animated icons.
                    var depth = new Grid { IsHitTestVisible = false };
                    Grid.SetColumn(depth, cell.Column);
                    Grid.SetRow(depth, cell.Row);
                    Grid.SetColumnSpan(depth, cell.ColumnSpan);
                    Grid.SetRowSpan(depth, cell.RowSpan);
                    depth.Children.Add(new Border { Margin = new Thickness(4,4,8,8), CornerRadius = new CornerRadius(9),
                        BorderThickness = new Thickness(2), BorderBrush = Frozen(Color.FromArgb(86,255,255,255)) });
                    depth.Children.Add(new Border { Margin = new Thickness(8,8,4,4), CornerRadius = new CornerRadius(9),
                        BorderThickness = new Thickness(2), BorderBrush = Frozen(Color.FromArgb(74,4,15,37)) });
                    tiles.Children.Add(depth);
                    button.PreviewMouseLeftButtonDown += (_, _) => depth.Opacity = .15;
                    button.LostMouseCapture += (_, _) => depth.Opacity = 1;
                }
                tiles.Children.Add(button);
            }
            if (count > 0)
            {
                panel.Children.Add(new ScrollViewer
                {
                    Content = tiles, MaxHeight = viewportHeight,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(-6, 0, -6, 10)
                });
            }
            if (group.ShowLiveGauges)
            {
                var gauges = new UniformGrid { Rows = 1, Margin = new Thickness(0, 2, 0, 15) };
                foreach (var gauge in new[] { VM.Cpu, VM.Gpu, VM.Ram })
                {
                    if (Modern)
                    {
                        var pair = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
                        var dial = new Controls.RingGauge { Width = 38, Height = 38, ToolTip = gauge.Label };
                        dial.SetBinding(Controls.RingGauge.ValueProperty, new Binding("Value") { Source = gauge });
                        dial.SetBinding(Controls.RingGauge.TextProperty, new Binding("Text") { Source = gauge });
                        dial.SetBinding(Controls.RingGauge.RingBrushProperty, new Binding("Brush") { Source = gauge });
                        dial.SetBinding(Controls.RingGauge.IsAlertProperty, new Binding("IsAlert") { Source = gauge });
                        pair.SetBinding(ToolTipProperty, new Binding("Detail") { Source = gauge });
                        pair.Children.Add(dial);
                        pair.Children.Add(LiveText("  " + gauge.Label, 12, Foreground));
                        gauges.Children.Add(pair);
                        continue;
                    }
                    var value = LiveText("", 13);
                    value.TextAlignment = TextAlignment.Center;
                    value.SetBinding(TextBlock.TextProperty, new Binding("Text") { Source = gauge, StringFormat = gauge.Label + "  {0}" });
                    value.SetBinding(ToolTipProperty, new Binding("Detail") { Source = gauge });
                    gauges.Children.Add(value);
                }
                panel.Children.Add(gauges);
            }

            var launch = new LaunchButton
            {
                Content = count switch { 0 => "+  Add apps", 1 => "▶  Launch", _ => "▶  Launch all" },
                Sync = group.SyncLaunchColor
            };
            _liveAction = launch;
            launch.SetColor(LaunchColor(S.SignalRgbEnabled && _srgb.IsStreaming ? _rgbFrame : null));
            launch.Style = (Style)FindResource("LiveDockAction");
            launch.FontWeight = FontWeights.SemiBold;
            launch.Margin = new Thickness(0);
            launch.Padding = new Thickness(12, 10, 12, 10);
            launch.Click += async (_, _) =>
            {
                if (primary == null) { Edit(); return; }
                popup.IsOpen = false;
                await LaunchGroupAsync(group, group.Apps);
            };
            panel.Children.Add(launch);

            var shell = DockPopupShell(popup, panel, true);
            shell.AllowDrop = true;
            shell.PreviewDragOver += BookmarkDragOver;
            shell.PreviewDrop += (_, e) =>
            {
                if (DropBookmarks(e, group)) popup.IsOpen = false;
            };
            popup.Child = shell;
            popup.IsOpen = true;
            AnimatePanel(shell, side);
        }

        private static string EntryName(AppEntry app) =>
            string.IsNullOrWhiteSpace(app.Name) ? System.IO.Path.GetFileNameWithoutExtension(app.Path) : app.Name;

        private async Task LaunchGroupAsync(AppList group, IEnumerable<AppEntry> requested)
        {
            if (_launchingGroup) return;
            _launchingGroup = true;
            try
            {
                var primary = group?.Primary();
                var entries = requested.OrderBy(a => a == primary).ToList();
                foreach (var key in _recentStarts.Where(p => p.Value < Environment.TickCount64).Select(p => p.Key).ToArray())
                    _recentStarts.Remove(key);

                // Release popup capture before restoring windows. Let Explorer dispatch
                // each activation before sending it another Store app request.
                await Task.Yield();
                foreach (var app in entries)
                {
                    if (_quitting) return;
                    if (string.IsNullOrWhiteSpace(app.Path)) continue;
                    var key = (app.Path, app.Args ?? "");
                    if (!AppCatalog.FocusPlainApp(app.Path, app.Args))
                    {
                        if (_recentStarts.ContainsKey(key)) continue;
                        if (!LaunchEntry(app)) continue;
                        _recentStarts[key] = Environment.TickCount64 + 1500;
                        CountLaunch(app.Path);
                        if (app != entries[^1]) await Task.Delay(160);
                    }
                    if (app == primary) StartGroupScene(group);
                }
            }
            finally { _launchingGroup = false; }
        }
    }
}
