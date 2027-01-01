using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using NexusDock.Interop;
using NexusDock.Services;

namespace NexusDock.Views
{
    // Which full-screen apps are games. Every full-screen app still hides the dock and pauses updates;
    // only games get the performance overlay and the game lighting scene.
    public partial class DockWindow
    {
        private GameAskBanner _gameAsk;
        private readonly HashSet<string> _askedThisRun = new(StringComparer.OrdinalIgnoreCase);

        private GameVerdict JudgeGame(string process, string exe)
        {
            var v = GameClassifier.Judge(process, exe, S, out string why);
            Log.Info($"Full-screen {process}: {v} ({why})");
            return v;
        }

        /// <summary>Shows or hides the overlay (and asks about unknown apps) for the full-screen app in front.</summary>
        private void UpdateGameExtras()
        {
            if (!_game.Active) return;
            if (_game.IsGame && S.GameOverlay)
            {
                if (_overlay == null || !_overlay.IsVisible) ShowGameOverlay();
            }
            else if (_overlay != null && !_overlay.MoveMode) _overlay.Hide();

            CloseGameAsk();
            string key = GameClassifier.Key(_game.ActiveProcess);
            if (_game.Verdict == GameVerdict.Unknown && S.AskAboutGames && key.Length > 0 && _askedThisRun.Add(key))
                ShowGameAsk(_game.ActiveProcess, _game.ActiveExe);
            SyncEffects();
        }

        /// <summary>Remembers whether an app is a game, and applies it right away if it's in front.</summary>
        internal void MarkGame(string process, bool game)
        {
            if (string.IsNullOrWhiteSpace(process)) return;
            GameClassifier.Mark(S, process, game);
            SaveSettings();
            Log.Info($"Marked {process} as {(game ? "a game" : "not a game")}");
            if (_game.Active && string.Equals(_game.ActiveProcess, process, StringComparison.OrdinalIgnoreCase))
            {
                _overlay?.SetMoveMode(false);
                _overlayMoveTimeout?.Stop();
                _game.Rejudge();
                UpdateGameExtras();
            }
        }

        private void ShowGameAsk(string process, string exe)
        {
            string name = GameClassifier.DisplayName(process, exe);
            _gameAsk = new GameAskBanner(Palette, Modern, name);
            _gameAsk.Answered += yes => { MarkGame(process, yes); CloseGameAsk(); };
            var banner = _gameAsk;
            banner.Closed += (_, _) => { if (_gameAsk == banner) _gameAsk = null; };
            banner.ShowOver(Native.GetForegroundWindow());
        }

        private void CloseGameAsk()
        {
            var b = _gameAsk;
            _gameAsk = null;
            try { b?.Close(); } catch { }
        }

        /// <summary>The process name an app icon would run as (for the right-click "Use game mode" choice), or null.</summary>
        private static string ProcessOf(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || Targets.IsSpecial(path) || Targets.IsWeb(path)) return null;
            string target = AppCatalog.ResolveTarget(path);
            return target != null && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                ? System.IO.Path.GetFileNameWithoutExtension(target) : null;
        }
    }

    /// <summary>"Is X a game?" — a small banner that never takes focus from the game, and fades away if ignored.</summary>
    internal class GameAskBanner : Window
    {
        public IntPtr Handle { get; private set; }
        public event Action<bool> Answered;
        private readonly System.Windows.Threading.DispatcherTimer _timeout = new() { Interval = TimeSpan.FromSeconds(15) };

        public GameAskBanner(NexusDock.Models.SurfacePalette p, bool modern, string name)
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            Focusable = false;
            SizeToContent = SizeToContent.WidthAndHeight;
            ResizeMode = ResizeMode.NoResize;
            FontFamily = Ui.Font;
            Foreground = Ui.Text;

            var top = modern ? p.PopupTop : Color.FromRgb(14, 30, 36);
            var bottom = modern ? p.PopupBottom : Color.FromRgb(8, 22, 26);
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock { Text = $"Is {name} a game?", FontSize = 14, FontWeight = FontWeights.SemiBold });
            stack.Children.Add(new TextBlock { Text = "Games get the performance overlay. SpectraDock remembers your answer.",
                Foreground = Ui.Dim, FontSize = 12, Margin = new Thickness(0, 2, 0, 10) });
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var no = Ui.Button("Not a game");
            var yes = Ui.Button("Yes, it's a game", Ui.Accent, Ui.AccentText);
            foreach (var b in new[] { no, yes }) { b.Focusable = false; b.Padding = new Thickness(12, 5, 12, 5); b.Margin = new Thickness(8, 0, 0, 0); buttons.Children.Add(b); }
            no.Click += (_, _) => Answered?.Invoke(false);
            yes.Click += (_, _) => Answered?.Invoke(true);
            stack.Children.Add(buttons);
            var face = new Border
            {
                CornerRadius = new CornerRadius(16), Padding = new Thickness(16, 12, 14, 12), Child = stack, BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(modern ? p.Rim : Color.FromArgb(90, 46, 230, 201)),
                Background = new LinearGradientBrush(Color.FromArgb(0xF2, top.R, top.G, top.B), Color.FromArgb(0xF2, bottom.R, bottom.G, bottom.B), 90),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { Direction = 270, ShadowDepth = 3, BlurRadius = 14, Opacity = .45 },
                Margin = new Thickness(12)
            };
            Content = face;

            SourceInitialized += (_, _) =>
            {
                Handle = new WindowInteropHelper(this).Handle;
                int ex = Native.GetWindowLong(Handle, Native.GWL_EXSTYLE);
                Native.SetWindowLong(Handle, Native.GWL_EXSTYLE, ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
            };
            // Ignored: fade away and ask again next time the app goes full screen (after a restart).
            _timeout.Tick += (_, _) =>
            {
                _timeout.Stop();
                var fade = new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromMilliseconds(400));
                fade.Completed += (_, _) => { try { Close(); } catch { } };
                BeginAnimation(OpacityProperty, fade);
            };
            MouseEnter += (_, _) => _timeout.Stop();
            MouseLeave += (_, _) => _timeout.Start();
            Closed += (_, _) => _timeout.Stop();
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

        /// <summary>Shows it near the top middle of the monitor the full-screen app is on, without taking focus.</summary>
        public void ShowOver(IntPtr appWindow)
        {
            Show();
            UpdateLayout();
            var mon = appWindow != IntPtr.Zero ? System.Windows.Forms.Screen.FromHandle(appWindow).Bounds
                                               : System.Windows.Forms.Screen.PrimaryScreen.Bounds;
            Native.GetWindowRect(Handle, out var r);
            int w = r.Right - r.Left;
            SetWindowPos(Handle, new IntPtr(-1), mon.Left + (mon.Width - w) / 2, mon.Top + 24, 0, 0, 0x0001 | 0x0010 /*NOSIZE|NOACTIVATE*/);
            _timeout.Start();
        }
    }
}
