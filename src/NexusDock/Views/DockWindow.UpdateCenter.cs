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

    internal void ConfigureUpdateCenter()
    {
        if (_windowsStopped) return;
        bool enabled = !S.HiddenModules.Contains(ModuleIds.Updates);
        if (_windowsEnabled != enabled)
        {
            _windowsEnabled = enabled;
            _windowsTimer.Tick -= WindowsCheckDue;
            if (enabled)
            {
                _windowsTimer.Tick += WindowsCheckDue;
                _windowsDue = DateTimeOffset.UtcNow.AddSeconds(45);
            }
            else
            {
                _windowsStatus = null;
                _windowsNotified = null;
            }
        }
        PaintUpdateBadge();
        ScheduleWindowsCheck();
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
        if (!_windowsEnabled || _windowsBusy || _game.Active) return;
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
        if (!_game.Active) _ = ReadWindowsUpdates(false);
    }

    private void ResumeUpdateCenter()
    {
        if (!_windowsEnabled) return;
        if (_windowsStatus?.Pending == true && _windowsNotified != _windowsStatus.Signature)
            _windowsDue = DateTimeOffset.UtcNow.AddSeconds(15);
        ScheduleWindowsCheck();
    }

    private async Task ReadWindowsUpdates(bool online)
    {
        if (!_windowsEnabled || _windowsBusy) return;
        _windowsTimer.Stop();
        _windowsBusy = true;
        _windowsSlow = false;
        PaintUpdateBadge();
        _refreshWindowsPopup?.Invoke();
        try
        {
            var read = Task.Run(() => WindowsUpdateReader.Read(online));
            // A slow COM call must never block the dispatcher or spawn overlapping scans.
            if (await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(30))) != read)
            {
                _windowsSlow = true;
                _refreshWindowsPopup?.Invoke();
            }
            var status = await read;
            if (!_windowsEnabled) return;
            _windowsStatus = status;
            var now = DateTimeOffset.UtcNow;
            _windowsDue = now.AddHours(6);
            bool announce = status.ShouldNotify(S.WindowsUpdateAlerts, _game.Active, now,
                S.WindowsUpdateReminder, _windowsNotified);
            if (announce)
            {
                _windowsNotified = status.Signature;
                if (_refreshWindowsPopup == null && !online)
                    NotifyClick("Windows Update · " + status.Summary, () =>
                    {
                        if (ModUpdates.IsVisible && !_editMode && !_game.Active)
                            UpdateCenter_Click(ModUpdates, null);
                        else OpenWindowsPage("windowsupdate");
                    });
            }
            if (!status.Pending && !status.Incomplete) _windowsNotified = null;
            if (S.WindowsUpdateReminder.HasValue && (announce || (!status.Pending && !status.Incomplete)))
            {
                S.WindowsUpdateReminder = null;
                SaveSettings();
            }
            else if (status.Incomplete && !status.Pending && S.WindowsUpdateReminder <= now)
            {
                // Don't loop when Windows cannot answer a due reminder.
                S.WindowsUpdateReminder = now.AddHours(1);
                SaveSettings();
            }
        }
        catch (Exception ex)
        {
            Log.Error("Windows Update Center", ex);
            _windowsDue = DateTimeOffset.UtcNow.AddHours(1);
            if (S.WindowsUpdateReminder <= DateTimeOffset.UtcNow) S.WindowsUpdateReminder = _windowsDue;
            _windowsStatus = new WindowsUpdateStatus(Array.Empty<WindowsPatch>(), false, online, DateTimeOffset.Now, true);
        }
        finally
        {
            _windowsBusy = _windowsSlow = false;
            if (_windowsEnabled)
            {
                _refreshWindowsPopup?.Invoke();
                PaintUpdateBadge();
                ScheduleWindowsCheck();
            }
        }
    }

    private void PaintUpdateBadge()
    {
        var status = _windowsStatus;
        string summary = _windowsBusy ? "Checking for updates…" : status?.Summary ?? "Open to check";
        string label = "Windows Update · " + summary;
        ModUpdates.ToolTip = label;
        System.Windows.Automation.AutomationProperties.SetName(ModUpdates, label);
        string badge = status?.Badge ?? "";
        WindowsBadgeText.Text = badge;
        WindowsBadge.Visibility = badge.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        WindowsBadge.Background = status?.Restart == true ? Brushes.Orange :
            status?.Incomplete == true ? Brushes.Salmon : Brushes.DeepSkyBlue;
        bool grouped = S.Panels.Any(p => p.Modules.Contains(ModuleIds.Updates) && p.Modules.Count > 1);
        bool hide = status?.HideIcon(S.WindowsUpdateOnlyPending, _editMode, _refreshWindowsPopup != null, grouped) == true;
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
        var panel = new StackPanel { Width = Math.Min(362, Math.Max(235, area.Width / dpi.DpiScaleX - 94)),
            Margin = new Thickness(18, 13, 18, 18) };
        var scroll = new ScrollViewer { Content = panel, MaxHeight = Math.Max(180, area.Height / dpi.DpiScaleY - 110),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var shell = DockPopupShell(popup, scroll);
        popup.Child = shell;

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
            var title = LiveText("Windows Update", 20);
            title.FontWeight = FontWeights.SemiBold;
            header.Children.Add(title);
            panel.Children.Add(new Border { Height = 1, Background = Ui.Line, Margin = new Thickness(0, 7, 0, 9) });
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
            if (state?.Pending == true && S.WindowsUpdateAlerts)
            {
                Line(S.WindowsUpdateReminder is DateTimeOffset when ? "Reminder set for " + when.ToLocalTime().ToString("g") : "Remind me in");
                var times = new WrapPanel { Margin = new Thickness(-4, 0, -4, 0) };
                panel.Children.Add(times);
                void Remind(int hours)
                {
                    S.WindowsUpdateReminder = hours == 0 ? null : DateTimeOffset.UtcNow.AddHours(hours);
                    _windowsNotified = state.Signature;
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
            if (_refreshWindowsPopup == Draw) _refreshWindowsPopup = null;
            PaintUpdateBadge();
        };
        Draw();
        popup.IsOpen = true;
        AnimatePanel(shell, side);
        if (_windowsStatus == null || DateTimeOffset.Now - _windowsStatus.Checked > TimeSpan.FromMinutes(5))
            _ = ReadWindowsUpdates(false);
    }
}
