// Live flight board, laid out like a launch webcast: a short run of mission events, the one
// happening now, and a plain reading of how this design is doing against the trip it was built for.
// No Unity types. The same time and the same sheet always produce the same chips.
using System;
using System.Collections.Generic;
using Kestrel.Core;
using Kestrel.Core.Timeline;

namespace Kestrel.Core.Flight
{
    public enum ChipState { Past, Now, Next }

    public sealed class WebcastChip
    {
        public string Id;
        public string Label;
        public string Clock;
        public ChipState State;
        public int Index;
    }

    public sealed class DesignPulse
    {
        public string Verdict;
        public string Detail;
        /// <summary>Speed so far divided by the mission's required speed. Above 1 means the speed is there.</summary>
        public double SpeedFraction;
        /// <summary>Live dynamic pressure divided by the design's max-Q readout. 0 when that readout is missing.</summary>
        public double HeatFraction;
    }

    public static class WebcastBoard
    {
        public const int Behind = 1;
        public const int Ahead = 3;
        public const double HeatWarn = 0.85;

        // The stage banner (h-verdict) lines. Every verdict Pulse and Lost can return; the HUD layout tests fit each one.
        public const string VerdictCount = "On the count";
        public const string VerdictHeating = "Heating hard";
        public const string VerdictSpeed = "Speed is there";
        public const string VerdictClimbing = "Climbing";
        public const string VerdictPastGoal = "Past the goal";
        public const string VerdictShort = "Short on speed";
        public const string VerdictOnTrack = "On track";
        public const string VerdictLost = "Vehicle lost";
        public const string VerdictOrbit = OrbitCoast.CalloutOrbit;
        public const string VerdictApogee = OrbitCoast.CalloutApogee;
        public const string SkipHint = "Tap to skip";
        public static readonly string[] Verdicts =
        {
            VerdictCount, VerdictHeating, VerdictSpeed, VerdictClimbing, VerdictPastGoal, VerdictShort, VerdictOnTrack, VerdictLost,
            VerdictOrbit, VerdictApogee,
        };

        /// <summary>The climax banner while the post-cutoff coast plays: "Orbit!" or "Apogee!" over the orbit or apex line.</summary>
        public static DesignPulse Coast(OrbitCoast coast)
        {
            if (coast == null) return new DesignPulse { Verdict = VerdictOnTrack, Detail = "" };
            return new DesignPulse
            {
                Verdict = coast.Callout,
                Detail = coast.Detail + " · " + SkipHint,
                SpeedFraction = 1,
            };
        }

        /// <summary>Index of the latest beat whose nominal is at or before <paramref name="time"/>. -1 before the first.</summary>
        public static int CurrentIndex(IReadOnlyList<LaunchBeat> beats, double time)
        {
            int cur = -1;
            if (beats == null) return cur;
            for (int i = 0; i < beats.Count; i++)
                if (beats[i] != null && beats[i].Nominal <= time + 1e-9) cur = i;
            return cur;
        }

        /// <summary>The webcast strip: one beat behind, the current beat, and the next few. Empty when there is no sequence.</summary>
        public static List<WebcastChip> Window(IReadOnlyList<LaunchBeat> beats, double time)
        {
            var chips = new List<WebcastChip>();
            if (beats == null || beats.Count == 0) return chips;
            int cur = CurrentIndex(beats, time);
            int from = cur < 0 ? 0 : Math.Max(0, cur - Behind);
            int to = Math.Min(beats.Count - 1, (cur < 0 ? -1 : cur) + Ahead);
            for (int i = from; i <= to; i++)
            {
                var b = beats[i];
                if (b == null) continue;
                chips.Add(new WebcastChip
                {
                    Id = b.Id,
                    Label = PlayerText.Leak(b.Label) ? "" : (b.Label ?? ""),
                    Clock = TimelineClock.Clock(b.Nominal),
                    State = i < cur ? ChipState.Past : i == cur ? ChipState.Now : ChipState.Next,
                    Index = i,
                });
            }
            return chips;
        }

