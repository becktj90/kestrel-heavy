using System;
using System.IO;
using Kestrel.Core.Sky;
using NUnit.Framework;

namespace Kestrel.Core.Tests
{
    public class SkyScatterTests
    {
        static SkyGrade Grade(double altM, double elevDeg, SkyWeather? weather = null) =>
            SkyColor.At(altM, elevDeg * Math.PI / 180, SkyArt.Neutral, weather ?? SkyWeather.Clear);

        static Rgb Sky(double altM, double elevDeg, double mu, double cosSun)
        {
            var g = Grade(altM, elevDeg);
            return SkyScatter.Sky(g.Column, g.SpaceT, SkyScatter.Haze(g), mu, cosSun, elevDeg);
        }

        [Test]
        public void NoonIsBlueOverhead_AndPaleAtTheHorizon()
        {
            var up = Sky(0, 50, 1, 0.77); var level = Sky(0, 50, 0, 0);
            Assert.Greater(up.B, 2 * up.R);
            Assert.Greater(up.B, up.G);
            Assert.Greater(level.Luminance, 2 * up.Luminance);
            Assert.Less(level.Saturation, 0.2);
        }

        [Test]
        public void ALowSunWarmsTheHorizon_MostTowardTheSun()
        {
            var toward = Sky(0, 3, 0.03, 0.99); var away = Sky(0, 3, 0.03, -0.5);
            Assert.Greater(away.R, 1.5 * away.B);
            Assert.Greater(toward.Luminance, away.Luminance);
            Assert.Greater(Sky(0, 3, 1, 0.05).B, Sky(0, 3, 1, 0.05).R, "overhead stays blue");
            for (double mu = 0; mu <= 1; mu += 0.05)
            {
                var c = Sky(0, 3, mu, 0);
                Assert.Less(c.G, 1.12 * Math.Max(c.R, c.B), "green sky at " + mu);
            }
        }

        [Test]
        public void TheSkyDarkensAllTheWayToBlackAtTheKarmanLine()
        {
            double last = double.MaxValue;
            for (int km = 0; km <= 100; km += 5)
            {
                double up = Sky(km * 1000, 50, 1, 0.77).Luminance;
                Assert.LessOrEqual(up, last, km + " km");
                last = up;
            }
            foreach (double mu in new[] { 1.0, 0.3, 0, -0.1, -0.17 })
                foreach (double alt in new[] { 100000.0, 250000 })
                    Assert.Less(Sky(alt, 3, mu, 1).Max, 1e-9);
        }

        [Test]
        public void TheLimbStaysBrightUnderABlackSky()
        {
            var limb = Sky(50000, 50, -0.9 * SkyScatter.Dip(50000), 0); var over = Sky(50000, 50, 0.2, 0);
            Assert.Greater(limb.Luminance, 0.3);
            Assert.Less(over.Luminance, 0.02);
        }

        [Test]
        public void ColoursAreSmoothAcrossLevel_AndAlwaysInRange()
        {
            foreach (double alt in new[] { 0.0, 9000, 40000, 90000 })
                foreach (double elev in new[] { -5.0, 0, 3, 50, 90 })
                    for (double mu = -1; mu <= 1; mu += 0.05)
                        foreach (double cosSun in new[] { -1.0, 0, 1 })
                        {
                            var c = Sky(alt, elev, mu, cosSun);
                            Assert.IsTrue(c.Min >= 0 && c.Max <= 1, alt + " " + elev + " " + mu);
                        }
            Assert.AreEqual(Sky(40000, 50, -1e-9, 0).B, Sky(40000, 50, 0, 0).B, 1e-4);
        }

        [Test]
        public void SunlightIsOrangeWhenLow_AndWhiteAboveTheAir()
        {
            var low = SkyScatter.Sunlight(1, 3);
            Assert.Greater(low.R, 1.4 * low.G);
            Assert.Greater(low.G, 1.8 * low.B);
            Assert.Greater(SkyScatter.Sunlight(1, 50).B, 0.75);
            Assert.Greater(SkyScatter.Sunlight(SkyColor.Column(60000), 3).B, 0.98);
        }

        [Test]
        public void NightAndRainKeepTheOldGrade()
        {
            var night = Grade(0, -20);
            Assert.AreEqual(0, SkyScatter.Weight(night, SkyWeather.Clear), 1e-9);
            Assert.AreEqual(night.Horizon.B, SkyScatter.Applied(night, 0).Horizon.B);
            var rain = SkyWeather.Clear; rain.Precip = true; rain.CloudFraction = 1;
            Assert.Less(SkyScatter.Weight(Grade(0, 50, rain), rain), 0.15);
        }

        [Test]
        public void TheShaderUsesTheSameNumbers()
        {
            string s = File.ReadAllText(Path.Combine(Kestrel.Core.Data.Catalog.FindRepoRoot(TestContext.CurrentContext.TestDirectory),
                "unity", "Assets", "Resources", "Shaders", "KH_Sky.shader"));
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string V(double a, double b, double c) => string.Format(inv, "float3({0}, {1}, {2})", a, b, c);
            StringAssert.Contains("AIR = " + V(SkyScatter.AirR, SkyScatter.AirG, SkyScatter.AirB), s);
            StringAssert.Contains("BEAM = " + V(SkyScatter.BeamR, SkyScatter.BeamG, SkyScatter.BeamB), s);
            foreach (var (name, v) in new[] { ("GAIN", SkyScatter.Gain), ("HAZE_G", SkyScatter.HazeG), ("HAZE_W", SkyScatter.HazeWeight), ("BEND", SkyScatter.Bend) })
                StringAssert.Contains(name + " = " + v.ToString("0.0##", inv) + ";", s);
        }
    }
}
