// Max-Q throttle (fun upgrade 3, Dec 2026). As the air load (dynamic pressure q = ½ρv²) climbs on the first stage, the
// HUD asks the player to THROTTLE DOWN. Held down, a q-limiter eases the throttle just enough to hold the load near
// TargetStress of the airframe's limit (down to DownThrottle at most), so the peak load is lower on a tight design and
// a roomy one keeps its climb (a deep dip on a no-law workhorse cut off eccentric: DECISIONS #83, KH-3/KH-5 live pad);
// once q has peaked and fallen away the HUD asks for THROTTLE UP. Down before the peak and back up quickly earns the
// max-Q skill check. Ignoring it flies full throttle (or the design's own law) through the peak: the airframe takes the
// higher load, and on a tight design q can pass its structural limit (FailureModel StructuralMaxQ breaks it up).
// Real history (educational text only): the Space Shuttle throttled its main engines to about 65–72 % through max-Q,
// and Saturn V and Falcon 9 flights ease off near Mach 1 for the same reason.
// No input means scale 1 on every step, so a hands-off flight is bit-identical to before. Pure: no clock, no sim.
using System;
using Kestrel.Core.Physics;

namespace Kestrel.Core.Flight
{
    public enum MaxQPhase
    {
        /// <summary>The load has not reached the prompt yet.</summary>
        Waiting = 0,
        /// <summary>THROTTLE DOWN: q is climbing toward its peak.</summary>
        Rising = 1,
        /// <summary>THROTTLE UP: q has peaked and fallen away (only while the player is still throttled down).</summary>
        Through = 2,
        Done = 3,
    }

    public enum MaxQGrade
    {
        None = 0,
        /// <summary>Down before the peak, back up within <see cref="MaxQCall.UpPerfectS"/>.</summary>
        Perfect = 1,
        /// <summary>Down before the peak, back up within <see cref="MaxQCall.UpGoodS"/>.</summary>
        Good = 2,
        /// <summary>Down only after the peak, or so slow back up that the throttle came up by itself.</summary>
        Late = 3,
        /// <summary>Throttled back up before the peak.</summary>
        Early = 4,
        /// <summary>Never throttled down.</summary>
        Ignored = 5,
    }

    public sealed class MaxQCall
    {
        /// <summary>The throttle a THROTTLE DOWN holds (fraction of full), never below the engine's own floor.</summary>
        public const double DownThrottle = 0.80;
        /// <summary>THROTTLE DOWN appears at this share of the structural q limit...</summary>
        public const double ArmQLimFraction = 0.5;
        /// <summary>...or, on a design with its own max-Q law, at this share of where that law engages
        /// (GuidanceProfile.MaxQReferencePa × MaxQBucketFraction), whichever comes first...</summary>
        public const double ArmLawFraction = 0.8;
        /// <summary>...and never below this (Pa).</summary>
        public const double ArmFloorPa = 8000;
        /// <summary>...once the load's climb has slowed to this relative rate (per second, smoothed over about a second), so
        /// the prompt comes a few seconds before the peak rather than half a minute early.</summary>
        public const double ArmRatePerS = 0.03;
        /// <summary>A held THROTTLE DOWN never lasts longer than this (sim seconds): then THROTTLE UP is asked for anyway.
        /// The Shuttle's throttle bucket lasted about half a minute; a game rocket on a low thrust margin cannot afford that.</summary>
        public const double MaxHoldS = 10.0;
        /// <summary>A THROTTLE DOWN this soon after the peak still counts as before it (reaction time).</summary>
        public const double DownGraceS = 1.0;
        /// <summary>Throttled down, the rocket keeps at least this thrust-to-weight, so easing off never stalls the climb.</summary>
        public const double MinHoldTwr = 1.3;
        /// <summary>Max-Q has passed once q falls below this share of its running peak.</summary>
        public const double PassFraction = 0.90;
        /// <summary>Back up within this (sim seconds after max-Q passed) is Perfect.</summary>
        public const double UpPerfectS = 1.5;
        /// <summary>Back up within this is Good. Past it the throttle comes back up by itself (Late), so nobody stays slow.</summary>
        public const double UpGoodS = 3.0;
        /// <summary>Reduce Motion: the up window is this much longer.</summary>
        public const double ReducedScale = 1.5;
        /// <summary>The prompt never opens above this altitude (m): the air is too thin to matter.</summary>
        public const double MaxArmAltM = 30000;
        /// <summary>Held down, the throttle eases only as far as it takes to keep the air load near this share of the limit
        /// (a q-limiter, like a real throttle bucket). A design with structural margin to spare barely changes its climb;
        /// a tight one eases off properly. Below it the engines stay at full.</summary>
        public const double TargetStress = 0.85;
        /// <summary>How hard the q-limiter eases per unit of load over the target.</summary>
        public const double LimiterGain = 3.0;
        /// <summary>The load bar's safe zone ends at this share of the limit.</summary>
        public const double SafeStress = 0.80;

