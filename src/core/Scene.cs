// The picture people judge a profile by. It is drawn, not photographed, so it has what matters for tuning a screen:
// near-black detail, a bright sun, and strong color next to soft color. Keep this file to C# 5 syntax.
using System;

namespace OledLook
{
    public static class Scene
    {
        static readonly double[][] Sky =
        {
            //           at    r     g     b
            new double[] { 0.00, 0.035, 0.047, 0.125 },
            new double[] { 0.34, 0.130, 0.115, 0.300 },
            new double[] { 0.60, 0.430, 0.210, 0.400 },
            new double[] { 0.82, 0.860, 0.410, 0.330 },
            new double[] { 1.00, 1.000, 0.740, 0.460 }
        };
        const double Shore = 0.80, SunX = 0.66, SunY = 0.585;

        // 32-bit BGRA rows, top first.
        public static byte[] Render(int width, int height)
        {
            byte[] px = new byte[width * height * 4];
            double[] c = new double[3], sum = new double[3];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    sum[0] = sum[1] = sum[2] = 0;
                    for (int s = 0; s < 4; s++)
                    {
                        Pixel((x + 0.25 + 0.5 * (s & 1)) / width, (y + 0.25 + 0.5 * (s >> 1)) / height, width / (double)height, c);
                        for (int k = 0; k < 3; k++) sum[k] += c[k] / 4;
                    }
                    int at = (y * width + x) * 4;
                    for (int k = 0; k < 3; k++) px[at + 2 - k] = (byte)Math.Round(Clamp(sum[k]) * 255);
                    px[at + 3] = 255;
                }
            return px;
        }

        // The same picture the way a profile would show it.
        public static byte[] Apply(byte[] picture, Profile look)
        {
            double[] m = Look.Saturation(look.Saturation);
            byte[,] curve = new byte[3, 256];
            for (int k = 0; k < 3; k++)
                for (int i = 0; i < 256; i++) curve[k, i] = (byte)Math.Round(Clamp(Look.Curve(look, k, i / 255.0)) * 255);
            byte[] px = new byte[picture.Length];
            for (int at = 0; at < px.Length; at += 4)
            {
                for (int k = 0; k < 3; k++)
                {
                    double v = m[k * 3] * picture[at + 2] + m[k * 3 + 1] * picture[at + 1] + m[k * 3 + 2] * picture[at];
                    px[at + 2 - k] = curve[k, (int)Math.Round(Math.Max(0, Math.Min(255, v)))];
                }
                px[at + 3] = 255;
            }
            return px;
        }

        static void Pixel(double x, double y, double aspect, double[] c)
        {
            bool water = y > Shore;
            double depth = water ? (y - Shore) / (1 - Shore) : 0;
            // The lake mirrors what is above it, broken up by ripples that widen toward the viewer.
            double wx = x, wy = y;
            if (water)
            {
                wx += Math.Sin(y * 420 + Math.Sin(x * 23) * 2) * 0.004 * (0.4 + depth * 2);
                wy = Shore - (y - Shore) * 1.9 + Math.Sin(y * 260 + x * 9) * 0.006;
            }
            Above(wx, wy, aspect, c);
            if (!water) return;
            double keep = 0.62 - depth * 0.30;
            c[0] = c[0] * keep + 0.012; c[1] = c[1] * keep + 0.016; c[2] = c[2] * keep * 1.08 + 0.030;
            double glint = Math.Exp(-Math.Pow((x - SunX) * aspect / (0.05 + depth * 0.10), 2)) * Math.Max(0, Math.Sin(y * 420 + Math.Sin(x * 37) * 3) - 0.35);
            Add(c, 1.0, 0.72, 0.46, glint * 0.75 * (1 - depth * 0.6));
        }

