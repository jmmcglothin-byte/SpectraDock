using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using NexusDock.Services;
using Windows.Networking.Connectivity;

namespace NexusDock.Views;

public partial class DockWindow
{
    private readonly DeferredUpdates _later = new();
    private readonly CenterActivity _activity = new();
    private DateTimeOffset _nextAttempt, _retryNetwork;
    private bool _networkPaused, _dispatching;
    private bool HasDeferred => WantsApps && (_later.Approved.Length > 0
        ? (!_later.AfterGame || _later.Earliest.HasValue) && !_later.Approved.Except(EligibleApps).Any()
        : _later.Automatic.Count > 0 && EligibleApps.Any(i => _later.Automatic.Contains(i.Id) && !_later.Attempted.Contains(i.Key)));

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInput { public uint Size, Time; }
    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LastInput info);
    private static bool IdleFiveMinutes()
    {
        var input = new LastInput { Size = 8 };
        return GetLastInputInfo(ref input) && unchecked((uint)Environment.TickCount - input.Time) >= 300000;
    }

    private static bool Unmetered()
    {
        try
        {
            var cost = NetworkInformation.GetInternetConnectionProfile()?.GetConnectionCost();
            return cost != null && cost.NetworkCostType == NetworkCostType.Unrestricted &&
                !cost.Roaming && !cost.OverDataLimit && !cost.ApproachingDataLimit;
        }
        catch { return false; }
    }

    private void PlanApps(PackageOffer[] queue, bool afterGame)
    {
        if (!WantsApps || _installingApps || queue.Length == 0 || queue.Except(EligibleApps).Any()) return;
        _later.Schedule(queue, afterGame);
        _nextAttempt = DateTimeOffset.UtcNow.AddSeconds(30);
        _pickingConfirmation = null;
        UpdateCenterChanged();
        ScheduleWindowsCheck();
    }

    private async Task DispatchCenter()
    {
        if (_dispatching || _windowsStopped || _game.Active) return;
        _dispatching = true;
        try
        {
            var now = DateTimeOffset.UtcNow;
            if (_activity.Wake(now) > 0)
            {
                if (_refreshWindowsPopup == null) ShowNoticeBalloon("You have snoozed notifications to review.");
                UpdateCenterChanged();
            }
            if (!HasSources || _readingDetails || _scanActive || _installingApps || _packageChecking || _storeChecking) return;
            bool scan = _windowsDue <= now || (S.WindowsUpdateAlerts && S.WindowsUpdateReminder <= now);
            if (_retryNetwork > now) return;
            if (!scan && !(HasDeferred && _nextAttempt <= now)) return;
            if (S.DeferMeteredUpdates && !await Task.Run(Unmetered))
            {
                _networkPaused = true;
                _retryNetwork = DateTimeOffset.UtcNow.AddMinutes(15);
                UpdateCenterChanged();
                return;
            }
            _networkPaused = false;
            _retryNetwork = default;
            if (_game.Active || _windowsStopped || _installingApps || _packageChecking || _storeChecking || _scanActive || _readingDetails) return;
            if (scan && _pickingConfirmation != null) { _retryNetwork = DateTimeOffset.UtcNow.AddMinutes(1); return; }
            if (scan) await ScanCenter(false);
            _nextAttempt = DateTimeOffset.UtcNow.AddMinutes(1);
            if (!HasDeferred || AnyBusy || _game.Active || _windowsStopped || _readingDetails) return;
            if (_pickingConfirmation != null || _refreshWindowsPopup != null) return;
            bool automatic = _later.Approved.Length == 0;
            var queue = _later.Ready(EligibleApps, DateTimeOffset.UtcNow, IdleFiveMinutes(), _game.Active, true);
            if (queue.Length == 0) return;
            await InstallApps(queue, true, automatic, !_later.AfterGame);
        }
        catch (Exception ex) { Log.Error("Scheduled updates", ex); _retryNetwork = DateTimeOffset.UtcNow.AddMinutes(5); }
        finally { _dispatching = false; ScheduleWindowsCheck(); }
    }
}
