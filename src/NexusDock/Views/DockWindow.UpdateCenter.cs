using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using NexusDock.Models;
using NexusDock.Services;

namespace NexusDock.Views;

public partial class DockWindow
{
    private readonly DispatcherTimer _windowsTimer = new(DispatcherPriority.Background);
    private WindowsUpdateStatus _windowsStatus;
    private DateTimeOffset _windowsDue;
    private bool _windowsEnabled, _windowsBusy, _windowsSlow, _windowsStopped;
    private string _windowsNotified;
    private Action _refreshWindowsPopup;

    private bool _scanActive, _configured;
    private string _configuration;
    private bool HasWindowsSource => S.CheckWindows;
    private bool WantsWindows => _windowsEnabled && HasWindowsSource;
    private bool HasSources => WantsApps || WantsWindows || S.AutoUpdateCheck;
    private bool AnyBusy => _installingApps || _packageChecking || _windowsBusy || _dockChecking;
    private UpdateSummary Summary()
    {
        var ids = new System.Collections.Generic.List<string>();
        bool incomplete = S.AutoUpdateCheck && _dockCheckFailed;
        if (S.AutoUpdateCheck && _pendingUpdate != null) ids.Add("dock:" + _pendingUpdate.Build);
        if (WantsWindows && _windowsStatus != null)
        {
            ids.AddRange(_windowsStatus.Items.Select(i => "windows:" + i.Id));
            incomplete |= _windowsStatus.Incomplete;
        }
        if (WantsApps)
        {
            ids.AddRange(EligibleApps.Select(i => "app:" + i.Key));
            incomplete |= _packages?.Problem != null;
        }
        return UpdateSummary.From(ids, WantsWindows && _windowsStatus?.Restart == true, incomplete);
    }

    internal void ConfigureUpdateCenter()
    {
        if (_windowsStopped) return;
        _windowsEnabled = !S.HiddenModules.Contains(ModuleIds.Updates);
        S.ExcludedUpdates ??= new();
        if (!WantsApps) { _packages = null; _pickedPackages.Clear(); _stopAfterCurrent = true; }
        string config = $"{S.CheckApplications}/{_windowsEnabled}/{S.CheckWindows}/{S.AutoUpdateCheck}/{S.UpdateIntervalHours}";
        if (!_configured || _configuration != config)
        {
            if (!_configured) _windowsTimer.Tick += WindowsCheckDue;
            _windowsDue = DateTimeOffset.UtcNow.AddSeconds(_configured ? 5 : 45);
            _configuration = config;
            _configured = true;
        }
        if (!WantsWindows) _windowsStatus = null;
        if (!S.AutoUpdateCheck) _pendingUpdate = null;
        UpdateCenterChanged();
        ScheduleWindowsCheck();
    }

    private void UpdateCenterChanged()
    {
        if (_windowsStopped) return;
        if (_updateMenuItem != null) _updateMenuItem.Text = _pendingUpdate == null
            ? "Check for SpectraDock updates" : $"Review SpectraDock {_pendingUpdate.Version}";
        PaintUpdateBadge();
        _refreshWindowsPopup?.Invoke();
    }

    private void StopUpdateCenter()
    {
        _windowsStopped = true;
        _windowsEnabled = false;
        _windowsTimer.Stop();
        _windowsTimer.Tick -= WindowsCheckDue;
    }

    private void ScheduleWindowsCheck()
    {
        _windowsTimer.Stop();
        if (_windowsStopped || !HasSources || _scanActive || _game.Active) return;
        var due = _windowsDue;
        if (S.WindowsUpdateAlerts && S.WindowsUpdateReminder is DateTimeOffset remind && remind < due)
            due = remind;
        var delay = due - DateTimeOffset.UtcNow;
        _windowsTimer.Interval = delay < TimeSpan.FromSeconds(2) ? TimeSpan.FromSeconds(2) : delay;
        _windowsTimer.Start();
    }

    private void WindowsCheckDue(object sender, EventArgs e)
    {
        _windowsTimer.Stop();
        if (!_game.Active) _ = ScanCenter(false);
    }

    private void ResumeUpdateCenter()
    {
        if (_windowsStopped || !_configured) return;
        var summary = Summary();
        if (summary.Pending && summary.Signature != _windowsNotified)
            _windowsDue = DateTimeOffset.UtcNow.AddSeconds(15);
        ScheduleWindowsCheck();
    }

