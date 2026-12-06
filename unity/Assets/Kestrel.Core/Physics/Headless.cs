// Headless 2-D (equatorial-plane, inertial, Earth-centred) ascent simulator.
// State y = [x, y, vx, vy, m] (m, m/s, kg). Fixed-step RK4, no per-step allocations.
// Faithful port of web/js/physics/headless.js (same guidance, same step-size rule, same events).
// AscentSim exposes the loop one iteration at a time (Tick) so a render loop can drive it;
// Headless.Simulate runs it to completion exactly like the JS simulate().
using System;
using System.Collections.Generic;
using System.Globalization;
using Kestrel.Core.Flight;

namespace Kestrel.Core.Physics
{
    public sealed class SimStage
    {
        public double thrustSL, thrustVac, ispSL, ispVac, propMass, dryMass, diameter, cd = 0.3, throttleMin;
        // derived by Normalize
        public double mdot, area; public string warn;
        public SimStage Clone() => (SimStage)MemberwiseClone();
    }

    public sealed class SimOptions
    {
        public double payload = 0, targetAlt = 200e3, latitude = 28.5, dt = 0.05, tMax = 3000;
        public double kickSpeed = 60, kickAngleDeg = 4, sampleEvery = 0;
        public bool vacuum = false, rotate = true, cutoff = true;
        /// <summary>#344: the design has strap-ons, so the sim's stage 0 is the combined strap-on+core phase
        /// and the failure monitor checks the core as well as the strap-on during it.</summary>
        public bool hasStrapOn;
        /// <summary>
        /// Energy cutoff (#313, Kestrel Physics): the engines cut off when the specific orbital energy
        /// v²/2 − μ/r reaches <see cref="cutoffEnergy"/>, located inside the step by bisection, so a 0.2 s
        /// batch step and the 1/120 s live step cut off at the same state. Replaces the perigee-based cutoff.
        /// False keeps the JS simulate() parity path (perigee within 10 km of the target), which no Kestrel
        /// flight uses: MissionFlightSetup turns this on for the batch, the designer, the timeline and the pad.
        /// </summary>
        public bool energyCutoff;
        /// <summary>
        /// Target specific orbital energy, J/kg: −μ/(2a), a = R + (h_apo + h_peri)/2; C3/2 for a C3 target.
        /// NaN never cuts off (an apogee hop burns out). Only read when <see cref="energyCutoff"/> is set.
        /// </summary>
        public double cutoffEnergy = double.NaN;
        /// <summary>
        /// #313: when a designer profile's first-stage turn follows the flight path, steer along the air-relative
        /// velocity inside every integrator substep (as the built-in gravity turn, mode 2, already does) instead of
        /// holding the step-start angle for the whole step. Holding it lofted a 0.2 s batch step kilometres above the
        /// 1/120 s pad. False keeps the JS simulate() parity path.
        /// </summary>
        public bool continuousTurn;

        /// <summary>Specific orbital energy, J/kg, of an orbit with this apoapsis and periapsis altitude (metres).</summary>
        public static double EnergyFor(double apoAltM, double periAltM)
            => -Gravity.MU_EARTH / (2 * (Gravity.R_EARTH + 0.5 * (apoAltM + periAltM)));
        /// <summary>
        /// #341: the design carries the optional closed-loop guidance computer (Flight.GuidanceComputer). The upper stages
        /// steer to (aim altitude, vr = 0) at the energy cutoff instead of PEG-lite, and the live pitch nudge is held on
        /// them. Only read with <see cref="energyCutoff"/> on and a finite <see cref="cutoffEnergy"/>. False (the default)
        /// leaves every step identical to basic guidance ("pre-set pitch program, no correction").
        /// </summary>
        public bool closedLoopInsertion;
        /// <summary>#341: the closed loop's aim altitude, metres: the circular target, the parking orbit, or an elliptical
        /// target's perigee. NaN aims at <see cref="targetAlt"/>.</summary>
        public double closedLoopAimAlt = double.NaN;
        /// <summary>#341 reference runs only (Physics ruling 4): lift the upper-stage pitch clamp (sin p in [−0.6, 0.95]) to
        /// [−1, 1] so a run measures what the clamp itself costs. No flight sets it.</summary>
        public bool closedLoopRelaxPitch;
        /// <summary>Null keeps the built-in kick. A profile adds its pitch program and throttle caps.</summary>
        public Flight.GuidanceProfile guidance;
        /// <summary>Null leaves the flight on the v2 path: no failure checks, identical steps.</summary>
        public Flight.FailureMonitor monitor;
        /// <summary>Null is calm air. Drag, q and alpha stay on the nominal path.</summary>
        public Flight.SeededWind wind;
        /// <summary>
        /// Fairing jettison altitude in metres. 0 emits nothing. A positive value records one "fairing"
        /// event after max-Q, once altitude has reached it, and drops the fairing mass
        /// (<see cref="fairingMassKg"/>) from the stack at that moment (#335, JS parity:
        /// web/js/physics/headless.js drops fairingMass at the fairing-jettison event).
        /// MissionFlightSetup (live flight and FlightBatch) sets it from the design; Stack.SimInputs sets
        /// fairingMassKg from the design; the JS-parity goldens leave both 0.
        /// </summary>
        public double fairingJettisonAltM;
        /// <summary>
        /// #335: fairing shell mass in kg, dropped from the stack at the "fairing" event. 0 keeps the old
        /// marker-only event (and is the default, so direct Simulate calls and the JS-parity goldens are
        /// unchanged). Stack.SimInputs sets it from Mass.FairingMass(design); a design with no fairing has 0.
        /// </summary>
        public double fairingMassKg;
        /// <summary>
        /// The payload's heat limit for the fairing event, W/m². 0 keeps the plain release-height rule above. A positive
        /// value gates the "fairing" event on <see cref="Flight.FairingHeatGate"/> instead (Physics, KH-7 follow-up): the
        /// first time ½ρv³ on the air-relative speed drops under this limit and stays under it for 2 s, counting from the
        /// fairing call's arming height (fairingJettisonAltM − 12 km) up. The AscentDirector runs the same gate on the
        /// same state, so the event and the director's jettison cannot disagree. The mass drop follows the
        /// (possibly heat-gated) event.
        /// </summary>
        public double fairingMaxHeatFlux;
    }

    public sealed class SimEvent
    {
        public double t; public string type; public int? stage; public double? alt, v, apoAlt, periAlt;
        /// <summary>#369: inertial flight-path angle at the event, degrees (+ climbing). Set on burnout; null elsewhere.</summary>
        public double? gamma;
        /// <summary>#335: jettisoned fairing mass in kg, set on the "fairing" event; null elsewhere.</summary>
        public double? mass;
        public override string ToString() => $"T+{t:F1} {type}{(stage.HasValue ? " S" + stage : "")}";
    }

    public struct SimSample { public double t, alt, v, vrel, q, m, pitch; public int stage, mode; }

    /// <summary>One sample of a post-cutoff coast (<see cref="AscentSim.CoastTrack"/>): inertial planar state, sim seconds.</summary>
    public struct CoastState
    {
        public double t, x, y, vx, vy;
    }

    public sealed class SimResult
    {
        public string outcome; public double time; public List<SimEvent> events; public OrbitElements orbit;
        public double maxQ, maxQTime, maxQAlt, maxG, lossGravity, lossDrag, lossSteering, idealDeltaV, deltaVExpended, finalMass;
        public double x, y, vx, vy, m;
        public List<SimSample> samples; public List<string> warnings;
        public Flight.FailureEvent failure;
        public List<Flight.FlightRisk> risks;
        public double minStability = double.NaN, minCar = double.NaN, qLimPa = double.NaN;
        /// <summary>#338: peak q·alpha share of the sideways allowance (FailureMonitor.PeakBendFraction); NaN with no monitor.</summary>
        public double peakBendFraction = double.NaN;
        /// <summary>#440: steps where the sensible-air α clamp moved the pitch command. 0 on a no-input flight.</summary>
        public int alphaClampSteps;
        /// <summary>#338: warning-only structural-margin note (q·alpha past 80% of the allowance); null when none.</summary>
        public Flight.StructuralWarning bendWarning;
        /// <summary>
        /// Drag-aware peak of a ballistic coast (periapsis below ground), metres: <see cref="AscentSim.CoastApexAlt"/>
        /// after a clean cutoff. NaN for an orbit, a failure, a crash, or a run still thrusting. Score apogee trips with
        /// <see cref="Flight.MissionScore.FlownApoAltM"/>, not the vacuum Kepler apoapsis at cutoff.
        /// </summary>
        public double coastApexAlt = double.NaN;
        /// <summary>
        /// #313: flight-path angle at a clean engine cutoff (the target-energy "cutoff" event), degrees; positive is
        /// still climbing, negative is diving. NaN on a burnout, a failure, or a run not flown through DirectedFlight.
        /// </summary>
        public double cutoffGammaDeg = double.NaN;
        /// <summary>
        /// #313 Physics A: vacuum Δv left in the stack at the end of the run, m/s: Isp·g0·ln(m_now/m_dry_after_burn) on the
        /// propellant actually left in the current stage (a mission's coast boil-off is already out of the upper tank),
        /// plus any later stages, staged in order.
        /// </summary>
        public double departureDv;
        /// <summary>Vacuum thrust over weight (g0) of the first stage with propellant left, at the end of the run. NaN if none.</summary>
        public double departureTW = double.NaN;
        /// <summary>The stages <see cref="departureDv"/> sums over, in burn order. Read only (Flight.DepartureBurn times the burn from it).</summary>
        public List<DepartureStage> departureStages;
        /// <summary>First integrator step with geometric altitude &gt;= 100 km. Observational: it does not change the step or the event list.</summary>
        public double? KarmanTime;
        /// <summary>#341: the closed-loop guidance computer steered an upper stage on this run (the part is fitted and the run reached S2).</summary>
        public bool guidanceInControl;
        /// <summary>#341: a live pitch nudge was held while the guidance computer flew an upper stage (Physics ruling 3: never fight it silently).</summary>
        public bool nudgeHeldByGuidance;
        /// <summary>#341: with the guidance computer flying, the top stage burned dry before the cutoff energy (upper-out).
        /// False on every run without the part.</summary>
        public bool upperRanDry;
        /// <summary>#341: the state the guidance computer was handed at its first upper-stage step: altitude (m), flight-path
        /// angle (deg) and lift ratio, thrust acceleration over net gravity (g − vt²/r). Below 1 the stage cannot hold
        /// altitude without pitching up. NaN when the part did not fly.</summary>
        public double guidanceHandoffAltM = double.NaN, guidanceHandoffGammaDeg = double.NaN, guidanceHandoffLiftRatio = double.NaN;
    }

