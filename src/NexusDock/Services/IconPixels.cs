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
