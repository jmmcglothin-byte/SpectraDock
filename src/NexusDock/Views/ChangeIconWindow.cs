using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using NexusDock.Services;

namespace NexusDock.Views
{
    internal sealed class ChangeIconWindow : Window
    {
        private readonly StackPanel _body = new() { Margin = new Thickness(20) };
        private readonly TextBlock _status = new() { Foreground = Ui.Danger, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(4, 5, 4, 5), Visibility = Visibility.Collapsed };
        private readonly bool _launcher;
        private readonly string _name;
        private readonly bool _globalOnly;
        private readonly string _existing;
        internal bool SetGlobal { get; private set; }
        private readonly Brush _mint = new SolidColorBrush(Color.FromRgb(114,242,219));
        private int _generation;
        // null selects global app rules, empty selects the original app image.
        // Cancellation is always represented by ShowDialog() != true.
        internal string Selection { get; private set; }

        internal ChangeIconWindow(string name, bool launcher, string existing = null, bool globalOnly = false)
        {
            _name = name;
            _existing = existing;
            SetGlobal = _globalOnly = globalOnly;
            _launcher = launcher;
            Title = "Change icon";
            Width = 440;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Ui.Panel;
            Foreground = Ui.Text;
            FontFamily = Ui.Font;
            ShowInTaskbar = false;
            UseLayoutRounding = true;
            Content = _body;
            SourceInitialized += (_, _) => Ui.Glass(this, false);
            Closed += (_, _) => _generation++;
            Choices();
        }

        private void Header(string title, string detail)
        {
            _generation++;
            _body.Children.Clear();
            _status.Visibility = Visibility.Collapsed;
            _body.Children.Add(new TextBlock { Text = title, FontSize = 21, FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(4,0,4,3) });
            _body.Children.Add(new TextBlock { Text = detail, Foreground = Ui.Dim, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4,0,4,12) });
        }

        private void Choose(string file)
        {
            if (!IsLoaded) return;
            Selection = file;
            DialogResult = true;
        }

        private void Error(Exception ex)
        {
            Log.Error("Change icon", ex);
            _status.Text = "Couldn’t load the icon. Choose another local file up to 8 MB.";
            _status.Visibility = Visibility.Visible;
        }

