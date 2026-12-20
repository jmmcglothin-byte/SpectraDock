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
            foreach (var app in VM.RunningApps) app.Icon=null;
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

        private void ChangeIcon(string name, string path, AppList mini = null)
        {
            var picker = new ChangeIconWindow(mini?.Name ?? name, mini != null) { Owner = this };
            if (picker.ShowDialog() != true) return;
            if (mini != null)
            {
                mini.LauncherIconPath = picker.Selection ?? "";
                SaveSettings();
                RebuildApps();
                _settingsWindow?.RefreshGroup(mini);
                return;
            }
            if (picker.Selection == null) S.IconChoices.Remove(path);
            else S.IconChoices[path] = picker.Selection;
            RefreshArtwork();
        }

        // Keep the All Apps list cheap. Only load an override for customized entries.
        private Image MenuIcon(string path, ImageSource fallback, int size)
        {
            var image = new Image { Source = fallback, Width = size, Height = size, Margin = new Thickness(0, 0, 10, 0) };
            if (!string.IsNullOrEmpty(path) && S.IconChoices.ContainsKey(path))
                image.Loaded += async (_, _) =>
                {
                    try { image.Source = await Task.Run(() => AppCatalog.DockIcon(path)) ?? fallback; }
                    catch (Exception ex) { Log.Error("App menu icon", ex); }
                };
            return image;
        }

        private void ShowTileMenu(FrameworkElement anchor, AppEntry app)
        {
            var popup = NewPopup(anchor);
            var panel = new StackPanel { MinWidth = 190 };
            var change = MenuButton("", "Change icon…");
            change.Click += (_, _) => { popup.IsOpen = false; ChangeIcon(EntryName(app), app.Path); };
            panel.Children.Add(change);
            popup.Child = PopupChrome(panel);
            popup.IsOpen = true;
        }
    }
}
