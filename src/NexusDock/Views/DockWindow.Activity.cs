using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NexusDock.Services;

namespace NexusDock.Views;

public partial class DockWindow
{
    private void RecordNotice(string category, string text)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(() => RecordNotice(category, text))); return; }
        if (_windowsStopped || !_windowsEnabled) return;
        _activity.Add(category, text, DateTimeOffset.Now);
        UpdateCenterChanged();
    }

    private void ShowNoticeBalloon(string text) => NotifyClick(text, () =>
    {
        if (!_game.Active && ModUpdates.IsVisible && !_editMode)
        {
            _openActivity = true;
            UpdateCenter_Click(ModUpdates, null);
        }
    });

    private bool _openActivity, _installsOnly;
    private string _lastReport;
    private void RecordReport()
    {
        var state = Summary();
        if (state.Signature == _lastReport || !_windowsEnabled || !S.WindowsUpdateAlerts) return;
        _lastReport = state.Signature;
        var now = DateTimeOffset.Now;
        void Add(string category, string text) => _activity.Add(category, text, now);
        if (state.Restart) Add("Restart", "Restart required. Open Windows Update to choose a time.");
        if (S.AutoUpdateCheck && _pendingUpdate != null) Add("SpectraDock", _pendingUpdate.Version + " is ready to review.");
        if (WantsApps && EligibleApps.Length > 0) Add("Applications", $"{EligibleApps.Length} application updates available through WinGet.");
        if (WantsStore && _store?.Items.Length > 0) Add("Microsoft Store", $"{_store.Items.Length} Store updates reported.");
        if (WantsWindows && _windowsStatus != null)
        {
            foreach (var group in _windowsStatus.Items.Where(i => i.IsDriver ? S.CheckDrivers : S.CheckWindows).GroupBy(i => i.IsDriver))
                Add(group.Key ? "Drivers" : "Windows", group.First().Title + (group.Count() > 1 ? $" and {group.Count()-1} more" : ""));
        }
    }

    private void ActivityPane(StackPanel panel)
    {
        void Redraw() { ScheduleWindowsCheck(); UpdateCenterChanged(); }
        void ButtonIn(Panel row, string title, Action onClick)
        {
            var b = Ui.Button(title);
            b.Padding = new Thickness(8, 4, 8, 4);
            b.Click += (_, _) => onClick();
            row.Children.Add(b);
        }
        var bar = new WrapPanel();
        panel.Children.Add(bar);
        var entries = _activity.Items.Where(i => _installsOnly ? i.Category == "Install" : !i.Archived).ToList();
        ButtonIn(bar, _installsOnly ? "All notifications" : "Install history", () => { _installsOnly = !_installsOnly; Redraw(); });
        if (entries.Count > 0)
        {
            ButtonIn(bar, "Mark shown read", () => { foreach (var n in entries) n.Seen = true; Redraw(); });
            if (_installsOnly) ButtonIn(bar, "Clear history", () => { foreach (var n in entries) _activity.Dismiss(n); Redraw(); });
        }
        var hint = LiveText(_installsOnly
            ? "WinGet results from this session. For Windows history, expand Windows below."
            : "Clear messages keeps snoozed notices and install history. Dismiss a snoozed notice to cancel it.", 12, Ui.Dim);
        hint.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(hint);
        foreach (var n in entries.OrderBy(i => i.SnoozedUntil.HasValue))
        {
            var accent = n.Category switch
            {
                "Applications" or "Install" => Brushes.Turquoise, "Windows" or "Drivers" or "Microsoft Store" => Brushes.DeepSkyBlue,
                "Restart" => Brushes.Orange, "Alert" => Brushes.Salmon, "Downloads" => Brushes.LightGreen,
                _ => Brushes.Plum
            };
            var body = new StackPanel();
            panel.Children.Add(new Border { BorderBrush = accent, BorderThickness = new Thickness(2,0,0,0),
                Padding = new Thickness(10,2,0,2), Margin = new Thickness(2,10,2,2), Child = body });
            body.Children.Add(LiveText((n.Seen ? "" : "• ") + n.Category + " · " + n.Time.ToLocalTime().ToString("g"), 12, accent));
            var message = LiveText(n.Message, 13, Ui.Text);
            message.TextWrapping = TextWrapping.Wrap;
            body.Children.Add(message);
            var actions = new WrapPanel();
            if (n.SnoozedUntil is DateTimeOffset until)
            {
                body.Children.Add(LiveText("Snoozed until " + until.ToLocalTime().ToString("g"), 12, Ui.Dim));
                ButtonIn(actions, "Undo snooze", () => { n.SnoozedUntil = null; n.Seen = false; Redraw(); });
            }
            else if (!n.Archived) ButtonIn(actions, "Snooze 1 h", () => { n.Seen = true; n.SnoozedUntil = DateTimeOffset.UtcNow.AddHours(1); Redraw(); });
            if (n.Category == "Restart") ButtonIn(actions, "Schedule in Windows", () => OpenWindowsPage("windowsupdate-restartoptions"));
            ButtonIn(actions, "Dismiss", () => { _activity.Dismiss(n); Redraw(); });
            body.Children.Add(actions);
        }
    }
}