    private async Task ScanCenter(bool online)
    {
        if (_windowsStopped || _scanActive || !HasSources) return;
        _scanActive = true;
        _windowsTimer.Stop();
        _windowsDue = DateTimeOffset.UtcNow.AddHours(UpdateSummary.Hours(S.UpdateIntervalHours));
        try
        {
            var jobs = new System.Collections.Generic.List<Task>();
            if (S.AutoUpdateCheck) jobs.Add(CheckForUpdatesAsync(false));
            if (WantsApps) jobs.Add(ReadApplications());
            if (WantsWindows) jobs.Add(ReadWindowsUpdates(online));
            await Task.WhenAll(jobs);
            if (_windowsStopped) return;
            var summary = Summary();
            var now = DateTimeOffset.UtcNow;
            bool announce = summary.ShouldNotify(S.WindowsUpdateAlerts, _game.Active, now,
                S.WindowsUpdateReminder, _windowsNotified);
            if (announce)
            {
                _windowsNotified = summary.Signature;
                if (_refreshWindowsPopup == null && !online)
                    NotifyClick("Update Center · " + summary.Label, () =>
                    {
                        if (_game.Active) return;
                        if (ModUpdates.IsVisible && !_editMode) UpdateCenter_Click(ModUpdates, null);
                        else if (_pendingUpdate != null) ShowUpdateWindow(_pendingUpdate);
                        else OpenSettings("Modules");
                    });
            }
            if (!summary.Pending && !summary.Incomplete) _windowsNotified = null;
            if (S.WindowsUpdateReminder.HasValue && (announce || (!summary.Pending && !summary.Incomplete)))
            {
                S.WindowsUpdateReminder = null;
                SaveSettings();
            }
            else if (!summary.Pending && summary.Incomplete && S.WindowsUpdateReminder <= now)
            {
                S.WindowsUpdateReminder = now.AddHours(1);
                SaveSettings();
            }
        }
        catch (Exception ex) { Log.Error("Update Center check", ex); }
        finally
        {
            _scanActive = false;
            UpdateCenterChanged();
            ScheduleWindowsCheck();
        }
    }

