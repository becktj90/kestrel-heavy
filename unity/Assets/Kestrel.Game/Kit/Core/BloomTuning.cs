// The numbers behind the flight's bloom (B2, docs/graphics-keywords.md), engine-free so the "heat, not fog" rule is tested.
// The project draws in gamma colour, and there URP's bloom compares its threshold with the raw values in the colour buffer.
// The sky undoes the tone curve, so it is stored above 1 (white cloud about 1.24): a stock 0.9 threshold would make the
// whole sky glow. Only things meant to look hot are drawn brighter than SoftStart.
using System;

namespace Kestrel.Kit
{
    public static class BloomTuning
    {
        /// <summary>URP's Threshold setting. URP raises it to a buffer value itself (Cutoff).</summary>
        public const float ThresholdSetting = 1.545f;
        public const float Intensity = 1.5f, Scatter = 0.68f;
        /// <summary>Brightest buffer value that feeds the glow, so a stacked flash cannot flood the screen.</summary>
        public const float Clamp = 8f;
        public const int Iterations = 5;

        /// <summary>How much brighter each hot thing is drawn while bloom runs. Pad lamps and beacons already emit 4 to 8.</summary>
        public const float PlumeCoreGain = 2.6f, StagingGain = 2.5f, SunBoost = 5f;

        public static float Cutoff => (float)Math.Pow(ThresholdSetting, 2.2);
        /// <summary>Below this nothing glows (URP's fixed soft knee is half the cutoff).</summary>
        public static float SoftStart => Cutoff * 0.5f;

        /// <summary>URP's prefilter: how much of a buffer value goes into the glow.</summary>
        public static float Glow(float buffer)
        {
            float v = Math.Min(Clamp, buffer), knee = SoftStart;
            float soft = Math.Min(2f * knee, Math.Max(0f, v - Cutoff + knee));
            soft = soft * soft / (4f * knee + 1e-4f);
            return Math.Max(v - Cutoff, soft);
        }
    }
}
