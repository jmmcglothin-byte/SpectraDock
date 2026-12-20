using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using NexusDock.Services;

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

        private void ShowIconOptions(FrameworkElement anchor,string path)
        {
            var popup=NewPopup(anchor);
            var panel=new StackPanel { MinWidth=215 };
            bool chosen=S.IconChoices.TryGetValue(path,out var file);
            void Add(string glyph,string title,Action action,bool active=false)
            {
                var row=MenuButton(active ? "\uE73E" : glyph,title);
                row.Click+=(_,_)=>{ popup.IsOpen=false; action(); };
                panel.Children.Add(row);
            }
            Add("\uE790","Use global settings",()=>{ S.IconChoices.Remove(path); RefreshArtwork(); },!chosen);
            Add("\uE777","Restore original icon",()=>{ S.IconChoices[path]=""; RefreshArtwork(); },chosen && string.IsNullOrEmpty(file));
            Add("\uE8B9","Replace icon…",()=>PickArtwork(path),!string.IsNullOrEmpty(file));
            popup.Child=PopupChrome(panel);
            popup.IsOpen=true;
        }

        private async void PickArtwork(string path)
        {
            var picker=new Microsoft.Win32.OpenFileDialog
            {
                Title="Choose artwork • WebP and PNG preferred",
                Filter="Icons and images|*.ico;*.png;*.webp;*.jpg;*.jpeg;*.svg|Preferred — WebP and PNG|*.webp;*.png|Simple SVG paths|*.svg"
            };
            if (picker.ShowDialog(this)!=true) return;
            var file=picker.FileName;
            try
            {
                if (System.IO.Path.GetExtension(file).ToLowerInvariant() is ".png" or ".webp" or ".jpg" or ".jpeg")
                {
                    file = await IconCropWindow.PickAsync(this, file, false);
                    if (file == null) return;
                }
                await Task.Run(()=>AppCatalog.ReadArtwork(file));
                S.IconChoices[path]=file;
                RefreshArtwork();
            }
            catch (Exception ex)
            {
                Log.Error("Select artwork",ex);
                Notify("Choose a local WebP, PNG, JPG, ICO or simple filled-path SVG with a viewBox, up to 8 MB.",true);
            }
        }
    }
}
