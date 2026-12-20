using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NexusDock.Services;
using Gdi = System.Drawing;
using Imaging = System.Drawing.Imaging;

namespace NexusDock.Controls
{
    // The custom artwork belongs to one list entry. Never change AppCatalog's
    // application-wide icon or feed frames through the automatic tracing filter.
    public sealed class MiniDockImage : Image
    {
        public static readonly DependencyProperty FallbackProperty = DependencyProperty.Register(
            nameof(Fallback), typeof(ImageSource), typeof(MiniDockImage),
            new PropertyMetadata(null, (d, e) =>
            {
                var image = (MiniDockImage)d;
                if (image._frames == null) image.Source = (ImageSource)e.NewValue;
            }));

        public ImageSource Fallback
        {
            get => (ImageSource)GetValue(FallbackProperty);
            set => SetValue(FallbackProperty, value);
        }

        private sealed record Frames(BitmapSource[] Images, int[] Delays)
        {
            public long Bytes => Images.Sum(f => (long)f.PixelWidth * f.PixelHeight * 4);
        }

        private static readonly Lazy<Frames> MistAnimation = new(() => LoadMist(true));
        private static readonly Lazy<Frames> MistStill = new(() => LoadMist(false));
        private static Frames LoadMist(bool play)
        {
            using var input = AppIconRules.OpenMist();
            var art = WebpIcon.Decode(input, play);
            return new Frames(Enumerable.Range(0, art.Pixels.Length).Select(i => AppCatalog.WebpFrame(art, i)).ToArray(), art.Delays);
        }

        private static readonly LinkedList<(string File, long Stamp, bool Play, Frames Data)> Cache = new();
        private static long _bytes;
        private DispatcherTimer _timer;
        private Frames _frames;
        private int _index, _request;

        public MiniDockImage()
        {
            IsVisibleChanged += (_, _) => UpdatePlayback();
            Loaded += (_, _) => UpdatePlayback();
            Unloaded += (_, _) => _timer?.Stop();
        }

        private void UpdatePlayback()
        {
            if (!IsLoaded || !IsVisible || _frames == null || _frames.Images.Length < 2 ||
                !SystemParameters.ClientAreaAnimation)
            {
                _timer?.Stop();
                return;
            }
            if (_timer == null)
            {
                _timer = new DispatcherTimer(DispatcherPriority.Background);
                _timer.Tick += (_, _) =>
                {
                    if (_frames == null || !IsVisible || !SystemParameters.ClientAreaAnimation)
                    {
                        _timer.Stop();
                        return;
                    }
                    _index = (_index + 1) % _frames.Images.Length;
                    Source = _frames.Images[_index];
                    _timer.Interval = TimeSpan.FromMilliseconds(_frames.Delays[_index]);
                };
            }
            _timer.Interval = TimeSpan.FromMilliseconds(_frames.Delays[_index]);
            _timer.Start();
        }

        internal async Task<bool> DisplayAsync(string file, bool play)
        {
            int request = ++_request;
            _timer?.Stop();
            _frames = null;
            Source = Fallback;
            if (string.IsNullOrEmpty(file)) return true;
            play &= SystemParameters.ClientAreaAnimation;
            try
            {
                var frames = await Task.Run(() => Read(file, play));
                if (request != _request) return false;
                _frames = frames;
                _index = 0;
                Source = frames.Images[0];
                UpdatePlayback();
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("Mini dock icon", ex);
                return false;
            }
        }