    /// <summary>One stage's share of the Δv left at the end of a run: the stack's mass at its start, the propellant left to it,
    /// and its vacuum Isp and thrust.</summary>
    public readonly struct DepartureStage
    {
        public readonly double StackMassKg, PropKg, IspVac, ThrustVacN;
        public DepartureStage(double stackMassKg, double propKg, double ispVac, double thrustVacN)
        {
            StackMassKg = stackMassKg; PropKg = propKg; IspVac = ispVac; ThrustVacN = thrustVacN;
        }
    }

    public static class Headless
    {
        public static SimStage[] Normalize(IList<SimStage> stages)
        {
            var o = new SimStage[stages.Count];
            for (int i = 0; i < o.Length; i++)
            {
                var s = stages[i].Clone();
                s.mdot = RocketEq.MassFlow(s.thrustVac, s.ispVac);
                double impliedSL = s.mdot * Atmosphere.G0 * s.ispSL;
                s.warn = s.thrustSL > 0 && Math.Abs(impliedSL - s.thrustSL) / s.thrustSL > 0.05
                    ? $"stage {i + 1}: thrustSL {s.thrustSL.ToString(CultureInfo.InvariantCulture)} N inconsistent with Isp ratio (implied {Math.Round(impliedSL).ToString(CultureInfo.InvariantCulture)} N)" : null;
                s.area = Aero.RefArea(s.diameter);
                o[i] = s;
            }
            return o;
        }

        /// <summary>Ideal (vacuum) Δv per stage and total for the stack plus payload.</summary>
        public static (double[] perStage, double total) StackDeltaV(IList<SimStage> stages, double payload = 0)
        {
            var st = Normalize(stages);
            var per = new double[st.Length]; double total = 0;
            for (int i = 0; i < st.Length; i++)
            {
                double above = payload;
                for (int j = i + 1; j < st.Length; j++) above += st[j].propMass + st[j].dryMass;
                double m0 = above + st[i].propMass + st[i].dryMass;
                per[i] = RocketEq.DeltaV(st[i].ispVac, m0, m0 - st[i].propMass);
            }
            foreach (var d in per) total += d; // JS reduce((a,b)=>a+b, 0): same left-to-right order
            return (per, total);
        }

        public static SimResult Simulate(IList<SimStage> stages, SimOptions opts = null, Flight.IFlightSimSink sink = null)
        {
            var sim = new AscentSim(stages, opts ?? new SimOptions());
            sim.Sink = sink;
            while (sim.Tick()) { }
            return sim.Finish();
        }

        /// <summary>
        /// The built-in kick, including its 3 s dwell, stays unless the profile changes the pitch program.
        /// A max-Q or g throttle cap still applies on that path. 100% leaves the scale at 1.
        /// </summary>
        public static bool LegacyPitch(GuidanceProfile g)
        {
            if (g == null) return true;
            if (g.useAltitudeKick || g.turnShapeSet) return false;
            return g.pitchKickDeg == GuidanceProfile.DefaultKickDeg;
        }

        /// <summary>Generic two-stage medium-lift archetype (kerosene/LOX, ~550 t GLOW).</summary>
        public static SimStage[] MediumLifter() => new[]
        {
            new SimStage { thrustSL = 7.6e6, thrustVac = 8.23e6, ispSL = 282, ispVac = 311, propMass = 411000, dryMass = 25600, diameter = 3.7, cd = 0.3 },
            new SimStage { thrustSL = 0, thrustVac = 981000, ispSL = 200, ispVac = 348, propMass = 107500, dryMass = 4500, diameter = 3.7, cd = 0.3 },
        };
    }

    /// <summary>The simulate() loop as a resumable object. One Tick == one JS while-iteration.</summary>
    public sealed class AscentSim
    {
        readonly IList<SimStage> stagesIn; readonly SimStage[] st; readonly SimOptions o;
        readonly double[] upperMass; readonly double vSite, omegaAir, kickAngle;
        readonly RK4 rk = new RK4(5); readonly Deriv deriv;
        public readonly double[] Y = new double[5];
        public int StageIdx { get; private set; }
        public int Mode { get; private set; }            // 0 vertical, 1 kick, 2 gravity turn, 3 closed-loop, 4 coast
        public double PitchCmd { get; private set; } = Math.PI / 2;
        public bool Thrusting { get; private set; } = true;
        public double T { get; private set; }
        public bool Done { get; private set; }
        public readonly List<SimEvent> Events = new List<SimEvent>();
        public readonly List<SimSample> Samples = new List<SimSample>();
        public int StageCount => st.Length;

        /// <summary>#341: the guidance computer steers this stage (part fitted, energy cutoff armed, an upper stage).</summary>
        bool UseClosedLoop => o.closedLoopInsertion && o.energyCutoff && o.cutoff && !double.IsNaN(o.cutoffEnergy) && StageIdx > 0;
        /// <summary>#341: true while the guidance computer flies an upper stage. The live pitch nudge is held then; the report
        /// and HUD layers read this (data only) to say plainly that guidance is in control.</summary>
        public bool GuidanceInControl => Thrusting && UseClosedLoop && StageIdx < st.Length;
        /// <summary>#341: a non-zero live nudge arrived while <see cref="GuidanceInControl"/> and was held.</summary>
        public bool NudgeHeldByGuidance { get; private set; }
        bool guidanceFlew, upperRanDry;
        double handoffAlt = double.NaN, handoffGamma = double.NaN, handoffLift = double.NaN;
        /// <summary>#341: seconds before the predicted cutoff at which the vertical-speed null completes (floor 1 s).</summary>
        public const double ClosedLoopLeadS = 2;
        /// <summary>#341: the altitude term fades out between these times-to-go, seconds.</summary>
        public const double ClosedLoopFadeLoS = 20, ClosedLoopFadeHiS = 40;
        /// <summary>#341: below this time-to-go the energy-rate clock replaces the rocket-equation estimate, seconds.</summary>
        public const double ClosedLoopEnergyClockS = 60;