        /// <summary>
        /// How the flying design compares with the speed the mission asked for, and with its own max-Q readout.
        /// Before liftoff the verdict is the count, and the detail is the sheet's spare or shortfall.
        /// In flight "Short on speed" is <paramref name="shortOnSpeed"/>: the caller's LiveSpare has stayed below zero for
        /// LiveSpare.HoldS (Δv on board against the Δv still needed). The speed share of the budget no longer decides it.
        /// </summary>
        /// <param name="qLimitKpa">The airframe's structural limit, kPa (null when unknown): HEATING and "Q x of y" read against it.</param>
        /// <param name="verdict">The one predictor verdict for this design (DECISIONS #83). When known, the count line and
        /// in-flight "short" cue follow it; when null the sheet spare/shortfall is used as before.</param>
        /// <param name="shortOnSpeed">The caller's held live spare (LiveSpare.Short): the live sim has stayed below zero
        /// for 3 s (DECISIONS #90). The in-flight "short" cue reads this, not the speed share of the budget.</param>
        public static DesignPulse Pulse(bool flying, double altitudeM, double speedMps, double requiredMps, double spareMps, double qPa, double? qLimitKpa, string orbitLabel, double goalAltM = 0, FlightVerdict verdict = null, bool shortOnSpeed = false)
        {
            double req = requiredMps > 1 ? requiredMps : 1;
            double frac = flying ? speedMps / req : 0;
            double heat = 0;
            if (qLimitKpa.HasValue && qLimitKpa.Value > 0.1)
                heat = (qPa / 1000.0) / qLimitKpa.Value;
            string trip = string.IsNullOrEmpty(orbitLabel) ? "this trip" : orbitLabel;
            var pulse = new DesignPulse { SpeedFraction = frac, HeatFraction = heat };
            if (!flying)
            {
                pulse.Verdict = VerdictCount;
                string fromVerdict = FlightVerdict.CountLine(verdict, trip);
                // #473 / M-10: hops must not fall back to the sheet's orbital spare (it reads "short" on rockets that
                // fly the hop). Until the predictor remembers, keep Checking — never "89 m/s short" next to Ready.
                if (fromVerdict != null) pulse.Detail = fromVerdict;
                else if (goalAltM > 0) pulse.Detail = "Checking the test flight…";
                else pulse.Detail = spareMps >= 0
                    ? $"{spareMps:N0} m/s to spare for {trip}"
                    : $"{-spareMps:N0} m/s short for {trip}";
                return pulse;
            }
            bool heating = heat >= HeatWarn;
            bool underHop = goalAltM > 0 && altitudeM <= goalAltM * 1.05;
            bool pastHop = goalAltM > 0 && altitudeM > goalAltM * 1.08;
            if (heating) pulse.Verdict = VerdictHeating;
            else if (frac >= 1) pulse.Verdict = VerdictSpeed;
            else if (underHop || altitudeM < 10000) pulse.Verdict = VerdictClimbing;
            else if (pastHop) pulse.Verdict = VerdictPastGoal;
            else if (shortOnSpeed) pulse.Verdict = VerdictShort;
            else pulse.Verdict = VerdictOnTrack;
            string q = qLimitKpa.HasValue ? $" · Q {qPa / 1000:0} of {qLimitKpa.Value:0} kPa" : $" · Q {qPa / 1000:0} kPa";
            pulse.Detail = $"{speedMps / 1000:0.00} of {req / 1000:0.00} km/s{q}";
            return pulse;
        }

        /// <summary>The stack has come apart. The verdict stays on the board for the rest of the flight.</summary>
        public static DesignPulse Lost(string kind, double altitudeM)
        {
            string where = $"{altitudeM / 1000:0.0} km";
            string detail;
            switch (kind)
            {
                case "structural-maxq": detail = "The stack broke apart at " + where + "."; break;
                case "overg": detail = "The push snapped the stack at " + where + "."; break;
                case "tumble": detail = "It tumbled and came apart at " + where + "."; break;
                default: detail = "The vehicle came apart at " + where + "."; break;
            }
            return new DesignPulse { Verdict = VerdictLost, Detail = detail };
        }

        /// <summary>One line for a tapped event, using the live numbers. The same beat and the same pulse always read the same.</summary>
        public static string Callout(LaunchBeat beat, DesignPulse pulse, double altitudeM)
        {
            if (beat == null) return pulse != null ? pulse.Detail : "";
            string id = beat.Id ?? "";
            string name = string.IsNullOrEmpty(beat.Banner) ? beat.Label : beat.Banner;
            if (PlayerText.Leak(name)) name = "";
            string alt = $"{altitudeM / 1000:0.0} km";
            if (id.IndexOf("maxq", StringComparison.OrdinalIgnoreCase) >= 0 || id.IndexOf("max-q", StringComparison.OrdinalIgnoreCase) >= 0)
                return name + ". Thickest air on the way up. " + (pulse != null ? pulse.Detail : "");
            if (id.IndexOf("karman", StringComparison.OrdinalIgnoreCase) >= 0)
                return name + ". The edge of space is 100 km. You are at " + alt + ".";
            if (id.IndexOf("fairing", StringComparison.OrdinalIgnoreCase) >= 0)
                return name + ". The nose cone waits until the air is thin. You are at " + alt + ".";
            if (id.IndexOf("meco", StringComparison.OrdinalIgnoreCase) >= 0 || id.IndexOf("seco", StringComparison.OrdinalIgnoreCase) >= 0)
                return name + ". Engines stop. " + (pulse != null ? pulse.Detail : "");
            if (id.IndexOf("liftoff", StringComparison.OrdinalIgnoreCase) >= 0)
                return name + ". The pad lets go.";
            if (beat.Nominal < 0)
                return name + " at " + TimelineClock.Clock(beat.Nominal) + ".";
            return name + ". " + (pulse != null ? pulse.Verdict : "");
        }
    }
}