        // Serial background decoding bounds temporary GDI+ memory. The UI
        // thread only swaps frozen frame references and never waits on this lock.
        private static Frames Read(string file, bool play)
        {
            if (file == AppIconRules.Mist) return play ? MistAnimation.Value : MistStill.Value;
            if (!Path.IsPathFullyQualified(file) || file.StartsWith(@"\\") || file.StartsWith("//"))
                throw new InvalidDataException();
            var info = new FileInfo(file);
            if (!info.Exists || info.Length > 8 * 1024 * 1024) throw new InvalidDataException();
            string ext = info.Extension.ToLowerInvariant();
            if (ext is not (".png" or ".gif" or ".webp" or ".ico")) throw new InvalidDataException();
            play &= ext is ".gif" or ".webp";
            long stamp = info.LastWriteTimeUtc.Ticks;
            lock (Cache)
            {
                for (var node = Cache.First; node != null; node = node.Next)
                {
                    var hit = node.Value;
                    if (hit.File != file || hit.Stamp != stamp || hit.Play != play) continue;
                    Cache.Remove(node);
                    Cache.AddFirst(node);
                    return hit.Data;
                }
                Frames data;
                if (ext is ".png" or ".ico")
                {
                    var png = (BitmapSource)AppCatalog.ReadArtwork(file);
                    data = new Frames(new[] { png }, Array.Empty<int>());
                }
                else if (ext == ".webp")
                {
                    using var input = File.OpenRead(file);
                    var webp = WebpIcon.Decode(input, play);
                    var frames = new BitmapSource[webp.Pixels.Length];
                    for (int i = 0; i < frames.Length; i++)
                        frames[i] = AppCatalog.WebpFrame(webp, i);
                    data = new Frames(frames, webp.Delays);
                }
                else data = DecodeGif(file, play);
                Cache.AddFirst((file, stamp, play, data));
                _bytes += data.Bytes;
                while (_bytes > 16 * 1024 * 1024 && Cache.Last != null)
                {
                    _bytes -= Cache.Last.Value.Data.Bytes;
                    Cache.RemoveLast();
                }
                return data;
            }
        }

        private static Frames DecodeGif(string file, bool play)
        {
            using var stream = File.OpenRead(file);
            Span<byte> header = stackalloc byte[10];
            stream.ReadExactly(header);
            if (!(header.StartsWith("GIF87a"u8) || header.StartsWith("GIF89a"u8))) throw new InvalidDataException();
            int width = header[6] + 256 * header[7], height = header[8] + 256 * header[9];
            if (width < 1 || height < 1 || width > 2048 || height > 2048) throw new InvalidDataException();
            stream.Position = 0;
            using var gif = Gdi.Image.FromStream(stream);
            int total = gif.GetFrameCount(Imaging.FrameDimension.Time);
            if (total < 1 || total > 240 || (long)width * height * total > 64000000)
                throw new InvalidDataException();
            int count = play ? total : 1;
            // Bound active animation buffers to 4 MiB each, including long loops.
            int edge = Math.Min(192, (int)Math.Sqrt(1048576.0 / count));
            double scale = Math.Min(1, (double)edge / Math.Max(width, height));
            int w = Math.Max(1, (int)(width * scale)), h = Math.Max(1, (int)(height * scale));
            var frames = new BitmapSource[count];
            var delays = new int[count];
            var timing = gif.PropertyIdList.Contains(0x5100) ? gif.GetPropertyItem(0x5100)?.Value : null;
            using var bitmap = new Gdi.Bitmap(w, h, Imaging.PixelFormat.Format32bppPArgb);
            for (int i = 0; i < count; i++)
            {
                if (count > 1) gif.SelectActiveFrame(Imaging.FrameDimension.Time, i);
                using (var graphics = Gdi.Graphics.FromImage(bitmap))
                {
                    graphics.Clear(Gdi.Color.Transparent);
                    graphics.InterpolationMode = Gdi.Drawing2D.InterpolationMode.HighQualityBicubic;
                    graphics.DrawImage(gif, new Gdi.Rectangle(0, 0, w, h), 0, 0, width, height, Gdi.GraphicsUnit.Pixel);
                }
                var data = bitmap.LockBits(new Gdi.Rectangle(0, 0, w, h), Imaging.ImageLockMode.ReadOnly, bitmap.PixelFormat);
                try
                {
                    var frame = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null,
                        data.Scan0, data.Stride * h, data.Stride);
                    frame.Freeze();
                    frames[i] = frame;
                }
                finally { bitmap.UnlockBits(data); }
                int ticks = timing != null && timing.Length >= (i+1)*4 ? BitConverter.ToInt32(timing, i*4) : 10;
                delays[i] = Math.Max(67, Math.Clamp(ticks, 1, 65535) * 10);
            }
            return new Frames(frames, delays);
        }
    }
}
