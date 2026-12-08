// The departure burn as the flight scene plays it: a few seconds of wall clock over the precomputed DepartureBurn
// profile, between the end of the flight and the result card. No Unity types and no physics: FlightDriver ticks it,
// the HUD reads Title / Counter / Reach, FailureHost waits while HoldsReport, and the skip button calls Skip.
//
// Fun pass (Dec 2026, #591 follow-up): the burn was a ~9 s show with nothing to do. Now it is a skill moment. The bulk
// of the burn plays fast (time-warped, the factor on the HUD), then the last stretch to the target slows down and a
// CUT OFF prompt with Good / Great / Perfect zones asks the player to call the cutoff just before guidance would. A tap
// freezes the picture where the burn really was (the precomputed profile at that moment: the honest Δv still to go and
// the apogee or C3 it had reached) and says a trim burn adds the rest. No tap: guidance cuts off on target, as before.
// Nothing here changes Result or the pass/fail: the total Δv is the same burn either way (DepartureBurn.SpentMps), so
// a hands-off flight and a tapped one score the same (MissionScore / FlightDebrief.DepartureMet). Only the skill star
// reads the grade. Tanks that run dry before the target get no prompt (there is nothing to cut off).
using System;
using System.Globalization;

namespace Kestrel.Core.Flight
{
    public enum DepartureShowPhase
    {
        /// <summary>No burn on this flight.</summary>
        Idle,
        /// <summary>Armed; the booster is still on its way down.</summary>
        Waiting,
        Ignition,
        Burning,
        /// <summary>Engine off, the end state held on screen.</summary>
        Cutoff,
        Done,
    }

    public sealed class DepartureBurnShow
    {
        public const double IgnitionSeconds = 1.2;
        /// <summary>The bulk of the burn (burn-time share 0 → <see cref="FinalFrom"/>), fast.</summary>
        public const double FastSeconds = 4.0;
        /// <summary>The final approach to the target (burn-time share <see cref="FinalFrom"/> → 1), slower, with the CUT OFF zones.</summary>
        public const double FinalSeconds = 3.0;
        public const double FinalFrom = 0.92;
        public const double BurningSeconds = FastSeconds + FinalSeconds;
        public const double CutoffSeconds = 1.8;
        /// <summary>CUT OFF zones, wall seconds before guidance's own cutoff: Perfect, Great, Good (earlier is Early).</summary>
        public const double PerfectS = 0.3, GreatS = 0.75, GoodS = 1.5;
        public const string CutLabel = "CUT OFF";
        public const double WallSeconds = IgnitionSeconds + BurningSeconds + CutoffSeconds;
        public const string SkipLabel = "Skip burn";
        /// <summary>Spoken as the burn enters the CUT OFF zones (Good and later).</summary>
        public const string SpokenCutNow = "Cut off now.";

        public DepartureBurn Burn { get; private set; }
        public DepartureShowPhase Phase { get; private set; }
        /// <summary>"played", "skipped", "reduced" (Reduce Motion) or "watchdog" once Done; null before.</summary>
        public string End { get; private set; }
        double wall, watched, watchMark = double.NaN;
        /// <summary>Burn-time share where the player cut off; NaN when guidance did (or the burn was skipped).</summary>
        double cutAt = double.NaN;

        /// <summary>The CUT OFF prompt opened on this burn (the skill check applies): set when the burn first enters the
        /// actionable Burning phase, never during ignition. Covered burns only, not Reduce Motion.</summary>
        public bool SkillOffered { get; private set; }
        /// <summary>The cutoff grade: Perfect / Great / Good / Early for a tap, Auto when guidance cut off or the burn was skipped.</summary>
        public StageTapGrade CutGrade { get; private set; }
        /// <summary>Δv still to go when the player cut off (m/s): the trim burn's size. 0 without a tap.</summary>
        public double CutShortMps { get; private set; }
        /// <summary>Counts cutoff grades, so a HUD reacts once.</summary>
        public int CutSerial { get; private set; }

        public bool Playing => Phase == DepartureShowPhase.Ignition || Phase == DepartureShowPhase.Burning || Phase == DepartureShowPhase.Cutoff;
        /// <summary>True from arming until the show is over: the result card waits for it.</summary>
        public bool HoldsReport => Phase == DepartureShowPhase.Waiting || Playing;

        public void Reset()
        {
            Burn = null;
            Phase = DepartureShowPhase.Idle;
            End = null;
            wall = watched = 0;
            watchMark = double.NaN;
            cutAt = double.NaN;
            SkillOffered = false;
            CutGrade = StageTapGrade.None;
            CutShortMps = 0;
        }

        public void Arm(DepartureBurn burn, bool reduceMotion)
        {
            Reset();
            if (burn == null) return;
            Burn = burn;
            Phase = DepartureShowPhase.Waiting;
            if (reduceMotion) Finish("reduced");
        }