        static void Above(double x, double y, double aspect, double[] c)
        {
            double t = Clamp(y / 0.72);
            int i = 0;
            while (i < Sky.Length - 2 && t > Sky[i + 1][0]) i++;
            double f = (t - Sky[i][0]) / (Sky[i + 1][0] - Sky[i][0]);
            f = f * f * (3 - 2 * f);
            for (int k = 0; k < 3; k++) c[k] = Sky[i][k + 1] + (Sky[i + 1][k + 1] - Sky[i][k + 1]) * f;

            Stars(x, y, aspect, c);
            // Long thin clouds, lit from below.
            double cloud = Wave(x * 5.1 + y * 9, 1.7) * Wave(x * 2.3 - y * 31, 4.2);
            double band = Math.Exp(-Math.Pow((y - 0.40) / 0.10, 2));
            Add(c, 0.95, 0.42, 0.42, Math.Max(0, cloud - 0.30) * band * 0.55);

            double dx = (x - SunX) * aspect, dy = y - SunY, r = Math.Sqrt(dx * dx + dy * dy);
            Add(c, 1.0, 0.55, 0.26, Math.Exp(-r * 6.0) * 0.55);
            Mix(c, 1.0, 0.93, 0.76, Clamp((0.062 - r) / 0.004));

            // Ridges, far to near. Each is darker, and the nearest hides detail that only shows if shadows survive.
            Ridge(x, y, 0.565, 0.055, 2.6, 0.4, c, 0.470, 0.240, 0.360);
            Ridge(x, y, 0.640, 0.050, 4.1, 2.1, c, 0.225, 0.140, 0.270);
            double top = Line(x, 0.715, 0.045, 3.3, 5.3) - Trees(x);
            if (y > top)
            {
                double fold = Wave(x * 21 + y * 60, 0.6) * 0.030 + Wave(x * 55 - y * 25, 2.9) * 0.014;
                double lit = Clamp((y - top) / 0.10);
                c[0] = 0.030 + fold * 0.9 + lit * 0.012; c[1] = 0.030 + fold * 0.8 + lit * 0.012; c[2] = 0.062 + fold * 1.4 + lit * 0.022;
                // One lit cabin window: a saturated point in the darkest area.
                if (Math.Abs(x - 0.215) * aspect < 0.010 && Math.Abs(y - 0.765) < 0.012) { c[0] = 1.0; c[1] = 0.70; c[2] = 0.28; }
            }
        }

        static double Line(double x, double level, double size, double freq, double phase)
        {
            return level - size * (0.62 * Math.Sin(x * freq + phase) + 0.27 * Math.Sin(x * freq * 2.7 + phase * 1.9) + 0.11 * Math.Sin(x * freq * 6.9 + phase * 0.7));
        }

        static void Ridge(double x, double y, double level, double size, double freq, double phase, double[] c, double r, double g, double b)
        {
            double top = Line(x, level, size, freq, phase);
            if (y <= top) return;
            double haze = Clamp((y - top) / 0.16) * 0.35;   // mist gathers low between the ridges
            c[0] = r + (0.62 - r) * haze; c[1] = g + (0.34 - g) * haze; c[2] = b + (0.42 - b) * haze;
        }

        // Pointed firs along the near ridge, taller at the left edge.
        static double Trees(double x)
        {
            double h = 0;
            for (int layer = 0; layer < 2; layer++)
            {
                double pitch = layer == 0 ? 0.021 : 0.034, u = x / pitch + layer * 0.4, cell = Math.Floor(u), tall = Hash(cell, layer + 3);
                double reach = 0.030 + 0.085 * Math.Pow(Math.Abs(x - 0.42) * 1.5, 1.6);
                h = Math.Max(h, Math.Max(0, 1 - Math.Abs(u - cell - 0.5) * 2.5) * (0.35 + 0.65 * tall) * reach);
            }
            return h;
        }

        static void Stars(double x, double y, double aspect, double[] c)
        {
            if (y > 0.36) return;
            double size = 0.030, gx = x * aspect / size, gy = y / size, cx = Math.Floor(gx), cy = Math.Floor(gy);
            if (Hash(cx, cy) < 0.80) return;
            double dx = gx - cx - 0.2 - 0.6 * Hash(cx + 7, cy), dy = gy - cy - 0.2 - 0.6 * Hash(cx, cy + 7);
            Add(c, 0.95, 0.95, 1.0, Math.Exp(-(dx * dx + dy * dy) * 260) * (0.3 + 0.7 * Hash(cx + 3, cy + 5)) * (1 - y / 0.36));
        }

        static double Hash(double a, double b)
        {
            double s = Math.Sin(a * 127.1 + b * 311.7) * 43758.5453;
            return s - Math.Floor(s);
        }

        static double Wave(double v, double phase) { return 0.5 + 0.5 * Math.Sin(v + phase + Math.Sin(v * 0.43 + phase * 2)); }
        static double Clamp(double v) { return v < 0 ? 0 : v > 1 ? 1 : v; }
        static void Add(double[] c, double r, double g, double b, double k) { c[0] = Clamp(c[0] + r * k); c[1] = Clamp(c[1] + g * k); c[2] = Clamp(c[2] + b * k); }
        static void Mix(double[] c, double r, double g, double b, double k) { c[0] += (r - c[0]) * k; c[1] += (g - c[1]) * k; c[2] += (b - c[2]) * k; }
    }
}