    private async Task ReadWindowsUpdates(bool online)
    {
        if (!WantsWindows || _windowsBusy) return;
        _windowsBusy = true;
        _windowsSlow = false;
        UpdateCenterChanged();
        try
        {
            var read = Task.Run(() => WindowsUpdateReader.Read(online));
            if (await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(30))) != read)
            {
                _windowsSlow = true;
                _refreshWindowsPopup?.Invoke();
            }
            var status = await read;
            if (WantsWindows) _windowsStatus = status;
        }
        catch (Exception ex)
        {
            Log.Error("Windows update check", ex);
            _windowsStatus = new WindowsUpdateStatus(Array.Empty<WindowsPatch>(), false, online, DateTimeOffset.Now, true);
        }
        finally
        {
            _windowsBusy = _windowsSlow = false;
            UpdateCenterChanged();
        }
    }

    private void PaintUpdateBadge()
    {
        var status = Summary();
        string label = "Update Center · " + (AnyBusy ? "Checking…" : status.Label);
        ModUpdates.ToolTip = label;
        System.Windows.Automation.AutomationProperties.SetName(ModUpdates, label);
        WindowsBadgeText.Text = status.Badge;
        WindowsBadge.Visibility = status.Badge.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        WindowsBadge.Background = status.Restart ? Brushes.Orange :
            status.Incomplete && !status.Pending ? Brushes.Salmon : Brushes.DeepSkyBlue;
        bool grouped = S.Panels.Any(p => p.Modules.Contains(ModuleIds.Updates) && p.Modules.Count > 1);
        bool hide = S.WindowsUpdateOnlyPending && !status.Pending && !status.Incomplete && !AnyBusy &&
                    !_editMode && _refreshWindowsPopup == null && grouped;
        ModUpdates.Visibility = hide ? Visibility.Collapsed : Visibility.Visible;
        UpdateSeparators();
    }

    private void OpenWindowsPage(string page)
    {
        CloseLiveDock();
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:" + page) { UseShellExecute = true });
            if (_windowsEnabled)
            {
                _windowsDue = DateTimeOffset.UtcNow.AddMinutes(5);
                ScheduleWindowsCheck();
            }
        }
        catch (Exception ex)
        {
            Log.Error("Windows Update settings", ex);
            Notify("Couldn't open Windows Update. Open it from Windows Settings.", true);
        }
    }

    private void UpdateCenter_Click(object sender, RoutedEventArgs e)
    {
        if (!_windowsEnabled || _editMode) return;
        var popup = OpenDockPopup(ModUpdates, out var side);
        var point = ModUpdates.PointToScreen(new Point());
        var area = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)point.X, (int)point.Y)).WorkingArea;
        var dpi = VisualTreeHelper.GetDpi(ModUpdates);
        var panel = new StackPanel { Width = Math.Min(394, Math.Max(235, area.Width / dpi.DpiScaleX - 94)),
            Margin = new Thickness(18, 13, 18, 18) };
        var scroll = new ScrollViewer { Content = panel, MaxHeight = Math.Max(180, area.Height / dpi.DpiScaleY - 110),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var shell = DockPopupShell(popup, scroll);
        popup.Child = shell;

        string expanded = "";
        void Draw()
        {
            panel.Children.Clear();
            var state = _windowsStatus;
            TextBlock Line(string text, double size = 12, Brush ink = null)
            {
                var line = LiveText(text, size, ink ?? Ui.Dim);
                line.TextWrapping = TextWrapping.Wrap;
                line.Margin = new Thickness(0, 3, 0, 4);
                panel.Children.Add(line);
                return line;
            }
            Button Link(Panel row, string title, Action go)
            {
                var b = Ui.Button(title);
                b.Padding = new Thickness(10, 6, 10, 6);
                b.Click += (_, _) => go();
                row.Children.Add(b);
                return b;
            }
            var header = new DockPanel();
            panel.Children.Add(header);
            var close = Link(header, "✕", () => popup.IsOpen = false);
            DockPanel.SetDock(close, Dock.Right);
            close.ToolTip = "Close Update Center";
            System.Windows.Automation.AutomationProperties.SetName(close, "Close Update Center");
            var title = LiveText("Update Center", 20);
            title.FontWeight = FontWeights.SemiBold;
            header.Children.Add(title);
            panel.Children.Add(new Border { Height = 1, Background = Ui.Line, Margin = new Thickness(0, 7, 0, 9) });
            var aggregate = Summary();
            var controls = new WrapPanel { Margin = new Thickness(-4, 3, 0, 6) };
            panel.Children.Add(controls);
            Link(controls, _scanActive ? "Checking…" : "Check all online", () => _ = ScanCenter(true)).IsEnabled =
                HasSources && !_scanActive && !AnyBusy;
            Link(controls, "Settings", () => { popup.IsOpen = false; OpenSettings("Modules"); });
            if (!HasSources) Line("Enable update sources in Modules.");
            else if (aggregate.Pending) Line(aggregate.Label, 14, Ui.Text);

            bool Section(string name, string value)
            {
                var b = Ui.Button("");
                b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                b.Margin = new Thickness(0, 4, 0, 3);
                b.Padding = new Thickness(11, 10, 11, 10);
                var row = new DockPanel();
                var sign = LiveText(expanded == name ? "−" : "+", 17);
                DockPanel.SetDock(sign, Dock.Right);
                row.Children.Add(sign);
                var caption = new StackPanel();
                var heading = LiveText(name, 14);
                heading.FontWeight = FontWeights.SemiBold;
                caption.Children.Add(heading);
                caption.Children.Add(LiveText(value, 12, Ui.Dim));
                row.Children.Add(caption);
                b.Content = row;
                System.Windows.Automation.AutomationProperties.SetName(b, name + " · " + value);
                b.Click += (_, _) => { _pickingConfirmation = null; expanded = expanded == name ? "" : name; Draw(); };
                panel.Children.Add(b);
                return expanded == name;
            }
            _liveAction = null;
            if (S.AutoUpdateCheck && Section("SpectraDock", _dockChecking ? "Checking official releases…" :
                _pendingUpdate != null ? _pendingUpdate.Version + " available" :
                _dockCheckFailed ? "Check unavailable" : _dockChecked == null ? "Not checked yet" : "No newer official release"))
            {
                Line("Installed · " + Log.BuildLabel);
                if (_dockChecked.HasValue) Line("Last checked · " + _dockChecked.Value.ToString("g"));
                if (_dockCheckFailed) Line("Couldn't reach GitHub.", 12, Ui.Danger);
                if (S.SkippedBuild > 0) Line($"Build {S.SkippedBuild} skipped. Restore it in General.");
                Link(panel, _pendingUpdate == null ? "Check SpectraDock" : "Review release notes and update…", () =>
                {
                    popup.IsOpen = false;
                    _ = CheckForUpdatesAsync(true);
                }).IsEnabled = !_dockChecking && UpdateService.CurrentBuild > 0;
            }
            if (WantsApps && Section("Applications", AppSummary)) ApplicationPane(panel);
            if (WantsWindows && Section("Windows", _windowsBusy ? "Checking…" : state?.Summary ?? "Not checked yet"))
            {
                string status = _windowsSlow ? "Windows is taking longer than usual…" :
                    _windowsBusy ? "Checking for updates…" : state?.Summary ?? "Waiting for Windows";
                Line(status, 16, state?.Restart == true ? Brushes.Orange : Ui.Text).FontWeight = FontWeights.SemiBold;
                if (state != null)
                {
                    Line((state.Online ? "Online check" : "Local records") + "  ·  " + state.Checked.ToString("g"));
                    if (state.Incomplete) Line("Some details are unavailable. Open Windows Update to confirm.", 12, Ui.Danger);
                    if (state.Items.Length > 0)
                    {
                        var updates = new StackPanel();
                        foreach (var item in state.Items)
                        {
                            var heading = LiveText(item.Title, 13);
                            heading.TextWrapping = TextWrapping.Wrap;
                            var detail = LiveText((item.Downloaded ? "Downloaded" : "Available") +
                                (item.Description.Length == 0 ? "" : "\n" + item.Description), 12, Ui.Dim);
                            detail.TextWrapping = TextWrapping.Wrap;
                            detail.Margin = new Thickness(22, 4, 0, 4);
                            updates.Children.Add(new Expander { Header = heading, Content = detail,
                                Margin = new Thickness(0, 6, 0, 6), Foreground = Ui.Text, HorizontalContentAlignment = HorizontalAlignment.Stretch });
                        }
                        panel.Children.Add(new ScrollViewer { Content = updates, MaxHeight = 190,
                            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 6, 0, 8) });
                    }
                }
                Line("Windows handles installation and restart timing.");
                var primary = new LaunchButton { Sync = S.SignalRgbEnabled && (S.ZoneEdge || S.ZoneGlass),
                    Content = state?.Restart == true ? "Schedule restart in Windows" : "Review updates in Windows",
                    Style = (Style)FindResource("LiveDockAction"), Padding = new Thickness(10, 10, 10, 10),
                    FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 6) };
                _liveAction = primary;
                primary.SetColor(LaunchColor(S.SignalRgbEnabled && _srgb.IsStreaming ? _rgbFrame : null));
                primary.Click += (_, _) => OpenWindowsPage(state?.Restart == true ? "windowsupdate-restartoptions" : "windowsupdate");
                panel.Children.Add(primary);
                var links = new WrapPanel { Margin = new Thickness(-4, 0, -4, 0) };
                panel.Children.Add(links);
                Link(links, "Check online", () => _ = ReadWindowsUpdates(true)).IsEnabled = !_windowsBusy;
                Link(links, "History", () => OpenWindowsPage("windowsupdate-history"));
                Link(links, "Optional updates", () => OpenWindowsPage("windowsupdate-optionalupdates"));
                if (state?.Restart == true) Link(links, "All updates", () => OpenWindowsPage("windowsupdate"));
            }
            if ((aggregate.Pending || S.WindowsUpdateReminder != null) && S.WindowsUpdateAlerts)
            {
                Line(S.WindowsUpdateReminder is DateTimeOffset when ? "Reminder set for " + when.ToLocalTime().ToString("g") : "Remind me in");
                var times = new WrapPanel { Margin = new Thickness(-4, 0, -4, 0) };
                panel.Children.Add(times);
                void Remind(int hours)
                {
                    S.WindowsUpdateReminder = hours == 0 ? null : DateTimeOffset.UtcNow.AddHours(hours);
                    _windowsNotified = aggregate.Signature;
                    SaveSettings();
                    ScheduleWindowsCheck();
                    Draw();
                }
                Link(times, "1 hour", () => Remind(1));
                Link(times, "4 hours", () => Remind(4));
                Link(times, "24 hours", () => Remind(24));
                if (S.WindowsUpdateReminder != null) Link(times, "Cancel", () => Remind(0));
            }
        }

        _refreshWindowsPopup = Draw;
        popup.Closed += (_, _) =>
        {
            if (_refreshWindowsPopup == Draw) { _refreshWindowsPopup = null; _pickingConfirmation = null; }
            PaintUpdateBadge();
        };
        Draw();
        popup.IsOpen = true;
        AnimatePanel(shell, side);
        if (HasSources && !_scanActive && !AnyBusy && ((WantsWindows && _windowsStatus == null) || (WantsApps && _packages == null) || (S.AutoUpdateCheck && _dockChecked == null))) _ = ScanCenter(false);
    }
}