        /// <summary>One frame. <paramref name="blocked"/> (the booster still flying) holds the start, never a running burn.</summary>
        public void Tick(double wallDt, bool blocked)
        {
            if (Phase == DepartureShowPhase.Waiting)
            {
                if (!blocked) Phase = DepartureShowPhase.Ignition;
                return;
            }
            if (!Playing) return;
            wall = OrbitCoast.Advance(wall, wallDt, wallDt);
            if (wall >= WallSeconds - 1e-9) Finish("played");
            else if (wall >= IgnitionSeconds + BurningSeconds - 1e-9) { CutOffByGuidance(); Phase = DepartureShowPhase.Cutoff; }
            else if (wall >= IgnitionSeconds - 1e-9)
            {
                Phase = DepartureShowPhase.Burning;
                // The check applies only once CUT OFF is actually on screen: a skip during ignition (or a hitch that jumps
                // straight past the burn) never showed the prompt, so it must not count as a missed skill check.
                if (CutoffOpen) SkillOffered = true;
            }
        }

        /// <summary>True while CUT OFF is on the HUD: burning toward a target the tanks can reach, no cut yet.</summary>
        public bool CutoffOpen => Phase == DepartureShowPhase.Burning && Burn != null && Burn.Covered && CutGrade == StageTapGrade.None;

        /// <summary>Wall seconds until guidance's own cutoff (the end of the burn).</summary>
        public double SecondsToGuidanceCut => Math.Max(0, IgnitionSeconds + BurningSeconds - wall);

        /// <summary>The CUT OFF grade for a tap now, by wall seconds before guidance's cutoff.</summary>
        public static StageTapGrade GradeAt(double secondsLeft)
        {
            if (double.IsNaN(secondsLeft) || secondsLeft < 0) secondsLeft = 0;
            if (secondsLeft <= PerfectS) return StageTapGrade.Perfect;
            if (secondsLeft <= GreatS) return StageTapGrade.Great;
            if (secondsLeft <= GoodS) return StageTapGrade.Good;
            return StageTapGrade.Early;
        }

        /// <summary>The player's CUT OFF. Freezes the burn where it is (the honest end state) and grades the timing.
        /// False when the prompt is not open.</summary>
        public bool Cut()
        {
            if (!CutoffOpen) return false;
            double f = BurnFraction(wall);
            var grade = GradeAt(SecondsToGuidanceCut);
            cutAt = f;
            CutShortMps = Math.Max(0, Burn.SpentMps - Burn.At(f).SpentMps);
            Resolve(grade);
            wall = IgnitionSeconds + BurningSeconds;
            Phase = DepartureShowPhase.Cutoff;
            return true;
        }

        void CutOffByGuidance()
        {
            if (SkillOffered && CutGrade == StageTapGrade.None) Resolve(StageTapGrade.Auto);
        }

        void Resolve(StageTapGrade g)
        {
            CutGrade = g;
            CutSerial++;
        }

        /// <summary>Burn-time share (0..1) at <paramref name="w"/> wall seconds into the show: fast to <see cref="FinalFrom"/>,
        /// then the slower final approach.</summary>
        public static double BurnFraction(double w)
        {
            double b = w - IgnitionSeconds;
            if (!(b > 0)) return 0;
            if (b < FastSeconds) return FinalFrom * b / FastSeconds;
            double u = (b - FastSeconds) / FinalSeconds;
            return u >= 1 ? 1 : FinalFrom + (1 - FinalFrom) * u;
        }

        /// <summary>How much faster than the real burn the picture plays right now (×), from the burn's real duration.
        /// 0 when unknown or not burning.</summary>
        public double WarpFactor
        {
            get
            {
                if (Phase != DepartureShowPhase.Burning || Burn == null || double.IsNaN(Burn.BurnSeconds) || !(Burn.BurnSeconds > 0)) return 0;
                double b = wall - IgnitionSeconds;
                double share = b < FastSeconds ? FinalFrom / FastSeconds : (1 - FinalFrom) / FinalSeconds;
                return Burn.BurnSeconds * share;
            }
        }

        /// <summary>Jump to the end state. False when no burn is on screen.</summary>
        public bool Skip()
        {
            if (!Playing) return false;
            Finish("skipped");
            return true;
        }

        /// <summary>
        /// Failsafe for a show nobody ticks (a disabled driver): counts real time while it plays, or while it waits with
        /// nothing blocking it (<paramref name="blocked"/>: the booster still flying), a hitch as one capped step, and ends
        /// it well after it should have finished, so the report can never be held forever.
        /// </summary>
        public void Watch(double unscaledTime, bool blocked = false)
        {
            bool stalled = Playing || (Phase == DepartureShowPhase.Waiting && !blocked);
            if (!stalled) { watchMark = double.NaN; watched = 0; return; }
            watched += OrbitCoast.WatchdogCredit(watchMark, unscaledTime, out watchMark);
            if (watched >= WallSeconds + 2) Finish("watchdog");
        }

        void Finish(string how)
        {
            // Skipped, Reduce Motion or the watchdog without a tap: guidance cut off on target (no credit).
            CutOffByGuidance();
            Phase = DepartureShowPhase.Done;
            End = how;
            wall = WallSeconds;
        }

