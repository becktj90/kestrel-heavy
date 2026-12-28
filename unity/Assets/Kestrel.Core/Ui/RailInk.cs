// Colours of the flight timeline's labels. They sit straight on the sky, which can be anything from black space to bright
// haze, so each label carries its own dark chip and reads at 4.5:1 or better over the worst case, pure white.
using System;

namespace Kestrel.Core.Ui
{
    public static class RailInk
    {
        public const float ChipR = 0.02f, ChipG = 0.04f, ChipB = 0.08f, ChipAlpha = 0.74f;
        public static readonly float[] Passed = { 0.45f, 0.86f, 0.62f };
        public static readonly float[] Upcoming = { 1f, 0.82f, 0.35f };
        public static readonly float[] Later = { 0.78f, 0.84f, 0.9f };

        /// <summary>WCAG contrast of an ink on the chip, with a grey backdrop (0..1) showing through.</summary>
        public static double Contrast(float[] ink, float backdrop)
        {
            double chip = Lum(Mix(ChipR, backdrop), Mix(ChipG, backdrop), Mix(ChipB, backdrop)), text = Lum(ink[0], ink[1], ink[2]);
            return (Math.Max(chip, text) + 0.05) / (Math.Min(chip, text) + 0.05);
        }

        static double Mix(float chip, float back) => chip * ChipAlpha + back * (1 - ChipAlpha);
        static double Lum(double r, double g, double b) => 0.2126 * Lin(r) + 0.7152 * Lin(g) + 0.0722 * Lin(b);
        static double Lin(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }
}