        /// <summary>
        /// #341 closed-loop insertion (Kestrel Physics rulings 1–2). Pure function of the state (no memory), so the 0.2 s
        /// batch step and the 1/120 s live step fly the same law. t_go: the Δv still needed (horizontal to the cutoff speed
        /// at the aim radius, radial to null vr against gravity) through the remaining stages by the rocket equation, and in
        /// the last 60 s the energy-rate clock ΔE/(v·a_T). The radial acceleration a_r(t) = A + B·t brings (h, vr) to
        /// (aim, 0) at t_go; between 40 s and 20 s to go the altitude term fades out, leaving vr nulled 2 s before cutoff.
        /// sin p = (a_r + g_eff)/a_T with PEG-lite's clamps, so a weak top stage still pays its steering loss.
        /// </summary>
        double ClosedLoopPitch(double r, double vr, double vt, double m, double F, double mdot)
        {
            double aT = m > 0 ? F / m : 0; if (!(aT > 1e-6)) aT = 1e-6;
            double aimAlt = double.IsNaN(o.closedLoopAimAlt) ? o.targetAlt : o.closedLoopAimAlt;
            double rAim = Gravity.R_EARTH + aimAlt;
            double vc2 = 2 * (o.cutoffEnergy + Gravity.MU_EARTH / rAim);
            double gNow = Gravity.MU_EARTH / (r * r) - vt * vt / r;
            double lo = o.closedLoopRelaxPitch ? -1 : -0.6, hi = o.closedLoopRelaxPitch ? 1 : 0.95;
            if (!(vc2 > 0)) return Math.Asin(Math.Max(lo, Math.Min(hi, gNow / aT)));
            double vc = Math.Sqrt(vc2);
            double gEnd = Gravity.MU_EARTH / (rAim * rAim) - vc2 / rAim;
            double dvH = vc - vt; if (dvH < 0) dvH = 0;
            double tgo = BurnTime(dvH, m, F, mdot);
            for (int i = 0; i < 3; i++)
            {
                double dvR = -vr + 0.5 * (gNow + gEnd) * tgo;
                tgo = BurnTime(Math.Sqrt(dvH * dvH + dvR * dvR), m, F, mdot);
            }
            double v = Math.Sqrt(vr * vr + vt * vt);
            double dE = o.cutoffEnergy - (0.5 * v * v - Gravity.MU_EARTH / r);
            double tE = dE > 0 && v > 0 ? dE / (v * aT) : 0;
            if (tE < ClosedLoopEnergyClockS) tgo = tE;
            double dh = aimAlt - (r - Gravity.R_EARTH);
            double T = tgo < 2 ? 2 : tgo;
            double aTwo = -4 * vr / T + 6 * dh / (T * T);
            double T1 = tgo - ClosedLoopLeadS; if (T1 < 1) T1 = 1;
            double aOne = -vr / T1;
            double w = (tgo - ClosedLoopFadeLoS) / (ClosedLoopFadeHiS - ClosedLoopFadeLoS); if (w < 0) w = 0; else if (w > 1) w = 1;
            double ar = w * aTwo + (1 - w) * aOne;
            double sinP = (ar + gNow) / aT;
            if (sinP > hi) sinP = hi; else if (sinP < lo) sinP = lo;
            return Math.Asin(sinP);
        }

        /// <summary>#341: burn time for <paramref name="dv"/> through the current stage (its actual thrust and flow) and the later stages (vacuum, full).
        /// Past the propellant on board it returns the whole remaining burn: the stage runs out.</summary>
        double BurnTime(double dv, double m, double F, double mdot)
        {
            if (!(dv > 0)) return 0;
            double t = 0;
            // #335: net a jettisoned fairing, the same way StageEndMass does: the live mass m no longer
            // carries it, and a later stage starts that much lighter (separation reset). JS parity.
            double dropped = fairingDropped ? o.fairingMassKg : 0;
            for (int i = StageIdx; i < st.Length; i++)
            {
                double m0 = i == StageIdx ? m : upperMass[i] - dropped;
                double prop = i == StageIdx ? m - (upperMass[i] - st[i].propMass - dropped) : st[i].propMass;
                double md = i == StageIdx ? mdot : st[i].mdot;
                double ve = i == StageIdx ? (mdot > 0 ? F / mdot : 0) : st[i].ispVac * Atmosphere.G0;
                if (!(prop > 1e-9) || !(md > 0) || !(ve > 0)) continue;
                double dvs = ve * Math.Log(m0 / (m0 - prop));
                if (dv <= dvs) return t + m0 / md * (1 - Math.Exp(-dv / ve));
                t += prop / md; dv -= dvs;
            }
            return t;
        }
        /// <summary>
        /// Peak q is confirmed once it falls below this fraction of the running maximum. OnMaxQ then reports that
        /// maximum (the first peak) at that moment. A later, higher peak still raises SimResult.maxQ but emits nothing.
        /// </summary>
        public const double MaxQConfirm = 0.98;
        /// <summary>Peak q is confirmed (q fell below <see cref="MaxQConfirm"/> of the running maximum).</summary>
        public bool MaxQPassed => maxQPassed;
        /// <summary>Bisection steps for the located energy cutoff. 40 halvings of a 0.2 s step is below 1e-12 s. Fixed, so deterministic.</summary>
        public const int CutoffBisections = 40;
        readonly double[] stepStart = new double[5];
        double maxQ, maxQTime, maxQAlt, maxG, lossG, lossD, lossS, dvExp, nextSample, kickStart = -1, thrustScale = 1, catchPitch;
        bool turned, followVelocity, pegContinuous;
        double pegTarget, pegThrottle = 1;
        /// <summary>
        /// #326: latched when a tolerated stage-1 engine-out drops the monitor's thrust factor. The open-loop
        /// pitch program was tuned for nominal thrust; the remaining S1 burn is re-planned closed-loop
        /// (PEG-lite to the target altitude) so the handoff to S2 stays recoverable.
        /// </summary>
        bool s1EngineOut;
        /// <summary>#326: the monitor's thrust factor when the S1 engine-out latched (e.g. 0.875 for 7 of 8).</summary>
        double s1EngineOutThrust = 1;
        double kickPrevT = -1, kickPrevVrel, kickPrevAlt;
        Flight.FairingHeatGate fairingGate;
        bool liftedOff, sawKarman, maxQPassed, fairingSent, fairingDropped, ignitionHooked; double karmanT; string outcome = "timeout";
        FailureEvent playedBreak;
        FlightVec pad;

        /// <summary>Last diagnostics for HUD use (ambient pressure Pa, dynamic pressure Pa, Mach, thrust N).</summary>
        public double LastP, LastQ, LastMach, LastThrust;
        /// <summary>#440: steps where the sensible-air α clamp moved the pitch command. 0 on a no-input flight.</summary>
        public int AlphaClampSteps;
        /// <summary>Running loss totals (m/s). Read by the ascent HUD. Writing them does not feed the step.</summary>
        public double LossGravity => lossG;
        public double LossDrag => lossD;
        public double LossSteering => lossS;
        /// <summary>
        /// Player or autopilot nudge. 1 and 0 leave the step untouched, so a sim that never
        /// sets these matches the golden path. Throttle scale multiplies the guidance scale.
        /// Pitch offset is radians added to the command, the same channel as the kick.
        /// </summary>
        public double LiveThrottleScale = 1;
        public double LivePitchOffsetRad;
        /// <summary>#422: largest nudge offset on the program pitch (rad).</summary>
        public const double MaxNudgeRad = 10 * Math.PI / 180.0;
        /// <summary>#422: offset currently added to the program pitch (rad); slews at RecoverySim.PitchRate.</summary>
        public double NudgeAppliedRad => nudgeApplied;
        double nudgeApplied, pitchWithNudge = double.NaN;
        /// <summary>DECISIONS #89: true on a tick where the design's own max-Q law held the throttle down (GuidanceProfile.MaxQThrottleActive). Observer only.</summary>
        public bool MaxQThrottling => maxQThrottleNow;
        bool maxQThrottleNow;
        /// <summary>
        /// Observer. Null leaves the step alone. The sim does not read the sink. Every call goes through a
        /// <see cref="Flight.GuardedFlightSink"/>, so a sink that throws is logged and cannot end or change the run.
        /// </summary>
        public Flight.IFlightSimSink Sink
        {
            get => sinkInner;
            set { sinkInner = value; hook = Flight.GuardedFlightSink.Wrap(value); }
        }
        Flight.IFlightSimSink sinkInner, hook;

        /// <summary>
        /// Propellant left in the burning stage, 1 full to 0 empty. NaN while coasting or after cutoff:
        /// there is no live tank measurement then, and a HUD must not invent one.
        /// </summary>
        public double PropellantFraction
        {
            get
            {
                if (!Thrusting || StageIdx < 0 || StageIdx >= st.Length || !(st[StageIdx].propMass > 0)) return double.NaN;
                double frac = (Y[4] - StageEndMass()) / st[StageIdx].propMass;
                if (double.IsNaN(frac) || frac < 0) return 0;
                if (frac > 1) return 1;
                return frac;
            }
        }

        /// <summary>True when this sim's "fairing" event waits for the payload heat gate (SimOptions.fairingMaxHeatFlux).</summary>
        public bool FairingHeatGated => fairingGate != null;

        /// <summary>True once the fairing has left the stack (its "fairing" event is in <see cref="Events"/>).</summary>
        public bool FairingJettisoned => fairingSent;

        /// <summary>
        /// The player pressed JETTISON FAIRING (AscentDirector, a touched fairing call; Trevor 2026-11-09: the halves
        /// waited for the release height or the heat gate, tens of seconds after the press, while the press was already
        /// judged for heat). The fairing leaves now, at this state: the same mass drop, event and hook as the automatic
        /// release below, so the picture, the mass and the heat verdict all describe one jettison. Nothing calls this
        /// without a player press, so Auto-assist, the batch and every golden fly exactly as before. False (no-op) when
        /// the design flies no fairing, it has already gone, or the flight is over.
        /// </summary>
        public bool JettisonFairingNow()
        {
            if (fairingSent || Done || !(o.fairingJettisonAltM > 0)) return false;
            fairingSent = true;
            fairingDropped = true;
            Y[4] -= o.fairingMassKg;
            double alt = JsMath.Hypot(Y[0], Y[1]) - Gravity.R_EARTH;
            double spd = JsMath.Hypot(Y[2], Y[3]);
            Events.Add(new SimEvent { t = T, type = "fairing", alt = alt, v = spd, mass = o.fairingMassKg });
            hook?.OnFairingSeparation(T, Pos(), Vel());
            return true;
        }

