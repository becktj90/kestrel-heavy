// Tap-to-stage (fun upgrade 2, Dec 2026). The STAGE button opens a few seconds before the burning stage runs dry and
// grades the tap by the burn time still left: Perfect in the last moment, then Great, then Good. Earlier than Good is
// Early: the stage separates at once and the propellant still in it is thrown away. No tap stages by itself at burnout
// (Auto), exactly as the rocket always staged, with no bonus, so nobody gets stuck and a hands-off flight is unchanged.
// A Good, Great or Perfect tap hot-stages: the next engine lights as the old one dies instead of after a sequencer's
// short coast, which saves that coast's gravity loss (g·sinγ per second). Pure: no clock, no sim.
using System;

namespace Kestrel.Core.Flight
{
    public enum StageTapGrade
    {
        None = 0,
        Perfect = 1,
        Great = 2,
        Good = 3,
        /// <summary>Tapped before the Good zone: staged at once, the propellant left in the stage was wasted.</summary>
        Early = 4,
        /// <summary>Not tapped: staged by itself at burnout, no bonus.</summary>
        Auto = 5,
    }

    public static class StagingWindow
    {
        /// <summary>Burn seconds left when the STAGE button appears.</summary>
        public const double OpenS = 5.0;
        /// <summary>Good zone starts at this much burn left (seconds). Before it a tap is Early.</summary>
        public const double GoodS = 2.5;
        /// <summary>Great zone starts here (seconds of burn left).</summary>
        public const double GreatS = 1.4;
        /// <summary>Perfect zone starts here (seconds of burn left) and runs to burnout.</summary>
        public const double PerfectS = 0.6;
        /// <summary>Reduce Motion (the ring does not animate): every zone is this much longer.</summary>
        public const double ReducedScale = 1.5;

        /// <summary>Sequencer coast a Perfect tap saves, seconds (Great and Good save less).</summary>
        public const double PerfectGapS = 2.0, GreatGapS = 1.4, GoodGapS = 0.7;

        public static double Scale(bool reduced) => reduced ? ReducedScale : 1.0;
        public static double Open(bool reduced) => OpenS * Scale(reduced);
        public static double Good(bool reduced) => GoodS * Scale(reduced);
        public static double Great(bool reduced) => GreatS * Scale(reduced);
        public static double Perfect(bool reduced) => PerfectS * Scale(reduced);

        /// <summary>The grade of a tap with <paramref name="burnLeftS"/> seconds of burn left. NaN or negative reads as burnout (Perfect).</summary>
        public static StageTapGrade Grade(double burnLeftS, bool reduced)
        {
            if (double.IsNaN(burnLeftS) || burnLeftS < 0) burnLeftS = 0;
            if (burnLeftS <= Perfect(reduced)) return StageTapGrade.Perfect;
            if (burnLeftS <= Great(reduced)) return StageTapGrade.Great;
            if (burnLeftS <= Good(reduced)) return StageTapGrade.Good;
            return StageTapGrade.Early;
        }

        /// <summary>True for the grades a tap earns a hot-staging bonus with (Good, Great, Perfect).</summary>
        public static bool InWindow(StageTapGrade g) => g == StageTapGrade.Perfect || g == StageTapGrade.Great || g == StageTapGrade.Good;

        /// <summary>True for the grades that count toward the staging star (Great or Perfect).</summary>
        public static bool Skilled(StageTapGrade g) => g == StageTapGrade.Perfect || g == StageTapGrade.Great;

        /// <summary>The sequencer coast (seconds) a tap of this grade saved. 0 for Early, Auto and None.</summary>
        public static double GapSavedS(StageTapGrade g)
        {
            switch (g)
            {
                case StageTapGrade.Perfect: return PerfectGapS;
                case StageTapGrade.Great: return GreatGapS;
                case StageTapGrade.Good: return GoodGapS;
                default: return 0;
            }
        }

        /// <summary>
        /// The hot-staging gain, m/s: the gravity loss a coast of <see cref="GapSavedS"/> would have cost on this flight path,
        /// g·sinγ·gap. A climbing first-stage separation (γ 20–40°) gains a few to ~10 m/s; a flat upper-stage one gains
        /// little. Never negative. <paramref name="gLocal"/> is local gravity (m/s²), <paramref name="gammaRad"/> the flight-path angle.
        /// </summary>
        public static double BonusMps(StageTapGrade g, double gLocal, double gammaRad)
        {
            double gap = GapSavedS(g);
            if (!(gap > 0) || !(gLocal > 0) || double.IsNaN(gammaRad)) return 0;
            double s = Math.Sin(gammaRad);
            return s > 0 ? gLocal * s * gap : 0;
        }

        /// <summary>Ring position 0 (just opened) to 1 (burnout) for <paramref name="burnLeftS"/>.</summary>
        public static double Marker(double burnLeftS, bool reduced)
        {
            double open = Open(reduced);
            if (double.IsNaN(burnLeftS)) return 0;
            double u = 1 - burnLeftS / open;
            return u < 0 ? 0 : u > 1 ? 1 : u;
        }

        /// <summary>Where each zone starts on the ring (0..1): Good, Great, Perfect.</summary>
        public static double ZoneStart(StageTapGrade g, bool reduced)
        {
            double open = Open(reduced);
            switch (g)
            {
                case StageTapGrade.Good: return 1 - Good(reduced) / open;
                case StageTapGrade.Great: return 1 - Great(reduced) / open;
                case StageTapGrade.Perfect: return 1 - Perfect(reduced) / open;
                default: return 0;
            }
        }

        /// <summary>Short HUD word for a grade ("PERFECT!", "GREAT", "GOOD", "TOO EARLY", "AUTO").</summary>
        public static string Word(StageTapGrade g)
        {
            switch (g)
            {
                case StageTapGrade.Perfect: return "PERFECT!";
                case StageTapGrade.Great: return "GREAT";
                case StageTapGrade.Good: return "GOOD";
                case StageTapGrade.Early: return "TOO EARLY";
                case StageTapGrade.Auto: return "AUTO";
                default: return "";
            }
        }
    }
}
