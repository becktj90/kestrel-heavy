// B1: colours drawn through FilmicCurve.Before come back out of URP's ACES curve as the colours that were asked for.
using System;
using Kestrel.Kit;
using NUnit.Framework;

namespace Kestrel.Kit.Tests
{
    public class FilmicCurveTests
    {
        // URP's AcesTonemap (Color.hlsl) without its glow and red tweaks, which only touch saturated warm colours.
        static double[] Curve(double r, double g, double b)
        {
            double e = FilmicCurve.Exposure; r = Lin(r) * e; g = Lin(g) * e; b = Lin(b) * e;
            double x = .4397010 * r + .3829780 * g + .1773350 * b, y = .0897923 * r + .8134230 * g + .0967616 * b, z = .0175440 * r + .1115440 * g + .8707040 * b;
            double p = Math.Max(0, 1.4514393161 * x - .2365107469 * y - .2149285693 * z), q = Math.Max(0, -.0765537734 * x + 1.1762296998 * y - .0996759264 * z), s = Math.Max(0, .0083161484 * x - .0060324498 * y + .9977163014 * z);
            double l = Y(p, q, s);
            p = Fit(p * .96 + l * .04); q = Fit(q * .96 + l * .04); s = Fit(s * .96 + l * .04);
            double k = Math.Pow(Math.Max(Y(p, q, s), 1e-9), .9811 - 1);
            p *= k; q *= k; s *= k; l = Y(p, q, s);
            p = p * .93 + l * .07; q = q * .93 + l * .07; s = s * .93 + l * .07;
            // AP1 to Rec.709, D65.
            return new[] { Out(1.704790 * p - .621689 * q - .083243 * s), Out(-.130263 * p + 1.140829 * q - .010550 * s), Out(-.024009 * p - .129000 * q + 1.153248 * s) };
        }
        static double Y(double p, double q, double s) => .272229 * p + .674082 * q + .0536895 * s;
        static double Fit(double c) => (c * (c + .0245786) - .000090537) / (c * (.983729 * c + .4329510) + .238081);
        static double Lin(double c) => c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4);
        static double Out(double c) { c = Math.Min(1, Math.Max(0, c * FilmicCurve.Gain)); return c <= .0031308 ? c * 12.92 : 1.055 * Math.Pow(c, 1 / 2.4) - .055; }

        [TestCase(200, 222, 244, TestName = "Noon sky")]
        [TestCase(13, 27, 38, TestName = "Navy at 48 km")]
        [TestCase(0, 0, 0, TestName = "Space")]
        [TestCase(255, 255, 255, TestName = "Sun disc and stars")]
        [TestCase(255, 180, 110, TestName = "Low sun")]
        [TestCase(60, 90, 160, TestName = "Dusk blue")]
        public void SkyColoursSurviveTheCurve(int r, int g, int b)
        {
            float x = r / 255f, y = g / 255f, z = b / 255f;
            FilmicCurve.Before(ref x, ref y, ref z);
            Assert.That(x, Is.LessThan(2f)); Assert.That(z, Is.LessThan(2f));
            var o = Curve(x, y, z);
            Assert.That(o[0] * 255, Is.EqualTo(r).Within(3)); Assert.That(o[1] * 255, Is.EqualTo(g).Within(3)); Assert.That(o[2] * 255, Is.EqualTo(b).Within(3));
        }

        [Test]
        public void MidGreyStaysPut()
        {
            Assert.That(Curve(.5, .5, .5)[1], Is.EqualTo(.5).Within(.03));
        }
    }
}
