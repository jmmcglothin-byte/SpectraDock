using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using NexusDock.Interop;
using NexusDock.Models;
using NexusDock.Services;
using WinForms = System.Windows.Forms;

namespace NexusDock.Views
{
    /// <summary>Dock settings. Every change applies immediately and is saved.</summary>
    public partial class SettingsWindow : Window
    {
        private readonly DockWindow _dock;
        private Settings S => _dock.S;
        private readonly StackPanel _root = new StackPanel { Margin = new Thickness(22, 14, 22, 22) };
        private readonly DispatcherTimer _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private TextBlock _srgbStatus, _sensorStatus;

        private static readonly string[] GlyphChoices =
            { "", "", "", "", "", "", "", "", "", "" };

        private readonly ScrollViewer _navScroll;
        private readonly DockPanel _sidebar = new DockPanel();
        private readonly ColumnDefinition _navColumn;
        private AppList _localDock;
        internal bool IsMiniEditor => _localDock != null;

        public SettingsWindow(DockWindow dock, AppList mini = null)
        {
            _dock = dock;
            Title = "SpectraDock settings · " + Log.BuildLabel;
            Width = Math.Min(940, SystemParameters.WorkArea.Width);
            Height = Math.Min(820, SystemParameters.WorkArea.Height);
            MinWidth = Math.Min(740, SystemParameters.WorkArea.Width);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Foreground = Ui.Text;
            FontFamily = Ui.Font;
            FontSize = 13;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            Background = Ui.Window;
            Icon = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/NexusDock.ico"));
            // Sidebar of pages (one per module and topic) + the selected page.
            var grid = new Grid();
            _navColumn = new ColumnDefinition { Width = GridLength.Auto, MinWidth = 200, MaxWidth = 300 };
            grid.ColumnDefinitions.Add(_navColumn);
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _nav = new StackPanel { Margin = new Thickness(10, 14, 6, 14) };
            _navScroll = new ScrollViewer
            {
                Content = _nav,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = Ui.Sidebar
            };
            var search = new StackPanel { Margin = new Thickness(12, 12, 10, 0) };
            var findHint = new TextBlock { Text = "Find a setting   ·   Ctrl+F", FontSize = 12, Margin = new Thickness(2, 0, 0, 4) };
            findHint.SetResourceReference(TextBlock.ForegroundProperty, "UiDim");
            search.Children.Add(findHint);
            System.Windows.Automation.AutomationProperties.SetName(_search, "Find a setting");
            search.Children.Add(_search);
            _search.TextChanged += (_, _) => { BuildNav(); _navScroll.ScrollToTop(); };
            _search.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) { _search.Clear(); e.Handled = true; }
                if (e.Key == Key.Enter && _nav.Children.OfType<Button>().FirstOrDefault()?.Tag is string match)
                { ShowPage(match); e.Handled = true; }
            };
            PreviewKeyDown += (_, e) =>
            {
                if (!IsMiniEditor && e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
                { _search.Focus(); _search.SelectAll(); e.Handled = true; }
            };
            DockPanel.SetDock(search, Dock.Top);
            _sidebar.Children.Add(search);
            _sidebar.Children.Add(_navScroll);
            var pageScroll = new ScrollViewer { Content = _root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Grid.SetColumn(pageScroll, 1);
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition());
            Grid.SetRowSpan(_sidebar, 2);
            Grid.SetRow(pageScroll, 1);
            Grid.SetColumn(_preview, 1);
            grid.Children.Add(_preview);
            grid.Children.Add(_sidebar);
            grid.Children.Add(pageScroll);
            Content = grid;
            SourceInitialized += OnSourceInitialized;
            // Follow the dock's surface: recolor and rebuild (debounced) whenever its theme changes.
            var themeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            themeTimer.Tick += (s, e) => { themeTimer.Stop(); Retheme(); };
            Action onTheme = () => { themeTimer.Stop(); themeTimer.Start(); };
            Ui.ThemeChanged += onTheme;
            Closed += (s, e) => { Ui.ThemeChanged -= onTheme; themeTimer.Stop(); _statusTimer.Stop(); _preview.Child = null; };
            _statusTimer.Tick += (s, e) =>
            {
                if (_rules != RuleState() && !IsKeyboardFocusWithinEditor() && Mouse.LeftButton == MouseButtonState.Released) Rebuild();
                RefreshStatus();
            };
            if (mini != null) ShowMini(mini);
            else Build();
            _statusTimer.Start();
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (Environment.OSVersion.Version.Build >= 22621)
            {
                HwndSource.FromHwnd(hwnd).CompositionTarget.BackgroundColor = Colors.Transparent;
                var m = new Native.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
                Native.DwmExtendFrameIntoClientArea(hwnd, ref m);
                Ui.Glass(this, true);
            }
            else
            {
                Background = Ui.Panel;
                Ui.Glass(this, false);
            }
        }

        private void Changed(bool lists = false)
        {
            _dock.SaveSettings();
            _dock.ApplySettings();
            if (lists) { _dock.RebuildTabs(); _dock.RebuildApps(); }
        }

        private void Retheme()
        {
            try
            {
                Foreground = Ui.Text;
                if (Environment.OSVersion.Version.Build >= 22621) Background = Ui.Window; else Background = Ui.Panel;
                _navScroll.Background = Ui.Sidebar;
                _preview.Background = Ui.Sidebar; _preview.BorderBrush = Ui.Line;
                _search.Background = Ui.Field; _search.Foreground = Ui.Text; _search.CaretBrush = Ui.Text; _search.BorderBrush = Ui.Edge;
                BuildNav();
                Rebuild();
                if (IsLoaded) Ui.Glass(this, Environment.OSVersion.Version.Build >= 22621);
            }
            catch (Exception ex) { Log.Error("Settings theme refresh failed", ex); }
        }

        private void Rebuild()
        {
            var pageScroll = (Content as Grid)?.Children.OfType<ScrollViewer>().LastOrDefault();
            double offset = pageScroll?.VerticalOffset ?? 0;
            _root.Children.Clear();
            Build();
            Dispatcher.BeginInvoke(new Action(() => pageScroll?.ScrollToVerticalOffset(offset)), DispatcherPriority.Loaded);
        }

        // =====================================================================

        // Only the twelve main destinations appear here. Studio and PC care
        // remain addressable subpages for imports and existing dock shortcuts.
        private static readonly (string key, string title, string glyph, string terms)[] PageList =
        {
            ("#", "Dock", "", ""),
            ("Welcome", "Quick setup", "\uE768", "first run guided wizard"),
            ("Appearance", "Appearance", "\uE790", "themes presets import export wallpaper colors palette surface glass frosted opacity transparency border motion glow strength hover animate icons on animation speed tint softness primary accent secondary effect style flat"),
            ("Layout", "Layout", "\uF0E2", "position screen edge dock size scale main window behavior show during orientation vertical horizontal monitors windows taskbar always on top alt+tab alt tab"),
            ("Modules", "Modules", "\uECA5", "edit layout arrange hide show floating panels size reset media connections network downloads windows update center restart alerts reminders frequency spectradock releases winget drivers applications microsoft store"),
            ("#", "Launchers", "", ""),
            ("Apps", "Apps & lists", "\uE71D", "pinned icon size contextual switching scheduled tabs labels bookmarks primary browser running include background window previews on hover top used automatic switch on app focus names"),
            ("MiniDocks", "Mini docks", "\uE8FD", "minidock popout use global default icon size scale scaling launch all highlight primary app companions show names gauges"),
            ("Icons", "Icon studio", "\uE91B", "custom saved images folder crop gif png webp ico themes set as global app assignments animate animated animation launcher playback quality automatic enhancement strength adaptive vector tracing clear cache predecessor"),
            ("#", "Lighting & gaming", "", ""),
            ("SignalRGB", "SignalRGB", "\uE945", "signal rgb scenes effects lighting sync control zones outside border whole body gauge rings app underglow shared default while gaming during alerts add-on install"),
            ("Gauges", "Gauges", "\uE9D9", "main dock gauge sensors size temperature cpu gpu ram alerts limits authorize helper startup pawnio"),
            ("Game", "Gaming", "\uE7FC", "game mode fullscreen full-screen detection hardware overlay corner alt+tab"),
            ("#", "System", "", ""),
            ("Tools", "Power tools", "\uE90F", "administrator command prompt cmd powershell task manager shortcuts pc care cleanup repair startup apps audio"),
            ("General", "General", "\uE713", "startup start with windows updates check backup restore import export diagnostics troubleshooting logs keyboard shortcuts hotkeys")
        };
        private readonly TextBox _search = DarkTextBox("", double.NaN);
        private string NavKey => _page switch { "Studio" => "Appearance", "PcCare" => "Tools", _ => _page };

        private string _page = "Layout";

