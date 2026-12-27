// The numbers behind FilmicLook, engine-free. Before() answers "what colour must be drawn so that, after URP's ACES curve,
// the screen shows this one?". The sky and the distance haze use it: their colours were chosen as final screen colours,
// and the plain curve turned the noon sky grey and the 48 km navy black. KH_Sky.shader's UndoFilmic is the same maths.
using System;

namespace Kestrel.Kit
{
    public static class FilmicCurve
    {
        /// <summary>Stops added before the curve, and the gain after it. Together they keep mid greys and the pale blue
        /// exhaust close to the colours they were drawn in, with highlights rolling off near white.</summary>
        public const float ExposureStops = 0.25f, Gain = 1.25f;
        public static readonly float Exposure = (float)Math.Pow(2, ExposureStops);

        /// <summary>True while the flight camera runs the curve (set by FilmicLook).</summary>
        public static bool On { get; set; }

        const double Yr = 0.272229, Yg = 0.674082, Yb = 0.0536895;

        /// <summary>sRGB in (0..1), sRGB out; may exceed 1 for near-white colours.</summary>
        public static void Before(ref float r, ref float g, ref float b)
        {
            double x = ToLinear(r) / Gain, y = ToLinear(g) / Gain, z = ToLinear(b) / Gain;
            // Rec.709 to the curve's working space (AP1, display side).
            double p = 0.613097 * x + 0.339523 * y + 0.047379 * z;
            double q = 0.070194 * x + 0.916356 * y + 0.013452 * z;
            double s = 0.020616 * x + 0.109570 * y + 0.869815 * z;
            double lum = Yr * p + Yg * q + Yb * s;
            double dim = Math.Pow(Math.Max(lum, 1e-7), 1 / 0.9811 - 1);
            p = Invert((p - 0.07 * lum) / 0.93 * dim);
            q = Invert((q - 0.07 * lum) / 0.93 * dim);
            s = Invert((s - 0.07 * lum) / 0.93 * dim);
            lum = Yr * p + Yg * q + Yb * s;
            p = Math.Max(0, (p - 0.04 * lum) / 0.96);
            q = Math.Max(0, (q - 0.04 * lum) / 0.96);
            s = Math.Max(0, (s - 0.04 * lum) / 0.96);
            r = ToSrgb((1.704790 * p - 0.621689 * q - 0.083243 * s) / Exposure);
            g = ToSrgb((-0.130263 * p + 1.140829 * q - 0.010550 * s) / Exposure);
            b = ToSrgb((-0.024009 * p - 0.129000 * q + 1.153248 * s) / Exposure);
        }

        static double Invert(double v)
        {
            v = Math.Min(0.95, Math.Max(0, v));
            double a = 1 - 0.983729 * v, b = 0.0245786 - 0.432951 * v, c = 0.000090537 + 0.238081 * v;
            return (-b + Math.Sqrt(b * b + 4 * a * c)) / (2 * a);
        }

        static double ToLinear(double c) => c <= 0.04045 ? Math.Max(0, c) / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        static float ToSrgb(double c) => (float)(c <= 0.0031308 ? Math.Max(0, c) * 12.92 : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055);
    }
}
