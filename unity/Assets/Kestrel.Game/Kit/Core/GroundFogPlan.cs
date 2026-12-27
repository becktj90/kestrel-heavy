// B4 (docs/graphics-keywords.md): how thick the ground haze is, engine-free. KH_GroundFog.shader draws it.
// It is a layer: density falls off with height over the ground, and the whole layer thins as the flight climbs.
using System;

namespace Kestrel.Kit
{
    public static class GroundFogPlan
    {
        /// <summary>Metres over which the layer's density falls to a third.</summary>
        public const float LayerM = 55f;
        /// <summary>Sight distance in the thickest part, at strength 1.</summary>
        public const float SightM = 850f;
        /// <summary>Simulated altitude over which the layer thins to a third, and where it stops being drawn.</summary>
        public const float ThinsOverM = 3000f, GoneAboveM = 12000f;
        /// <summary>The haze never hides what is behind it completely.</summary>
        public const float MaxOpacity = 0.86f;
        /// <summary>Clear air in front of the lens, so the rocket on the pad keeps its edges.</summary>
        public const float ClearM = 40f;

        /// <summary>0 = do not draw. Low sun makes morning and evening mist; weather haze thickens it.</summary>
        public static float Strength(double altitudeM, double sunElevationDeg, double haze01)
        {
            if (!(altitudeM < GoneAboveM)) return 0f;
            double climb = Math.Exp(-Math.Max(0, altitudeM) / ThinsOverM);
            double fade = Math.Min(1, (GoneAboveM - altitudeM) / 3000.0);   // reaches zero, no pop where it switches off
            double low = 1 - Math.Min(1, Math.Max(0, (sunElevationDeg - 4) / 26));
            double air = 0.65 + 0.5 * Math.Min(1, Math.Max(0, haze01));
            return (float)(climb * fade * air * (0.75 + 0.6 * low));
        }

        /// <summary>Opacity of a straight look through the layer (no drifting wisps), as the shader computes it.</summary>
        public static float Opacity(float strength, float eyeHeightM, float riseOverRun, float distanceM)
        {
            double t = Math.Max(0, distanceM - ClearM), k = riseOverRun / LayerM;
            double along = Math.Abs(k * t) < 1e-4 ? t : (1 - Math.Exp(-k * t)) / k;
            double tau = strength / SightM * Math.Exp(-Math.Max(0, eyeHeightM + riseOverRun * ClearM) / LayerM) * along;
            return (float)Math.Min(MaxOpacity, 1 - Math.Exp(-tau));
        }
    }
}
