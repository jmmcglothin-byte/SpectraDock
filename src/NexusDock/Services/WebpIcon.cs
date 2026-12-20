using System;
using System.IO;
using SkiaSharp;

namespace NexusDock.Services
{
    internal static class WebpIcon
    {
        // Return premultiplied BGRA so WPF can display transparent edges directly.
        internal sealed record Artwork(int Width, int Height, byte[][] Pixels, int[] Delays, int NativeWidth, int NativeHeight);

        internal static Artwork Decode(Stream stream, bool animate)
        {
            if (stream.Length < 12 || stream.Length > 8 * 1024 * 1024) throw new InvalidDataException();
            Span<byte> header = stackalloc byte[12];
            stream.ReadExactly(header);
            if (!header[..4].SequenceEqual("RIFF"u8) || !header[8..].SequenceEqual("WEBP"u8))
                throw new InvalidDataException();
            stream.Position = 0;
            return Import(stream, animate, null, true);
        }

        internal static Artwork Import(Stream stream, bool animate, IconCrop? crop, bool webpOnly = false)
        {
            using var codec = SKCodec.Create(stream) ?? throw new InvalidDataException();
            if (codec.EncodedFormat != SKEncodedImageFormat.Webp && (webpOnly ||
                codec.EncodedFormat is not (SKEncodedImageFormat.Gif or SKEncodedImageFormat.Png or SKEncodedImageFormat.Jpeg)))
                throw new InvalidDataException();
            int width = codec.Info.Width, height = codec.Info.Height;
            int total = Math.Max(1, codec.FrameCount);
            int limit = total == 1 ? 4096 : 2048;
            if (width < 1 || height < 1 || width > limit || height > limit ||
                total > 240 || (long)width * height * total > 64000000) throw new InvalidDataException();

            int count = animate ? total : 1;
            int edge = count == 1 ? 512 : Math.Min(192, (int)Math.Sqrt(1048576.0 / count));
            double scale = Math.Min(1, (double)edge / Math.Max(width, height));
            int w = Math.Max(1, (int)(width * scale)), h = Math.Max(1, (int)(height * scale));
            if (crop.HasValue) w = h = Math.Min(count == 1 ? 256 : edge, Math.Max(width, height));
            var pixels = new byte[count][];
            var delays = new int[count];
            var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var canvas = new SKBitmap(info);
            var frames = count > 1 ? codec.FrameInfo : Array.Empty<SKCodecFrameInfo>();
            for (int i = 0; i < count; i++)
            {
                // WebP delta frames depend on the preceding full-size canvas.
                // Downsample a copy only after the codec has composited the frame.
                int prior = codec.EncodedFormat == SKEncodedImageFormat.Webp && i > 0 && frames[i].RequiredFrame >= 0 ? i - 1 : -1;
                if (codec.GetPixels(info, canvas.GetPixels(), new SKCodecOptions(i, prior)) != SKCodecResult.Success)
                    throw new InvalidDataException();
                if (crop.HasValue) pixels[i] = crop.Value.Render(canvas, w);
                else if (width == w && height == h) pixels[i] = canvas.Bytes;
                else
                {
                    using var small = canvas.Resize(new SKImageInfo(w, h, info.ColorType, info.AlphaType),
                        new SKSamplingOptions(SKFilterMode.Linear)) ?? throw new InvalidDataException();
                    pixels[i] = small.Bytes;
                }
                delays[i] = count > 1 ? Math.Max(67, frames[i].Duration) : 0;
            }
            return new Artwork(w, h, pixels, delays, width, height);
        }
    }
}