        private void Choices()
        {
            Header(_name, _globalOnly ? "Global app icon" : _launcher ? "Mini dock launcher" : "App icon");
            if (!_globalOnly)
                _body.Children.Add(Ui.Switch(SetGlobal, value => SetGlobal = value, "Set as global"));
            _body.Children.Add(new TextBlock { Text = _globalOnly
                ? "Applies to every copy of this app, replacing individual icon choices."
                : "Global replaces this app’s icon in every list and mini dock, including existing overrides.",
                Foreground = Ui.Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4,5,4,10), FontSize = 12 });
            void Option(string glyph, string title, string hint, Action action)
            {
                var b = Ui.Button("", Ui.Line);
                b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                b.Padding = new Thickness(14,12,14,12);
                var line = new DockPanel();
                line.Children.Add(new TextBlock { Text = glyph, FontFamily = Ui.Glyphs, FontSize = 19,
                    Foreground = _mint, VerticalAlignment = VerticalAlignment.Center, Width = 34 });
                var arrow = new TextBlock { Text = "›", FontSize = 21, Foreground = Ui.Dim, VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(arrow, Dock.Right);
                line.Children.Add(arrow);
                var labels = new StackPanel();
                labels.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 15 });
                labels.Children.Add(new TextBlock { Text = hint, Foreground = Ui.Dim, FontSize = 12,
                    Margin = new Thickness(0,3,5,0), TextWrapping = TextWrapping.Wrap });
                line.Children.Add(labels);
                b.Content = line;
                System.Windows.Automation.AutomationProperties.SetName(b, title + " — " + hint);
                b.Click += (_, _) => action();
                _body.Children.Add(b);
            }
            Option("\uE8B9", "SpectraDock Image", "Reuse an image saved in Custom Icons.", Gallery);
            Option("\uECA5", "Icon", "Browse Themes › Icons for Windows icon files (.ico).", () => Browse(true));
            Option("\uE790", "Custom", "Crop a new image. WebP and PNG preferred.", () => Browse(false));
            _body.Children.Add(_status);
            var footer = new WrapPanel { Margin = new Thickness(0,10,0,0) };
            if (!_globalOnly && !string.IsNullOrEmpty(_existing))
            {
                var promote = Ui.Button("Set current icon as global", _mint);
                promote.Click += (_, _) => { SetGlobal = true; Choose(_existing); };
                footer.Children.Add(promote);
            }
            if (!_launcher)
            {
                var auto = Ui.Button(_globalOnly ? "Reset default" : "Use global settings");
                auto.Click += (_, _) => { SetGlobal = _globalOnly; Choose(null); };
                footer.Children.Add(auto);
            }
            var reset = Ui.Button(_launcher ? "Use app icon" : "Restore original");
            reset.Click += (_, _) => { if (_launcher) SetGlobal = false; Choose(""); };
            footer.Children.Add(reset);
            var cancel = Ui.Button("Cancel");
            cancel.IsCancel = true;
            footer.Children.Add(cancel);
            _body.Children.Add(footer);
        }

        private async void Browse(bool icon)
        {
            var picker = new Microsoft.Win32.OpenFileDialog
            {
                Title = icon ? "Choose an icon" : "Choose an image to crop",
                Filter = icon ? "Windows icons only|*.ico" :
                    "Images|*.webp;*.png;*.gif;*.jpg;*.jpeg;*.svg|Preferred — WebP and PNG|*.webp;*.png|Simple SVG paths|*.svg"
            };
            try
            {
                if (icon)
                {
                    picker.InitialDirectory = IconCrop.ThemeFolder(Log.Folder);
                    picker.RestoreDirectory = true;
                }
                if (picker.ShowDialog(this) != true) return;
                _body.IsEnabled = false;
                var path = picker.FileName;
                if (icon)
                {
                    if (!await Task.Run(() => IconCrop.IsIconFile(path))) throw new InvalidDataException();
                    await Task.Run(() => AppCatalog.ReadArtwork(path));
                }
                else
                {
                    path = await IconCropWindow.PickAsync(this, path, true);
                    if (path == null) return;
                }
                Choose(path);
            }
            catch (Exception ex) { Error(ex); }
            finally { _body.IsEnabled = true; }
        }

        private async void Gallery()
        {
            Header("SpectraDock Image", "Choose a saved image for " + _name + ".");
            int request = _generation;
            var grid = new UniformGrid { Columns = 4, Rows = 3, Height = 270 };
            var bar = new DockPanel { Margin = new Thickness(0,8,0,0) };
            var back = Ui.Button("‹  Back");
            back.Click += (_, _) => Choices();
            bar.Children.Add(back);
            var folder = Ui.Button("Open folder");
            folder.Click += (_, _) =>
            {
                try
                {
                    var dir = Directory.CreateDirectory(IconCropWindow.Folder);
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dir.FullName) { UseShellExecute = true });
                }
                catch (Exception ex) { Error(ex); }
            };
            bar.Children.Add(folder);
            var next = Ui.Button("›");
            var prev = Ui.Button("‹");
            next.ToolTip = "Next page";
            prev.ToolTip = "Previous page";
            next.IsEnabled = prev.IsEnabled = false;
            DockPanel.SetDock(next, Dock.Right);
            DockPanel.SetDock(prev, Dock.Right);
            bar.Children.Add(next);
            bar.Children.Add(prev);
            var page = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            bar.Children.Add(page);
            _body.Children.Add(grid);
            _body.Children.Add(_status);
            _body.Children.Add(bar);
            try
            {
                string[] files = await Task.Run(() => IconCrop.SavedFiles(IconCropWindow.Folder));
                if (request != _generation) return;
                if (files.Length == 0)
                {
                    grid.Visibility = Visibility.Collapsed;
                    var create = Ui.Button("No saved images yet • Create a custom icon…", _mint);
                    create.Click += (_, _) => Browse(false);
                    _body.Children.Insert(2, create);
                    return;
                }
                int index = 0;
                async void RenderPage(int number)
                {
                    int ticket = ++_generation;
                    index = number;
                    grid.Children.Clear();
                    prev.IsEnabled = index > 0;
                    next.IsEnabled = (index + 1) * 12 < files.Length;
                    page.Text = $"{index + 1} / {(files.Length + 11) / 12}";
                    foreach (var file in files.Skip(index * 12).Take(12))
                    {
                        var tile = Ui.Button("");
                        tile.Padding = new Thickness(6);
                        tile.ToolTip = Path.GetFileName(file);
                        tile.IsEnabled = false;
                        grid.Children.Add(tile);
                        try
                        {
                            var art = await Task.Run(() => AppCatalog.ReadArtwork(file));
                            if (ticket != _generation) return;
                            tile.Content = new Image { Source = art, Width = 60, Height = 60, Stretch = Stretch.Uniform };
                            tile.IsEnabled = true;
                            tile.Click += (_, _) => Choose(file);
                            System.Windows.Automation.AutomationProperties.SetName(tile, Path.GetFileName(file));
                        }
                        catch (Exception)
                        {
                            if (ticket != _generation) return;
                            tile.Content = "Unavailable";
                        }
                    }
                }
                prev.Click += (_, _) => RenderPage(index - 1);
                next.Click += (_, _) => RenderPage(index + 1);
                RenderPage(0);
            }
            catch (Exception ex) { if (request == _generation) Error(ex); }
        }
    }
}