        /// <summary>
        /// Tap-to-stage: seconds of burn left in the burning stage at its current flow (propellant left over mass flow,
        /// with the last guidance throttle). NaN while coasting, on the last stage's cutoff, or with no flow. Read only.
        /// </summary>
        public double StageBurnLeftS
        {
            get
            {
                if (!Thrusting || Done || StageIdx < 0 || StageIdx >= st.Length) return double.NaN;
                double flow = st[StageIdx].mdot * (thrustScale > 0 ? thrustScale : 1);
                if (!(flow > 0)) return double.NaN;
                double left = Y[4] - StageEndMass();
                return left > 0 ? left / flow : 0;
            }
        }

        /// <summary>Tap-to-stage: propellant (kg) the player threw away by staging before burnout (<see cref="StageNow"/>).</summary>
        public double EarlyStagePropKg { get; private set; }
        /// <summary>Tap-to-stage: the hot-staging gain the player's timed taps added (m/s, <see cref="AddProgradeDv"/>).</summary>
        public double PlayerStagingDvMps { get; private set; }

        /// <summary>
        /// Tap-to-stage: the player pressed STAGE early. The burning stage separates now, with the propellant it still
        /// carries thrown away, exactly as the burnout branch separates it (monitor separation check, the next stage's
        /// mass, the separation and ignition events and hooks). Never the last stage (it has nothing to separate from).
        /// Nothing calls this without a player tap, so the batch, the predictor and every golden fly as before.
        /// Returns false (no-op) when there is nothing to separate.
        /// </summary>
        public bool StageNow()
        {
            if (Done || !Thrusting || StageIdx < 0 || StageIdx >= st.Length - 1) return false;
            double x = Y[0], yy = Y[1], vx = Y[2], vy = Y[3];
            double r = JsMath.Hypot(x, yy);
            double alt = r - Gravity.R_EARTH;
            double ux = x / r, uy = yy / r, tx = -uy, ty = ux;
            double vr = vx * ux + vy * uy, vt = vx * tx + vy * ty;
            double spd = JsMath.Hypot(vx, vy);
            double vrel = JsMath.Hypot(vx + omegaAir * yy, vy - omegaAir * x);
            double left = Y[4] - StageEndMass();
            if (left > 0) EarlyStagePropKg += left;
            Events.Add(new SimEvent { t = T, type = "burnout", stage = StageIdx + 1, alt = alt, v = spd,
                gamma = Math.Atan2(vr, Math.Abs(vt)) * 180 / Math.PI });
            if (o.monitor != null && o.monitor.OnSeparation(T, alt, Dynamic(alt, vrel), StageIdx, st[StageIdx].dryMass, upperMass[StageIdx + 1]))
            {
                Fail(alt, spd);
                return true;
            }
            StageIdx++;
            Y[4] = upperMass[StageIdx] - (fairingDropped ? o.fairingMassKg : 0);
            Events.Add(new SimEvent { t = T, type = "separation", stage = StageIdx, alt = alt });
            Events.Add(new SimEvent { t = T, type = "ignition", stage = StageIdx + 1, alt = alt });
            if (hook != null)
            {
                hook.OnStageSeparation(StageIdx, Pos(), Vel());
                hook.OnIgnition(StageIdx + 1, T);
            }
            return true;
        }

        /// <summary>
        /// Tap-to-stage: a timed STAGE tap hot-stages the next engine (StagingWindow). The sim's automatic staging has no
        /// coast between burnout and the next ignition; a real sequencer coasts a second or two and pays gravity loss
        /// (g·sinγ per second) for it. The tap's grade sets the gap it saved and this adds that velocity back along the
        /// flight path. No-op on a bad value, a finished flight or a standstill.
        /// </summary>
        public void AddProgradeDv(double dvMps)
        {
            if (Done || !(dvMps > 0) || double.IsInfinity(dvMps)) return;
            double v = JsMath.Hypot(Y[2], Y[3]);
            if (!(v > 1)) return;
            Y[2] += dvMps * Y[2] / v;
            Y[3] += dvMps * Y[3] / v;
            PlayerStagingDvMps += dvMps;
        }

        public AscentSim(IList<SimStage> stages, SimOptions opts)
        {
            stagesIn = stages; o = opts; st = Headless.Normalize(stages);
            kickAngle = o.kickAngleDeg * Math.PI / 180;
            upperMass = new double[st.Length + 1];
            upperMass[st.Length] = o.payload;
            for (int i = st.Length - 1; i >= 0; i--) upperMass[i] = upperMass[i + 1] + st[i].propMass + st[i].dryMass;
            vSite = o.rotate ? Earth.SiteRotationSpeed(o.latitude) : 0;
            Y[0] = 0; Y[1] = Gravity.R_EARTH; Y[2] = -vSite; Y[3] = 0; Y[4] = upperMass[0];
            pad = new FlightVec(Y[0], Y[1]);
            omegaAir = o.rotate ? vSite / Gravity.R_EARTH : 0;
            if (o.fairingJettisonAltM > 0 && o.fairingMaxHeatFlux > 0)
                fairingGate = new Flight.FairingHeatGate(o.fairingJettisonAltM, o.fairingMaxHeatFlux);
            deriv = Deriv;
            Events.Add(new SimEvent { t = 0, type = "ignition", stage = 1 });
        }

        void Deriv(double t, double[] s, double[] dy)
        {
            double x = s[0], yy = s[1], vx = s[2], vy = s[3], m = s[4];
            double r2 = x * x + yy * yy, r = Math.Sqrt(r2), gk = -Gravity.MU_EARTH / (r2 * r);
            double ax = gk * x, ay = gk * yy, mdot = 0;
            double ux = x / r, uy = yy / r, tx = -uy, ty = ux;
            double alt = r - Gravity.R_EARTH;
            double p = 0, rho = 0, a = 340;
            if (!o.vacuum && alt < 300e3) { var atm = Atmosphere.At(alt); p = atm.p; rho = atm.rho; a = atm.a; }
            double avx = vx + omegaAir * yy, avy = vy - omegaAir * x;
            double vrel = Math.Sqrt(avx * avx + avy * avy);
            if (o.wind != null && !o.vacuum && alt < 300e3)
                vrel = o.wind.Retarget(alt, tx, ty, ref avx, ref avy, vrel);
            if (rho > 0 && vrel > 0)
            {
                var S = st[Math.Min(StageIdx, st.Length - 1)];
                double D = 0.5 * rho * vrel * vrel * Aero.CdMach(vrel / a, S.cd) * S.area;
                ax -= D * avx / (vrel * m); ay -= D * avy / (vrel * m);
            }
            if (Thrusting && StageIdx < st.Length)
            {
                var S = st[StageIdx];
                double F = S.mdot * Atmosphere.G0 * RocketEq.IspAt(S.ispSL, S.ispVac, p);
                mdot = S.mdot;
                if (thrustScale != 1) { F *= thrustScale; mdot *= thrustScale; }
                double dx, dyy;
                if ((Mode == 2 || followVelocity) && vrel > 1) { dx = avx / vrel; dyy = avy / vrel; }
                else
                {
                    double pitch = PitchCmd;
                    if (Mode == 3 && UseClosedLoop)
                    {
                        double vr = vx * ux + vy * uy, vt = vx * tx + vy * ty;
                        pitch = ClosedLoopPitch(r, vr, vt, m, F, mdot);
                    }
                    else if (pegContinuous && Mode == 3)
                    {
                        // #313: the closed-loop insertion law evaluated at this substage's state, not held from the
                        // step start (same law, PegLitePitch, as the per-step command).
                        double vr = vx * ux + vy * uy, vt = vx * tx + vy * ty;
                        double gr = Gravity.MU_EARTH / r2 - vt * vt / r;
                        double unscaled = S.mdot * Atmosphere.G0 * RocketEq.IspAt(S.ispSL, S.ispVac, p);
                        pitch = Flight.GuidanceProfile.PegLitePitch(alt, pegTarget, vr, gr, m > 0 ? unscaled * pegThrottle / m : 0);
                    }
                    double c = Math.Cos(pitch), sn = Math.Sin(pitch); dx = c * tx + sn * ux; dyy = c * ty + sn * uy;
                }
                ax += F * dx / m; ay += F * dyy / m;
            }
            dy[0] = vx; dy[1] = vy; dy[2] = ax; dy[3] = ay; dy[4] = -mdot;
        }

        /// <summary>#335: stage-end mass, net of a fairing already jettisoned (it no longer rides the stack). JS parity.</summary>
        double StageEndMass() => upperMass[StageIdx] - st[StageIdx].propMass - (fairingDropped ? o.fairingMassKg : 0);