        readonly double qLimPa, throttleMin, scaleUp;
        double lastQ = double.NaN, rateEma = double.NaN, maxSeen, maxSeenT = double.NaN, fullTwr = double.NaN, applied = 1;

        public MaxQCall(double qLimPa, bool lawSet, double throttleMin, bool reduceMotion)
        {
            this.qLimPa = qLimPa > 1000 ? qLimPa : 0;
            this.throttleMin = double.IsNaN(throttleMin) || throttleMin < 0 ? 0 : throttleMin > 1 ? 1 : throttleMin;
            scaleUp = reduceMotion ? ReducedScale : 1;
            ArmPa = ArmFor(this.qLimPa, lawSet);
            // A design with its own max-Q law flies it (GuidanceProfile, DECISIONS #89): the flight computer has max-Q, so
            // no prompt. The player's throttle is for the designs without one.
            CanThrottle = this.throttleMin < 0.999 && !lawSet;
        }

        /// <summary>The q (Pa) at which THROTTLE DOWN appears for a design with this limit and law.</summary>
        public static double ArmFor(double qLimPa, bool lawSet)
        {
            double arm = qLimPa > 1000 ? ArmQLimFraction * qLimPa : GuidanceProfile.MaxQReferencePa * ArmQLimFraction;
            if (lawSet)
            {
                double law = ArmLawFraction * GuidanceProfile.MaxQReferencePa * GuidanceProfile.MaxQBucketFraction;
                if (law < arm) arm = law;
            }
            return arm < ArmFloorPa ? ArmFloorPa : arm;
        }

        public double ArmPa { get; }
        /// <summary>False when the first stage cannot throttle at all (floor at full), or the design flies its own max-Q law:
        /// the prompt never opens.</summary>
        public bool CanThrottle { get; }
        public MaxQPhase Phase { get; private set; }
        public MaxQGrade Grade { get; private set; }
        /// <summary>The player is holding the throttle down.</summary>
        public bool Down { get; private set; }
        /// <summary>The prompt opened on this flight (the check applies).</summary>
        public bool Offered { get; private set; }
        public double PeakQPa { get; private set; }
        public double PeakT { get; private set; } = double.NaN;
        public double DownT { get; private set; } = double.NaN;
        public double ThroughT { get; private set; } = double.NaN;
        /// <summary>Seconds after max-Q passed that the player throttled back up (NaN until then).</summary>
        public double UpAfterS { get; private set; } = double.NaN;
        /// <summary>q over the structural limit right now and at its worst (0 when the limit is unknown).</summary>
        public double LiveStress { get; private set; }
        public double PeakStress { get; private set; }
        /// <summary>Counts grade changes (0 or 1) and toggles, so a HUD can react once.</summary>
        public int Serial { get; private set; }
        double lastT;

