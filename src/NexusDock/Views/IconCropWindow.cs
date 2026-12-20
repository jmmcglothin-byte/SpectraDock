using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NexusDock.Services;

namespace NexusDock.Views
{
    internal sealed class IconCropWindow : Window
    {
        internal static string Folder => Path.Combine(Log.Folder, "Custom Icons");
        private string _file;
        private bool _saving;

        internal static async Task<string> PickAsync(Window owner, string path, bool animate)
        {
            var source = await Task.Run(() =>
            {
                if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\") || path.StartsWith("//"))
                    throw new InvalidDataException();
                using var input = File.OpenRead(path);
                if (input.Length < 12 || input.Length > 8 * 1024 * 1024) throw new InvalidDataException();
                byte[] bytes;
                if (path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
                {
                    var svg = AppCatalog.ReadArtwork(path);
                    var ratio = 1024 / Math.Max(svg.Width, svg.Height);
                    int w = Math.Max(1, (int)Math.Round(svg.Width * ratio));
                    int h = Math.Max(1, (int)Math.Round(svg.Height * ratio));
                    var visual = new DrawingVisual();
                    using (var context = visual.RenderOpen()) context.DrawImage(svg, new Rect(0, 0, w, h));
                    var raster = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                    raster.Render(visual);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(raster));
                    using var output = new MemoryStream();
                    encoder.Save(output);
                    bytes = output.ToArray();
                }
                else
                {
                    bytes = new byte[(int)input.Length];
                    input.ReadExactly(bytes);
                }
                var preview = WebpIcon.Import(new MemoryStream(bytes, false), false, null);
                return (bytes, preview);
            });
            if (!owner.IsLoaded) return null;
            var dialog = new IconCropWindow(source.bytes, source.preview, animate) { Owner = owner };
            return dialog.ShowDialog() == true ? dialog._file : null;
        }

        private IconCropWindow(byte[] original, WebpIcon.Artwork source, bool animate)
        {
            Title = "Crop icon";
            Width = 402;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.NoResize;
            Background = Ui.Panel;
            Foreground = Ui.Text;
            FontFamily = Ui.Font;
            ShowInTaskbar = false;
            SourceInitialized += (_, _) => Ui.Glass(this, false);
            Closing += (_, e) => e.Cancel = _saving;

            var root = new StackPanel { Margin = new Thickness(18) };
            Content = root;
            root.Children.Add(new TextBlock { Text = "Drag to position • Scroll to zoom", Foreground = Ui.Dim,
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 12) });

            const double side = 242;
            var mint = new SolidColorBrush(Color.FromRgb(95, 239, 211));
            var bitmap = AppCatalog.WebpFrame(source, 0);
            var checker = new DrawingGroup();
            using (var dc = checker.Open())
            {
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(27, 43, 51)), null, new Rect(0, 0, 20, 20));
                var light = new SolidColorBrush(Color.FromRgb(42, 59, 66));
                dc.DrawRectangle(light, null, new Rect(0, 0, 10, 10));
                dc.DrawRectangle(light, null, new Rect(10, 10, 10, 10));
            }
            var canvas = new Canvas { Width = side, Height = side, ClipToBounds = true, Cursor = Cursors.Hand,
                Background = new DrawingBrush(checker) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute,
                    Viewport = new Rect(0, 0, 20, 20) }};
            var image = new Image { Source = bitmap, Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            canvas.Children.Add(image);
            root.Children.Add(new Border { HorizontalAlignment = HorizontalAlignment.Center, Child = canvas,
                BorderBrush = mint, BorderThickness = new Thickness(1) });
            var fit = IconCrop.Fit;
            var fill = IconCrop.Fill(source.NativeWidth, source.NativeHeight);
            var crop = fit;
            var zoom = new Slider { Minimum = 1, Maximum = Math.Max(6, fill.Zoom), Value = 1,
                Style = (Style)FindResource("SettingsSlider"), Width = 180, VerticalAlignment = VerticalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(zoom, "Icon zoom");
            var percent = new TextBlock { Width = 55, TextAlignment = TextAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center, Foreground = mint };
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 10, 0, 5) };
            row.Children.Add(zoom);
            row.Children.Add(percent);
            root.Children.Add(row);
            void Draw(IconCrop next)
            {
                var (x, y, w, h) = next.Placement(source.NativeWidth, source.NativeHeight);
                crop = new IconCrop(next.Zoom, x + (w - 1) / 2, y + (h - 1) / 2);
                image.Width = side * w;
                image.Height = side * h;
                Canvas.SetLeft(image, side * x);
                Canvas.SetTop(image, side * y);
                percent.Text = next.Zoom.ToString("0%");
            }
            zoom.ValueChanged += (_, _) => Draw(crop with { Zoom = zoom.Value });
            canvas.MouseWheel += (_, e) => { zoom.Value *= e.Delta > 0 ? 1.1 : 1/1.1; e.Handled = true; };
            Point start = default;
            IconCrop initial = fit;
            canvas.MouseLeftButtonDown += (_, e) =>
            {
                start = e.GetPosition(canvas);
                initial = crop;
                canvas.CaptureMouse();
            };
            canvas.MouseMove += (_, e) =>
            {
                if (!canvas.IsMouseCaptured) return;
                var delta = e.GetPosition(canvas) - start;
                Draw(new IconCrop(initial.Zoom, initial.X + delta.X / side, initial.Y + delta.Y / side));
            };
            canvas.MouseLeftButtonUp += (_, _) => canvas.ReleaseMouseCapture();
            Draw(fit);
            var modes = new UniformGrid { Columns = 2, Width = side };
            var fitButton = Ui.Button("Fit");
            var fillButton = Ui.Button("Fill");
            fitButton.ToolTip = "Show the entire image with transparent padding";
            fillButton.ToolTip = "Cover the square and trim excess edges";
            fitButton.Click += (_, _) => { zoom.Value = fit.Zoom; Draw(fit); };
            fillButton.Click += (_, _) => { zoom.Value = fill.Zoom; Draw(fill); };
            modes.Children.Add(fitButton);
            modes.Children.Add(fillButton);
            root.Children.Add(modes);
            var note = new TextBlock { Foreground = Ui.Dim, FontSize = 12, TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 8, 0, 8),
                Text = "Saves a copy in SpectraDock’s Custom Icons folder. " +
                    (animate ? "The crop applies to every frame." : "Uses the first frame only.") };
            root.Children.Add(note);
            var footer = new UniformGrid { Columns = 2 };
            var cancel = Ui.Button("Cancel");
            cancel.IsCancel = true;
            var save = Ui.Button("Save icon", mint, mint);
            save.IsDefault = true;
            footer.Children.Add(cancel);
            footer.Children.Add(save);
            root.Children.Add(footer);
            save.Click += async (_, _) =>
            {
                if (_saving) return;
                _saving = true;
                root.IsEnabled = false;
                note.Text = "Saving icon…";
                try
                {
                    var selected = crop;
                    _file = await Task.Run(() => selected.Save(original, Folder, animate));
                }
                catch (Exception ex)
                {
                    Log.Error("Crop icon", ex);
                    note.Text = "Couldn’t save this icon. Try a smaller image or another file.";
                }
                finally { root.IsEnabled = true; _saving = false; }
                if (_file != null) DialogResult = true;
            };
        }
    }
}
