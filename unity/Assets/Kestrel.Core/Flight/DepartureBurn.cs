// The transfer or departure burn a GTO or C3 mission flies from its parking orbit. Pure math on numbers the ascent sim
// already produced: the Δv left in the stack (SimResult.departureDv) against MissionScore.DepartureRequiredMps, the
// orbit that Δv reaches (vis-viva, with the finite-burn loss taken off), the propellant and burn time (rocket equation on
// SimResult.departureStages) and a sampled profile the flight scene animates. It decides nothing: Covered is the same
// comparison FlightDebrief.DepartureMet makes, so no design passes or fails differently for it.
using System;
using System.Collections.Generic;
using System.Globalization;
using Kestrel.Core.Physics;

namespace Kestrel.Core.Flight
{
    /// <summary>One moment of the burn.</summary>
    public struct DepartureSample
    {
        /// <summary>Δv gained from the tanks so far, m/s.</summary>
        public double SpentMps;
        /// <summary>Apogee altitude so far, km. +Infinity once C3 is 0 or more.</summary>
        public double ApoKm;
        /// <summary>C3 so far, km²/s².</summary>
        public double C3Km2PerS2;
    }

    public sealed class DepartureBurn
    {
        public const int SampleCount = 241;
        /// <summary>Less Δv than this and there is nothing to light.</summary>
        public const double MinSpentMps = 1.0;
        /// <summary>A C3 target under this is a lunar path (C3 −2); the higher ones are departure paths.</summary>
        public const double LunarTargetC3 = -1.0;
        /// <summary>Mean Earth–Moon distance, km from Earth's centre.</summary>
        public const double MoonDistanceKm = 384400;

        /// <summary>"ellipse" or "c3".</summary>
        public string Kind { get; private set; }
        public double ParkAltM { get; private set; }
        public double TargetApoKm { get; private set; }
        public double TargetC3 { get; private set; }

        /// <summary>The burn the mission needs, impulsive plus finite-burn loss (MissionScore.DepartureRequiredMps).</summary>
        public double NeedMps { get; private set; }
        public double AvailableMps { get; private set; }
        public double SpentMps { get; private set; }
        public double ShortMps { get; private set; }
        public double LeftMps { get; private set; }
        public double LossFraction { get; private set; }
        public bool Covered { get; private set; }

        public double ReachedApoKm { get; private set; }
        public double ReachedC3 { get; private set; }
        public bool Escape => ReachedC3 >= 0;
        public bool ReachesMoon => Escape || ReachedApoKm + Gravity.R_EARTH / 1000.0 >= MoonDistanceKm;
        public bool LunarTarget => Kind == "c3" && TargetC3 < LunarTargetC3;

        /// <summary>NaN without stage detail.</summary>
        public double PropellantKg { get; private set; } = double.NaN;
        /// <summary>Full-thrust burn time, seconds. NaN without stage detail.</summary>
        public double BurnSeconds { get; private set; } = double.NaN;

        DepartureSample[] profile;
        /// <summary>Evenly spaced in burn time, first at ignition and last at cutoff.</summary>
        public IReadOnlyList<DepartureSample> Profile => profile;

        DepartureBurn() { }

        /// <summary>The state at <paramref name="fraction"/> (0..1) of the burn, read off <see cref="Profile"/>.</summary>
        public DepartureSample At(double fraction)
        {
            if (!(fraction > 0)) return profile[0];
            if (fraction >= 1) return profile[profile.Length - 1];
            double x = fraction * (profile.Length - 1);
            int i = (int)x;
            double u = x - i;
            var a = profile[i];
            var b = profile[i + 1];
            return new DepartureSample
            {
                SpentMps = Mix(a.SpentMps, b.SpentMps, u),
                ApoKm = Mix(a.ApoKm, b.ApoKm, u),
                C3Km2PerS2 = Mix(a.C3Km2PerS2, b.C3Km2PerS2, u),
            };
        }

        static double Mix(double a, double b, double u) => double.IsPositiveInfinity(b) ? (u > 0 ? b : a) : a + (b - a) * u;