        /// <summary>0 at ignition, 1 from cutoff on.</summary>
        public double Progress => !double.IsNaN(cutAt) && (Phase == DepartureShowPhase.Done || Phase == DepartureShowPhase.Cutoff) ? cutAt
            : Phase == DepartureShowPhase.Done || Phase == DepartureShowPhase.Cutoff ? 1
            : Phase == DepartureShowPhase.Burning ? BurnFraction(wall) : 0;

        /// <summary>The player cut the burn off (the picture holds where it was).</summary>
        public bool PlayerCut => !double.IsNaN(cutAt);

        public DepartureSample Now => Burn != null ? Burn.At(Progress) : default;

        /// <summary>Plume throttle 0..1.</summary>
        public double Throttle => Phase == DepartureShowPhase.Burning ? 1
            : Phase == DepartureShowPhase.Ignition ? Math.Min(1, Math.Max(0, wall / IgnitionSeconds)) : 0;

        public string Title
        {
            get
            {
                if (Burn == null) return "";
                if (Phase == DepartureShowPhase.Cutoff || Phase == DepartureShowPhase.Done)
                {
                    if (PlayerCut) return SkillToastText.Cutoff(CutGrade, CutShortMps).Title;
                    if (!Burn.Covered) return "Tanks dry · " + DepartureBurnText.Short(Burn) + " m/s short";
                    if (Burn.Kind != "c3") return "SECO-2 · GTO reached";
                    return Burn.LunarTarget ? "SECO-2 · Moon-bound" : "SECO-2 · departure set";
                }
                if (Burn.Kind != "c3") return "TRANSFER BURN";
                return Burn.LunarTarget ? "TRANS-LUNAR INJECTION" : "DEPARTURE BURN";
            }
        }

        /// <summary>The live counter: Δv spent against needed.</summary>
        public string Counter => Burn == null ? ""
            : "Δv " + DepartureBurnText.Whole(Now.SpentMps) + " / " + DepartureBurnText.Whole(Burn.NeedMps) + " m/s";

        /// <summary>The orbit climbing: apogee on a transfer, C3 on a departure.</summary>
        public string Reach => Burn == null ? ""
            : Burn.Kind == "c3" ? "C3 " + Now.C3Km2PerS2.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " km²/s²"
            : "apogee " + DepartureBurnText.Whole(Now.ApoKm) + " km";

        public string Detail
        {
            get
            {
                if (Burn == null) return "";
                if (PlayerCut && (Phase == DepartureShowPhase.Cutoff || Phase == DepartureShowPhase.Done))
                    return Reach + " · " + SkillToastText.Cutoff(CutGrade, CutShortMps).Detail;
                return Counter + " · " + Reach;
            }
        }

        /// <summary>The target the cutoff aims at, in the same words as <see cref="Reach"/>.</summary>
        public string Target => Burn == null ? ""
            : Burn.Kind == "c3" ? "C3 " + DepartureBurnText.TargetC3(Burn) + " km²/s²"
            : "apogee " + DepartureBurnText.Whole(Burn.TargetApoKm) + " km";

        /// <summary>
        /// The CUT OFF prompt for the dock while <see cref="CutoffOpen"/>: a zoned ring like STAGE (Good, Great, Perfect up to
        /// guidance's cutoff), the live counter and reach as its detail, and Skip burn as its second button. Null otherwise.
        /// </summary>
        public AscentPrompt? Prompt()
        {
            if (!CutoffOpen) return null;
            var inv = CultureInfo.InvariantCulture;
            double left = SecondsToGuidanceCut;
            var now = GradeAt(left);
            double warp = WarpFactor;
            string chip = warp > 1.5 ? "  ⏩ ×" + Math.Round(warp).ToString("0", inv) : "";
            var p = new AscentPrompt
            {
                Call = AscentCall.Burn,
                Eyebrow = Title + chip,
                Quote = now == StageTapGrade.Early ? "Cut off right at " + Target + "!" : "CUT OFF NOW! " + StagingWindow.Word(now),
                Detail = Counter + " · " + Reach,
                Primary = CutLabel,
                SkipLabel = SkipLabel,
                Soft = true,
                Zoned = true,
                Marker = Math.Max(0, Math.Min(1, (wall - IgnitionSeconds) / BurningSeconds)),
                GoodStart = 1 - GoodS / BurningSeconds,
                GreatStart = 1 - GreatS / BurningSeconds,
                PerfectStart = 1 - PerfectS / BurningSeconds,
                LeftS = left,
                // Two lines, so VoiceOver hears the prompt open and again as the cutoff zones arrive (SkillCues speaks
                // each change once).
                Spoken = now == StageTapGrade.Early
                    ? "Burning to " + Target + ". Tap cut off just before the target."
                    : SpokenCutNow,
            };
            p.GreenStart = p.GreatStart;
            p.GreenEnd = 1;
            p.InGreen = StagingWindow.Skilled(now);
            return p;
        }
    }
}
