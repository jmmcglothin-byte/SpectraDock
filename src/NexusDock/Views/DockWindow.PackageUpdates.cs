using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NexusDock.Services;

namespace NexusDock.Views;

public partial class DockWindow
{
    private PackageSnapshot _packages;
    private bool _packageChecking, _installingApps, _stopAfterCurrent;
    private int _appStep, _appTotal;
    private string _appProgress;
    private readonly List<string> _appResults = new();
    private readonly HashSet<string> _pickedPackages = new(StringComparer.OrdinalIgnoreCase);
    private bool WantsApps => _windowsEnabled && S.CheckApplications;
    private PackageOffer[] EligibleApps => !WantsApps || _packages == null ? Array.Empty<PackageOffer>() :
        PackageUpdates.Eligible(_packages.Items, S.ExcludedUpdates);
    private string AppSummary => _installingApps ? _appProgress : _packageChecking ? "Checking WinGet…" :
        _packages == null ? "Not checked yet" : EligibleApps.Length > 0 ? $"{EligibleApps.Length} available" :
        _packages.Problem != null ? "Check incomplete" : "No eligible updates";

    private async Task ReadApplications()
    {
        if (!WantsApps || _packageChecking || _installingApps || _storeChecking) return;
        _packageChecking = true;
        UpdateCenterChanged();
        try
        {
            var found = await Task.Run(PackageUpdates.Check);
            if (!WantsApps) return;
            _pickingConfirmation = null;
            _packages = found;
            _pickedPackages.IntersectWith(EligibleApps.Select(o => o.Key));
        }
        finally { _packageChecking = false; UpdateCenterChanged(); }
    }

    private async Task InstallApps(PackageOffer[] requested)
    {
        if (!WantsApps || _installingApps || _packageChecking || _storeChecking || _readingDetails || _game.Active || requested.Length == 0) return;
        var jobs = requested.Intersect(EligibleApps).ToArray();
        if (jobs.Length != requested.Length) return;
        _installingApps = true;
        _stopAfterCurrent = false;
        _appTotal = jobs.Length;
        _appStep = 0;
        _appResults.Clear();
        string summary = "";
        try
        {
            await PackageUpdates.RunApproved(jobs,
                item => !_stopAfterCurrent && !_game.Active && !_windowsStopped && EligibleApps.Contains(item),
                async item =>
            {
                _appProgress = $"{_appStep + 1} of {_appTotal} · {item.Name}";
                UpdateCenterChanged();
                try
                {
                    int code = await Task.Run(() => PackageUpdates.Upgrade(item));
                    if (code == 0)
                    {
                        _pickedPackages.Remove(item.Key);
                        _appResults.Add(item.Name + " · Updated");
                    }
                    else _appResults.Add($"{item.Name} · WinGet returned 0x{code:X8}. Review in WinGet.");
                }
                catch (Exception ex)
                {
                    Log.Error("WinGet upgrade", ex);
                    _appResults.Add(item.Name + " · Couldn't start the update");
                }
                _appStep++;
            });
            summary = $"WinGet finished {_appStep} of {_appTotal} attempts. Review results in Update Center.";
            if (_appStep < _appTotal) _appResults.Add($"{_appTotal - _appStep} skipped. Start them again when ready.");
        }
        finally
        {
            _installingApps = false;
            _pickingConfirmation = null;
            UpdateCenterChanged();
        }
        if (!_windowsStopped && !_game.Active)
        {
            if (_refreshWindowsPopup == null && S.WindowsUpdateAlerts && S.WindowsUpdateReminder == null)
                Notify(summary);
            await ReadApplications();
        }
        else _windowsDue = DateTimeOffset.UtcNow;
        ScheduleWindowsCheck();
    }

    private PackageOffer[] _pickingConfirmation;
    private string _detailKey, _detailText;
    private bool _readingDetails;
    private async Task ToggleDetails(PackageOffer item)
    {
        if (_readingDetails) return;
        if (_detailKey == item.Key) { _detailKey = null; UpdateCenterChanged(); return; }
        _readingDetails = true;
        _detailKey = item.Key;
        _detailText = "Reading WinGet metadata…";
        UpdateCenterChanged();
        try { _detailText = await Task.Run(() => PackageUpdates.Details(item)); }
        catch (Exception ex) { Log.Error("WinGet details", ex); _detailText = "Details unavailable."; }
        finally { _readingDetails = false; UpdateCenterChanged(); }
    }