        /// <summary>
        /// Ideal (vacuum) Δv still on board, m/s: the burning stage's propellant left from the current mass, then every
        /// later stage full (the same sum as SimResult.departureDv). Read only, for the stage banner's live spare
        /// (LiveSpare); 0 once the last stage is gone.
        /// </summary>
        public double RemainingVacDeltaV()
        {
            if (StageIdx < 0 || StageIdx >= st.Length) return 0;
            DepartureBudget(out double dv, out _);
            return dv;
        }

        void DepartureBudget(out double dv, out double tw, List<DepartureStage> detail = null)
        {
            dv = 0; tw = double.NaN;
            // #335: net a jettisoned fairing, the same way StageEndMass does: the live mass no longer
            // carries it, and a later stage starts that much lighter. Without this the remaining
            // propellant (and so the reported departure Δv) is undercounted by the shell's mass.
            double dropped = fairingDropped ? o.fairingMassKg : 0;
            for (int i = StageIdx; i < st.Length; i++)
            {
                double m0 = i == StageIdx ? Y[4] : upperMass[i] - dropped;
                double prop = i == StageIdx ? Y[4] - (upperMass[i] - st[i].propMass - dropped) : st[i].propMass;
                if (!(prop > 1e-6) || !(m0 > prop)) continue;
                dv += st[i].ispVac * Atmosphere.G0 * Math.Log(m0 / (m0 - prop));
                if (double.IsNaN(tw)) tw = st[i].thrustVac / (m0 * Atmosphere.G0);
                detail?.Add(new DepartureStage(m0, prop, st[i].ispVac, st[i].thrustVac));
            }
        }

