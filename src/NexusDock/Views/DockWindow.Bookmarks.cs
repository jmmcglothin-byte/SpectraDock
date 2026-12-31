using System;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using NexusDock.Interop;
using System.Windows;
using System.Windows.Controls;
using NexusDock.Models;
using NexusDock.Services;

namespace NexusDock.Views
{
    public partial class DockWindow
    {
        private sealed class WebWindow
        {
            public AppList Group;
            public AppEntry Bookmark;
            public string Primary;
            public Process Process;
            public IntPtr Handle;
            public long Started = Environment.TickCount64;
            public Bookmarks.ExitWatch Watch = new();
        }

        private readonly List<WebWindow> _webWindows = new();

        [DllImport("user32.dll", EntryPoint = "PostMessageW")]
        private static extern bool RequestWebClose(IntPtr handle, uint message, IntPtr wParam, IntPtr lParam);

        private AppList CompanionGroup(AppEntry entry) => S.AllGroups().FirstOrDefault(g =>
            g.Apps.Contains(entry) && g.Primary() is AppEntry main && main != entry && !Targets.IsWeb(main.Path));

        private void CheckWebWindows(HashSet<string> running)
        {
            for (int i = _webWindows.Count - 1; i >= 0; i--)
            {
                var web = _webWindows[i];
                bool keep = false;
                try
                {
                    if (web.Process.HasExited || !web.Bookmark.CloseWithPrimary ||
                        !S.AllGroups().Contains(web.Group) || !web.Group.Apps.Contains(web.Bookmark) ||
                        web.Group.Primary()?.Path != web.Primary) continue;
                    long now = Environment.TickCount64;
                    if (web.Handle == IntPtr.Zero)
                    {
                        web.Process.Refresh();
                        var candidate = web.Process.MainWindowHandle;
                        if (candidate == IntPtr.Zero || Native.ClassOf(candidate) != "Chrome_WidgetWin_1")
                        {
                            keep = now - web.Started < 30000;
                            continue;
                        }
                        web.Handle = candidate;
                    }
                    Native.GetWindowThreadProcessId(web.Handle, out uint owner);
                    if (owner != web.Process.Id || Native.ClassOf(web.Handle) != "Chrome_WidgetWin_1") continue;
                    if (web.Watch.ShouldClose(running.Any(exe => MatchesPrimary(web.Primary, exe)), now))
                    {
                        // A normal close request to this one window only. Respect browser prompts.
                        if (!web.Process.HasExited)
                            RequestWebClose(web.Handle, 0x0010, IntPtr.Zero, IntPtr.Zero);
                    }
                    else keep = true;
                }
                catch (Exception ex) { Log.Error("Bookmark tracking stopped", ex); }
                finally
                {
                    if (!keep) { web.Process.Dispose(); _webWindows.RemoveAt(i); }
                }
            }
        }

        private bool LaunchEntry(AppEntry entry, bool? appOverride = null)
        {
            bool app = appOverride ?? entry.OpenAsApp;
            string browser = appOverride == false ? Bookmarks.Default : entry.Browser;
            if (app && entry.CloseWithPrimary && Targets.IsWeb(entry.Path) && CompanionGroup(entry) is AppList group)
            {
                try
                {
                    var request = Bookmarks.Request(entry.Path, browser, S.PrimaryBrowser, true, Bookmarks.Installed());
                    Bookmarks.Isolate(request, group.Id, entry.Path);
                    var process = Process.Start(request);
                    if (process == null) return false;
                    _webWindows.Add(new WebWindow { Group = group, Primary = group.Primary().Path,
                        Bookmark = entry, Process = process });
                    return true;
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Could not open the bookmark. " + ex.Message, "SpectraDock");
                    return false;
                }
            }
            if (IsMissing(entry)) return LaunchMissing(entry);
            return AppCatalog.TryLaunch(entry.Path, entry.Args, openAsApp: app, browser: browser, primaryBrowser: S.PrimaryBrowser);
        }

        private void OpenBookmark(AppEntry entry, bool asApp)
        {
            if (LaunchEntry(entry, asApp)) CountLaunch(entry.Path);
        }

