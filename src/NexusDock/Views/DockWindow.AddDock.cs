using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NexusDock.Models;
using NexusDock.Services;

namespace NexusDock.Views
{
    public partial class DockWindow
    {
        internal void AddToDock(IEnumerable<AppEntry> source, AppList destination = null)
        {
            AppEntry ResolveBookmark(AppEntry a)
            {
                if (Targets.IsWeb(a.Path)) return Bookmarks.Address(a.Path) == null ? null : a;
                if (!a.Path.EndsWith(".url", StringComparison.OrdinalIgnoreCase)) return a;
                if (Bookmarks.Shortcut(a.Path) is string address)
                    return new AppEntry { Path = address, Name = System.IO.Path.GetFileNameWithoutExtension(a.Path), OpenAsApp = true, Browser = Bookmarks.Primary };
                // Keep existing game launchers such as Steam Internet shortcuts as files.
                if (Bookmarks.IsGameShortcut(a.Path)) return a;
                return null;
            }
            var apps = source.Where(a => !string.IsNullOrWhiteSpace(a.Path)).Select(ResolveBookmark).Where(a => a != null)
                .DistinctBy(a => (a.Path, a.Args)).ToList();
            if (apps.Count == 0) { Notify("Choose a valid HTTP or HTTPS bookmark."); return; }
            bool targeted = destination != null;
            destination ??= S.Lists.Find(l => l.Id == S.ActiveList) ?? S.Lists.Find(l => l.Name == "Pinned");
            var dialog = new Window
            {
                Title = "Add to list",
                Width = 440, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                Background = Ui.Panel, Foreground = Ui.Text, FontFamily = Ui.Font,
                ShowInTaskbar = false, Topmost = true
            };
            dialog.SourceInitialized += (_, _) => Ui.Glass(dialog, false);
            var root = new StackPanel { Margin = new Thickness(20) };
            dialog.Content = root;
            var heading = LiveText(apps.Count == 1 ? EntryName(apps[0]) : $"Add {apps.Count} apps", 19);
            heading.FontWeight = FontWeights.SemiBold;
            root.Children.Add(heading);
            if (apps.Count > 1)
                root.Children.Add(LiveText(string.Join(", ", apps.Select(EntryName)), 13, Ui.Dim));

            var websites = apps.Where(a => Targets.IsWeb(a.Path)).ToList();
            bool appWindow = websites.Count > 0 && websites.All(a => a.OpenAsApp);
            if (websites.Count > 0)
            {
                var address = LiveText(string.Join(", ", websites.Select(a => new Uri(a.Path).Host).Distinct()), 13, Ui.Dim);
                address.ToolTip = string.Join(Environment.NewLine, websites.Select(a => a.Path));
                root.Children.Add(address);
                var mode = Ui.Switch(appWindow, enabled => appWindow = enabled,
                    websites.Count == 1 ? "Open in a dedicated app window" : "Open bookmarks in dedicated app windows");
                mode.Margin = new Thickness(0, 12, 0, 4);
                root.Children.Add(mode);
                var hint = LiveText("App windows use Edge, Chrome or Brave. Turn off for your default browser. Right-click a saved bookmark to change browsers.", 12, Ui.Dim);
                hint.TextWrapping = TextWrapping.Wrap;
                root.Children.Add(hint);
            }

            if (!targeted)
            {
                root.Children.Add(LiveText("Choose a list", 13, Ui.Dim));
                var picker = new ComboBox { ItemsSource = S.Lists, DisplayMemberPath = "Name",
                    SelectedItem = destination, Margin = new Thickness(0, 6, 0, 10) };
                if (destination == null && S.Lists.Count > 0) picker.SelectedIndex = 0;
                picker.SelectionChanged += (_, _) => destination = picker.SelectedItem as AppList;
                destination = picker.SelectedItem as AppList;
                if (S.Lists.Count > 0) root.Children.Add(picker);
                else root.Children.Add(LiveText("Your first list will be named Pinned.", 13, Ui.Dim));
                var hint = LiveText("After adding, right-click an icon in Apps and choose Create mini dock.", 12, Ui.Dim);
                hint.TextWrapping = TextWrapping.Wrap;
                root.Children.Add(hint);
            }
            var pin = Ui.Button(targeted ? "Add to " + destination.Name : "Add to list");
            pin.IsDefault = true;
            pin.Click += (_, _) => dialog.DialogResult = true;
            root.Children.Add(pin);
            var cancel = Ui.Button("Cancel");
            cancel.IsCancel = true;
            root.Children.Add(cancel);
            if (dialog.ShowDialog() != true) return;
            if (destination == null)
            {
                destination = new AppList { Name = "Pinned", IconKey = "General/Folder" };
                S.Lists.Add(destination);
            }
            foreach (var app in apps)
                if (!destination.Apps.Any(a => string.Equals(a.Path, app.Path, Targets.IsWeb(app.Path)
                    ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase) && a.Args == app.Args))
                    destination.Apps.Add(new AppEntry { Path = app.Path, Name = EntryName(app), Args = app.Args, OpenAsApp = Targets.IsWeb(app.Path) && appWindow, Browser = Targets.IsWeb(app.Path) && !appWindow ? Bookmarks.Default : app.Browser });

            if (targeted)
            {
                SaveSettings();
                if (destination.Id == S.ActiveList) RebuildApps();
            }
            else
            {
                // A direct pin to the main Apps module still shows the pinned list.
                SelectAppsList(destination.Id);
            }
            RebuildTabs();
            _settingsWindow?.EditGroup(destination.Id);
        }

        internal void EditMiniDock(AppEntry owner, AppList template = null)
        {
            var mini = S.CreateMiniDock(owner, template);
            if (mini == null) return;
            SaveSettings();
            RebuildApps();
            OpenSettings("Apps");
            _settingsWindow.EditGroup(mini.Id);
        }
    }
}