        public bool PromptOpen => Phase == MaxQPhase.Rising || Phase == MaxQPhase.Through;
        public bool Hit => Grade == MaxQGrade.Perfect || Grade == MaxQGrade.Good;
        public double UpPerfect => UpPerfectS * scaleUp;
        public double UpGood => UpGoodS * scaleUp;
        public double DownGrace => DownGraceS * scaleUp;
        /// <summary>The throttle (fraction) a held THROTTLE DOWN flies.</summary>
        public double DownLevel => DownThrottle < throttleMin ? throttleMin : DownThrottle;

        /// <summary>The extra throttle scale for this step. 1 unless the player holds it down on the first stage. While the
        /// design's own max-Q law already holds the throttle lower, the player's hold adds nothing (the flight computer is
        /// already easing off), so the two never stack below the engine's floor.</summary>
        public double Scale(in AscentSample s)
        {
            if (!s.Thrusting || s.StageIndex != 0 || s.MaxQThrottling) { applied = 1; return 1; }
            if (!Down) { applied = 1; return 1; }
            double level = 1;
            if (qLimPa > 0)
            {
                double over = LiveStress - TargetStress;
                if (over > 0) level = 1 - LimiterGain * over;
            }
            else level = DownLevel;
            if (level < DownLevel) level = DownLevel;
            if (fullTwr > 0 && !double.IsInfinity(fullTwr))
            {
                double floor = MinHoldTwr / fullTwr;
                if (floor > level) level = floor;
            }
            if (level > 1) level = 1;
            applied = level;
            return level;
        }

        public void Step(in AscentSample s)
        {
            double dt = double.IsNaN(lastQ) ? 0 : s.T - lastT;
            lastT = s.T;
            double q = s.QPa > 0 ? s.QPa : 0;
            if (dt > 1e-6 && q > 1)
            {
                double rate = (q - lastQ) / dt / q;
                double k = dt >= 1 ? 1 : dt;
                rateEma = double.IsNaN(rateEma) ? rate : rateEma + (rate - rateEma) * k;
            }
            if (s.Thrusting && s.MassKg > 1 && s.ThrustN > 0 && applied > 0.05)
                fullTwr = s.ThrustN / applied / (s.MassKg * Atmosphere.G0);

            if (q > maxSeen) { maxSeen = q; maxSeenT = s.T; }
            LiveStress = qLimPa > 0 ? q / qLimPa : 0;
            if (Offered && LiveStress > PeakStress) PeakStress = LiveStress;
            switch (Phase)
            {
                case MaxQPhase.Waiting:
                    if (s.StageIndex > 0) { Phase = MaxQPhase.Done; break; }
                    if (!CanThrottle) break;
                    // The design's own max-Q law is already easing the throttle: the flight computer has this one, no prompt.
                    if (s.MaxQThrottling) { Phase = MaxQPhase.Done; break; }
                    bool slowing = !double.IsNaN(rateEma) && rateEma <= ArmRatePerS;
                    if (s.Thrusting && q >= ArmPa && s.AltM <= MaxArmAltM && slowing && q >= PassFraction * maxSeen)
                    {
                        Phase = MaxQPhase.Rising;
                        Offered = true;
                        PeakQPa = maxSeen;
                        PeakT = maxSeenT;
                        PeakStress = LiveStress;
                        Serial++;
                    }
                    else if (s.AltM > MaxArmAltM) Phase = MaxQPhase.Done;
                    break;
                case MaxQPhase.Rising:
                    if (q > PeakQPa) { PeakQPa = q; PeakT = s.T; }
                    if (s.StageIndex > 0 || !s.Thrusting) { Finish(); break; }
                    if (q < PassFraction * PeakQPa || (Down && s.T - DownT >= MaxHoldS))
                    {
                        ThroughT = s.T;
                        if (Down) { Phase = MaxQPhase.Through; Serial++; }
                        else Finish();
                    }
                    break;
                case MaxQPhase.Through:
                    if (s.StageIndex > 0 || !s.Thrusting || s.T - ThroughT >= UpGood)
                    {
                        // Too slow (or the stage ended): the throttle comes back up by itself. No softlock, no bonus.
                        Down = false;
                        UpAfterS = s.T - ThroughT;
                        Resolve(MaxQGrade.Late);
                    }
                    break;
            }
            lastQ = q;
        }