        private void ShowBookmarkMenu(FrameworkElement anchor, AppEntry entry)
        {
            var menu = NewPopup(anchor);
            var panel = new StackPanel { MinWidth = 215, MaxWidth = 310 };
            var title = LiveText(EntryName(entry), 13, PopDim);
            title.Margin = new Thickness(10, 6, 10, 4);
            panel.Children.Add(title);
            void Item(string icon, string label, Action action)
            {
                var button = MenuButton(icon, label);
                button.Click += (_, _) => { menu.IsOpen = false; action(); };
                panel.Children.Add(button);
            }
            Item("\uE8A7", "Open as an app", () => OpenBookmark(entry, true));
            Item("\uE774", "Open in default browser", () => OpenBookmark(entry, false));
            Item("\uE713", "Always open with…", () => EditBookmark(entry));
            Item("", "Change icon…", () => ChangeIcon(EntryName(entry), entry.Path, entry));
            menu.Child = PopupChrome(panel);
            menu.IsOpen = true;
        }

        internal bool EditBookmark(AppEntry entry)
        {
            var dialog = new Window
            {
                Title = "Always open with", Topmost = true, Width = 395, SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterScreen, ResizeMode = ResizeMode.NoResize,
                Background = Ui.Panel, Foreground = Ui.Text, FontFamily = Ui.Font, ShowInTaskbar = false
            };
            dialog.SourceInitialized += (_, _) => Ui.Glass(dialog, false);
            var root = new StackPanel { Margin = new Thickness(18) };
            dialog.Content = root;
            root.Children.Add(LiveText(EntryName(entry), 18));
            var address = LiveText(entry.Path, 12, Ui.Dim);
            address.ToolTip = entry.Path;
            root.Children.Add(address);

            var browsers = Bookmarks.Installed();
            string choice = entry.Browser;
            var choices = new WrapPanel { Margin = new Thickness(0, 12, 0, 8) };
            root.Children.Add(choices);
            var note = LiveText("", 12, Ui.Dim);
            note.TextWrapping = TextWrapping.Wrap;
            note.Margin = new Thickness(0, 8, 0, 12);
            var save = Ui.Button("Save");
            save.IsDefault = true;
            var companion = CompanionGroup(entry);
            var close = Ui.Switch(entry.CloseWithPrimary, _ => { }, "Close when primary app closes");
            close.Margin = new Thickness(0, 10, 0, 0);
            System.Windows.Controls.Primitives.ToggleButton mode = null;
            mode = Ui.Switch(entry.OpenAsApp, _ => Refresh(), "Open in a dedicated app window");
            root.Children.Add(mode);
            root.Children.Add(close);
            root.Children.Add(note);

            void Refresh()
            {
                foreach (Button item in choices.Children)
                {
                    bool active = (string)item.Tag == choice;
                    item.BorderBrush = active ? VM.PrimaryBrush : Ui.Line;
                    item.Content = (active ? "✓ " : "") + item.Tag;
                }
                var resolved = Bookmarks.Resolve(choice, S.PrimaryBrowser, false, browsers.Keys);
                bool available = resolved == Bookmarks.Default || (resolved != null && browsers.ContainsKey(resolved));
                save.IsEnabled = available;
                mode.IsEnabled = available && Bookmarks.SupportsApp(resolved);
                mode.Opacity = mode.IsEnabled ? 1 : .5;
                close.IsEnabled = companion != null && mode.IsEnabled && mode.IsChecked == true;
                close.Opacity = close.IsEnabled ? 1 : .5;
                note.Text = !available ? "This browser is unavailable. Choose another browser."
                    : "Clicks and Launch all use " + resolved + ". " +
                        (mode.IsEnabled ? "Turn on app mode for a separate window." :
                        "Choose Edge, Chrome or Brave for an app window.");
                note.Text += companion == null ? " Auto-close needs a different desktop app as primary."
                    : !close.IsEnabled ? " Enable an app window to use auto-close."
                    : " Auto-close follows " + EntryName(companion.Primary()) + " from the next launch. It uses a separate browser profile and may require sign-in.";
            }

            foreach (string browser in new[] { Bookmarks.Primary, Bookmarks.Default }.Concat(browsers.Keys))
            {
                var item = Ui.Button(browser);
                item.Tag = browser;
                item.Padding = new Thickness(9, 5, 9, 5);
                item.Click += (_, _) => { choice = browser; Refresh(); };
                choices.Children.Add(item);
            }
            Refresh();
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = Ui.Button("Cancel");
            cancel.IsCancel = true;
            save.Click += (_, _) => dialog.DialogResult = true;
            actions.Children.Add(cancel);
            actions.Children.Add(save);
            root.Children.Add(actions);
            if (dialog.ShowDialog() != true) return false;
            entry.Browser = choice;
            entry.OpenAsApp = mode.IsEnabled && mode.IsChecked == true;
            entry.CloseWithPrimary = close.IsEnabled && close.IsChecked == true;
            SaveSettings();
            return true;
        }
    }
}