        /// <summary>
        /// The burn for a flight that ended in <paramref name="row"/>'s parking orbit, or null when there is none to fly: not
        /// a departure mission, the parking perigee out of band, the target already flown directly, or no Δv left.
        /// </summary>
        public static DepartureBurn Plan(CampaignMission row, double apoM, double periM, double c3Km2PerS2,
            double availableMps, double tw, IReadOnlyList<DepartureStage> stages)
        {
            if (row == null || !row.DepartsFromParking || !(availableMps >= MinSpentMps)) return null;
            if (!MissionScore.AltitudeWithin(periM, row.PeriKm * 1000)) return null;
            if (MissionScore.TargetMet(row.TargetKind, row.ApoKm, row.PeriKm, row.C3Km2PerS2, apoM, periM, c3Km2PerS2, false, out _)) return null;
            return Compute(row.TargetKind, row.ApoKm, row.C3Km2PerS2, row.GuidanceAltM, availableMps, tw, stages);
        }

        /// <summary><see cref="Plan"/> from a finished run; null after a failure or a run that did not reach orbit.</summary>
        public static DepartureBurn For(CampaignMission row, SimResult result)
        {
            if (result == null || result.failure != null || result.outcome != "orbit") return null;
            return Plan(row, MissionScore.FlownApoAltM(result), result.orbit.periAlt, MissionScore.C3(result.orbit.energy) / 1e6,
                result.departureDv, result.departureTW, result.departureStages);
        }

        /// <summary>The burn from a circular parking orbit at <paramref name="parkAltM"/> (the mission's aim perigee).</summary>
        public static DepartureBurn Compute(string kind, double targetApoKm, double targetC3, double parkAltM,
            double availableMps, double tw, IReadOnlyList<DepartureStage> stages)
        {
            double need = MissionScore.DepartureRequiredMps(kind, targetApoKm, targetC3, parkAltM, tw);
            double available = availableMps > 0 ? availableMps : 0;
            bool covered = !double.IsNaN(need) && available + 1e-6 >= need;
            var b = new DepartureBurn
            {
                Kind = kind,
                ParkAltM = parkAltM,
                TargetApoKm = targetApoKm,
                TargetC3 = targetC3,
                NeedMps = need,
                AvailableMps = available,
                Covered = covered,
                SpentMps = covered ? need : available,
                ShortMps = covered ? 0 : need - available,
                LeftMps = covered ? Math.Max(0, available - need) : 0,
                LossFraction = MissionScore.DepartureLoss(tw),
            };
            b.Sample(stages);
            var end = b.profile[b.profile.Length - 1];
            b.ReachedApoKm = end.ApoKm;
            b.ReachedC3 = end.C3Km2PerS2;
            return b;
        }

        struct Leg
        {
            public double M0, ExhaustMps, ThrustN, Dv, Seconds;
        }

        void Sample(IReadOnlyList<DepartureStage> stages)
        {
            var legs = new List<Leg>();
            double left = SpentMps, seconds = 0, prop = 0;
            bool timed = stages != null && stages.Count > 0;
            for (int i = 0; timed && i < stages.Count && left > 1e-9; i++)
            {
                var s = stages[i];
                double ve = s.IspVac * Atmosphere.G0;
                if (!(ve > 0) || !(s.PropKg > 0) || !(s.StackMassKg > s.PropKg)) continue;
                if (!(s.ThrustVacN > 0)) { timed = false; break; }
                double dv = Math.Min(left, ve * Math.Log(s.StackMassKg / (s.StackMassKg - s.PropKg)));
                double used = s.StackMassKg * (1 - Math.Exp(-dv / ve));
                var leg = new Leg { M0 = s.StackMassKg, ExhaustMps = ve, ThrustN = s.ThrustVacN, Dv = dv, Seconds = used * ve / s.ThrustVacN };
                legs.Add(leg);
                prop += used;
                seconds += leg.Seconds;
                left -= dv;
            }
            // A budget that does not cover the Δv spent cannot time the burn.
            timed = timed && legs.Count > 0 && left <= 1e-3;
            if (timed)
            {
                PropellantKg = prop;
                BurnSeconds = seconds;
            }
            profile = new DepartureSample[SampleCount];
            for (int i = 0; i < SampleCount; i++)
            {
                double f = i / (double)(SampleCount - 1);
                double spent = i == SampleCount - 1 ? SpentMps : timed ? SpentAt(legs, f * seconds) : f * SpentMps;
                profile[i] = Orbit(spent);
            }
        }