        /// <summary>
        /// Coast warp's lead (fun pass): sim seconds until the load could reach <see cref="ArmPa"/> at its current climb
        /// rate, times <see cref="ArmLeadShare"/> (a margin in case q accelerates; on the starters the plain linear figure
        /// already comes in early, because q's climb slows toward its peak). 0 once there, or while the rate is unknown or not climbing,
        /// so the estimate never warps into the prompt blind.
        /// </summary>
        public const double ArmLeadShare = 0.8;

        public double SecondsToArm()
        {
            if (Phase != MaxQPhase.Waiting || !CanThrottle) return Phase == MaxQPhase.Done ? double.PositiveInfinity : 0;
            double q = double.IsNaN(lastQ) ? 0 : lastQ;
            if (q >= ArmPa || double.IsNaN(rateEma) || !(rateEma > 0) || !(q > 1)) return 0;
            return ArmLeadShare * (ArmPa - q) / (rateEma * q);
        }

        /// <summary>The player's tap (THROTTLE DOWN / THROTTLE UP). Returns false when no prompt is open.</summary>
        public bool Toggle()
        {
            if (Phase == MaxQPhase.Rising)
            {
                Down = !Down;
                // DownT is the start of the CURRENT hold: let go and grab it again after the peak and the grade sees the
                // later hold, not the first tap (no Perfect for flying full throttle through the peak).
                if (Down) DownT = lastT;
                if (!Down) earlyUp = true;
                Serial++;
                return true;
            }
            if (Phase == MaxQPhase.Through && Down)
            {
                Down = false;
                UpAfterS = lastT - ThroughT;
                bool beforePeak = !double.IsNaN(DownT) && DownT <= PeakT + DownGrace + 1e-9;
                MaxQGrade g = !beforePeak ? MaxQGrade.Late
                    : UpAfterS <= UpPerfect + 1e-9 ? MaxQGrade.Perfect
                    : UpAfterS <= UpGood + 1e-9 ? MaxQGrade.Good
                    : MaxQGrade.Late;
                Resolve(g);
                return true;
            }
            return false;
        }

        bool earlyUp;

        /// <summary>The prompt's Skip: fly the design's own throttle, no bonus. Releases a held throttle.</summary>
        public bool Decline()
        {
            if (!PromptOpen) return false;
            bool wasDown = Down;
            Down = false;
            Resolve(wasDown || !double.IsNaN(DownT) ? MaxQGrade.Late : MaxQGrade.Ignored);
            return true;
        }

        void Finish()
        {
            // The prompt ends with the player not holding the throttle down (or the stage ended).
            bool wasDown = Down;
            Down = false;
            if (wasDown) Resolve(MaxQGrade.Late);
            else if (double.IsNaN(DownT)) Resolve(MaxQGrade.Ignored);
            else Resolve(earlyUp ? MaxQGrade.Early : MaxQGrade.Late);
        }

        void Resolve(MaxQGrade g)
        {
            if (Phase == MaxQPhase.Done && Grade != MaxQGrade.None) return;
            Grade = g;
            Phase = MaxQPhase.Done;
            Serial++;
        }

        /// <summary>Short HUD word for a grade.</summary>
        public static string Word(MaxQGrade g)
        {
            switch (g)
            {
                case MaxQGrade.Perfect: return "PERFECT MAX-Q!";
                case MaxQGrade.Good: return "GOOD MAX-Q";
                case MaxQGrade.Late: return "MAX-Q: LATE";
                case MaxQGrade.Early: return "MAX-Q: UP TOO SOON";
                case MaxQGrade.Ignored: return "";
                default: return "";
            }
        }
    }
}