        /// <summary>Run one loop iteration. Returns false when the run has ended (call Finish()).</summary>
        public bool Tick()
        {
            if (Done) return false;
            EnsureIgnition();
            if (!(T < o.tMax)) { Done = true; return false; }
            double x = Y[0], yy = Y[1], vx = Y[2], vy = Y[3], m = Y[4];
            double r = JsMath.Hypot(x, yy), alt = r - Gravity.R_EARTH;
            double ux = x / r, uy = yy / r, tx = -uy, ty = ux;
            double vr = vx * ux + vy * uy, vt = vx * tx + vy * ty;
            double avx = vx + omegaAir * yy, avy = vy - omegaAir * x;
            double vrel = JsMath.Hypot(avx, avy);
            if (o.wind != null && !o.vacuum && alt < 300e3)
                vrel = o.wind.Retarget(alt, tx, ty, ref avx, ref avy, vrel);

            // ---- guidance ----
            maxQThrottleNow = false;
            if (Thrusting)
            {
                thrustScale = o.monitor != null ? o.monitor.ThrustFactor : 1;
                // #326: detect a tolerated stage-1 engine-out. The monitor's thrust factor drops only on a
                // survived engine-out; max-Q and g-limit caps multiply thrustScale but leave ThrustFactor at 1.
                if (StageIdx == 0 && !s1EngineOut && o.monitor != null && thrustScale < 0.999)
                {
                    s1EngineOut = true;
                    s1EngineOutThrust = thrustScale;
                    Events.Add(new SimEvent { t = T, type = "engine-out", stage = 1, alt = alt });
                }
                followVelocity = false; pegContinuous = false;
                if (nudgeApplied != 0 && PitchCmd == pitchWithNudge) PitchCmd -= nudgeApplied;
                if (Headless.LegacyPitch(o.guidance))
                {
                    bool holdKick = HoldingMaxQPitch(alt, m, vr, vrel);
                    if (StageIdx == 0)
                    {
                        if (Mode == 0 && vrel >= o.kickSpeed) { Mode = 1; kickStart = T; PitchCmd = Math.PI / 2 - kickAngle; }
                        else if (Mode == 1)
                        {
                            double vgam = Math.Atan2(avx * ux + avy * uy, avx * tx + avy * ty);
                            if (turned && holdKick)
                            {
                                // Stay on the angle caught when the path first sagged. Folding
                                // catchPitch down to this tick's vgam releases the hold after
                                // one step and the nose ratchets into the dive.
                                PitchCmd = catchPitch;
                            }
                            else if (turned)
                                Mode = 2;
                            else if (T - kickStart > 3 && vgam <= PitchCmd + 0.002)
                            {
                                catchPitch = vgam;
                                turned = true;
                                Mode = 2;
                            }
                        }
                        else if (Mode == 2 && holdKick)
                        {
                            // Follow the turn unless the path sags under the angle we caught.
                            // A cut thrust that keeps chasing that sag dives and q rises.
                            // PitchCmd stays on the kick until that freeze, so an uncapped
                            // flight still records the golden kick angle.
                            double vgam = Math.Atan2(avx * ux + avy * uy, avx * tx + avy * ty);
                            if (vgam < catchPitch - 0.002)
                            {
                                PitchCmd = catchPitch;
                                Mode = 1;
                            }
                        }
                    }
                    else
                    {
                        Mode = 3;
                        double g = Gravity.MU_EARTH / (r * r) - vt * vt / r;
                        double vrCmd = Math.Max(-150, Math.Min(250, (o.targetAlt - alt) / 40));
                        var S = st[StageIdx];
                        var atmG = Atmosphere.At(Math.Min(alt, 300e3));
                        double aT = S.mdot * Atmosphere.G0 * RocketEq.IspAt(S.ispSL, S.ispVac, o.vacuum ? 0 : atmG.p) / m;
                        double sinP = Math.Max(-0.6, Math.Min(0.95, (g + 0.03 * (vrCmd - vr)) / aT));
                        PitchCmd = Math.Asin(sinP);
                        pegContinuous = o.continuousTurn; pegTarget = o.targetAlt; pegThrottle = 1;
                    }
                    if (o.guidance != null && (o.guidance.maxQThrottleSet || o.guidance.gLimitSet))
                    {
                        var gs = Guide(alt, m, vr, Gravity.MU_EARTH / (r * r) - vt * vt / r, vrel);
                        double cap = o.guidance.Command(gs).throttle;
                        if (cap != 1) thrustScale *= cap;
                        maxQThrottleNow = o.guidance.MaxQThrottleActive(gs);
                    }
                }
                else
                {
                    double flight = Math.Atan2(avx * ux + avy * uy, avx * tx + avy * ty);
                    var gs = Guide(alt, m, vr, Gravity.MU_EARTH / (r * r) - vt * vt / r, vrel, flight);
                    var cmd = o.guidance.Command(gs);
                    maxQThrottleNow = o.guidance.MaxQThrottleActive(gs);
                    PitchCmd = cmd.pitchRad;
                    followVelocity = o.continuousTurn && StageIdx == 0 && cmd.pitchRad == flight;
                    if (StageIdx > 0 && o.continuousTurn) { pegContinuous = true; pegTarget = o.guidance.targetAlt; pegThrottle = cmd.throttle; }
                    if (StageIdx > 0) Mode = 3;
                    else if (Mode == 2) Mode = 1;
                    if (cmd.throttle != 1) thrustScale *= cmd.throttle;
                }
                if (LiveThrottleScale != 1)
                {
                    double s = LiveThrottleScale;
                    if (double.IsNaN(s) || s <= 0) s = 1;
                    else if (s > 1) s = 1;
                    if (s != 1) thrustScale *= s;
                }
                // #422: the nudge is a bounded offset on the program pitch, not an increment. The legacy
                // program does not rewrite PitchCmd every tick (Mode 0, Mode 1 before the catch), so the
                // old `PitchCmd += dp` integrated a held 1° into ~120°/s. Strip last tick's offset if the
                // program left it in place, then slew the applied offset toward the clamped target at the
                // vehicle attitude rate (RecoverySim.PitchRate, 10°/s, #351) and add it once.
                double dpTarget = LivePitchOffsetRad;
                if (double.IsNaN(dpTarget)) dpTarget = 0;
                if (dpTarget > MaxNudgeRad) dpTarget = MaxNudgeRad;
                else if (dpTarget < -MaxNudgeRad) dpTarget = -MaxNudgeRad;
                if (dpTarget != 0 || nudgeApplied != 0)
                {
                    double step = Flight.RecoverySim.PitchRate * o.dt;
                    double diff = dpTarget - nudgeApplied;
                    if (diff > step) diff = step;
                    else if (diff < -step) diff = -step;
                    nudgeApplied += diff;
                    if (nudgeApplied != 0)
                    {
                        PitchCmd += nudgeApplied;
                        pitchWithNudge = PitchCmd;
                        followVelocity = false; pegContinuous = false;
                    }
                }
                // #326: re-plan the remaining S1 burn closed-loop after an engine-out. The open-loop
                // pitch program was tuned for nominal thrust; with less thrust it lofts the handoff and
                // S2's PEG-lite cannot recover. Steer S1 with the same PEG-lite law the upper stages use,
                // aimed at the target altitude, so the handoff stays recoverable. Mode 3 makes Deriv use
                // PitchCmd instead of following the (now wrong) velocity vector.
                if (s1EngineOut && StageIdx == 0)
                {
                    double g = Gravity.MU_EARTH / (r * r) - vt * vt / r;
                    var S = st[StageIdx];
                    var atmG = Atmosphere.At(Math.Min(alt, 300e3));
                    double aT = S.mdot * Atmosphere.G0 * RocketEq.IspAt(S.ispSL, S.ispVac, o.vacuum ? 0 : atmG.p) * thrustScale / m;
                    PitchCmd = Flight.GuidanceProfile.PegLitePitch(alt, o.targetAlt, vr, g, aT);
                    Mode = 3;
                    followVelocity = false;
                    pegContinuous = false;
                }
            }

            if (Thrusting && Mode == 3 && UseClosedLoop && StageIdx < st.Length)
            {
                // #341: the guidance computer owns the upper stage. A live nudge is held, not added (Physics ruling 3).
                if (LivePitchOffsetRad != 0 && !double.IsNaN(LivePitchOffsetRad)) NudgeHeldByGuidance = true;
                var S = st[StageIdx];
                double pa = !o.vacuum && alt < 300e3 ? Atmosphere.At(alt).p : 0;
                double F = S.mdot * Atmosphere.G0 * RocketEq.IspAt(S.ispSL, S.ispVac, pa) * thrustScale;
                if (!guidanceFlew)
                {
                    double gNet = Gravity.MU_EARTH / (r * r) - vt * vt / r;
                    handoffAlt = alt;
                    handoffGamma = Math.Atan2(vr, vt) * 180 / Math.PI;
                    handoffLift = gNet > 0 ? F / m / gNet : double.PositiveInfinity;
                }
                guidanceFlew = true;
                PitchCmd = ClosedLoopPitch(r, vr, vt, m, F, S.mdot * thrustScale);
                followVelocity = false; pegContinuous = false;
            }
            // ---- step size: land exactly on burnout ----
            double dt = o.dt;
            if (Thrusting && StageIdx < st.Length)
            {
                double remain = m - StageEndMass();
                if (remain <= 1e-6)
                {
                    double spd = JsMath.Hypot(vx, vy);
                    Events.Add(new SimEvent { t = T, type = "burnout", stage = StageIdx + 1, alt = alt, v = spd,
                        gamma = Math.Atan2(vr, Math.Abs(vt)) * 180 / Math.PI });
                    bool fail = false;
                    if (guidanceFlew && StageIdx >= st.Length - 1) upperRanDry = true;
                    if (o.monitor != null)
                    {
                        bool last = StageIdx >= st.Length - 1;
                        if (o.monitor.OnEmpty(T, alt, last, o.targetAlt)) fail = true;
                        if (!last && o.monitor.OnSeparation(T, alt, Dynamic(alt, vrel), StageIdx, st[StageIdx].dryMass, upperMass[StageIdx + 1])) fail = true;
                    }
                    if (fail) { Fail(alt, spd); return true; }
                    StageIdx++;
                    if (StageIdx >= st.Length) { Thrusting = false; Mode = 4; return true; }
                    Y[4] = upperMass[StageIdx] - (fairingDropped ? o.fairingMassKg : 0);
                    Events.Add(new SimEvent { t = T, type = "separation", stage = StageIdx, alt = alt });
                    Events.Add(new SimEvent { t = T, type = "ignition", stage = StageIdx + 1, alt = alt });
                    if (hook != null)
                    {
                        hook.OnStageSeparation(StageIdx, Pos(), Vel());
                        hook.OnIgnition(StageIdx + 1, T);
                    }
                    return true;
                }
                double flow = st[StageIdx].mdot;
                if (thrustScale != 1) flow *= thrustScale;
                dt = Math.Min(o.dt, flow > 0 ? remain / flow : o.dt);
                if (o.continuousTurn && StageIdx == 0) dt = LandOnKick(dt, alt, vr, vrel);
            }
            kickPrevT = T; kickPrevVrel = vrel; kickPrevAlt = alt;

            // ---- diagnostics ----
            double p = 0, rho = 0, sound = 340;
            if (!o.vacuum && alt < 300e3) { var atm = Atmosphere.At(alt); p = atm.p; rho = atm.rho; sound = atm.a; }
            double q = 0.5 * rho * vrel * vrel;
            // Observational, like KarmanTime: recording the altitude does not change the step.
            if (q > maxQ) { maxQ = q; maxQTime = T; maxQAlt = alt; }
            else if (!maxQPassed && maxQ > 0 && q < maxQ * MaxQConfirm)
            {
                maxQPassed = true;
                hook?.OnMaxQ(maxQ, maxQTime);
            }
            double gl = Gravity.MU_EARTH / (r * r);
            double v = JsMath.Hypot(vx, vy);
            double lossG0 = lossG, lossD0 = lossD, lossS0 = lossS, dvExp0 = dvExp;
            LastP = p; LastQ = q; LastMach = vrel / sound; LastThrust = 0;
            // #440: in sensible air, a stage with control authority must not hold a fixed pitch far off
            // the air-relative velocity. Clamp the commanded in-plane angle of attack to the same 15° the
            // breakup rule allows (FailureModel.TumbleAlphaRad), slewed at RecoverySim.PitchRate so the
            // nose moves like the real vehicle. Below 20 kPa (TumbleQPa) the program pitch flies unchanged;
            // a passive stage (not thrusting) stays passive and the breakup rule applies as before. Mode 2
            // is the gravity turn, whose thrust already follows the velocity (α = 0), so there is nothing to
            // clamp. RCS is a recovery-side concept (RecoveryModel); in the ascent sim the engine is the
            // authority. No-input flights never command more than 15° in sensible air, so this is a no-op
            // for them and their goldens stay bit-identical.
            if (Thrusting && Mode != 2 && q > Flight.FailureModel.TumbleQPa && vrel > 1)
            {
                double gammaAir = Math.Atan2(avx * ux + avy * uy, avx * tx + avy * ty);
                double lo = gammaAir - Flight.FailureModel.TumbleAlphaRad;
                double hi = gammaAir + Flight.FailureModel.TumbleAlphaRad;
                double want = PitchCmd;
                if (want < lo) want = lo;
                else if (want > hi) want = hi;
                double step = Flight.RecoverySim.PitchRate * dt;
                if (want > PitchCmd + step) { PitchCmd += step; AlphaClampSteps++; }
                else if (want < PitchCmd - step) { PitchCmd -= step; AlphaClampSteps++; }
                else if (want != PitchCmd) { PitchCmd = want; AlphaClampSteps++; }
            }
            if (o.monitor != null && Watch(alt, q, m, vrel, p, rho, sound, avx, avy, ux, uy, tx, ty, dt))
                Fail(alt, v);
            if (Thrusting && StageIdx < st.Length)
            {
                var S = st[StageIdx];
                double F = S.mdot * Atmosphere.G0 * RocketEq.IspAt(S.ispSL, S.ispVac, p);
                if (thrustScale != 1) F *= thrustScale;
                LastThrust = F;
                double aT = F / m; dvExp += aT * dt;
                double dx, dyy;
                if ((Mode == 2 || followVelocity) && vrel > 1) { dx = avx / vrel; dyy = avy / vrel; }
                else { double c = Math.Cos(PitchCmd), sn = Math.Sin(PitchCmd); dx = c * tx + sn * ux; dyy = c * ty + sn * uy; }
                double cos = v > 1 ? (dx * vx + dyy * vy) / v : 0;
                double Dm = rho > 0 ? 0.5 * rho * vrel * vrel * Aero.CdMach(vrel / sound, S.cd) * S.area / m : 0;
                LossAccount.Add(ref lossG, ref lossD, ref lossS, gl, vr, v, aT, cos, Dm, dt);
                double gload = (aT - Dm) / Atmosphere.G0; if (gload > maxG) maxG = gload;
            }
            if (o.sampleEvery > 0 && T >= nextSample)
            {
                Samples.Add(new SimSample { t = T, alt = alt, v = v, vrel = vrel, q = q, m = m, stage = StageIdx + 1, pitch = PitchCmd, mode = Mode });
                nextSample += o.sampleEvery;
            }

            bool locate = o.energyCutoff && o.cutoff && Thrusting && !double.IsNaN(o.cutoffEnergy);
            if (locate) Array.Copy(Y, stepStart, 5);
            double t0 = T;
            rk.Step(deriv, T, Y, dt);
            T += dt;
            bool energyCut = locate && EnergyMargin(Y) >= 0;
            if (energyCut)
            {
                // The target energy was reached inside this step. Bisect on the step length (fixed count, deterministic):
                // lo stays before the crossing, hi at or past it. The flight cuts off at hi.
                double lo = 0, hi = dt;
                var trial = new double[5];
                for (int it = 0; it < CutoffBisections; it++)
                {
                    double mid = 0.5 * (lo + hi);
                    Array.Copy(stepStart, trial, 5);
                    rk.Step(deriv, t0, trial, mid);
                    if (EnergyMargin(trial) >= 0) hi = mid; else lo = mid;
                }
                Array.Copy(stepStart, Y, 5);
                rk.Step(deriv, t0, Y, hi);
                T = t0 + hi;
                // The loss and Δv tallies are linear in the step: keep only the part flown.
                double f = dt > 0 ? hi / dt : 1;
                lossG = lossG0 + (lossG - lossG0) * f;
                lossD = lossD0 + (lossD - lossD0) * f;
                lossS = lossS0 + (lossS - lossS0) * f;
                dvExp = dvExp0 + (dvExp - dvExp0) * f;
            }

            double r1 = JsMath.Hypot(Y[0], Y[1]), alt1 = r1 - Gravity.R_EARTH;
            if (!liftedOff && alt1 > 1)
            {
                liftedOff = true;
                Events.Add(new SimEvent { t = T, type = "liftoff" });
                hook?.OnLiftoff(T, pad);
            }
            if (!sawKarman && alt1 >= UpperAtmosphere.KarmanM) { sawKarman = true; karmanT = T; }
            if (!fairingSent && o.fairingJettisonAltM > 0 && maxQPassed
                && (fairingGate != null
                    ? fairingGate.Update(T, alt1, JsMath.Hypot(Y[2] + omegaAir * Y[1], Y[3] - omegaAir * Y[0]))
                    : alt1 >= o.fairingJettisonAltM))
            {
                fairingSent = true;
                // #335: the fairing shell leaves the stack here (JS parity: headless.js drops
                // fairingMass at the fairing-jettison event). A design with no fairing has
                // fairingMassKg 0, so this is a no-op for it. The drop follows the (possibly
                // heat-gated) event; the stage-end mass and the separation reset net it too.
                fairingDropped = true;
                Y[4] -= o.fairingMassKg;
                double spd = JsMath.Hypot(Y[2], Y[3]);
                Events.Add(new SimEvent { t = T, type = "fairing", alt = alt1, v = spd, mass = o.fairingMassKg });
                hook?.OnFairingSeparation(T, Pos(), Vel());
            }
            if (alt1 < 0)
            {
                if (!liftedOff && Thrusting) { Y[0] = 0; Y[1] = Gravity.R_EARTH; Y[2] = -vSite; Y[3] = 0; return true; }
                double sink = r1 > 0 ? -(Y[2] * Y[0] + Y[3] * Y[1]) / r1 : 0;
                if (o.monitor != null && outcome != "failure")
                {
                    if (o.monitor.OnImpact(T, sink)) Fail(0, sink);
                }
                if (outcome != "failure") outcome = "crash";
                Events.Add(new SimEvent { t = T, type = "impact" });
                double impactSpeed = sink > 0 ? sink : JsMath.Hypot(Y[2], Y[3]);
                hook?.OnImpact(impactSpeed, Pos());
                Done = true; return false;
            }
            if (energyCut)
            {
                Thrusting = false; Mode = 4;
                Events.Add(new SimEvent { t = T, type = "cutoff", stage = StageIdx + 1, alt = alt1 });
            }
            else if (Thrusting && Mode == 3 && o.cutoff && !o.energyCutoff)
            {
                // JS simulate() parity only (energyCutoff off): perigee within 10 km of min(target, altitude).
                var orb = Orbit.Planar(Y[0], Y[1], Y[2], Y[3]);
                if (orb.periAlt >= Math.Min(o.targetAlt, alt1) - 10e3 && orb.e < 1)
                {
                    Thrusting = false; Mode = 4;
                    Events.Add(new SimEvent { t = T, type = "cutoff", stage = StageIdx + 1, alt = alt1 });
                }
            }
            // Debris after a real failure coasts until impact or tMax. A clean cutoff still ends the run.
            if (!Thrusting && outcome != "failure") { Done = true; return false; }
            return true;
        }