    private void ApplicationPane(StackPanel panel)
    {
        void Note(string value, Brush ink = null)
        {
            var l = LiveText(value, 12, ink ?? Ui.Dim);
            l.TextWrapping = TextWrapping.Wrap;
            l.Margin = new Thickness(2, 5, 2, 5);
            panel.Children.Add(l);
        }
        Button ActionButton(Panel area, string text, Action click, bool enabled = true)
        {
            var button = Ui.Button(text);
            button.Padding = new Thickness(9, 5, 9, 5);
            button.Click += (_, _) => click();
            button.IsEnabled = enabled;
            area.Children.Add(button);
            return button;
        }
        void Refresh() => UpdateCenterChanged();
        if (_installingApps)
        {
            Note(_appProgress, Ui.Text);
            panel.Children.Add(new ProgressBar { Height = 6, Maximum = _appTotal, Value = _appStep,
                IsIndeterminate = _appTotal == 1, Foreground = Frozen(_primary) });
            if (_appStep + 1 < _appTotal)
                ActionButton(panel, _stopAfterCurrent ? "Stopping after this app" : "Stop after current app",
                    () => { _stopAfterCurrent = true; Refresh(); }, !_stopAfterCurrent);
            Note("An installer may ask for permission. Closing this panel keeps the approved queue running.");
        }
        else if (_pickingConfirmation is { } queue)
        {
            Note($"Update {queue.Length} application(s) through WinGet?", Ui.Text);
            foreach (var item in queue) Note($"{item.Name} · {item.Id} → {item.Available}");
            Note("Save your work first. Continuing authorizes these installers to update running apps and possibly close them.", Brushes.Orange);
            var confirm = new WrapPanel();
            panel.Children.Add(confirm);
            ActionButton(confirm, "Cancel", () => { _pickingConfirmation = null; Refresh(); });
            ActionButton(confirm, "Confirm updates", () => _ = InstallApps(queue), !_game.Active);
            return;
        }
        else
        {
            bool busy = _packageChecking || _storeChecking || _readingDetails;
            if (_packages != null) Note("WinGet · " + _packages.Checked.ToString("g"));
            if (_packages?.Problem != null) Note(_packages.Problem, Ui.Danger);
            var offers = EligibleApps;
            var tools = new WrapPanel();
            panel.Children.Add(tools);
            ActionButton(tools, "Refresh", () => _ = ReadApplications(), !busy);
            if (offers.Length > 0)
            {
                var selected = ActionButton(tools, "Update selected", () =>
                {
                    _pickingConfirmation = offers.Where(o => _pickedPackages.Contains(o.Key)).ToArray();
                    Refresh();
                }, !busy && _pickedPackages.Count > 0 && !_game.Active);
                ActionButton(tools, "Update all", () => { _pickingConfirmation = offers; Refresh(); }, !busy && !_game.Active);
                Note("Only listed apps are included. Exclude an app to hide it from future checks.");
                foreach (var item in offers)
                {
                    var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0), IsEnabled = !busy };
                    panel.Children.Add(row);
                    var ignore = ActionButton(row, "Exclude", () =>
                    {
                        S.ExcludedUpdates.Add(item.Id);
                        _pickedPackages.Remove(item.Key);
                        SaveSettings();
                        Refresh();
                    });
                    DockPanel.SetDock(ignore, Dock.Right);
                    var cb = new CheckBox { Content = LiveText(item.Name, 13), IsChecked = _pickedPackages.Contains(item.Key),
                        Foreground = Ui.Text, VerticalAlignment = VerticalAlignment.Center, ToolTip = item.Id };
                    cb.Click += (_, _) =>
                    {
                        if (cb.IsChecked == true) _pickedPackages.Add(item.Key);
                        else _pickedPackages.Remove(item.Key);
                        selected.IsEnabled = _pickedPackages.Count > 0 && !_game.Active;
                    };
                    row.Children.Add(cb);
                    Note($"{item.Id}  ·  {item.Current} → {item.Available}");
                    ActionButton(panel, _detailKey == item.Key ? "Hide details" : "Details and release notes…",
                        () => _ = ToggleDetails(item), !_readingDetails);
                    if (_detailKey == item.Key) Note(_detailText);
                }
            }
            if (S.ExcludedUpdates.Count != 0)
            {
                var hidden = new StackPanel();
                panel.Children.Add(new Expander { Header = $"Excluded apps ({S.ExcludedUpdates.Count})",
                    Foreground = Ui.Text, Content = hidden, Margin = new Thickness(2, 8, 0, 6) });
                foreach (var id in S.ExcludedUpdates)
                    ActionButton(hidden, "Restore " + id, () => { S.ExcludedUpdates.Remove(id); SaveSettings(); Refresh(); });
            }
        }
        if (_appResults.Count > 0)
        {
            Note("Latest results", Ui.Text);
            foreach (var result in _appResults) Note(result);
        }
    }
}
