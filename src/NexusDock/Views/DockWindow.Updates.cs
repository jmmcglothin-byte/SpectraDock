using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using NexusDock.Services;

namespace NexusDock.Views
{
    public partial class DockWindow
    {
        private UpdateWindow _updateWindow;
        private UpdateInfo _pendingUpdate;
        private bool _dockChecking, _dockCheckFailed;
        private DateTimeOffset? _dockChecked;

        private void StartUpdateChecks()
        {
            // Memory use in the log: once after start-up settles, then every 10 minutes.
            var mem = new DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
            bool first = true;
            mem.Tick += (s, e) =>
            {
                mem.Interval = TimeSpan.FromMinutes(10);
                Log.Info("Memory: " + Log.MemoryLine());
                if (first) { first = false; Log.LogMemoryBreakdown(); }
            };
            mem.Start();
        }

        // The tray, General page and Update Center share one release check and consent dialog.
        public async Task CheckForUpdatesAsync(bool manual)
        {
            if (_updateWindow != null) { if (manual) _updateWindow.Activate(); return; }
            if (manual && _pendingUpdate != null) { ShowUpdateWindow(_pendingUpdate); return; }
            if (_dockChecking || UpdateService.CurrentBuild == 0) return;
            _dockChecking = true;
            _refreshWindowsPopup?.Invoke();
            try
            {
                var info = await UpdateService.CheckAsync(S.TestBuilds);
                if (_windowsStopped || (!manual && !S.AutoUpdateCheck)) return;
                _dockChecked = DateTimeOffset.Now;
                _dockCheckFailed = false;
                _pendingUpdate = info != null && (manual || info.Build != S.SkippedBuild) ? info : null;
                if (manual)
                {
                    if (info != null) ShowUpdateWindow(info);
                    else Notify(S.TestBuilds ? $"No newer build than {Log.BuildLabel}." : $"No newer official release than {Log.BuildLabel}.");
                }
            }
            catch (Exception ex)
            {
                _dockCheckFailed = true;
                Log.Error("Update check", ex);
                if (manual) MessageBox.Show("Couldn't check for updates.\n\n" + ex.Message, "SpectraDock");
            }
            finally
            {
                _dockChecking = false;
                UpdateCenterChanged();
            }
        }

        private void ShowUpdateWindow(UpdateInfo info)
        {
            if (_updateWindow != null) { _updateWindow.Activate(); return; }
            _updateWindow = new UpdateWindow(info, UpdateService.CurrentBuild);
            _updateWindow.Closed += (s, e) =>
            {
                _updateWindow = null;
                // Later keeps the offer available. Only Skip dismisses this release.
                UpdateCenterChanged();
            };
            _updateWindow.Skipped += () =>
            {
                S.SkippedBuild = info.Build;
                _pendingUpdate = null;
                SaveSettings();
            };
            _updateWindow.Downloaded += exe =>
            {
                try
                {
                    UpdateService.InstallAndRestart(exe);
                    Quit();
                }
                catch (Exception ex)
                {
                    Log.Error("Installing update", ex);
                    var r = MessageBox.Show("The update downloaded, but SpectraDock couldn't replace its own file (" + ex.Message +
                        ").\n\nThis can happen if it's in a protected folder like Program Files. Open the download page to update by hand?",
                        "SpectraDock", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                    if (r == MessageBoxResult.Yes)
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(info.PageUrl) { UseShellExecute = true });
                }
            };
            _updateWindow.Show();
            _updateWindow.Activate();
        }
    }
}
