using System;

namespace NexusDock.Services
{
    // CPU-only fallback for small raster artwork. Work in premultiplied BGRA
    // so transparent edges cannot pick up a dark or colored fringe.
    internal static class IconPixels
    {
        public static (int X, int Y, int Size) Artwork(byte[] pixels, int size)
        {
            int left = size, top = size, right = -1, bottom = -1;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    if (pixels[4 * (y * size + x) + 3] < 9) continue;
                    left = Math.Min(x, left); right = Math.Max(x, right);
                    top = Math.Min(y, top); bottom = Math.Max(y, bottom);
                }
            if (right < 0) return (0, 0, 0);
            // Some shell entries are tiny icons parked in a 256px transparent canvas.
            // Leave normal icon design margins alone.
            int extent = Math.Max(right - left, bottom - top) + 1;
            if (extent > size / 2) return (0, 0, size);
            int side = Math.Min(size, extent + Math.Max(2, extent / 8));
            return (Math.Clamp((left + right + 1 - side) / 2, 0, size - side),
                Math.Clamp((top + bottom + 1 - side) / 2, 0, size - side), side);
        }

        // Only nearly white, opaque artwork on a transparent canvas qualifies.
        // Reject colored marks, photos, gradients and white-on-dark square tiles.
        internal static bool IsLightStencil(byte[] pixels)
        {
            int clear = 0, solid = 0, neutral = 0, light = 0, opaque = 0;
            for (int i = 0; i < pixels.Length; i += 4)
            {
                int a = pixels[i+3];
                if (a < 16) clear++;
                if (a < 128) continue;
                int lo = Math.Min(pixels[i], Math.Min(pixels[i+1], pixels[i+2]));
                int hi = Math.Max(pixels[i], Math.Max(pixels[i+1], pixels[i+2]));
                solid++;
                if (hi - lo <= 10) neutral++;
                if (lo >= a * .87) light++;
                if (a >= 240 && lo >= 220) opaque++;
            }
            return clear > pixels.Length / 16 && solid >= 16 && opaque > solid * .25
                && neutral >= solid * .99 && light >= solid * .88;
        }

        // Smooth pixel steps in the coverage field, then use the local gradient to
        // give the outline a narrow antialiased edge even for a blurry source.
        internal static byte[] RenderStencil(byte[] source, int size, int output)
        {
            var result = Enlarge(source, size, output);
            var field = new float[output * output];
            var scratch = new float[field.Length];
            for (int i = 0; i < field.Length; i++)
                field[i] = result[4*i+3];

            int radius = Math.Max(1, (int)Math.Round(.4 * output / size));
            void Smooth(int step, int line)
            {
                for (int y = 0; y < output; y++)
                {
                    int start = y * line;
                    float sum = 0;
                    for (int k = -radius; k <= radius; k++)
                        sum += field[start + Math.Clamp(k, 0, output - 1) * step];
                    for (int x = 0; x < output; x++)
                    {
                        scratch[start + x*step] = sum / (2*radius+1);
                        sum += field[start + Math.Min(output-1, x+radius+1)*step]
                             - field[start + Math.Max(0, x-radius)*step];
                    }
                }
                (field, scratch) = (scratch, field);
            }
            for (int pass = 0; pass < 2; pass++)
            {
                Smooth(1, output);
                Smooth(output, 1);
            }
            for (int i = 0; i < field.Length; i++)
            {
                int j = i * 4;
                int a = result[j+3];
                if (a == 0 || a == 255) continue;
                int x = i % output;
                double dx = field[x == output-1 ? i : i+1] - field[x == 0 ? i : i-1];
                double dy = field[i+output >= field.Length ? i : i+output] - field[i < output ? i : i-output];
                double width = Math.Clamp(Math.Sqrt(dx*dx + dy*dy), 24, 128);
                double t = Math.Clamp(.5 + (field[i] - 127.5) / width, 0, 1);
                double coverage = t*t*(3-2*t);
                // Preserve faint tips and holes while narrowing the soft fringe.
                int alpha = (int)Math.Round(.12 * a + .88 * coverage * 255);
                for (int c = 0; c < 3; c++)
                    result[j+c] = (byte)Math.Min(alpha, (result[j+c] * alpha + a/2) / a);
                result[j+3] = (byte)alpha;
            }
            return result;
        }

        private static double Cubic(double a, double b, double c, double d, double t) =>
            b + .5 * t * (c - a + t * (2*a - 5*b + 4*c - d + t * (3*(b-c) + d-a)));

        public static byte[] Enlarge(byte[] src, int size, int output)
        {
            // Separable Catmull-Rom. Reuse the same weights for each axis.
            var indices = new (int A, int B, int C, int D, double T)[output];
            for (int i = 0; i < output; i++)
            {
                double pos = (i + .5) * size / output - .5;
                int p = (int)Math.Floor(pos);
                int At(int delta) => Math.Clamp(p + delta, 0, size - 1);
                indices[i] = (At(-1), At(0), At(1), At(2), pos - p);
            }
            var temp = new float[size * output * 4];
            var result = new byte[output * output * 4];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < output; x++)
                {
                    var (a,b,c,d,t) = indices[x];
                    for (int channel = 0; channel < 4; channel++)
                    {
                        int j = 4 * size * y + channel;
                        temp[(y * output + x) * 4 + channel] = (float)Cubic(src[j+a*4], src[j+b*4], src[j+c*4], src[j+d*4], t);
                    }
                }
            int stride = output * 4;
            for (int y = 0; y < output; y++)
            {
                var (a,b,c,d,t) = indices[y];
                for (int x = 0; x < stride; x += 4)
                {
                    int cap = 255;
                    for (int channel = 3; channel >= 0; channel--)
                    {
                        int j = x + channel;
                        double v = Cubic(temp[j+a*stride], temp[j+b*stride], temp[j+c*stride], temp[j+d*stride], t);
                        byte value = (byte)Math.Clamp(Math.Round(v), 0, cap);
                        result[y*stride+j] = value;
                        if (channel == 3) cap = value;
                    }
                }
            }
            return result;
        }
    }
}
