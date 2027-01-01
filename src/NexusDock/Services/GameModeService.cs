using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using NexusDock.Interop;

namespace NexusDock.Services
{
    /// <summary>Detects a full-screen app in the foreground (games, full-screen video) and raises enter/exit events.</summary>
    public sealed class GameModeService
    {
        private readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private readonly Func<IntPtr[]> _ownWindows;
        private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
        private delegate void WinEventProc(IntPtr hook, uint evt, IntPtr window, int obj, int child, uint thread, uint time);
        [DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEventProc callback, uint pid, uint thread, uint flags);
        [DllImport("user32.dll")]
        private static extern bool UnhookWinEvent(IntPtr hook);
        private readonly WinEventProc _callback;
        private IntPtr _hook;
        private bool _queued;
        private IntPtr _activeWindow, _windowHook;
        private const uint Destroy = 0x8001, Hide = 0x8003;
        private void WatchWindow(IntPtr hwnd, int pid)
        {
            if (_activeWindow == hwnd && _activePid == pid && _windowHook != IntPtr.Zero) return;
            if (_windowHook != IntPtr.Zero) UnhookWinEvent(_windowHook);
            _activeWindow = hwnd;
            _activePid = pid;
            // Only listen for window lifecycle events from the active fullscreen process.
            _windowHook = hwnd == IntPtr.Zero ? IntPtr.Zero :
                SetWinEventHook(Destroy, Hide, IntPtr.Zero, _callback, (uint)pid, 0, 2);
        }

        // Out-of-context foreground notifications arrive on the installing UI thread.
        // Re-read the actual foreground after Windows has finished dispatching the event.
        private void ForegroundChanged(IntPtr hook, uint evt, IntPtr window, int obj, int child, uint thread, uint time)
        {
            if (evt != 3 && (hook != _windowHook || window != _activeWindow ||
                obj != 0 || child != 0 || (evt != Hide && evt != Destroy))) return;
            if (_queued || !_timer.IsEnabled || _dispatcher.HasShutdownStarted) return;
            _queued = true;
            _dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                _queued = false;
                Refresh();
            }));
        }

        public void Refresh()
        {
            if (_timer.IsEnabled) Check();
        }

        public void Stop()
        {
            _timer.Stop();
            WatchWindow(IntPtr.Zero, 0);
            if (_hook != IntPtr.Zero && UnhookWinEvent(_hook)) _hook = IntPtr.Zero;
        }

        public event Action Entered;
        public event Action Exited;
        /// <summary>Another full-screen app came to the front while game mode was already on.</summary>
        public event Action Switched;
        public bool Active { get; private set; }
        public string ActiveProcess { get; private set; }

        private static readonly HashSet<string> Ignore = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "explorer", "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost", "LockApp", "TextInputHost", "NexusDock", "SpectraDock" };

        /// <summary>Whether the full-screen app in front is a game (gets the overlay and game scene). Fullscreen apps
        /// that are not games still hide the dock and pause updates, as before.</summary>
        public bool IsGame => Active && Verdict == GameVerdict.Game;
        public GameVerdict Verdict { get; private set; } = GameVerdict.Unknown;
        public string ActiveExe { get; private set; }
        private readonly Func<string, string, GameVerdict> _judge;

        public GameModeService(Func<IntPtr[]> ownWindows, Func<string, string, GameVerdict> judge = null)
        {
            _ownWindows = ownWindows;
            _judge = judge;
            _callback = ForegroundChanged;
            _timer.Tick += (s, e) => Check();
        }

        public void SetEnabled(bool on)
        {
            if (on)
            {
                if (_hook == IntPtr.Zero)
                    _hook = SetWinEventHook(3, 3, IntPtr.Zero, _callback, 0, 0, 2); // FOREGROUND, SKIPOWNPROCESS
                _timer.Interval = TimeSpan.FromMilliseconds(_hook == IntPtr.Zero ? 200 : 1000);
                _timer.Start();
                Refresh();
            }
            else
            {
                Stop();
                if (Active) Leave("game mode was switched off");
            }
        }

        /// <summary>The game's process id while game mode is on.</summary>
        private int _activePid;

        /// <summary>Raised every check while game mode is on (used to keep the overlay above the game).</summary>
        public event Action Tick;

        private enum Front { Fullscreen, Normal, Neutral }

        // Windows' own pop-ups that briefly take the front: they shouldn't end game mode.
        private static readonly HashSet<string> NeutralClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "XamlExplorerHostIslandWindow", "MultitaskingViewFrame", "TaskSwitcherWnd", "ForegroundStaging", "Shell_TrayWnd",
          "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow", "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland" };

        private void Check()
        {
            var fg = Native.GetForegroundWindow();
            var front = Classify(fg, out string proc, out int pid, out string why);
            if (front == Front.Neutral)
            {
                if (Active && !FullscreenWindow.CoversMonitor(_activeWindow, (uint)_activePid))
                    Leave("the fullscreen window closed, hid or changed size");
                else if (Active) Tick?.Invoke();
                return;
            }
            if (front == Front.Normal)
            {
                if (Active) Leave(why);
                return;
            }
            bool sameApp = Active && _activePid == pid;
            ActiveProcess = proc;
            WatchWindow(fg, pid);
            if (sameApp) { Tick?.Invoke(); return; }
            ActiveExe = Native.GetProcessPath((uint)pid);
            Verdict = _judge?.Invoke(proc, ActiveExe) ?? GameVerdict.Game;
            if (Active)
            {
                // A different full-screen app took over: the dock stays hidden, only the game parts follow the new app.
                Log.Info($"Game mode: {proc} in front ({Verdict})");
                Switched?.Invoke();
                return;
            }
            Active = true;
            Entered?.Invoke();
            Log.Info($"Game mode on: {proc} ({Verdict})");
        }

        /// <summary>Re-reads the verdict for the app in front (after you mark it as a game or not).</summary>
        public void Rejudge()
        {
            if (!Active) return;
            Verdict = _judge?.Invoke(ActiveProcess, ActiveExe) ?? GameVerdict.Game;
            Log.Info($"Game mode: {ActiveProcess} is now {Verdict}");
        }

        private void Leave(string why)
        {
            Active = false;
            ActiveProcess = null;
            WatchWindow(IntPtr.Zero, 0);
            Exited?.Invoke();
            Log.Info("Game mode off: " + why);
        }

        private Front Classify(IntPtr fg, out string processName, out int pid, out string why)
        {
            processName = null; pid = 0; why = "";
            if (fg == IntPtr.Zero) return Front.Neutral;
            foreach (var own in _ownWindows()) if (own == fg) return Front.Neutral;   // the dock, its panels, the overlay
            string cls = Native.ClassOf(fg);
            if (NeutralClasses.Contains(cls)) return Front.Neutral;
            Native.GetWindowThreadProcessId(fg, out uint upid);
            pid = (int)upid;


            if (fg == Native.GetShellWindow() || fg == Native.GetDesktopWindow() || cls == "Progman" || cls == "WorkerW")
            { why = "the desktop is in front"; return Front.Normal; }
            if (!FullscreenWindow.CoversMonitor(fg, upid))
            { why = "foreground window is no longer fullscreen"; return Front.Normal; }
            try { using var p = Process.GetProcessById(pid); processName = p.ProcessName; } catch { }
            if (processName == null || Ignore.Contains(processName)) { why = $"{processName ?? "?"} in front"; return Front.Normal; }
            return Front.Fullscreen;
        }
    }
}