        /// <summary>Jumps to a page (by its key in the sidebar list).</summary>
        public void ShowPage(string key, string groupId = null)
        {
            if (_localDock != null)
            {
                _localDock = null;
                _navColumn.MinWidth = 200;
                _navColumn.Width = GridLength.Auto;
                _sidebar.Visibility = Visibility.Visible;
                Title = "SpectraDock settings · " + Log.BuildLabel;
            }
            bool jumpToCenter = key == "UpdateCenter";
            key = key switch
            {
                "Taskbar" => "Layout",
                "Running" => "Apps",
                "Connections" or "Downloads" or "Media" or "UpdateCenter" => "Modules",
                _ => key
            };
            if (key != "Studio" && key != "PcCare" && !PageList.Any(p => p.key == key && key != "#")) return;
            if (_search.Text.Length > 0) _search.Clear();
            if (_editingGroup != groupId) _iconExpanded = false;
            _editingGroup = groupId;
            _page = key;
            (Content as Grid)?.Children.OfType<ScrollViewer>().LastOrDefault()?.ScrollToTop();
            if (_nav == null) return;
            _root.Children.Clear();
            Build();
            if (jumpToCenter) Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_page == "Modules" && _updateAnchor != null &&
                    (Content as Grid)?.Children.OfType<ScrollViewer>().LastOrDefault() is ScrollViewer scroll)
                    scroll.ScrollToVerticalOffset(_updateAnchor.TranslatePoint(new Point(), _root).Y);
            }), DispatcherPriority.Loaded);
        }
        private FrameworkElement _updateAnchor;
        private StackPanel _nav;

        private string _rules;
        private bool IsKeyboardFocusWithinEditor() => Keyboard.FocusedElement is TextBox;
        private string RuleState() => _page switch
        {
            "Appearance" or "SignalRGB" or "Gauges" => $"{S.SignalRgbEnabled && _dock.SignalRgbStreaming}/{S.GaugesOnMainDock()}/{SystemParameters.ClientAreaAnimation}/{S.HiddenModules.Count}/{string.Join(",", S.HiddenModules)}",
            "Icons" or "Modules" or "Layout" or "Apps" or "MiniDocks" or "LocalMini" or "Tools" => string.Join("|", S.Panels.Select(p => p.Id + string.Join(",", p.Modules))) + SystemParameters.ClientAreaAnimation,
            _ => ""
        };

        private void Build()
        {
            _rules = RuleState();
            _sharedScene = null;
            _sensorStatus = _srgbStatus = null;
            if (_localDock != null)
            {
                _preview.Child = null;
                _preview.Visibility = Visibility.Collapsed;
                _nav.Children.Clear();
                Title = _localDock.Name + " · Mini dock settings";
                var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                var global = Ui.Button("Global mini dock settings…");
                global.Click += (_, _) => ShowPage("MiniDocks");
                DockPanel.SetDock(global, Dock.Right);
                header.Children.Add(global);
                header.Children.Add(new TextBlock { Text = "Mini dock settings", FontSize = 22,
                    FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
                _root.Children.Add(header);
                ListEditor(_localDock);
                return;
            }
            BuildNav();
            Preview();
            if (_page != "Welcome") { _step = 0; _draft = null; }
            if (_page != "Studio") _pending = null;
            switch (_page)
            {
                case "Studio": Studio(); break;
                case "Welcome": Welcome(); break;
                case "Layout": PageLayout(); break;
                case "Appearance": PageAppearance(); break;
                case "Icons": PageIcons(); break;
                case "SignalRGB": PageSignalRgb(); break;
                case "Gauges": PageGauges(); break;
                case "MiniDocks": PageMiniDocks(); break;
                case "Apps": PageApps(); break;
                case "Modules": PageModules(); break;
                case "Tools": PageTools(); break;
                case "Game": PageGame(); break;
                case "PcCare": PagePcCare(); break;
                default: PageGeneral(); break;
            }
        }

        private void BuildNav()
        {
            if (_nav == null) return;
            _nav.Children.Clear();
            var words = _search.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var (key, title, glyph, terms) in PageList)
            {
                if (words.Length > 0 && (key == "#" || !words.All(word =>
                    (title + " " + terms).Contains(word, StringComparison.OrdinalIgnoreCase)))) continue;
                if (key == "#")
                {
                    _nav.Children.Add(new TextBlock
                    {
                        Text = title.ToUpperInvariant(),
                        FontSize = 11,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = Ui.Dim,
                        Margin = new Thickness(10, _nav.Children.Count == 0 ? 2 : 14, 0, 4)
                    });
                    continue;
                }
                var k = key;
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(new TextBlock { Text = glyph, FontFamily = Ui.Glyphs, FontSize = 14, Width = 24, VerticalAlignment = VerticalAlignment.Center });
                row.Children.Add(new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 240 });
                var b = Ui.Button("");
                b.Content = row;
                b.Tag = k;
                System.Windows.Automation.AutomationProperties.SetName(b, title);
                b.HorizontalAlignment = HorizontalAlignment.Stretch;
                b.HorizontalContentAlignment = HorizontalAlignment.Left;
                b.Margin = new Thickness(0, 1, 0, 1);
                b.Padding = new Thickness(10, 6, 10, 6);
                if (k == NavKey)
                {
                    b.FontWeight = FontWeights.SemiBold;
                    b.Background = Ui.AccentSoft;
                }
                if (k != NavKey) b.Background = Brushes.Transparent; // menu items stay flat until selected
                b.BorderBrush = k == NavKey ? Ui.AccentEdge : Brushes.Transparent;
                b.Foreground = k == NavKey ? Ui.AccentText : Ui.Text;
                b.Click += (_, _) => ShowPage(k);
                _nav.Children.Add(b);
                if (k == NavKey && words.Length == 0) b.Loaded += (_, _) => b.BringIntoView();
            }
            if (words.Length > 0)
            {
                if (_nav.Children.Count == 0) _nav.Children.Add(new TextBlock
                { Text = "No matching pages.\nTry a shorter keyword.", Foreground = Ui.Dim, Margin = new Thickness(8) });
                return;
            }
            // Support the developer.
            var coffee = Ui.Button("");
            var cRow = new StackPanel { Orientation = Orientation.Horizontal };
            cRow.Children.Add(new TextBlock { Text = "\u2615", FontFamily = new FontFamily("Segoe UI Emoji"), FontSize = 14, Width = 24, VerticalAlignment = VerticalAlignment.Center });
            cRow.Children.Add(new TextBlock { Text = "Buy me a coffee", VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold });
            coffee.Content = cRow;
            coffee.HorizontalAlignment = HorizontalAlignment.Stretch;
            coffee.HorizontalContentAlignment = HorizontalAlignment.Left;
            coffee.Margin = new Thickness(0, 4, 0, 1);
            coffee.Padding = new Thickness(10, 7, 10, 7);
            coffee.Foreground = Ui.Coffee;
            coffee.Background = new SolidColorBrush(Color.FromArgb(0x1A, 255, 214, 10));
            coffee.BorderBrush = Ui.Coffee;
            coffee.ToolTip = "Enjoying SpectraDock? Support it on PayPal.";
            coffee.Click += (s, e) => UpdateService.OpenCoffee();
            _nav.Children.Add(coffee);
        }

        private void ModulePlacement(string id, string label = null)
        {
            var panel = S.Panels.FirstOrDefault(p => p.Modules.Contains(id));
            string location = panel == null ? "Hidden" : panel.IsMain ? "Main dock" : "Floating";
            var controls = new StackPanel { Orientation = Orientation.Horizontal };
            var move = Ui.Button(panel == null ? "Show" : panel.IsMain ? "Detach" : "Return");
            move.Click += (_, _) =>
            {
                if (panel == null) _dock.ShowModule(id);
                else if (panel.IsMain) _dock.DetachModule(id);
                else _dock.ReturnModule(id);
                Rebuild();
            };
            controls.Children.Add(move);
            if (panel != null)
            {
                var hide = Ui.Button("Hide");
                hide.Click += (_, _) => { _dock.HideModule(id); Rebuild(); };
                controls.Children.Add(hide);
            }
            LabeledRow(label ?? ModuleIds.Title(id), controls, location);
        }

        private bool VisibleModule(string id) => !S.HiddenModules.Contains(id);
        private bool MainEmpty => !S.Panels.Any(p => p.IsMain && p.Modules.Count > 0);
        private bool BodySync => S.SignalRgbEnabled && S.ZoneGlass;
        private bool Flat => !BodySync && S.DockStyle == "Flat";
        private bool EdgeSync => S.SignalRgbEnabled && S.ZoneEdge && !Flat;
        private bool BorderOn => !Flat && (EdgeSync || S.NeonMode != "Off");
        private const string EmptyReason = "All modules are hidden or detached. Return a module to the main dock in Modules.";

        private static void Dim(UIElement row, string reason)
        {
            row.IsEnabled = false;
            row.Opacity = .51;
            if (row is FrameworkElement fe)
            {
                fe.ToolTip = reason;
                ToolTipService.SetShowOnDisabled(fe, true);
                System.Windows.Automation.AutomationProperties.SetHelpText(fe, reason);
            }
        }

        private static TextBlock Reason(string reason) => new TextBlock
        {
            Text = reason,
            Foreground = Ui.Dim,
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 9)
        };

        private void Locked(UIElement row, bool locked, string reason)
        {
            if (!locked) return;
            Dim(row, reason);
            _root.Children.Insert(_root.Children.IndexOf(row) + 1, Reason(reason));
        }

        // One visible explanation for adjacent controls with the same dependency.
        private void Group(bool locked, string reason, Action build)
        {
            int first = _root.Children.Count;
            build();
            if (!locked) return;
            for (int n = first; n < _root.Children.Count; n++) Dim(_root.Children[n], reason);
            _root.Children.Insert(first, Reason(reason));
        }

        /// <summary>A smaller heading inside a page.</summary>
        private void SubSection(string title)
        {
            _root.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Ui.Accent,
                Margin = new Thickness(0, 16, 0, 2)
            });
        }

        private void PageModules()
        {
            Section("Modules");
            Hint("Drag modules in Edit layout to reorder or group them. Return moves a floating module back to the main dock.");
            var layoutButtons = new WrapPanel();
            var edit = Ui.Button("Edit layout");
            edit.Click += (s, e) => { _dock.SetEditMode(true); };
            var resetLayout = Ui.Button("Reset layout");
            resetLayout.Click += (s, e) =>
            {
                if (MessageBox.Show(this, "Put every module back in the main dock in its original order?", "SpectraDock", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                { _dock.ResetLayout(); Rebuild(); }
            };
            layoutButtons.Children.Add(edit);
            layoutButtons.Children.Add(resetLayout);
            _root.Children.Add(layoutButtons);
            foreach (var id in ModuleIds.All) ModulePlacement(id);
            foreach (var panel in S.Panels.Where(p => !p.IsMain))
            {
                string names = string.Join(" + ", panel.Modules.Select(ModuleIds.Title));
                SliderRow(names + " size", 50, 200, Math.Round(panel.Scale * 100), v => $"{v:0}%",
                    v => { panel.Scale = v / 100; _dock.LayoutChanged(); });
            }
            SubSection("Update Center");
            _updateAnchor = (FrameworkElement)_root.Children[_root.Children.Count - 1];
            void UpdateOption()
            {
                _dock.SaveSettings();
                _dock.ConfigureUpdateCenter();
            }
            Locked(Toggle("SpectraDock releases", S.AutoUpdateCheck, on => { S.AutoUpdateCheck = on; UpdateOption(); },
                "Checks official releases even when the module is hidden. Review the notes before installing."),
                UpdateService.CurrentBuild == 0, "Automatic checks require a published build.");
            Toggle("Install test builds", S.TestBuilds, on => { S.TestBuilds = on; UpdateOption(); },
                "Also offers SpectraDock test builds (pre-releases) as updates, so fixes can be tried before they're released. They may be unfinished. Turn off to get official releases only.");
            Pills("Check every", new[] { "6", "12", "24" }, UpdateSummary.Hours(S.UpdateIntervalHours).ToString(),
                v => { S.UpdateIntervalHours = int.Parse(v); UpdateOption(); }, v => v + " h");
            Toggle("Wait for an unmetered connection", S.DeferMeteredUpdates, on => { S.DeferMeteredUpdates = on; UpdateOption(); },
                "Pauses scheduled checks and installs when the connection is metered or unknown. Manual actions still work.");
            Group(!VisibleModule(ModuleIds.Updates), "Show Update Center above to enable these controls.", () =>
            {
                Toggle("Applications via WinGet", S.CheckApplications, on => { S.CheckApplications = on; UpdateOption(); },
                    "Approve a specific version or opt in to idle updates for individual apps this session.");
                Toggle("Microsoft Store", S.CheckStore, on => { S.CheckStore = on; UpdateOption(); },
                    "Checks Store apps visible to WinGet. Open the Store for the full list.");
                Toggle("Windows updates", S.CheckWindows, on => { S.CheckWindows = on; UpdateOption(); });
                Toggle("Drivers", S.CheckDrivers, on => { S.CheckDrivers = on; UpdateOption(); },
                    "Shows drivers offered by Windows Update. You choose what to install in Windows.");
                Toggle("Update notifications", S.WindowsUpdateAlerts, on =>
                {
                    S.WindowsUpdateAlerts = on;
                    if (!on) S.WindowsUpdateReminder = null;
                    _dock.SaveSettings();
                    _dock.ConfigureUpdateCenter();
                }, "Game mode defers alerts until you leave full screen. Reminders never change Windows restart timing.");
                Toggle("Hide the icon when clear", S.WindowsUpdateOnlyPending, on =>
                {
                    S.WindowsUpdateOnlyPending = on;
                    _dock.SaveSettings();
                    _dock.ConfigureUpdateCenter();
                }, "The icon stays visible in edit mode and when alone on a panel.");
            });
            SubSection("Downloads");
            Locked(Toggle("Show browser download percentages", S.UseBrowserDownloadSizes,
                v => { S.UseBrowserDownloadSizes = v; _dock.SaveSettings(); },
                "While Downloads is open, read active download paths and total sizes locally from Opera, Chrome and Edge profiles. No browsing URLs are read. Unavailable totals show activity only."),
                !S.ShowDownloads, "Show Downloads above to enable browser percentages.");
            Locked(Toggle("Pulse the border on download", S.DownloadPulse,
                v => { S.DownloadPulse = v; _dock.SaveSettings(); }),
                !S.ShowDownloads || !BorderOn, !S.ShowDownloads ? "Show Downloads above to enable the pulse." :
                Flat ? "Flat style has no border. Choose a different surface in Appearance." :
                "Border effect is Off in Appearance.");
        }

        private void PageLayout()
        {
            Section("Layout");
            int floating = S.Panels.Count(p => !p.IsMain);
            int main = S.Panels.First(p => p.IsMain).Modules.Count;
            Hint($"{main} modules on the main dock   ·   {floating} floating panels   ·   {S.HiddenModules.Count} hidden");
            Actions(("Arrange or hide modules", () => ShowPage("Modules")));
            SubSection("Main dock");
            Group(MainEmpty, EmptyReason, () =>
            {
                Pills("Screen edge", new[] { "Left", "Top", "Right", "Bottom" },
                    S.Vertical ? S.VerticalEdge : S.HorizontalEdge, edge =>
                    {
                        S.Vertical = edge is "Left" or "Right";
                        if (S.Vertical) S.VerticalEdge = edge; else S.HorizontalEdge = edge;
                        Changed();
                    });
                SliderRow("Dock size", 70, 150, Math.Round(S.DockScale * 100), v => $"{v:0}%",
                    v => { S.DockScale = v / 100; Changed(); });
                MonitorChoice();
            });
            WindowOptions();
            PageTaskbar();
        }

        private void MonitorChoice()
        {
            var monitors = Monitors.Choices();
            if (monitors.Count <= 1)
            {
                Hint("Display   ·   " + (monitors.Count == 1 ? monitors[0].label : "Main monitor"));
                return;
            }
            var ids = new System.Collections.Generic.List<string> { Monitors.Primary, Monitors.FollowMouse };
            ids.AddRange(monitors.Select(m => m.id));
            string current = ids.Contains(S.DockMonitor) ? S.DockMonitor : Monitors.Primary;
            Pills("Monitor", ids.ToArray(), current, v => { S.DockMonitor = v; _dock.SaveSettings(); _dock.ApplyMonitorChoice(); },
                v => v == Monitors.Primary ? "Main monitor" : v == Monitors.FollowMouse ? "Follow the mouse"
                    : monitors.First(m => m.id == v).label);
            Hint("Follow the mouse moves only the main dock.");
        }

        private void WindowOptions()
        {
            SubSection("Window behavior");
            Toggle("Always on top", S.DockOnTop, v => { S.DockOnTop = v; Changed(); Rebuild(); },
                S.DockOnTop ? "Pins all panels above apps. Full-screen detection in Gaming can hide them." : "Apps cover the dock and floating panels. Press Ctrl+Alt+D to bring them forward.");
            SubSection("Smart Nudge");
            Pills("Window behavior", new[] { "Smart Nudge", "Overlay", "Reserved Space" }, S.SwitchMode,
                v => { S.SwitchMode = v; Changed(); Rebuild(); });
            bool reserve = S.SwitchMode == "Reserved Space";
            Hint(reserve ? "Works like the classic taskbar: the dock's edge is taken out of the desktop, maximized and snapped apps fit beside it, the dock stays above apps, and any window dragged or opened over it slides out. Full-screen games are left alone."
                : S.SwitchMode == "Overlay" ? "Temporarily show the dock over apps without moving them."
                : "Any app that comes to the front, opens or is dropped over the dock or a floating panel slides just clear of it, right away, and stays there. Tall snapped windows are trimmed to the dock's edge. Maximized and full-screen apps stay untouched.");
            Toggle("Show dock on Alt+Tab", S.ShowOnAltTab, v => { S.ShowOnAltTab = v; Changed(); Rebuild(); });
            Group(!S.ShowOnAltTab, "Turn on Show dock on Alt+Tab to adjust how long it stays up.", () =>
                SliderRow("Stay on top after Alt+Tab", 0, 50, S.NudgeDelayMs / 100d, v => $"{v / 10:0.0} s",
                    v => { S.NudgeDelayMs = (int)Math.Round(v) * 100; _dock.SaveSettings(); }));
            if (reserve || S.SwitchMode == "Smart Nudge")
            {
                SliderRow("Slide duration", 0, 250, S.NudgeMotionMs, v => $"{v:0} ms",
                    v => { S.NudgeMotionMs = (int)v; _dock.SaveSettings(); });
                SliderRow("Clearance", 0, 32, S.NudgeGap, v => $"{v:0} px", v => { S.NudgeGap = (int)v; Changed(); });
                Toggle("Clear floating panels too", S.NudgePanels, v => { S.NudgePanels = v; _dock.SaveSettings(); });
                TextRow("Never move these apps", S.NudgeExclusions, v => { S.NudgeExclusions = v; _dock.SaveSettings(); });
                Hint("Separate process names with commas, for example chrome.exe, Code.exe.");
            }
            SubSection("Snap zones");
            Toggle("SpectraDock snap zones", S.SnapZones, v => { S.SnapZones = v; Changed(); Rebuild(); });
            Hint(S.SnapZones
                ? "Drag a window to the top of a screen and drop it on a zone. Zones sit right beside the dock, so windows land flush. Windows' own drag-to-top layouts are turned off while this is on (edge snapping and Win+Arrow keys still work), and are put back when you turn this off or uninstall. If Windows' bar still appears, sign out and back in once."
                : "Windows' own snap layouts are used.");
            if (S.SnapZones)
            {
                Toggle("SpectraFill", S.SpectraFill, v => { S.SpectraFill = v; _dock.SaveSettings(); });
                Hint("After you drop a window on a zone, live previews of your other windows appear in the next empty zone. Pick one to fill it, or press Esc to leave the rest empty.");
            }
        }

        private void PageAppearance()
        {
            Section("Appearance");
            Actions(("Themes & presets…", () => ShowPage("Studio")), ("SignalRGB…", () => ShowPage("SignalRGB")),
                ("Preview pop-out", () => _dock.PreviewPopout()), ("Preview snap zones", () => _dock.PreviewSnapZones()));
            SubSection("Surface");
            string style = DockSurfaces.Effective(S.DockStyle, BodySync);
            void SelectSurface(string v) { S.DockStyle = v; Changed(); Rebuild(); }
            Pills("Surface", DockSurfaces.Modern, style, SelectSurface);
            if (BodySync)
            {
                Pills("Classic", new[] { "Frosted" }, style, SelectSurface);
                Hint("Whole-body SignalRGB works with all four new surfaces and Frosted. To use Glass or Flat, turn off body lighting in SignalRGB.");
            }
            else Pills("Classic", new[] { "Glass", "Frosted", "Flat" }, style, SelectSurface);
            bool litBody = style == "Frosted" || DockSurfaces.ModernStyle(style);
            if (style == "Frosted")
            {
                SliderRow("Color strength", 10, 90, Math.Round(S.FrostStrength * 100), v => $"{v:0}%", v => { S.FrostStrength = v / 100; _dock.SaveSettings(); });
                SliderRow("Softness", 0, 8, S.FrostSoftness, v => $"{v:0}", v => { S.FrostSoftness = (int)Math.Round(v); _dock.SaveSettings(); });
            }
            else if (Flat)
                SliderRow("Panel opacity", 10, 90, Math.Round(S.FlatOpacity * 100), v => $"{v:0}%", v => { S.FlatOpacity = v / 100; Changed(); });
            else SliderRow("Glass tint", 5, 85, S.Tint * 100, v => $"{v:0}%", v => { S.Tint = v / 100; Changed(); });

            SubSection("Palette");
            Toggle("Use wallpaper colors", S.UseWallpaperColors, v => { S.UseWallpaperColors = v; Changed(); Rebuild(); });
            Group(S.UseWallpaperColors, "Turn off Use wallpaper colors to choose the palette.", () =>
            {
                ColorRow("Primary", () => S.PrimaryColor, v => { S.PrimaryColor = v; Changed(); });
                ColorRow("Accent (secondary)", () => S.AccentColor, v => { S.AccentColor = v; Changed(); });
            });
            SubSection("Border and motion");
            bool localBody = litBody && !(BodySync && _dock.SignalRgbStreaming);
            bool synced = EdgeSync && _dock.SignalRgbStreaming;
            Group(Flat, "Flat style has no border or motion. Choose a different surface.", () =>
            {
                Locked(Pills(synced && localBody ? "Fallback border effect" : "Border effect", new[] { "Off", "Solid", "Comet", "Flow", "Rainbow" }, S.NeonMode,
                    v => { S.NeonMode = v; Changed(); Rebuild(); }), synced && !localBody,
                    "SignalRGB controls the border. Set SignalRGB zones to Whole body or Neither.");
                Locked(SliderRow("Glow strength", 0, 100, Math.Round(S.NeonGlow * 100), v => $"{v:0}%", v => { S.NeonGlow = v / 100; Changed(); }),
                    !Flat && !BorderOn, "Select a border effect to enable glow.");
                bool moving = localBody || (!synced && S.NeonMode is "Comet" or "Flow" or "Rainbow");
                Locked(SliderRow("Animation speed", 1, 10, Math.Round(S.NeonSpeed / .3), v => $"{v:0}", v => { S.NeonSpeed = v * .3; Changed(); }),
                    !Flat && !moving, synced ? "SignalRGB controls animation speed." : "Border effect is " + S.NeonMode + ". Choose a moving effect.");
            });
            if (localBody) Hint(synced
                ? "SignalRGB lights the border until it disconnects. Rainbow also changes the frosted body now. Other choices use the palette."
                : "Animation speed also controls frosted glass. Rainbow changes its colors.");
            if (EdgeSync && !synced) Hint("SignalRGB is waiting for a scene. Local effects apply until it connects.");
            SubSection("Icon motion");
            bool apps = VisibleModule(ModuleIds.Apps), running = VisibleModule(ModuleIds.Running);
            Locked(Toggle("Animate icons on hover", S.AnimateIcons, v => { S.AnimateIcons = v; _dock.SaveSettings(); }),
                (!apps && !running) || !SystemParameters.ClientAreaAnimation,
                !SystemParameters.ClientAreaAnimation ? "Enable Animation effects in Windows accessibility settings." : "Show Apps or Running apps in Modules.");
        }

        private void PageIcons()
        {
            Section("Icon studio");
            Hint("Right-click an app or bookmark and choose Change icon. Choose Custom to crop a PNG or WebP, or Icon to browse .ico themes.");
            Actions(("Saved images", () => Process.Start(new ProcessStartInfo(
                System.IO.Directory.CreateDirectory(IconCropWindow.Folder).FullName) { UseShellExecute = true })),
                ("Theme icons", () => Process.Start(new ProcessStartInfo(
                    IconCrop.ThemeFolder(Log.Folder)) { UseShellExecute = true })));
            SubSection("Animated images");
            Locked(Toggle("Animate launcher icons", S.AnimateMiniDockGifs, value =>
            {
                S.AnimateMiniDockGifs = value;
                _dock.RefreshArtwork();
            }, "Play animated WebP and GIF icons when the dock is visible. Turn off to show only the first frame."),
                !SystemParameters.ClientAreaAnimation, "Enable animation effects in Windows accessibility settings.");
            SubSection("Global app icons");
            Hint("Right-click an app and choose Change icon → Set as global to use one image across SpectraDock.");
            foreach (var pair in S.GlobalIcons.ToArray())
            {
                string key = pair.Key;
                string label = key == AppIconRules.Game ? "Predecessor" : System.IO.Path.GetFileNameWithoutExtension(key);
                if (string.IsNullOrEmpty(label)) label = key;
                var edit = Ui.Button("Change icon…");
                edit.Click += (_, _) =>
                {
                    var dialog = new ChangeIconWindow(label, false, globalOnly: true) { Owner = this };
                    if (dialog.ShowDialog() != true) return;
                    string chosen = dialog.Selection ?? (key == AppIconRules.Game ? AppIconRules.Mist : null);
                    AppIconRules.Apply(S, key, chosen, AppCatalog.IconTarget);
                    _dock.RefreshArtwork();
                    Rebuild();
                };
                string description = pair.Value == AppIconRules.Mist ? "Mist · Soft Edge  ·  Animated WebP" :
                    string.IsNullOrEmpty(pair.Value) ? "Original app icon" : System.IO.Path.GetFileName(pair.Value);
                LabeledRow(label, edit, description).ToolTip = key == AppIconRules.Game ? description : key;
            }
            SubSection("Icon quality");
            Toggle("Automatic enhancement", S.EnhanceIcons, v =>
            {
                S.EnhanceIcons = v; _dock.RefreshArtwork(); Rebuild();
            }, "Use local artwork and improve small icons. Custom replacements stay unchanged.");
            Group(!S.EnhanceIcons, "Turn on Automatic enhancement to adjust icon quality.", () =>
            {
                Toggle("Adaptive vector tracing", S.TraceIcons, v => { S.TraceIcons = v; _dock.RefreshArtwork(); },
                    "Draw simple, single-color logos as smooth outlines at any size.");
                SliderRow("Enhancement strength", 0, 100, Math.Clamp(S.IconStrength, 0, 100), v => $"{v:0}%",
                    v => { S.IconStrength = (int)v; _dock.RefreshArtwork(); });
            });
            Hint("Strength sharpens enlarged bitmap icons. Right-click an app and choose Change icon to customize it.");
            Actions(("Clear enhanced icon cache", () => _dock.ClearArtwork()));
        }

        private void PageSignalRgb()
        {
            Section("SignalRGB");
            SignalRgbSection();
            if (S.SignalRgbEnabled) Effects();
        }

        private void SignalRgbSection()
        {

            Toggle("SignalRGB control", S.SignalRgbEnabled, v => { S.SignalRgbEnabled = v; Changed(); Rebuild(); },
                "Turn this on, then use \"Add or update in SignalRGB\" once. The dock then appears under Devices in SignalRGB.");
            _srgbStatus = Hint("");
            RefreshStatus();
            if (!S.SignalRgbEnabled) return;
            var install = Ui.Button("Add or update in SignalRGB");
            install.HorizontalAlignment = HorizontalAlignment.Left;
            install.Click += (s, e) =>
            {
                if (SignalRgbService.OpenAddonInstall())
                    MessageBox.Show(this, "SignalRGB will open and ask to install the SpectraDock add-on. Approve it, " +
                        "then \"SpectraDock\" appears under Devices. Place it on your layout like any other device.\n\n" +
                        "If SignalRGB doesn't open, add this under SignalRGB > Settings > Add-ons:\n" + SignalRgbService.AddonRepo,
                        "SpectraDock", MessageBoxButton.OK, MessageBoxImage.Information);
                else install.Content = "Couldn't open SignalRGB. Is it installed?";
            };
            _root.Children.Add(install);

            string lights = S.ZoneEdge && S.ZoneGlass ? "Both" : S.ZoneEdge ? "Border" : S.ZoneGlass ? "Body" : "Neither";
            Pills("SignalRGB zones", new[] { "Border", "Body", "Both", "Neither" }, lights, v =>
            {
                S.ZoneEdge = v == "Border" || v == "Both";
                S.ZoneGlass = v == "Body" || v == "Both";
                Changed(); Rebuild();
            }, v => v == "Border" ? "Outside border" : v == "Body" ? "Whole body" : v);
            if (Flat && S.ZoneEdge) Hint("Flat style hides the border. Select a different surface to see border lighting.");
            Locked(Toggle("App underglow", S.ZoneUnderglow, v => { S.ZoneUnderglow = v; Changed(); }),
                !VisibleModule(ModuleIds.Apps), "Show Apps in Modules to use underglow.");
            Locked(Toggle("Gauge rings", S.ZoneRings, v => { S.ZoneRings = v; Changed(); }),
                !VisibleModule(ModuleIds.Gauges), "Show Gauges in Modules to light the rings.");
        }

        private Grid _sharedScene;
        private void Effects()
        {
            SubSection("Shared SignalRGB scenes");
            Hint("Alerts take priority over mini dock and list scenes, then the gaming scene. Type a scene name or pick one with SignalRGB Pro.");
            var game = EffectRow("While gaming", S.GameEffect, v => { S.GameEffect = v; _dock.SaveSettings(); _dock.SyncEffects(); });
            Locked(game, !S.GameModeEnabled, "Enable full-screen detection in Gaming.");
            var alert = EffectRow("During alerts", S.AlertEffect, v => { S.AlertEffect = v; _dock.SaveSettings(); _dock.SyncEffects(); });
            Locked(alert, !S.AlertsEnabled, "Enable Alerts in Gauges.");
            _sharedScene = EffectRow("Default scene (all docks)", S.NormalEffect, v => { S.NormalEffect = v; _dock.SaveSettings(); _dock.SyncEffects(); });
            Hint("After the primary app exits, return to this scene when no other override is active. Leave blank to restore the previous scene if available.");
        }

        private void PageGauges()
        {
            Section("Gauges");
            var size = SliderRow("Main dock gauge size", Settings.MinGaugeSize, Settings.MaxGaugeSize,
                S.MainGaugeSize, v => $"{v:0} px", _ => _dock.SaveSettings(), v =>
                {
                    S.MainGaugeSize = (int)Math.Round(v);
                    _dock.RefreshGaugeSize();
                });
            Locked(size, !S.GaugesOnMainDock(), !VisibleModule(ModuleIds.Gauges)
                ? "Show Gauges in Modules to resize them. Alerts can still run while hidden."
                : "Gauges are on a floating panel. In Modules, select Return beside Gauges to use this slider.");
            if (S.GaugesOnMainDock()) Hint("Resizes the CPU, GPU and RAM rings together. The original size is 36 px.");

            bool needsPawn = !SensorHost.PawnIoInstalled() || _dock.LastSensors?.CpuNeedsPawnIo == true;

            Toggle("Alerts", S.AlertsEnabled, v => { S.AlertsEnabled = v; Changed(); Rebuild(); },
                "Notify after five consecutive readings at or above a limit. Repeat notifications are at least two minutes apart.");
            SubSection("Gauge and alert limits");
            bool colors = VisibleModule(ModuleIds.Gauges) && !(S.SignalRgbEnabled && S.ZoneRings && _dock.SignalRgbStreaming);
            if (colors && !S.AlertsEnabled) Hint("Alerts are off. The limits still set the warning colors on the gauges.");
            Group(!S.AlertsEnabled && !colors, VisibleModule(ModuleIds.Gauges)
                ? "Alerts are off and SignalRGB controls Gauge rings. Enable Alerts or disable ring sync."
                : "Alerts are off and Gauges are hidden in Modules. Enable either to use limits.", () =>
            {
                SliderRow("CPU limit", 60, 100, S.CpuLimit, v => $"{v:0}°C", v => { S.CpuLimit = Math.Round(v); Changed(); });
                SliderRow("GPU limit", 60, 100, S.GpuLimit, v => $"{v:0}°C", v => { S.GpuLimit = Math.Round(v); Changed(); });
                SliderRow("RAM limit", 60, 100, S.RamLimit, v => $"{v:0}% used", v => { S.RamLimit = Math.Round(v); Changed(); });

            });
            SubSection("Sensors");
            _sensorStatus = Hint(_dock.SensorStatus);
            Hint("Temperature readings use an administrator helper. You can authorize it to start automatically.");
            bool authorized = StartupService.SensorTaskExists();
            var taskButton = Ui.Button(authorized ? "Already authorized at startup ✓" : "Authorize sensor helper at startup");
            if (authorized) Dim(taskButton, "The helper is already authorized to start automatically.");
            taskButton.HorizontalAlignment = HorizontalAlignment.Left;
            taskButton.Click += (s, e) =>
            {
                if (StartupService.RequestSensorTask())
                {
                    taskButton.Content = "Sensor helper authorized ✓";
                    Dim(taskButton, "The helper is already authorized to start automatically.");
                    SensorClient.LaunchHelper();
                }
                else taskButton.Content = "Couldn't set that up. Try again?";
            };
            _root.Children.Add(taskButton);

            // CPU temperatures now go through the PawnIO driver (Windows blocks the old one).
            if (needsPawn)
            {
                Hint("CPU temperature needs the PawnIO driver. GPU and RAM readings work without it.");
                var pawn = Ui.Button("Install PawnIO");
                pawn.HorizontalAlignment = HorizontalAlignment.Left;
                pawn.Click += async (s, e) =>
                {
                    pawn.IsEnabled = false;
                    pawn.Content = "Installing… approve the Windows prompt";
                    int code = await _dock.InstallPawnIoAsync();
                    if (code == PawnIoSetup.Ok) pawn.Content = "PawnIO installed ✓ CPU temperature appears within about 15 seconds";
                    else if (code == PawnIoSetup.RestartNeeded) pawn.Content = "PawnIO installed ✓ Restart the PC once to finish";
                    else if (code == PawnIoSetup.Declined) { pawn.Content = "Install PawnIO (admin approval needed)"; pawn.IsEnabled = true; }
                    else
                    {
                        pawn.Content = "Couldn't install automatically: open the PawnIO download page";
                        pawn.IsEnabled = true;
                        pawn.Click += (s2, e2) => Process.Start(new ProcessStartInfo("https://pawnio.eu") { UseShellExecute = true });
                    }
                };
                _root.Children.Add(pawn);
            }
        }

        internal void ShowMini(AppList group)
        {
            if (!S.Lists.Any(l => l.Apps.Any(a => a.MiniDock == group))) return;
            _localDock = group;
            _editingGroup = null;
            _page = "LocalMini";
            _sidebar.Visibility = Visibility.Collapsed;
            _navColumn.MinWidth = 0;
            _navColumn.Width = new GridLength(0);
            _root.Children.Clear();
            Build();
            (Content as Grid)?.Children.OfType<ScrollViewer>().LastOrDefault()?.ScrollToTop();
        }

        internal void RefreshIconSettings()
        {
            if (_page is "LocalMini" or "Apps" or "MiniDocks" or "Icons") Rebuild();
        }

        internal void RefreshGroup(AppList group)
        {
            if (_localDock == group || _editingGroup == group.Id || _page == "MiniDocks") Rebuild();
        }

        private void PageMiniDocks()
        {
            Section("Mini docks");
            SubSection("Defaults for all mini docks");
            Locked(PopoutScaleRow(), !VisibleModule(ModuleIds.Apps), "Show Apps in Modules to open mini docks.");
            Hint("This scale applies to mini docks using global sizing. Change it for one mini dock with its gear.");
            SubSection("Your mini docks");
            Hint("Choose a mini dock to change its launcher icon, apps, appearance or launch behavior.");
            foreach (var parent in S.Lists)
            foreach (var entry in parent.Apps.Where(a => a.MiniDock != null))
            {
                var edit = Ui.Button("Edit…");
                System.Windows.Automation.AutomationProperties.SetName(edit, "Edit " + entry.MiniDock.Name);
                edit.Click += (_, _) => ShowMini(entry.MiniDock);
                LabeledRow(entry.MiniDock.Name, edit, parent.Name + "  ·  " + entry.Name);
            }
            if (!S.Lists.Any(l => l.Apps.Any(a => a.MiniDock != null)))
                Hint("To create one, right-click a pinned app or bookmark in Apps and choose Create mini dock.");
        }

        private void PageApps()
        {
            if (_editingGroup != null)
            {
                var group = S.Lists.FirstOrDefault(l => l.Id == _editingGroup);
                if (group != null)
                {
                    Section("List settings");
                    Actions(("‹  All apps & lists", () => ShowPage("Apps")));
                    ListEditor(group);
                    return;
                }
                _editingGroup = null;
            }
            Section("Apps & lists");
            SubSection("Contextual lists");
            Hint("List tabs switch the apps you see. Add an app or bookmark to a list, then right-click its icon in Apps and choose Create mini dock.");
            foreach (var list in S.Lists)
            {
                var edit = Ui.Button("Edit…");
                System.Windows.Automation.AutomationProperties.SetName(edit, "Edit " + list.Name);
                edit.Click += (_, _) => EditGroup(list.Id);
                string primary = list.Primary()?.Name;
                LabeledRow(list.Name, edit, list.Apps.Count == 0 ? "Empty" :
                    $"{list.Apps.Count} {(list.Apps.Count == 1 ? "app" : "apps")}" +
                    (string.IsNullOrWhiteSpace(primary) ? "" : "   ·   Primary app — " + primary));
            }
            Actions(("+ New list", () =>
            {
                var created = new AppList { Name = "List " + (S.Lists.Count + 1) };
                S.Lists.Add(created);
                if (S.HiddenModules.Contains(ModuleIds.Tabs)) _dock.ShowModule(ModuleIds.Tabs);
                Changed(true);
                EditGroup(created.Id);
            }), ("Manage modules", () => ShowPage("Modules")));
            SubSection("Bookmarks");
            var installed = Bookmarks.Installed();
            Pills("Primary browser", new[] { Bookmarks.Auto, Bookmarks.Default }.Concat(installed.Keys).ToArray(),
                S.PrimaryBrowser, choice => { S.PrimaryBrowser = choice; _dock.SaveSettings(); Rebuild(); });
            Hint("Automatic uses the first available browser in this order — Edge, Chrome, Brave, then Windows default. Right-click a bookmark for “Open as an app” or “Always open with…”");
            if (S.PrimaryBrowser != Bookmarks.Auto && S.PrimaryBrowser != Bookmarks.Default && !installed.ContainsKey(S.PrimaryBrowser))
                Hint("Your saved primary browser is unavailable. Choose another browser above.");
            bool apps = VisibleModule(ModuleIds.Apps), running = VisibleModule(ModuleIds.Running);
            bool lists = apps || VisibleModule(ModuleIds.Tabs);
            SubSection("Pinned apps and list tabs");
            bool tabs = VisibleModule(ModuleIds.Tabs);
            Locked(SliderRow("Pinned icon size", 32, 64, S.IconSize, v => $"{v:0} px",
                v => { S.IconSize = Math.Round(v); Changed(); }), !apps && !(tabs && S.MatchPinnedIconSize),
                tabs ? "Show Apps in Modules or turn on Match pinned icon size." : "Show Apps in Modules.");
            Group(!tabs, "Show List tabs in Modules to change list tab icons.", () =>
            {
                Toggle("Match pinned icon size", S.MatchPinnedIconSize,
                    v => { S.MatchPinnedIconSize = v; Changed(); Rebuild(); },
                    "Use the pinned app size for all group tabs.");
                var size = SliderRow("List tab icon size", 24, 96, S.LiveDockIconSize, v => $"{v:0} px",
                    v => { S.LiveDockIconSize = (int)Math.Round(v); Changed(); });
                Locked(size, tabs && S.MatchPinnedIconSize,
                    "Match pinned icon size is on. Turn it off to use the saved size shown here.");
            });
            Locked(Toggle("Show names under pinned apps", S.ShowLabels, v => { S.ShowLabels = v; Changed(); }),
                !apps, "Show Apps in Modules to display pinned app names.");
            Locked(Toggle("Window previews on hover", S.ShowWindowPreviews, v => { S.ShowWindowPreviews = v; Changed(); }),
                !apps && !running, "Show Apps or Running apps in Modules.");
            Locked(Toggle("Include background apps", S.RunningShowBackground, v => { S.RunningShowBackground = v; Changed(); }),
                !running, "Show Running apps in Modules to include tray apps.");
            SubSection("Automatic switching");
            Locked(Toggle("Switch lists on app focus", S.ContextAware, v => { S.ContextAware = v; Changed(); Rebuild(); },
                "Choose which apps trigger a switch in each list. Scheduled switches work independently."), !lists, "Show Apps or List tabs in Modules.");
            SubSection("Top used");
            Group(!apps, "Show Apps in Modules to display frequently used apps.", () =>
            {
                SliderRow("Number of apps", 4, 16, S.TopCount, v => $"{v:0} apps", v => { S.TopCount = (int)Math.Round(v); Changed(true); });
                if (S.TopOrder.Count > 0)
                {
                    var resort = Ui.Button("Reset manual order to most used");
                    resort.HorizontalAlignment = HorizontalAlignment.Left;
                    resort.Click += (s, e) => { S.TopOrder.Clear(); Changed(true); Rebuild(); };
                    _root.Children.Add(resort);
                }
                if (S.HiddenFromTop.Count > 0)
                {
                    var unhide = Ui.Button($"Restore hidden apps ({S.HiddenFromTop.Count})");
                    unhide.HorizontalAlignment = HorizontalAlignment.Left;
                    unhide.Click += (s, e) => { S.HiddenFromTop.Clear(); Changed(true); Rebuild(); };
                    _root.Children.Add(unhide);
                }
            });
        }

        private void PageTools()
        {
            Section("Power tools");
            Actions(("PC care…", () => ShowPage("PcCare")));
            bool hidden = !VisibleModule(ModuleIds.Tools);
            Group(hidden, "Tools is hidden. Open Modules and select Show beside Tools.", () =>
            {
                void Tool(string label, bool value, Action<bool> set, string hint = null) =>
                    Toggle(label, value, v => { set(v); Changed(); Rebuild(); }, hint);
                void Launch(string tool, bool enabled, string current, Action<bool> show, Action<string> set)
                {
                    Pills(tool, new[] { "Hidden", "Ask", "Normal", "Admin" }, enabled ? current : "Hidden", choice =>
                    {
                        show(choice != "Hidden");
                        if (choice != "Hidden") set(choice);
                        Changed();
                    });
                }
                SubSection("Administrator shortcuts");
                Hint("Hidden removes the shortcut. Ask lets you choose each time. Admin requests administrator access through Windows.");
                Launch("Command Prompt", S.ShowCmd, S.CmdOpenAs, v => S.ShowCmd = v, v => S.CmdOpenAs = v);
                Launch("PowerShell", S.ShowPowerShell, S.PowerShellOpenAs, v => S.ShowPowerShell = v, v => S.PowerShellOpenAs = v);
                Launch("Task Manager", S.ShowTaskManager, S.TaskManagerOpenAs, v => S.ShowTaskManager = v, v => S.TaskManagerOpenAs = v);
                Hint("PowerShell uses version 7 when installed, otherwise Windows PowerShell.");
                SubSection("Shortcuts");
                Tool("File Explorer", S.ShowExplorer, v => S.ShowExplorer = v);
                Tool("PC care", S.ShowPcCare, v => S.ShowPcCare = v);
                Tool("All apps", S.ShowAllApps, v => S.ShowAllApps = v);
                Tool("Audio output switcher", S.ShowAudio, v => S.ShowAudio = v);
                Tool("Switch horizontal / vertical", S.ShowRotate, v => S.ShowRotate = v);
                Tool("Power (shut down, restart, sleep, lock, sign out)", S.ShowPower, v => S.ShowPower = v,
                    "Shut down, restart and sign out always ask you to confirm first.");
            });
            if (hidden) Hint("Settings stays available from the system tray.");
            Actions(("Manage modules", () => ShowPage("Modules")));
        }

        private void PageTaskbar()
        {
            SubSection("Windows taskbar");

            Pills("Taskbar behavior", new[] { "Windows", "Auto-hide", "Keep hidden" },
                !S.AutoHideTaskbar ? "Windows" : S.KeepTaskbarHidden ? "Keep hidden" : "Auto-hide", choice =>
                {
                    S.AutoHideTaskbar = choice != "Windows";
                    S.KeepTaskbarHidden = choice == "Keep hidden";
                    Changed();
                    Rebuild();
                });
            Hint(!S.AutoHideTaskbar ? "Windows controls the taskbar." : S.KeepTaskbarHidden
                ? "Move the pointer to the edge without revealing the taskbar. Press Ctrl+Alt+T to peek."
                : "Move the pointer to the screen edge to reveal the taskbar.");
            Hint("Quitting SpectraDock restores the original taskbar setting.");
        }

        private void PageGame()
        {
            Section("Gaming");
            Toggle("Full-screen detection", S.GameModeEnabled, v => { S.GameModeEnabled = v; Changed(); Rebuild(); },
                S.DockOnTop ? "Hide the dock while a full-screen app is in front. Alt+Tab behavior is under Layout." : "The dock stays behind the game. Detection still enables the overlay and game scene.");
            Locked(Toggle("Hardware overlay", S.GameOverlay, v => { S.GameOverlay = v; Changed(); Rebuild(); },
                "Show CPU and GPU temperatures and RAM usage over borderless games. Exclusive full screen can cover it."),
                !S.GameModeEnabled, "Turn on Full-screen detection to use the overlay.");
            Locked(Pills("Overlay position", new[] { "TopLeft", "TopRight", "BottomLeft", "BottomRight", "Custom" }, S.OverlayCorner,
                v => { S.OverlayCorner = v; Changed(); if (v == "Custom") _dock.ToggleOverlayMove(); },
                v => v == "Custom" ? "custom" : v.Replace("Top", "Top ").Replace("Bottom", "Bottom ").ToLower().Trim()),
                !S.GameModeEnabled || !S.GameOverlay, !S.GameModeEnabled ? "Full-screen detection is off." : "Turn on Hardware overlay to choose its corner.");
            if (S.GameOverlay)
            {
                Hint("To place it anywhere, press Ctrl+Alt+O (in a game or here), drag it, then press Ctrl+Alt+O again. Works over borderless and windowed games.");
                Actions(("Preview overlay", () => _dock.PreviewGameOverlay()), ("Move overlay", () => _dock.ToggleOverlayMove()));
            }
            Actions(("Window behavior", () => ShowPage("Layout")), ("Gaming scene", () => ShowPage("SignalRGB")));

            Section("Which apps are games");
            Hint("Every full-screen app hides the dock, but only games get the overlay and the game scene. Games installed by " +
                 "Steam, Epic, GOG, EA, Ubisoft, Xbox, Riot and other launchers are recognized by themselves, and browsers, AI apps, " +
                 "video players and Snipping Tool never count.");
            Locked(Toggle("Ask about new full-screen apps", S.AskAboutGames, v => { S.AskAboutGames = v; Changed(); },
                "A small banner asks once, without leaving your app. Ignored banners fade away."), !S.GameModeEnabled, "Full-screen detection is off.");
            GameChips("Games", S.GameApps, "Right-click an app on the dock and choose Use game mode, or answer Yes on the banner.");
            GameChips("Not games", S.NotGameApps, "Answer Not a game on the banner, or press Ctrl+Alt+O in the app and click Not a game.");
        }

        /// <summary>Your game / not-a-game choices as removable chips.</summary>
        private void GameChips(string title, System.Collections.Generic.List<string> apps, string empty)
        {
            var wrap = new WrapPanel { Margin = new Thickness(0, 2, 0, 8) };
            if (apps.Count == 0)
                wrap.Children.Add(new TextBlock { Text = empty, Foreground = Ui.Dim, FontSize = 12, TextWrapping = TextWrapping.Wrap });
            foreach (var key in apps.ToList())
            {
                var chip = Ui.Button(key + "   \u00D7");
                chip.Padding = new Thickness(10, 3, 10, 3);
                chip.Margin = new Thickness(0, 0, 6, 6);
                chip.ToolTip = "Forget this choice";
                chip.Click += (_, _) => { GameClassifier.Forget(S, key); Changed(); Rebuild(); };
                wrap.Children.Add(chip);
            }
            var box = new StackPanel();
            box.Children.Add(new TextBlock { Text = title, Margin = new Thickness(0, 6, 0, 4) });
            box.Children.Add(wrap);
            _root.Children.Add(box);
        }

        private void PagePcCare()
        {
            Section("PC care");
            Actions(("‹  Power tools", () => ShowPage("Tools")));

            Hint("Review files before cleanup, manage Windows startup apps or run Windows repair tools.");
            var care = new WrapPanel();
            var junk = Ui.Button("Clean junk files…");
            junk.Click += (s, e) => new JunkWindow { Owner = this }.Show();
            var startup = Ui.Button("Startup apps…");
            startup.Click += (s, e) => new StartupAppsWindow { Owner = this }.Show();
            var repair = Ui.Button("Repair Windows…");
            repair.Click += (s, e) =>
            {
                if (MessageBox.Show(this, "This runs Microsoft's own repair tools (DISM, then System File Checker) in an admin window. " +
                        "It can take 15–30 minutes and is safe to use while you work.\n\nStart now?", "Repair Windows",
                        MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes && !WindowsRepair.Run())
                    MessageBox.Show(this, "Admin approval was declined, so the repair didn't start.", "SpectraDock");
            };
            care.Children.Add(junk);
            care.Children.Add(startup);
            care.Children.Add(repair);
            _root.Children.Add(care);
            Toggle("Check for leftover folders after uninstalling", S.ScanLeftovers, v => { S.ScanLeftovers = v; _dock.SaveSettings(); },
                "You approve every folder, and removed ones go to the Recycle Bin.");
        }





        private void PageGeneral()
        {
            Section("General");
            SubSection("Startup");
            Toggle("Start SpectraDock with Windows", StartupService.StartsWithWindows(), v => { StartupService.SetStartWithWindows(v); S.StartWithWindows = v; Changed(); });

            SubSection("SpectraDock updates");
            _root.Children.Add(new TextBlock
            {
                Text = (UpdateService.CurrentBuild > 0 ? $"You're running {Log.BuildLabel}." : "This is a local test build, so it doesn't update itself.")
                    + "\nMemory right now: " + Log.MemoryLine(),
                Foreground = Ui.Dim,
                Margin = new Thickness(0, 0, 0, 8),
                TextWrapping = TextWrapping.Wrap
            });
            Actions(("Update Center settings", () => ShowPage("UpdateCenter")));
            var row = new WrapPanel();
            var check = Ui.Button("Check now");
            check.Click += async (s, e) => { check.IsEnabled = false; check.Content = "Checking…"; await _dock.CheckForUpdatesAsync(true); check.Content = "Check now"; check.IsEnabled = true; };
            var page = Ui.Button("All releases on GitHub");
            page.Click += (s, e) => Process.Start(new ProcessStartInfo(UpdateService.ReleasesPage) { UseShellExecute = true });
            if (UpdateService.CurrentBuild > 0) row.Children.Add(check);
            row.Children.Add(page);
            _root.Children.Add(row);
            if (S.SkippedBuild > 0)
            {
                var unskip = Ui.Button("Restore skipped update");
                unskip.HorizontalAlignment = HorizontalAlignment.Left;
                unskip.Click += (s, e) => { S.SkippedBuild = 0; Changed(); Rebuild(); };
                _root.Children.Add(unskip);
            }

            SubSection("Keyboard shortcuts");
            foreach (var (keys, what) in new[]
            {
                ("Ctrl+Alt+D", S.DockOnTop ? "Show or hide the dock" : "Bring the dock to the front; press again to hide it"),
                ("Ctrl+Alt+T", "Peek at the Windows taskbar while it's kept hidden"),
                ("Shift+click an app", "Open a new window instead of switching to the open one"),
                ("Middle-click a list tab", "Open every app in that list"),
            })
            {
                var line = new Grid { Margin = new Thickness(0, 3, 0, 3) };
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var k = new TextBlock { Text = keys, FontWeight = FontWeights.SemiBold };
                var w = new TextBlock { Text = what, Foreground = Ui.Dim, TextWrapping = TextWrapping.Wrap };
                Grid.SetColumn(w, 1);
                line.Children.Add(k); line.Children.Add(w);
                _root.Children.Add(line);
            }

            SubSection("Backup and troubleshooting");
            Hint("A backup includes app lists and settings. Copy custom image files separately when moving to another PC. To share only appearance or layout, open Appearance → Themes & presets.");
            var buttons = new WrapPanel();
            var export = Ui.Button("Save full backup…");
            export.Click += (s, e) =>
            {
                var dlg = new Microsoft.Win32.SaveFileDialog { FileName = "SpectraDock-backup.json", Filter = "SpectraDock backup|*.json" };
                if (dlg.ShowDialog(this) != true) return;
                try { SettingsStore.Export(S, dlg.FileName); export.Content = "Exported ✓"; }
                catch (Exception ex) { MessageBox.Show(this, "Backup failed. " + ex.Message, "SpectraDock"); }
            };
            var import = Ui.Button("Restore backup…");
            import.Click += (s, e) =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "SpectraDock backup|*.json" };
                if (dlg.ShowDialog(this) != true) return;
                try
                {
                    string json = System.IO.File.ReadAllText(dlg.FileName);
                    using var backup = System.Text.Json.JsonDocument.Parse(json);
                    if (backup.RootElement.TryGetProperty("Format", out _))
                        throw new System.IO.InvalidDataException("Open shared presets in Themes & presets.");
                    if (!backup.RootElement.TryGetProperty(nameof(Settings.Lists), out _) &&
                        !backup.RootElement.TryGetProperty(nameof(Settings.PrimaryColor), out _))
                        throw new System.IO.InvalidDataException("Choose a SpectraDock settings backup.");
                    var restored = SettingsStore.Import(dlg.FileName);
                    if (MessageBox.Show(this, "Replace your current settings, app lists and layout with this backup?",
                        "Restore backup", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                    _dock.ReplaceSettings(restored);
                    _undo = null;
                    Rebuild();
                }
                catch (Exception ex) { MessageBox.Show(this, "That backup couldn't be loaded: " + ex.Message, "SpectraDock"); }
            };
            var logs = Ui.Button("Open log folder");
            logs.Click += (s, e) => Process.Start(new ProcessStartInfo("explorer.exe", Log.Folder) { UseShellExecute = true });
            buttons.Children.Add(export);
            buttons.Children.Add(import);
            buttons.Children.Add(logs);
            _root.Children.Add(buttons);


        }

        private void RefreshStatus()
        {
            if (_sensorStatus != null) _sensorStatus.Text = "Sensors: " + _dock.SensorStatus;
            if (_srgbStatus == null) return;
            if (!S.SignalRgbEnabled) { _srgbStatus.Text = "● Off — enable SignalRGB to configure zones and scenes"; _srgbStatus.Foreground = Ui.Dim; }
            else if (_dock.SignalRgbStreaming) { _srgbStatus.Text = "● Connected to SignalRGB" + (_dock.SignalRgbProtocol == 2 ? " (add-on 1.2.0 with the Glass zone)" : _dock.SignalRgbProtocol == 1 ? ". The add-on is an older version without the Glass zone: click \"Add or update in SignalRGB\"." : ""); _srgbStatus.Foreground = Ui.Accent; }
            else { _srgbStatus.Text = "● Waiting for SignalRGB. Add the add-on below if you have not yet, and check SpectraDock is enabled under Devices."; _srgbStatus.Foreground = Ui.Coffee; }
        }

        // =====================================================================
        // Row builders
        // =====================================================================

        private void Section(string title)
        {
            _root.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = _root.Children.Count == 0 ? 22 : 16,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, _root.Children.Count == 0 ? 0 : 22, 0, 6)
            });
            _root.Children.Add(new Rectangle { Height = 1, Fill = Ui.Line, Margin = new Thickness(0, 0, 0, 6) });
        }

        private TextBlock Hint(string text)
        {
            var t = new TextBlock { Text = text, Foreground = Ui.Dim, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 6) };
            _root.Children.Add(t);
            return t;
        }

        private Grid LabeledRow(string label, UIElement control, string hint = null)
        {
            var g = new Grid { Margin = new Thickness(0, 5, 0, 5) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap });
            if (hint != null) left.Children.Add(new TextBlock { Text = hint, Foreground = Ui.Dim, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 10, 0) });
            g.Children.Add(left);
            Grid.SetColumn(control, 1);
            g.Children.Add(control);
            _root.Children.Add(g);
            return g;
        }

        private UIElement Toggle(string label, bool value, Action<bool> onChange, string hint = null)
        {
            var toggle = Ui.Switch(value, onChange);
            System.Windows.Automation.AutomationProperties.SetName(toggle, label);
            var row = LabeledRow(label, toggle, hint);
            row.Background = Brushes.Transparent;
            row.Cursor = Cursors.Hand;
            // The toggle handles its own click. The label and hint remain clickable too.
            row.MouseLeftButtonUp += (_, e) =>
            {
                if (!row.IsEnabled || toggle.IsMouseOver) return;
                toggle.IsChecked = toggle.IsChecked != true;
                e.Handled = true;
                onChange(toggle.IsChecked == true);
            };
            return row;
        }

        private Grid PopoutScaleRow(AppList group = null)
        {
            string label = group == null ? "Default icon scale" : "Mini dock icon scale";
            var sizes = new TextBlock { Foreground = Ui.Dim, FontSize = 12, TextWrapping = TextWrapping.Wrap };
            string Describe(double percent)
            {
                int size = PopoutLayout.BaseSize((int)percent);
                sizes.Text = group == null ? $"Icons {size} px   ·   Highlighted primary {size * 2} px"
                    : group.HighlightPrimary && group.Apps.Count > 1
                    ? $"Primary {size * 2} px   ·   Companions {size} px" : $"All icons {size} px";
                return $"{percent:0}%";
            }
            // Record the value immediately so switching modes mid-debounce never loses an override.
            var row = SliderRow(label, PopoutLayout.MinScale, PopoutLayout.MaxScale,
                group?.EffectiveIconScale(S) ?? S.PopoutIconScale, Describe, _ => _dock.SaveSettings(), value =>
                {
                    if (group == null) S.PopoutIconScale = (int)value;
                    else group.ManualIconScale = (int)value;
                });
            ((StackPanel)row.Children[0]).Children.Add(sizes);
            return row;
        }

        private Grid SliderRow(string label, double min, double max, double value, Func<double, string> fmt, Action<double> onChange, Action<double> onInput = null)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            var readout = new TextBlock { Text = fmt(value), Width = 70, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Foreground = Ui.Dim };
            var slider = new Slider
            {
                Style = (Style)FindResource("SettingsSlider"),
                Minimum = min, Maximum = max, Value = value, VerticalAlignment = VerticalAlignment.Center,
                IsSnapToTickEnabled = true, TickFrequency = 1
            };
            System.Windows.Automation.AutomationProperties.SetName(slider, label);
            var debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            debounce.Tick += (s, e) => { debounce.Stop(); onChange(slider.Value); };
            slider.ValueChanged += (s, e) => { onInput?.Invoke(slider.Value); readout.Text = fmt(slider.Value); debounce.Stop(); if (_page == "Welcome") onChange(slider.Value); else debounce.Start(); };
            panel.Children.Add(slider);
            panel.Children.Add(readout);
            return LabeledRow(label, panel);
        }

        private Grid Pills(string label, string[] options, string current, Action<string> onChange, Func<string, string> display = null)
        {
            var panel = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, MaxWidth = 260 };
            var buttons = new System.Collections.Generic.List<Button>();
            foreach (var opt in options)
            {
                var o = opt;
                var b = Ui.Button(display?.Invoke(o) ?? o);
                System.Windows.Automation.AutomationProperties.SetName(b, label + " — " + b.Content);
                b.Padding = new Thickness(10, 3, 10, 3);
                b.Margin = new Thickness(2);
                b.Tag = o;
                b.Click += (s, e) =>
                {
                    foreach (var x in buttons) Highlight(x, (string)x.Tag == o);
                    onChange(o);
                };
                Highlight(b, o == current);
                buttons.Add(b);
                panel.Children.Add(b);
            }
            return LabeledRow(label, panel);
        }

        private static void Highlight(Button b, bool on)
        {
            var yellow = Mint;
            b.BorderBrush = on ? yellow : Ui.Line;
            b.Foreground = on ? yellow : Ui.Text;
        }

        private Grid ColorRow(string label, Func<string> get, Action<string> set)
        {
            var swatch = new Border
            {
                Width = 56,
                Height = 24,
                CornerRadius = new CornerRadius(6),
                Cursor = Cursors.Hand,
                BorderBrush = Ui.Line,
                BorderThickness = new Thickness(1),
                Background = new SolidColorBrush(DockWindow.ParseColor(get(), Colors.Teal)),
                ToolTip = "Pick a color"
            };
            swatch.MouseLeftButtonUp += (s, e) =>
            {
                var c = DockWindow.ParseColor(get(), Colors.Teal);
                using var dlg = new WinForms.ColorDialog { FullOpen = true, Color = System.Drawing.Color.FromArgb(c.R, c.G, c.B) };
                if (dlg.ShowDialog() != WinForms.DialogResult.OK) return;
                string hex = $"#{dlg.Color.R:X2}{dlg.Color.G:X2}{dlg.Color.B:X2}";
                swatch.Background = new SolidColorBrush(Color.FromRgb(dlg.Color.R, dlg.Color.G, dlg.Color.B));
                set(hex);
            };
            return LabeledRow(label, swatch);
        }

        private static TextBox DarkTextBox(string text, double width) => new TextBox
        {
            Text = text ?? "",
            Width = width,
            Padding = new Thickness(6, 3, 6, 3),
            Background = Ui.Field,
            Foreground = Ui.Text,
            CaretBrush = Ui.Text,
            BorderBrush = Ui.Edge,
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center
        };

        private void TextRow(string label, string value, Action<string> onChange)
        {
            var box = DarkTextBox(value, 190);
            box.LostFocus += (s, e) => onChange(box.Text.Trim());
            LabeledRow(label, box);
        }

        /// <summary>Text box for an effect name plus a "Pick…" list of the installed effects when SignalRGB's API answers.</summary>
        private Grid EffectRow(string label, string value, Action<string> onChange)
        {
            var box = DarkTextBox(value, 170);
            System.Windows.Automation.AutomationProperties.SetName(box, label);
            string saved = box.Text.Trim();
            void Commit()
            {
                string next = box.Text.Trim();
                if (saved == next) return;
                saved = next;
                onChange(next);
            }
            box.LostFocus += (_, _) => Commit();
            box.Unloaded += (_, _) => Commit();
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Commit(); e.Handled = true; } };
            var pick = Ui.Button("Pick…");
            pick.Padding = new Thickness(8, 3, 8, 3);
            pick.Margin = new Thickness(6, 0, 0, 0);
            var popup = new Popup { PlacementTarget = box, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true };
            var listBox = new ListBox
            {
                MaxHeight = 300,
                Width = 260,
                Background = Ui.Panel,
                Foreground = Ui.Text,
                BorderBrush = Ui.Line
            };
            popup.Child = listBox;
            listBox.MouseUp += (s, e) =>
            {
                if (listBox.SelectedItem is ListBoxItem it) { box.Text = (string)it.Content; Commit(); popup.IsOpen = false; }
            };
            pick.Click += async (s, e) =>
            {
                pick.Content = "Loading…";
                pick.IsEnabled = false;
                var names = await SignalRgbService.ListEffectsAsync();
                pick.IsEnabled = true;
                pick.Content = "Pick…";
                if (names == null || names.Count == 0)
                {
                    pick.ToolTip = "Couldn't read your effects. The list needs SignalRGB Pro, with SignalRGB open. You can still type the name.";
                    pick.Content = "Not available";
                    return;
                }
                listBox.Items.Clear();
                listBox.Items.Add(new ListBoxItem { Content = "", Foreground = Ui.Dim, ToolTip = "None" });
                foreach (var n in names) listBox.Items.Add(new ListBoxItem { Content = n, Foreground = Ui.Text });
                popup.IsOpen = true;
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(box);
            row.Children.Add(pick);
            return LabeledRow(label, row);
        }

        private bool _iconExpanded;
        private FrameworkElement IconPicker(AppList list)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 8, 0, 6) };
            string page = ListIcons.BuiltIn.FirstOrDefault(p => list.IconKey?.StartsWith(p.Name + "/") == true)?.Name
                ?? ListIcons.BuiltIn.FirstOrDefault(p => p.Name == list.Name)?.Name ?? "General";

            void SaveIcon()
            {
                _dock.SaveSettings();
                _dock.RebuildTabs();
                Refresh();
            }

            void Refresh()
            {
                panel.Children.Clear();
                var selected = list.Primary();
                var header = new WrapPanel();
                panel.Children.Add(header);
                header.Children.Add(new ContentControl
                {
                    Content = _dock.ListIcon(list, 32), FontFamily = Ui.Glyphs, FontSize = 20,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 12, 0)
                });

                Button Choice(Panel row, string label, bool active, Action click)
                {
                    var button = Ui.Button(label);
                    button.Padding = new Thickness(8, 4, 8, 4);
                    Highlight(button, active);
                    button.Click += (_, _) => click();
                    row.Children.Add(button);
                    return button;
                }

                bool appMode = list.UseAppIcon && selected != null;
                Choice(header, "Built-in", !appMode, () => { list.UseAppIcon = false; SaveIcon(); });
                var source = Choice(header, "Primary app", appMode, () =>
                {
                    list.PrimaryAppPath = selected.Path;
                    list.UseAppIcon = true;
                    SaveIcon();
                });
                if (list.Apps.Count == 0)
                {
                    const string reason = "Add an app above to use its icon.";
                    Dim(source, reason);
                    panel.Children.Add(Reason(reason));
                }
                if (appMode)
                {
                    panel.Children.Add(Reason("Using " + selected.Name + ". Choose Make primary beside another app above to switch icons."));
                    return;
                }

                var categories = new WrapPanel();
                panel.Children.Add(categories);
                foreach (var category in ListIcons.BuiltIn.Select(p => p.Name).Append("Classic"))
                    Choice(categories, category, page == category, () => { page = category; Refresh(); });

                var icons = new WrapPanel();
                panel.Children.Add(icons);
                if (page == "Classic")
                {
                    foreach (var glyph in GlyphChoices)
                    {
                        var button = Choice(icons, glyph, string.IsNullOrEmpty(list.IconKey) && list.Glyph == glyph,
                            () => { list.IconKey = ""; list.Glyph = glyph; SaveIcon(); });
                        button.FontFamily = Ui.Glyphs;
                    }
                }
                else
                {
                    foreach (var icon in ListIcons.BuiltIn.First(p => p.Name == page).Icons)
                    {
                        string key = page + "/" + icon.Id;
                        var button = Choice(icons, icon.Id, key == list.IconKey,
                            () => { list.IconKey = key; SaveIcon(); });
                        button.Content = new Image { Source = _dock.SymbolPreview(list, icon), Width = 28, Height = 28 };
                        button.ToolTip = icon.Id;
                        System.Windows.Automation.AutomationProperties.SetName(button, icon.Id);
                        button.Padding = new Thickness(4);
                    }
                }
                if (ListIcons.Lookup(list.IconKey) == null)
                {
                    panel.Children.Add(Reason("Choose a vector icon from Gaming, Dev, Create or General to customize colors."));
                    return;
                }

                void Colors(string title, string current, Action<string> set)
                {
                    var row = new WrapPanel();
                    panel.Children.Add(row);
                    row.Children.Add(new TextBlock { Text = title, Width = 68, VerticalAlignment = VerticalAlignment.Center });
                    foreach (var value in new[] { "Primary", "Accent", "Transparent" })
                        Choice(row, value, current == value, () =>
                        {
                            set(value);
                            if (list.TileColor == list.SymbolColor)
                            {
                                if (title == "Symbol") list.TileColor = value == "Transparent" ? "Primary" : "Transparent";
                                else list.SymbolColor = value == "Transparent" ? "Primary" : "Transparent";
                            }
                            SaveIcon();
                        });
                }
                Colors("Symbol", list.SymbolColor, v => list.SymbolColor = v);
                Colors("Tile", list.TileColor, v => list.TileColor = v);
                panel.Children.Add(Reason("Accent is the secondary dock color. Matching choices adjust the other layer for visibility."));
            }

            Refresh();
            return panel;
        }

        private string _editingGroup;

        internal void EditGroup(string id)
        {
            ShowPage("Apps", id);
        }

        private void ListEditor(AppList list)
        {
            var card = new Border
            {
                BorderBrush = Ui.Line,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 8, 12, 10),
                Margin = new Thickness(0, 8, 0, 4),
                Background = Ui.Control
            };
            var stack = new StackPanel();
            card.Child = stack;

            var owner = S.Lists.SelectMany(l => l.Apps).FirstOrDefault(a => a.MiniDock == list);
            bool mini = owner != null;
            string kind = mini ? "mini dock" : "list";
            string nameLabel = mini ? "Mini dock name" : "List name";
            // Name and removal
            var name = DarkTextBox(list.Name, 220);
            name.MaxLength = 60;
            System.Windows.Automation.AutomationProperties.SetName(name, nameLabel);
            stack.Children.Add(new TextBlock { Text = nameLabel, Foreground = Ui.Dim, Margin = new Thickness(0, 4, 0, 4) });
            name.HorizontalAlignment = HorizontalAlignment.Left;
            void SaveName()
            {
                string next = name.Text.Trim();
                if (next.Length == 0 || next == list.Name) { name.Text = list.Name; return; }
                list.Name = next;
                if (_localDock == list) Title = next + " · Mini dock settings";
                _dock.SaveSettings();
                _dock.RebuildTabs();
            }
            name.LostFocus += (_, _) => SaveName();
            name.Unloaded += (_, _) => SaveName();
            name.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) { SaveName(); e.Handled = true; }
                if (e.Key == Key.Escape) { name.Text = list.Name; e.Handled = true; }
            };
            var del = Ui.Button("Delete " + kind, Ui.Danger, Ui.Danger);
            del.Padding = new Thickness(10, 3, 10, 3);
            del.Click += (s, e) =>
            {
                if (MessageBox.Show(this, $"Delete the {kind} \"{list.Name}\"? {(mini ? "The original icon stays in your list." : "Attached mini docks will also be removed.")} Your apps stay installed.", "SpectraDock",
                        MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                if (mini) owner.MiniDock = null;
                else S.Lists.Remove(list);
                if (!mini) S.ForgetList(list.Id);
                Changed(true);
                _dock.SyncEffects();
                ShowPage(mini ? "MiniDocks" : "Apps");
            };
            stack.Children.Add(name);
            if (mini) LauncherPicker(stack, list, owner);

            void Heading(string text) => stack.Children.Add(new TextBlock
            {
                Text = text, FontWeight = FontWeights.SemiBold, Foreground = Mint,
                Margin = new Thickness(0, 15, 0, 6)
            });
            Heading("Apps and primary app");
            stack.Children.Add(Reason(mini
                ? $"Click {owner.Name} to open this mini dock. Drop apps or bookmarks onto the icon or the open panel."
                : "Right-click an app or bookmark in the dock to give it a mini dock."));
            if (!mini && list.Primary() is AppEntry host && host.MiniDock == null)
            {
                var copy = Ui.Button("Copy list to a mini dock on " + host.Name);
                copy.ToolTip = "Copy the apps, launch options and appearance. This list stays intact.";
                copy.Click += (_, _) => _dock.EditMiniDock(host, list);
                stack.Children.Add(copy);
            }
            stack.Children.Add(Reason("The primary app controls when the scene returns to your default. Removing an app here keeps it installed."));
            // Apps
            foreach (var app in list.Apps.ToList())
            {
                var a = app;
                var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var img = new Image { Width = 20, Height = 20, Margin = new Thickness(0, 0, 8, 0) };
                System.Threading.Tasks.Task.Run(() => AppCatalog.EntryIcon(a)).ContinueWith(t => img.Source = t.Result,
                    System.Threading.Tasks.TaskScheduler.FromCurrentSynchronizationContext());
                var label = new TextBlock { Text = a.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = a.Path };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                bool chosen = list.Primary() == a;
                var choose = Ui.Button(chosen ? "Primary" : "Make primary");
                choose.Padding = new Thickness(7, 3, 7, 3);
                Highlight(choose, chosen);
                choose.ToolTip = "The primary app controls the launch shortcut and scene restoration.";
                System.Windows.Automation.AutomationProperties.SetName(choose, (chosen ? "Primary app " : "Make primary ") + a.Name);
                choose.Click += (_, _) =>
                {
                    list.PrimaryAppPath = a.Path;
                    _dock.SaveSettings();
                    _dock.SyncEffects();
                    _dock.RebuildTabs();
                    Rebuild();
                };
                Grid.SetColumn(choose, 2);
                row.Children.Add(choose);
                var rm = Ui.Button("");
                rm.FontFamily = Ui.Glyphs;
                rm.Padding = new Thickness(6, 2, 6, 2);
                rm.ToolTip = "Remove from this list";
                System.Windows.Automation.AutomationProperties.SetName(rm, "Remove " + a.Name + " from this list");
                rm.Click += (s, e) =>
                {
                    if (a.MiniDock != null && MessageBox.Show(this, "Remove this icon and its mini dock?",
                        "SpectraDock", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                    list.Apps.Remove(a);
                    Changed(true);
                    _dock.SyncEffects();
                    Rebuild();
                };
                Grid.SetColumn(label, 1);
                Grid.SetColumn(rm, 3);
                row.Children.Add(img); row.Children.Add(label); row.Children.Add(rm);
                stack.Children.Add(row);
                if (Targets.IsWeb(a.Path))
                {
                    var browserButton = Ui.Button((a.OpenAsApp ? "App window" : "Browser") + " · " + a.Browser + "   ›");
                    browserButton.HorizontalAlignment = HorizontalAlignment.Left;
                    browserButton.Margin = new Thickness(28, 0, 0, 8);
                    browserButton.Padding = new Thickness(8, 3, 8, 3);
                    browserButton.ToolTip = "Choose how this bookmark opens, including Launch all.";
                    browserButton.Click += (_, _) => { if (_dock.EditBookmark(a)) Rebuild(); };
                    stack.Children.Add(browserButton);
                }
            }
            var addRow = new WrapPanel();
            var addInstalled = Ui.Button("+ Installed app…");
            addInstalled.Padding = new Thickness(10, 3, 10, 3);
            addInstalled.ToolTip = "Pick from everything in your Start menu, including Microsoft Store apps like Claude";
            addInstalled.Click += (s, e) =>
            {
                var dlg = new AppPickerWindow(list.Name) { Owner = this };
                if (dlg.ShowDialog() != true) return;
                _dock.AddToDock(dlg.Picked.Select(p => new AppEntry
                {
                    Path = p.IsStoreApp ? Targets.StorePath(p.StoreAppId) : p.Path, Name = p.Name
                }), list);
            };
            var addSite = Ui.Button("+ Website…");
            addSite.Padding = new Thickness(10, 3, 10, 3);
            addSite.Click += (s, e) =>
            {
                var dlg = new WebsiteDialog { Owner = this };
                if (dlg.ShowDialog() != true) return;
                _dock.AddToDock(new[] { new AppEntry { Path = dlg.Url, Name = dlg.SiteName, OpenAsApp = true, Browser = Bookmarks.Primary } }, list);
            };
            var addApp = Ui.Button("+ File…");
            addApp.ToolTip = "Browse for an .exe, shortcut or script";
            addApp.Padding = new Thickness(10, 3, 10, 3);
            addApp.Click += (s, e) =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Apps and shortcuts|*.exe;*.lnk;*.url;*.bat;*.cmd", Multiselect = true, DereferenceLinks = false };
                if (dlg.ShowDialog(this) != true) return;
                _dock.AddToDock(dlg.FileNames.Select(f => new AppEntry { Path = f, Name = AppCatalog.DisplayName(f) }), list);
            };
            addRow.Children.Add(addInstalled);
            addRow.Children.Add(addSite);
            addRow.Children.Add(addApp);
            stack.Children.Add(addRow);
            if (mini)
            {
                Heading("Mini dock appearance");
                string inactive = !VisibleModule(ModuleIds.Apps) ? "Show Apps in Modules to open mini docks." : null;
                void Option(string text, bool value, Action<bool> set, string reason = null, bool refresh = false)
                {
                    var control = Ui.Switch(value, enabled => { set(enabled); _dock.SaveSettings(); if (refresh) Rebuild(); }, text);
                    control.HorizontalAlignment = HorizontalAlignment.Left;
                    control.Margin = new Thickness(0, 3, 0, 3);
                    stack.Children.Add(control);
                    if (reason == null) return;
                    Dim(control, reason);
                    if (reason != inactive) stack.Children.Add(Reason(reason));
                }
                if (inactive != null) stack.Children.Add(Reason(inactive));
                Option("Highlight primary app", list.HighlightPrimary, v => list.HighlightPrimary = v,
                    inactive ?? (list.Apps.Count < 2 ? "Add a second app to highlight the primary at twice its size." : null), refresh: true);
                Option("Use global icon scale", list.UseGlobalIconScale, v => list.SetGlobalScaling(v, S), inactive, refresh: true);
                var scale = PopoutScaleRow(list);
                _root.Children.Remove(scale);
                stack.Children.Add(scale);
                if (inactive != null) Dim(scale, inactive);
                else if (list.UseGlobalIconScale)
                {
                    const string why = "Turn off “Use global icon scale” to adjust this mini dock independently.";
                    Dim(scale, why);
                    stack.Children.Add(Reason(why));
                }
                Option("Show names in this mini dock", list.ShowTileNames, v => list.ShowTileNames = v, inactive);
                Option("Show CPU, GPU and RAM gauges", list.ShowLiveGauges, v => list.ShowLiveGauges = v, inactive);
                Option("Sync launch button color with SignalRGB", list.SyncLaunchColor, v => list.SyncLaunchColor = v,
                    inactive ?? (!S.SignalRgbEnabled ? "Enable SignalRGB control in Settings → SignalRGB." : null), refresh: true);
                if (inactive == null)
                    stack.Children.Add(Reason(list.SyncLaunchColor && S.SignalRgbEnabled
                        ? "Uses the live scene when connected and the primary color otherwise."
                        : "The launch button uses the dock’s primary color."));
                Heading("Launch behavior");
                if (inactive != null) stack.Children.Add(Reason("The primary tile is only available in a popout. " + inactive));
                Option("Launch all apps when I click the primary tile", list.LaunchAll, v => list.LaunchAll = v,
                    inactive ?? (list.Apps.Count < 2 ? "Add a second app to launch a group." : null));

                if (list.Apps.Count > 1 && inactive == null)
                    stack.Children.Add(Reason("The Launch all button always opens every app. This choice only changes the primary tile."));
            }
            var mode = Pills("SignalRGB on launch", new[] { "Global", "Keep", "Custom" },
                list.EffectiveSceneMode(), choice =>
                {
                    list.SceneMode = choice;
                    _dock.SaveSettings();
                    _dock.SyncEffects();
                    Rebuild();
                }, choice => choice switch { "Keep" => "Keep current", "Custom" => "Use scene", _ => "Global" });
            _root.Children.Remove(mode);
            stack.Children.Add(mode);
            var scene = EffectRow("Launch scene", list.Effect, value =>
            {
                list.Effect = value;
                _dock.SaveSettings();
                _dock.SyncEffects();
            });
            _root.Children.Remove(scene);
            stack.Children.Add(scene);
            if (!S.SignalRgbEnabled || list.Apps.Count == 0)
            {
                string reason = !S.SignalRgbEnabled ? "Enable SignalRGB control in Settings → SignalRGB." : "Add an app above to assign a scene.";
                Dim(mode, reason);
                Dim(scene, reason);
                stack.Children.Add(Reason(reason));
            }
            else if (list.EffectiveSceneMode() != "Custom")
            {
                string reason = list.EffectiveSceneMode() == "Keep"
                    ? "Keep current preserves the active scene. Select Use scene to choose a different one."
                    : "Global follows the general game and alert settings. Select Use scene to override game lighting.";
                Dim(scene, reason);
                stack.Children.Add(Reason(reason));
            }
            else stack.Children.Add(Reason("Enter an installed effect name or use Pick with SignalRGB Pro."));
            if (S.SignalRgbEnabled)
                stack.Children.Add(Reason(string.IsNullOrWhiteSpace(S.NormalEffect)
                    ? "On exit, restore the previous scene when available."
                    : "Shared default on exit — " + S.NormalEffect));
            if (!mini)
            {
                var lighting = Ui.Button(S.SignalRgbEnabled ? "Edit shared scenes…" : "Open SignalRGB…");
                lighting.HorizontalAlignment = HorizontalAlignment.Left;
                lighting.Click += (_, _) =>
                {
                    ShowPage("SignalRGB");
                    if (S.SignalRgbEnabled) Dispatcher.BeginInvoke(new Action(() => _sharedScene?.BringIntoView()), DispatcherPriority.Loaded);
                };
                stack.Children.Add(lighting);
                var icons = new Expander { Header = "List tab icon and colors", Foreground = Ui.Text,
                    Margin = new Thickness(0, 12, 0, 0), IsExpanded = _iconExpanded };
                if (_iconExpanded) icons.Content = IconPicker(list);
                icons.Expanded += (_, _) => { _iconExpanded = true; icons.Content ??= IconPicker(list); };
                icons.Collapsed += (_, _) => _iconExpanded = false;
                stack.Children.Add(icons);
                if (!VisibleModule(ModuleIds.Tabs))
                {
                    const string why = "Show List tabs in Modules to display this icon.";
                    Dim(icons, why);
                    stack.Children.Add(Reason(why));
                }
                Heading("Automatic switching");
                // Profile hours
                var prof = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
                prof.Children.Add(new TextBlock { Text = "Switch to this list from", VerticalAlignment = VerticalAlignment.Center, Foreground = Ui.Dim });
                var from = DarkTextBox(list.ActiveFrom?.ToString() ?? "", 40);
                from.Margin = new Thickness(6, 0, 6, 0);
                prof.Children.Add(from);
                prof.Children.Add(new TextBlock { Text = "to", VerticalAlignment = VerticalAlignment.Center, Foreground = Ui.Dim });
                var to = DarkTextBox(list.ActiveTo?.ToString() ?? "", 40);
                System.Windows.Automation.AutomationProperties.SetName(from, "Schedule start hour");
                System.Windows.Automation.AutomationProperties.SetName(to, "Schedule end hour");
                to.Margin = new Thickness(6, 0, 6, 0);
                prof.Children.Add(to);
                prof.Children.Add(new TextBlock { Text = "(hours 0–23, blank = off)", VerticalAlignment = VerticalAlignment.Center, Foreground = Ui.Dim, FontSize = 11.5 });
                void SaveHours()
                {
                    list.ActiveFrom = int.TryParse(from.Text.Trim(), out int f) && f >= 0 && f <= 23 ? f : (int?)null;
                    list.ActiveTo = int.TryParse(to.Text.Trim(), out int t) && t >= 0 && t <= 23 ? t : (int?)null;
                    from.Text = list.ActiveFrom?.ToString() ?? "";
                    to.Text = list.ActiveTo?.ToString() ?? "";
                    _dock.SaveSettings();
                }
                from.LostFocus += (s, e) => SaveHours();
                to.LostFocus += (s, e) => SaveHours();
                stack.Children.Add(prof);
                var scheduleNote = Reason("");
                stack.Children.Add(scheduleNote);
                void ScheduleHint()
                {
                    scheduleNote.Text = !list.ActiveFrom.HasValue && !list.ActiveTo.HasValue
                        ? "Optional schedule. Enter both hours to switch once when the time window begins."
                        : !list.ActiveFrom.HasValue || !list.ActiveTo.HasValue || list.ActiveFrom == list.ActiveTo
                        ? "Schedule inactive. Use two different hours from 0 to 23, or clear both."
                        : $"Switch once between {list.ActiveFrom:00}:00 and {list.ActiveTo:00}:00" +
                            (list.ActiveFrom > list.ActiveTo ? " the next day." : ".") + " Changing lists manually still works.";
                }
                ScheduleHint();
                from.LostFocus += (_, _) => ScheduleHint();
                to.LostFocus += (_, _) => ScheduleHint();

                // Context-aware switching for this list
                var ctxRow = new Grid { Margin = new Thickness(0, 6, 0, 2) };
                ctxRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                ctxRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                ctxRow.Children.Add(new TextBlock { Text = "Switch to this list when one of its apps gains focus", Foreground = Ui.Dim, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
                var ctxSwitch = Ui.Switch(list.AutoContext, v => { list.AutoContext = v; _dock.SaveSettings(); Rebuild(); });
                Grid.SetColumn(ctxSwitch, 1);
                ctxRow.Children.Add(ctxSwitch);
                System.Windows.Automation.AutomationProperties.SetName(ctxSwitch, "Switch to this list on app focus");
                stack.Children.Add(ctxRow);

                var trig = new WrapPanel { Margin = new Thickness(0, 2, 0, 4) };
                trig.Children.Add(new TextBlock { Text = "Also switch here for:", Foreground = Ui.Dim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
                foreach (var t in list.TriggerApps.ToList())
                {
                    var trigger = t;
                    var chip = Ui.Button(System.IO.Path.GetFileNameWithoutExtension(trigger) + "  \u2715");
                    chip.Padding = new Thickness(8, 2, 8, 2);
                    chip.Margin = new Thickness(0, 2, 4, 2);
                    chip.ToolTip = "Remove " + trigger;
                    chip.Click += (s, e) => { list.TriggerApps.Remove(trigger); _dock.SaveSettings(); Rebuild(); };
                    trig.Children.Add(chip);
                }
                var addTrig = Ui.Button("+ App…");
                addTrig.Padding = new Thickness(8, 2, 8, 2);
                addTrig.Margin = new Thickness(0, 2, 4, 2);
                addTrig.Click += (s, e) =>
                {
                    var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Apps and shortcuts|*.exe;*.lnk", DereferenceLinks = true, Multiselect = true };
                    if (dlg.ShowDialog(this) != true) return;
                    foreach (var f in dlg.FileNames)
                    {
                        string exe = System.IO.Path.GetFileName(AppCatalog.ResolveTarget(f));
                        if (exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !list.TriggerApps.Contains(exe, StringComparer.OrdinalIgnoreCase))
                            list.TriggerApps.Add(exe);
                    }
                    _dock.SaveSettings();
                    Rebuild();
                };
                trig.Children.Add(addTrig);
                stack.Children.Add(trig);
                bool visibleLists = VisibleModule(ModuleIds.Apps) || VisibleModule(ModuleIds.Tabs);
                if (!visibleLists || !S.ContextAware || !list.AutoContext)
                {
                    string reason = !visibleLists ? "Show Apps or List tabs in Modules." :
                        !S.ContextAware ? "Turn on “Switch lists on app focus” in Apps & lists." :
                        "Turn on automatic switching for this list to add trigger apps.";
                    if (!visibleLists || !S.ContextAware) Dim(ctxRow, reason);
                    Dim(trig, reason);
                    stack.Children.Add(Reason(reason));
                }

            }
            del.Margin = new Thickness(0, 20, 0, 4);
            del.HorizontalAlignment = HorizontalAlignment.Left;
            stack.Children.Add(del);
            _root.Children.Add(card);
        }
    }
}
