using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NexusDock.Controls;
using NexusDock.Models;
using NexusDock.Services;

namespace NexusDock.Views
{
    public partial class SettingsWindow
    {
        private void LauncherPicker(StackPanel stack, AppList mini, AppEntry owner)
        {
            var panel = new DockPanel { Margin = new Thickness(0, 14, 0, 4) };
            var preview = new MiniDockImage { Width = 56, Height = 56, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(preview, BitmapScalingMode.HighQuality);
            panel.Children.Add(new Border
            {
                Child = preview, Padding = new Thickness(10), CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(25, 255, 255, 255)),
                BorderBrush = Ui.Line, BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center
            });
            var body = new StackPanel();
            panel.Children.Add(body);
            body.Children.Add(new TextBlock { Text = "Launcher icon", Foreground = Mint, FontWeight = FontWeights.SemiBold });
            body.Children.Add(Reason("WebP and PNG preferred. GIF also supported. Cropped copies are saved in Custom Icons."));
            var buttons = new WrapPanel();
            var pick = Ui.Button("Choose and crop…");
            var reset = Ui.Button("Use app icon");
            buttons.Children.Add(pick);
            buttons.Children.Add(reset);
            body.Children.Add(buttons);
            var status = Reason("");
            body.Children.Add(status);
            stack.Children.Add(panel);

            async Task Show(string file, bool commit)
            {
                pick.IsEnabled = reset.IsEnabled = false;
                status.Text = "Loading icon…";
                bool loaded = await preview.DisplayAsync(file, S.AnimateMiniDockGifs);
                if (_localDock != mini) return;
                if (loaded && commit)
                {
                    mini.LauncherIconPath = file;
                    _dock.SaveSettings();
                    _dock.RebuildApps();
                }
                if (!loaded && commit)
                    await preview.DisplayAsync(mini.LauncherIconPath, S.AnimateMiniDockGifs);
                bool custom = !string.IsNullOrWhiteSpace(mini.LauncherIconPath);
                status.ToolTip = custom ? mini.LauncherIconPath : null;
                status.Text = !loaded
                    ? commit ? "Couldn’t use that file. Choose a smaller local WebP, PNG or GIF (up to 8 MB and 240 frames)."
                             : "Icon unavailable. Using the app icon until you choose another file."
                    : custom ? System.IO.Path.GetFileName(file) : "Using the app or bookmark icon";
                pick.IsEnabled = true;
                reset.IsEnabled = custom;
            }
            async Task LoadFallback()
            {
                try { preview.Fallback = await Task.Run(() => AppCatalog.DockIcon(owner.Path)); }
                catch (Exception ex) { Log.Error("Mini dock preview", ex); }
            }

            pick.Click += async (_, _) =>
            {
                var picker = new Microsoft.Win32.OpenFileDialog
                {
                    Title = "Choose a launcher icon for " + mini.Name,
                    Filter = "Launcher icons|*.webp;*.png;*.gif|Preferred — WebP and PNG|*.webp;*.png|GIF images|*.gif"
                };
                if (picker.ShowDialog(this) != true) return;
                try
                {
                    var saved = await IconCropWindow.PickAsync(this, picker.FileName, true);
                    if (saved != null && _localDock == mini) await Show(saved, true);
                }
                catch (Exception ex)
                {
                    Log.Error("Mini dock icon import", ex);
                    status.Text = "Couldn’t open that image. Choose a local WebP, PNG or GIF up to 8 MB and 240 frames.";
                }
            };
            reset.Click += async (_, _) => await Show("", true);
            _ = LoadFallback();
            _ = Show(mini.LauncherIconPath, false);
        }
    }
}