        static double SpentAt(List<Leg> legs, double t)
        {
            double gained = 0;
            for (int i = 0; i < legs.Count; i++)
            {
                var leg = legs[i];
                if (t >= leg.Seconds) { gained += leg.Dv; t -= leg.Seconds; continue; }
                double mass = leg.M0 - leg.ThrustN * t / leg.ExhaustMps;
                return gained + leg.ExhaustMps * Math.Log(leg.M0 / mass);
            }
            return gained;
        }

        /// <summary>Vis-viva at the parking perigee with the impulsive-equivalent Δv, spent / (1 + loss).</summary>
        DepartureSample Orbit(double spent)
        {
            double r = Gravity.R_EARTH + ParkAltM;
            double v = Math.Sqrt(Gravity.MU_EARTH / r) + spent / (1 + LossFraction);
            double c3 = v * v - 2 * Gravity.MU_EARTH / r;
            // Bound: a = -μ/C3, and the apogee radius is 2a minus the perigee radius.
            double apo = c3 < 0 ? (-2 * Gravity.MU_EARTH / c3 - r - Gravity.R_EARTH) / 1000.0 : double.PositiveInfinity;
            return new DepartureSample { SpentMps = spent, ApoKm = apo, C3Km2PerS2 = c3 / 1e6 };
        }
    }

    /// <summary>The burn in words: the result card's line and the pieces the flight banner shares with it.</summary>
    public static class DepartureBurnText
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        const double GtoApoKm = 35786;

        public static string Name(DepartureBurn b) => b.Kind == "c3" ? "Departure burn" : "Transfer burn";
        public static string Whole(double x) => Math.Round(x).ToString("#,0", Inv);
        /// <summary>A shortfall never reads as zero.</summary>
        public static string Short(DepartureBurn b) => Whole(Math.Max(1, b.ShortMps));
        public static string TargetC3(DepartureBurn b) => b.TargetC3.ToString("0.0#", Inv);

        /// <summary>"45 s" or "3 min 12 s".</summary>
        public static string Duration(double seconds)
        {
            long s = (long)Math.Round(seconds);
            if (s < 60) return s.ToString(Inv) + " s";
            return (s / 60).ToString(Inv) + " min" + (s % 60 == 0 ? "" : " " + (s % 60).ToString(Inv) + " s");
        }

        public static string CardLine(DepartureBurn b)
        {
            if (b.Covered)
            {
                string line = Name(b) + " " + Whole(b.SpentMps) + " m/s"
                    + (double.IsNaN(b.BurnSeconds) ? "" : " in " + Duration(b.BurnSeconds)) + ". ";
                if (b.Kind == "c3")
                    line += "C3 " + TargetC3(b) + " km²/s², " + (b.LunarTarget ? "on a path to the Moon." : "on its departure path.");
                else
                    line += "Apogee " + Whole(b.ReachedApoKm) + " km" + (Math.Abs(b.TargetApoKm - GtoApoKm) < 1 ? " (GTO)." : ".");
                double spare = Math.Floor(b.LeftMps);
                return spare >= 1 ? line + " " + Whole(spare) + " m/s left." : line;
            }
            // Rounded down, so a burn that is barely short never reads as having arrived.
            double places = b.TargetC3 - b.ReachedC3 < 0.1 ? 100 : 10;
            string reached = b.Kind == "c3"
                ? "C3 " + (Math.Floor(b.ReachedC3 * places) / places).ToString("0.0#", Inv) + " km²/s², short of " + TargetC3(b) + "."
                : "Apogee " + Math.Floor(b.ReachedApoKm).ToString("#,0", Inv) + " km, short of " + Whole(b.TargetApoKm) + " km.";
            return Name(b) + " ran dry after " + Whole(b.SpentMps) + " m/s, " + Short(b) + " m/s short. " + reached;
        }
    }
}