        /// <summary>
        /// #313: end the step where the pitch kick arms (air speed reaching the kick speed, or altitude reaching the kick
        /// altitude), so the kick starts at the same state whatever the step. The crossing time is extrapolated from the
        /// last step's rate; a gravity turn is sensitive to its kick, and a kick up to one 0.2 s step late lofted the
        /// batch kilometres above the pad.
        /// </summary>
        double LandOnKick(double dt, double alt, double vr, double vrel)
        {
            var g = o.guidance;
            bool legacy = Headless.LegacyPitch(g);
            double now, target, rate;
            if (legacy)
            {
                if (Mode != 0) return dt;
                now = vrel; target = o.kickSpeed;
                rate = kickPrevT >= 0 && T > kickPrevT ? (vrel - kickPrevVrel) / (T - kickPrevT) : 0;
            }
            else if (g.useAltitudeKick)
            {
                now = alt; target = g.pitchKickAlt; rate = vr;
            }
            else
            {
                now = vrel; target = g.kickSpeed;
                rate = kickPrevT >= 0 && T > kickPrevT ? (vrel - kickPrevVrel) / (T - kickPrevT) : 0;
            }
            if (!(now < target) || !(rate > 0)) return dt;
            double need = (target - now) / rate;
            // Aim a hair past the crossing so the next step starts armed; never shorter than a microsecond.
            need = need * (1 + 1e-9) + 1e-9;
            if (need < 1e-6) need = 1e-6;
            return need < dt ? need : dt;
        }

        /// <summary>
        /// PR5 coast warp (read-only): the cutoff energy margin now, J/kg (below 0 still burning toward it). NaN when this
        /// flight has no energy cutoff or is not thrusting. Reads the state; changes nothing.
        /// </summary>
        public double CutoffEnergyMargin
            => o.energyCutoff && o.cutoff && Thrusting && !double.IsNaN(o.cutoffEnergy) ? EnergyMargin(Y) : double.NaN;

        /// <summary>Specific orbital energy minus the cutoff target, J/kg: at or above 0 cuts off.</summary>
        double EnergyMargin(double[] y)
        {
            double r = Math.Sqrt(y[0] * y[0] + y[1] * y[1]);
            double v2 = y[2] * y[2] + y[3] * y[3];
            return 0.5 * v2 - Gravity.MU_EARTH / r - o.cutoffEnergy;
        }

        /// <summary>
        /// End the played flight at a breakup so the explosion can play.
        /// Headless.Simulate never calls this, so a recorded failure there still coasts to impact.
        /// </summary>
        public void BreakUp(FailureEvent ev)
        {
            EnsureIgnition();
            if (ev != null)
            {
                playedBreak = ev;
                if (o.monitor != null && o.monitor.Event == null) o.monitor.Event = ev;
            }
            if (outcome != "failure")
            {
                double r = JsMath.Hypot(Y[0], Y[1]);
                Fail(r - Gravity.R_EARTH, JsMath.Hypot(Y[2], Y[3]));
            }
            Done = true;
        }

        void Fail(double alt, double speed)
        {
            if (outcome == "failure") return;
            outcome = "failure";
            Thrusting = false;
            thrustScale = 0;
            Mode = 4;
            int stage = StageIdx < st.Length ? StageIdx + 1 : st.Length;
            Events.Add(new SimEvent { t = T, type = "failure", stage = stage, alt = alt, v = speed });
            if (hook == null) return;
            var ev = o.monitor != null ? o.monitor.Event : null;
            if (ev == null) ev = playedBreak;
            string kind = ev != null && ev.kind != null ? ev.kind : "failure";
            string cause = ev != null && ev.cause != null ? ev.cause : "";
            int engine = ev != null ? ev.engineIndex : -1;
            hook.OnFailure(kind, cause, engine, Pos(), Vel(), T);
            if (FlightEngineMode.IsEngine(kind)) hook.OnEngineFailure(engine, FlightEngineMode.Of(kind));
        }

        void EnsureIgnition()
        {
            if (ignitionHooked) return;
            ignitionHooked = true;
            hook?.OnIgnition(1, 0);
        }

        FlightVec Pos() => new FlightVec(Y[0], Y[1]);
        FlightVec Vel() => new FlightVec(Y[2], Y[3]);

        /// <summary>
        /// Hold the kick while a max-Q cap is actually cutting thrust. The gravity turn
        /// resumes when q leaves the bucket or the engine cannot throttle any lower.
        /// </summary>
        bool HoldingMaxQPitch(double alt, double mass, double vr, double vrel)
        {
            if (StageIdx != 0 || o.guidance == null) return false;
            double q = Dynamic(alt, vrel);
            if (!o.guidance.HoldKickThroughMaxQ(q)) return false;
            double r = alt + Gravity.R_EARTH;
            var cmd = o.guidance.Command(Guide(alt, mass, vr, Gravity.MU_EARTH / (r * r), vrel));
            return cmd.throttle < 1;
        }

        double Dynamic(double alt, double vrel)
        {
            if (o.vacuum || !(alt < 300e3) || !(vrel > 0)) return 0;
            return 0.5 * Atmosphere.At(alt).rho * vrel * vrel;
        }

