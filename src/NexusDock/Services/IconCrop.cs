using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace NexusDock.Services
{
    // All offsets use fractions of the crop square, independent of window DPI.
    internal readonly record struct IconCrop(double Zoom, double X, double Y)
    {
        internal static string ThemeFolder(string root) =>
            Directory.CreateDirectory(Path.Combine(root, "Themes", "Icons")).FullName;

        internal static string[] SavedFiles(string directory) =>
            Directory.CreateDirectory(directory).EnumerateFiles()
                .Where(f => f.Extension.ToLowerInvariant() is ".png" or ".webp")
                .OrderByDescending(f => f.LastWriteTimeUtc).ThenBy(f => f.Name)
                .Select(f => f.FullName).ToArray();

        internal static bool IsIconFile(string path)
        {
            if (!path.EndsWith(".ico", StringComparison.OrdinalIgnoreCase) ||
                !Path.IsPathFullyQualified(path) || path.StartsWith(@"\\") || path.StartsWith("//")) return false;
            using var stream = File.OpenRead(path);
            if (stream.Length < 22 || stream.Length > 8388608) return false;
            using var reader = new BinaryReader(stream);
            if (reader.ReadUInt16() != 0 || reader.ReadUInt16() != 1) return false;
            int count = reader.ReadUInt16();
            return count > 0 && stream.Length >= 6 + 16 * count;
        }

        internal static IconCrop Fit => new(1, 0, 0);
        internal static IconCrop Fill(int width, int height) =>
            new((double)Math.Max(width, height) / Math.Min(width, height), 0, 0);

        internal (double Left, double Top, double Width, double Height) Placement(int width, int height)
        {
            double scale = Zoom / Math.Max(width, height);
            double w = width * scale, h = height * scale;
            double dx = Math.Abs(w - 1) * .5, dy = Math.Abs(h - 1) * .5;
            return ((1 - w) * .5 + Math.Clamp(X, -dx, dx),
                    (1 - h) * .5 + Math.Clamp(Y, -dy, dy), w, h);
        }

        internal byte[] Render(SKBitmap source, int edge)
        {
            var (x, y, w, h) = Placement(source.Width, source.Height);
            using var output = new SKBitmap(edge, edge, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var image = SKImage.FromBitmap(source);
            using var canvas = new SKCanvas(output);
            canvas.Clear(SKColors.Transparent);
            var rect = SKRect.Create((float)(x * edge), (float)(y * edge), (float)(w * edge), (float)(h * edge));
            canvas.DrawImage(image, rect, new SKSamplingOptions(SKFilterMode.Linear));
            canvas.Flush();
            return output.Bytes;
        }

        // Encode independent, fully composited frames. ANMF no-blend replaces
        // the previous frame including transparent areas. Keep timing and loop.
        internal static byte[] Encode(WebpIcon.Artwork art)
        {
            bool animated = art.Pixels.Length > 1;
            using var output = new MemoryStream();
            using var writer = new BinaryWriter(output, Encoding.ASCII, true);
            void U24(int value)
            {
                writer.Write((byte)value);
                writer.Write((ushort)(value >> 8));
            }
            if (animated)
            {
                writer.Write("RIFF"u8); writer.Write(0); writer.Write("WEBP"u8);
                writer.Write("VP8X"u8); writer.Write(10); writer.Write(0x12);
                U24(art.Width - 1); U24(art.Height - 1);
                writer.Write("ANIM"u8); writer.Write(6); writer.Write(0); writer.Write((ushort)0);
            }
            using var bitmap = new SKBitmap(art.Width, art.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            for (int i = 0; i < art.Pixels.Length; i++)
            {
                Marshal.Copy(art.Pixels[i], 0, bitmap.GetPixels(), art.Pixels[i].Length);
                bitmap.NotifyPixelsChanged();
                using var image = SKImage.FromBitmap(bitmap);
                using var encoded = image.Encode(animated ? SKEncodedImageFormat.Webp : SKEncodedImageFormat.Png, 100)
                    ?? throw new InvalidDataException();
                if (!animated) return encoded.ToArray();
                var bytes = encoded.AsSpan();
                if (bytes.Length < 20 || !bytes.Slice(12, 4).SequenceEqual("VP8L"u8)) throw new InvalidDataException();
                writer.Write("ANMF"u8); writer.Write(16 + bytes.Length - 12);
                U24(0); U24(0); U24(art.Width - 1); U24(art.Height - 1);
                U24(Math.Clamp(art.Delays[i], 67, 0xffffff)); writer.Write((byte)2);
                writer.Write(bytes[12..]);
                if (output.Length > 8 * 1024 * 1024) throw new InvalidDataException();
            }
            output.Position = 4;
            writer.Write((int)output.Length - 8);
            return output.ToArray();
        }

        internal string Save(byte[] original, string directory, bool animate)
        {
            var cropped = WebpIcon.Import(new MemoryStream(original, false), animate, this);
            var bytes = Encode(cropped);
            // Verify the encoded result before publishing or changing any setting.
            var check = WebpIcon.Import(new MemoryStream(bytes, false), animate, null);
            if (check.Pixels.Length != cropped.Pixels.Length) throw new InvalidDataException();
            Directory.CreateDirectory(directory);
            string name = "Icon-" + Guid.NewGuid().ToString("N") + (cropped.Pixels.Length == 1 ? ".png" : ".webp");
            string file = Path.Combine(directory, name);
            string temp = file + ".tmp";
            try
            {
                File.WriteAllBytes(temp, bytes);
                File.Move(temp, file);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
            return file;
        }
    }
}
