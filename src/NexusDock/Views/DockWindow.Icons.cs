using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using NexusDock.Services;
using NexusDock.Models;
using System.Windows.Media;

namespace NexusDock.Views
{
    public partial class DockWindow
    {
        internal void RefreshArtwork()
        {
            AppCatalog.ConfigureIcons(S);
            SaveSettings();
            CloseLiveDock();
            VM.RunningApps.Clear();
            _ = RefreshRunningAppsAsync();
            RebuildTabs();
            RebuildApps();
        }

        internal async void ClearArtwork()
        {
            try
            {
                await Task.Run(AppCatalog.ClearEnhanced);
                AppCatalog.ClearIconCache();
                RefreshArtwork();
                Notify("Icon cache cleared. Visible icons are being refreshed.");
            }
            catch (Exception ex)
            {
                Log.Error("Clear icon cache",ex);
                Notify("Some cached icons could not be removed.",true);
            }
        }

        internal void ChangeIcon(string name, string path, AppEntry entry = null, Window parent = null)
        {
            var mini = entry?.MiniDock;
            string existing = mini?.LauncherIconPath ?? entry?.LocalIcon;
            if (existing == null) S.IconChoices.TryGetValue(path, out existing);
            var picker = new ChangeIconWindow(mini?.Name ?? name, mini != null, existing) { Owner = parent ?? this };
            if (picker.ShowDialog() != true) return;
            if (picker.SetGlobal)
                AppIconRules.Apply(S, AppCatalog.GlobalKey(path), picker.Selection, AppCatalog.ResolveTarget);
            else if (mini != null)
                mini.LauncherIconPath = picker.Selection ?? "";
            else if (entry != null)
            {
                entry.LocalIcon = picker.Selection;
                if (picker.Selection == null) S.IconChoices.Remove(path);
            }
            else if (picker.Selection == null) S.IconChoices.Remove(path);
            else S.IconChoices[path] = picker.Selection;
            RefreshArtwork();
            _settingsWindow?.RefreshIconSettings();
        }

        // Keep the All Apps list cheap. Only load an override for customized entries.
        private Image MenuIcon(string path, ImageSource fallback, int size)
        {
            var image = new Image { Source = fallback, Width = size, Height = size, Margin = new Thickness(0, 0, 10, 0) };
            if (!string.IsNullOrEmpty(path) && (S.IconChoices.ContainsKey(path) || S.GlobalIcons.Count > 0))
                image.Loaded += async (_, _) =>
                {
                    try
                    {
                        var selected = await Task.Run(() => AppCatalog.Choice(path) != null ? AppCatalog.DockIcon(path) : null);
                        if (selected != null) image.Source = selected;
                    }
                    catch (Exception ex) { Log.Error("App menu icon", ex); }
                };
            return image;
        }

        private void ShowTileMenu(FrameworkElement anchor, AppEntry app)
        {
            var popup = NewPopup(anchor);
            var panel = new StackPanel { MinWidth = 190 };
            var change = MenuButton("", "Change icon…");
            change.Click += (_, _) => { popup.IsOpen = false; ChangeIcon(EntryName(app), app.Path, app); };
            panel.Children.Add(change);
            popup.Child = PopupChrome(panel);
            popup.IsOpen = true;
        }
    }
}