        GuidanceState Guide(double alt, double m, double vr, double g, double vrel, double flight = 0)
        {
            double p = 0, rho = 0;
            if (!o.vacuum && alt < 300e3) { var atm = Atmosphere.At(alt); p = atm.p; rho = atm.rho; }
            double F = 0, tMin = 0;
            if (StageIdx < st.Length)
            {
                var S = st[StageIdx];
                F = S.mdot * Atmosphere.G0 * RocketEq.IspAt(S.ispSL, S.ispVac, p);
                tMin = S.throttleMin;
            }
            return new GuidanceState
            {
                alt = alt, vrel = vrel, flightPathRad = flight, vr = vr, g = g, q = 0.5 * rho * vrel * vrel,
                mass = m, thrustN = F, throttleMin = tMin, stageIndex = StageIdx,
            };
        }

        /// <summary>True when this step must stop thrusting. Predict records the hit and returns false.</summary>
        bool Watch(double alt, double q, double m, double vrel, double p, double rho, double sound, double avx, double avy, double ux, double uy, double tx, double ty, double dt)
        {
            int si = StageIdx < st.Length ? StageIdx : st.Length - 1;
            if (si < 0) si = 0;
            var body = st[si];
            double propFrac = 1;
            if (Thrusting && StageIdx < st.Length && st[StageIdx].propMass > 0)
            {
                propFrac = (Y[4] - StageEndMass()) / st[StageIdx].propMass;
                if (propFrac < 0) propFrac = 0;
                else if (propFrac > 1) propFrac = 1;
            }
            double aAxial = 0;
            if (Thrusting && StageIdx < st.Length && m > 0)
            {
                var S = st[StageIdx];
                double F = S.mdot * Atmosphere.G0 * RocketEq.IspAt(S.ispSL, S.ispVac, p);
                if (thrustScale != 1) F *= thrustScale;
                double Dm = rho > 0 ? 0.5 * rho * vrel * vrel * Aero.CdMach(vrel / sound, S.cd) * S.area / m : 0;
                aAxial = F / m - Dm;
            }
            double alpha = 0;
            if (Thrusting && Mode != 2 && vrel > 1)
            {
                double c = Math.Cos(PitchCmd), sn = Math.Sin(PitchCmd);
                double dx = c * tx + sn * ux, dyy = c * ty + sn * uy;
                double cosA = (dx * avx + dyy * avy) / vrel;
                if (cosA > 1) cosA = 1;
                else if (cosA < -1) cosA = -1;
                alpha = Math.Acos(cosA);
            }
            var step = new FailureMonitor.Step
            {
                t = T, dt = dt, alt = alt, qPa = q, accel = aAxial, alphaRad = alpha,
                mass = m, area = body.area, cd = body.cd, stageIndex = StageIdx, propFraction = propFrac,
                thrusting = Thrusting, targetAlt = o.targetAlt,
                // #344: the axial load is the mass above the section, not the whole stack. During the strap-on
                // phase (stage 0) the core is the next stage, so the mass above it is upperMass[2].
                massAboveKg = upperMass[si + 1],
                massAboveCoreKg = o.hasStrapOn && StageIdx == 0 && st.Length > 2 ? upperMass[2] : 0,
            };
            return o.monitor.Consider(step);
        }

        /// <summary>
        /// The flown peak of a ballistic coast: keeps integrating a copy of the state after a clean cutoff with the
        /// same gravity, drag, rotation and wind as the ascent until the radial rate turns down. Above the drag
        /// ceiling (300 km) or in vacuum the rest of the climb is Kepler, so it returns the vacuum apoapsis there.
        /// NaN while thrusting or after a failure. Observational: the sim's own state, events and result are untouched.
        /// </summary>
        public double CoastApexAlt()
        {
            if (Thrusting || outcome == "failure" || outcome == "crash") return double.NaN;
            var s = (double[])Y.Clone();
            double t = T, dt = o.dt > 0 ? o.dt : 0.05;
            for (int i = 0; i < 400000; i++)
            {
                double r = JsMath.Hypot(s[0], s[1]), alt = r - Gravity.R_EARTH;
                double vr = (s[2] * s[0] + s[3] * s[1]) / r;
                if (vr <= 0) return alt;
                if (o.vacuum || alt >= 300e3) return Orbit.Planar(s[0], s[1], s[2], s[3]).apoAlt;
                rk.Step(deriv, t, s, dt);
                t += dt;
            }
            return JsMath.Hypot(s[0], s[1]) - Gravity.R_EARTH;
        }

        /// <summary>
        /// The coast after a clean cutoff, flown on this sim's own equations of motion (gravity, drag and wind; no thrust)
        /// from the state the run ended in, sampled every <paramref name="sampleEvery"/> sim seconds (first sample is the
        /// cutoff state itself). Stops at the apex when <paramref name="stopAtApex"/> (radial speed through zero), at the
        /// ground, or after <paramref name="maxSpan"/> seconds. Read-only: Y, T and the event list are untouched.
        /// Empty while thrusting and after a failure or a crash.
        /// </summary>
        public List<CoastState> CoastTrack(double maxSpan, double sampleEvery, bool stopAtApex)
        {
            var track = new List<CoastState>();
            if (Thrusting || outcome == "failure" || outcome == "crash" || !(maxSpan > 0) || !(sampleEvery > 0)) return track;
            var s = (double[])Y.Clone();
            double t = T, end = T + maxSpan, nextSample = T;
            double fine = o.dt > 0 ? o.dt : 0.05;
            for (int i = 0; i < 2000000; i++)
            {
                double r = JsMath.Hypot(s[0], s[1]), alt = r - Gravity.R_EARTH;
                double vr = (s[2] * s[0] + s[3] * s[1]) / r;
                bool apex = stopAtApex && vr <= 0 && i > 0;
                bool last = apex || alt < 0 || t >= end - 1e-9;
                if (t >= nextSample - 1e-9 || last)
                {
                    track.Add(new CoastState { t = t, x = s[0], y = s[1], vx = s[2], vy = s[3] });
                    nextSample += sampleEvery;
                }
                if (last) break;
                // Above the air the step only has gravity to follow; RK4 at 1 s holds a low orbit to well under a metre a minute.
                double dt = !o.vacuum && alt < 150e3 ? fine : 1.0;
                if (t + dt > end) dt = end - t;
                if (t + dt > nextSample && nextSample > t) dt = nextSample - t;
                rk.Step(deriv, t, s, dt);
                t += dt;
            }
            return track;
        }

        public SimResult Finish()
        {
            EnsureIgnition();
            if (!maxQPassed && maxQ > 0)
            {
                maxQPassed = true;
                hook?.OnMaxQ(maxQ, maxQTime);
            }
            var orb = Orbit.Planar(Y[0], Y[1], Y[2], Y[3]);
            if (outcome == "timeout" && !Thrusting) outcome = orb.periAlt > 120e3 ? "orbit" : "suborbital";
            if (outcome == "orbit") Events.Add(new SimEvent { t = T, type = "orbit", apoAlt = orb.apoAlt, periAlt = orb.periAlt });
            var warnings = new List<string>();
            foreach (var s in st) if (s.warn != null) warnings.Add(s.warn);
            var result = new SimResult
            {
                outcome = outcome, time = T, events = Events, orbit = orb, maxQ = maxQ, maxQTime = maxQTime, maxQAlt = maxQAlt, maxG = maxG,
                lossGravity = lossG, lossDrag = lossD, lossSteering = lossS,
                idealDeltaV = Headless.StackDeltaV(stagesIn, o.payload).total, deltaVExpended = dvExp, finalMass = Y[4],
                x = Y[0], y = Y[1], vx = Y[2], vy = Y[3], m = Y[4], samples = Samples, warnings = warnings,
                KarmanTime = sawKarman ? (double?)karmanT : null,
                guidanceInControl = guidanceFlew,
                nudgeHeldByGuidance = NudgeHeldByGuidance,
                upperRanDry = upperRanDry,
                alphaClampSteps = AlphaClampSteps,
                guidanceHandoffAltM = handoffAlt, guidanceHandoffGammaDeg = handoffGamma, guidanceHandoffLiftRatio = handoffLift,
            };
            if (orb.periAlt < 0) result.coastApexAlt = CoastApexAlt();
            result.departureStages = new List<DepartureStage>();
            DepartureBudget(out result.departureDv, out result.departureTW, result.departureStages);
            if (o.monitor != null)
            {
                o.monitor.Finish(maxQ);
                result.failure = o.monitor.Event;
                result.risks = o.monitor.Risks;
                result.minStability = o.monitor.MinStability;
                result.minCar = o.monitor.MinCar;
                result.qLimPa = o.monitor.QLimPa;
                result.peakBendFraction = o.monitor.PeakBendFraction;
                result.bendWarning = o.monitor.BendWarning;
            }
            if (result.failure == null && playedBreak != null) result.failure = playedBreak;
            return result;
        }
    }
}
