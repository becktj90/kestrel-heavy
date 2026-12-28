// B5 (docs/graphics-keywords.md): single scattering for the sky's colours, in closed form. KH_Sky.shader runs the same maths
// for every pixel; this copy colours what has to match it (haze, clear colour, sunlight) and is what the tests check.
// Colours only: the flight's physics atmosphere is not touched. Air above the vehicle comes from its USSA76 column.
using System;

namespace Kestrel.Core.Sky
{
    public static class SkyScatter
    {
        /// <summary>Optical depth of the whole atmosphere straight up: light scattered by air, and light lost from the sun's beam
        /// (green loses more than air alone takes: ozone, and without it a low sun turns the sky green).</summary>
        public const double AirR = 0.055, AirG = 0.13, AirB = 0.34, BeamR = 0.05, BeamG = 0.19, BeamB = 0.36;
        /// <summary>Brightness; the haze's forward lobe and its weight; Earth radius over twice the 8 km scale height.</summary>
        public const double Gain = 3.2, HazeG = 0.76, HazeWeight = 0.35, Bend = 398.0;
        /// <summary>Most of the sky the model paints. The rest stays the mission palette's.</summary>
        public const double MaxWeight = 0.9;
        const double EarthM = 6371000.0;

        /// <summary>Path length through the air for a ray at sine <paramref name="mu"/> over the horizon; 1 is straight up.</summary>
        public static double Path(double mu) { double m = Math.Max(0, mu); return 1 / (m + 0.028 * Math.Exp(-11 * m)); }

        /// <summary>Haze (dust and water) optical depth for a grade.</summary>
        public static double Haze(SkyGrade g) => 0.012 + 0.03 * SkyColor.Clamp01(g.Haze);

        /// <summary>Sine of how far the real horizon sits below level at an altitude.</summary>
        public static double Dip(double altitudeM) => Math.Sqrt(2 * Math.Max(0, double.IsNaN(altitudeM) ? 0 : altitudeM) / EarthM);

        /// <summary>Share of the sky the model paints: none at night, less under cloud and rain, where the sky is grey.</summary>
        public static double Weight(SkyGrade g, SkyWeather weather)
        {
            double day = 1 - SkySun.NightFactor((float)g.SunElevationDeg);
            double over = SkyColor.Clamp01((weather.CloudFraction - 0.4) / 0.6);
            return MaxWeight * day * (1 - 0.7 * over) * (weather.Precip ? 0.4 : 1);
        }

        /// <summary>Linear sky colour in a direction: its height over level, its cosine to the sun, and the sun's elevation.</summary>
        public static Rgb Sky(double column, double spaceT, double haze, double mu, double cosSun, double sunElevationDeg)
        {
            double sunPath = Path(Math.Sin(sunElevationDeg * Math.PI / 180)), air, lit;
            if (mu >= 0) { air = column * Path(mu); lit = column * (0.5 - 0.42 * Math.Sqrt(mu)); }
            else
            {
                // Below level the ray dips into thicker air and climbs out again: the bright limb.
                double low = Math.Min(1, column * Math.Exp(Math.Min(30, Bend * mu * mu)));
                air = Math.Max(0, 2 * low * Path(0) - column * Path(-mu)); lit = low * 0.5;
            }
            double byAir = 0.75 * (1 + cosSun * cosSun);
            double byHaze = HazeWeight * (1 - HazeG * HazeG) / Math.Pow(1 + HazeG * HazeG - 2 * HazeG * cosSun, 1.5);
            double vac = 1 - spaceT;
            return new Rgb(One(AirR, BeamR), One(AirG, BeamG), One(AirB, BeamB));

            double One(double t, double beam)
            {
                double all = t + haze;
                double light = Math.Exp(-beam * lit * sunPath) * (t * byAir + haze * byHaze) / all * (1 - Math.Exp(-all * air)) * Gain;
                return (1 - Math.Exp(-light)) * vac;
            }
        }

        /// <summary>Colour of direct sunlight after the air above the vehicle: orange when low on the pad, white in space.</summary>
        public static Rgb Sunlight(double column, double sunElevationDeg)
        {
            double path = 0.5 * column * Path(Math.Sin(sunElevationDeg * Math.PI / 180));
            var c = new Rgb(Math.Exp(-BeamR * path), Math.Exp(-BeamG * path), Math.Exp(-BeamB * path));
            return c * (1 / c.Max);
        }

        /// <summary>Moves a grade's sky, haze and sun colours to the model by <paramref name="weight"/>.</summary>
        public static SkyGrade Applied(SkyGrade g, double weight)
        {
            if (!(weight > 0)) return g;
            double haze = Haze(g), sunUp = Math.Sin(g.SunElevationDeg * Math.PI / 180);
            Rgb At(double mu, double cosSun) => Sky(g.Column, g.SpaceT, haze, mu, cosSun, g.SunElevationDeg);
            g.Zenith = Rgb.Lerp(g.Zenith, At(1, sunUp), weight);
            // Side-on to the sun: the one colour that is fair for haze all the way round.
            g.Horizon = SkyColor.NoMagenta(Rgb.Lerp(g.Horizon, At(0, 0), weight));
            g.Limb = Rgb.Lerp(g.Limb, At(0.05, 0), weight);
            g.Ground = Rgb.Lerp(g.Ground, g.Horizon * 0.42, weight);
            g.Fog = g.Horizon;
            g.Sun = Rgb.Lerp(g.Sun, Sunlight(g.Column, g.SunElevationDeg) * g.Sun.Max, weight);
            return g;
        }
    }
}
