// Active ascent (stepper S6). Timed calls, seeded anomalies, and engineer nudges.
// Every effect is a guidance input the autopilot already has: throttle scale, pitch offset,
// or the separation scale EventModel drew. Nothing here raises q_lim, adds an engine,
// or invents crossfeed. A skipped call takes the autopilot action and is not an instant fail.
// Gentle flights still fly. Random anomalies stay off. The same seed replays the same calls.
using System;
using System.Collections.Generic;
using System.Globalization;
using Kestrel.Core.Data;
using Kestrel.Core.Physics;
using Kestrel.Core.Vehicle;

namespace Kestrel.Core.Flight
{
    public enum AscentCall
    {
        /// <summary>DECISIONS #89: never built. The design's max-Q throttle flies automatically; the value stays for saved data.</summary>
        MaxQ = 1,
        Pitch = 2,
        Staging = 3,
        Fairing = 4,
        EngineOut = 5,
        WindShear = 6,
        FuelBalance = 7,
        /// <summary>Fun pass (Dec 2026): the transfer / departure burn's CUT OFF prompt (DepartureBurnShow.Prompt). Never a
        /// director call: the flight driver's burn show owns it after the ascent ends.</summary>
        Burn = 8,
    }

    public enum AscentGrade
    {
        None = 0,
        Perfect = 1,
        Good = 2,
        Late = 3,
    }

    public enum AscentMedal
    {
        None = 0,
        Bronze = 1,
        Silver = 2,
        Gold = 3,
    }

    /// <summary>One telemetry step. The director reads it and writes nothing back to the sim.</summary>
    public struct AscentSample
    {
        public double T, AltM, DownrangeM, SpeedMps, QPa, G, MassKg, ThrustN, PropFraction;
        public double LossGravity, LossDrag, LossSteering;
        public int StageIndex;
        public bool Thrusting;
        /// <summary>DECISIONS #89: the design's own max-Q law held the throttle down on this step (AscentSim.MaxQThrottling).</summary>
        public bool MaxQThrottling;
        /// <summary>Tap-to-stage: seconds of burn left in the burning stage (AscentSim.StageBurnLeftS). Read only when
        /// <see cref="BurnLeftKnown"/>; a hand-built sample without it times the STAGE window from when it opened.</summary>
        public double BurnLeftS;
        public bool BurnLeftKnown;
        /// <summary>Flight-path angle, radians above the local horizontal (inertial). The hot-staging gain reads it.</summary>
        public double GammaRad;
    }

    /// <summary>What the next integrator step should apply. Scale 1 and offset 0 are a no-op.</summary>
    public struct AscentCommand
    {
        public double ThrottleScale;
        public double PitchOffsetRad;
        public bool Lost;
        public string LossKind, LossKid, LossEngineer;
        /// <summary>The player pressed JETTISON FAIRING: the fairing leaves the stack on the next step
        /// (AscentSim.JettisonFairingNow). Only a touched press sets it; Auto-assist keeps the sim's own release.</summary>
        public bool JettisonFairing;
        /// <summary>Tap-to-stage: changes once per early STAGE tap; DirectedFlight separates the stage now (AscentSim.StageNow).</summary>
        public int StageNowSerial;
        /// <summary>Tap-to-stage: changes once per hot-staging gain; DirectedFlight adds <see cref="StageBonusMps"/> along the path.</summary>
        public int StageBonusSerial;
        public double StageBonusMps;
    }

    /// <summary>Portrait HUD numbers. Points, not pixels. The action zone is the thumb reach.</summary>
    public static class AscentLayout
    {
        public const float ActionZonePt = 230f;
        public const float ButtonMinPt = 52f;
        public const int MaxPrompts = 2;

        public static float Px(float pt, float unitsPerPoint)
        {
            float u = unitsPerPoint > 0.5f ? unitsPerPoint : 1f;
            return pt * u;
        }
    }

    public struct AscentPrompt
    {
        public AscentCall Call;
        public string Eyebrow, Quote, Detail, Primary, Alternate;
        public bool ShowAlternate, DangerAlternate;
        /// <summary>True when the big (primary) button is the decline: the engine-out call on a design that cannot
        /// hold the shutdown, where the big button is "Ride it out" (DECISIONS #76). Press it through
        /// <see cref="AscentDirector.ChoosePrimary"/>.</summary>
        public bool PrimaryDeclines;
        public double Marker, GreenStart, GreenEnd, LeftS;
        public bool InGreen;
        /// <summary>Tap-to-stage ring: where the Good, Great and Perfect zones start (0..1). <see cref="Zoned"/> marks a
        /// STAGE prompt; other prompts keep the single green zone.</summary>
        public bool Zoned;
        public double GoodStart, GreatStart, PerfectStart;
        /// <summary>A prompt that never blocks Skip or coast-warp's skip (STAGE, max-Q): skipping auto-resolves it.</summary>
        public bool Soft;
        /// <summary>The prompt row's second button. Null keeps "Skip".</summary>
        public string SkipLabel;
        /// <summary>One line for VoiceOver when the prompt opens.</summary>
        public string Spoken;
    }

    /// <summary>Plan vs flown samples for the trajectory card. The plan is a shape, not a second integrator.</summary>
    public sealed class AscentTrack
    {
        public const int Capacity = 48;

        public struct Pt
        {
            public double AltM, DownM, QPa;
        }

        readonly List<Pt> pts = new List<Pt>();

        public int Count => pts.Count;
        public bool Nudged { get; set; }
        public Pt this[int i] => pts[i];

        public void Push(double altM, double downM, double qPa)
        {
            if (pts.Count >= Capacity) pts.RemoveAt(0);
            pts.Add(new Pt { AltM = altM, DownM = downM, QPa = qPa });
        }

        /// <summary>Cyan plan: steep at liftoff, bending over toward the target.</summary>
        public static double PlanDownrange(double altM, double targetAltM)
        {
            if (!(altM > 0) || !(targetAltM > 0)) return 0;
            double u = altM / targetAltM;
            if (u < 0) u = 0;
            else if (u > 1.6) u = 1.6;
            return targetAltM * 0.55 * u * u;
        }
    }

    public sealed class AscentFlightScore
    {
        public AscentMedal Medal;
        public int Perfect, Good, Late, Decided;
        public bool PlayerFlew, PayloadDamaged;
        public bool AltitudeHit, SpeedHit, FuelHit, CleanStaging, PeakGHit;
        public double FairingFlux, PeakAltM, PeakSpeed, PeakG;
        public string Summary;
    }

    /// <summary>Design facts the calls are allowed to see. Odds and limits come from the design, not from the thumbs.</summary>
    public sealed class AscentVehicle
    {
        public int Stages = 1;
        public int Engines = 1;
        public int AnomalyStage = -1;
        public int AnomalyEngine = -1;
        public bool HasAnomaly, Redundant, HotChamber, Gentle, MaxQSet, HasFairing, CanStage;
        public bool Crossfeed, FuelEvent, CalmWind = true;
        public double MaxQRaw = 100, ThrottleMin, PitchKickDeg = GuidanceProfile.DefaultKickDeg;
        public double SafetyFactor = EventModel.NominalSafetyFactor;
        public double QLimPa, GLimit, JettisonAltM = 110000, MaxHeatFlux, TargetAltM = 200000;
        public double AltitudeTargetM, SpeedTargetMps, BonusMaxG;
        public bool BonusAltitude, BonusSpeed, BonusFuel, BonusClean, BonusPeakG;
        public int StrapOns;
        /// <summary>The recovery the released first stage actually flies ("rtls" or "barge"); null when unknown. An expendable
        /// design's stage still flies its Haven attempt (RecoveryCrafts.TryAnyway: barge), so its rail plans no Boostback.</summary>
        public string RecoveryMode;
        /// <summary>The design chose a booster landing (RecoverySim.Offered(design.recoveryMode)). False for an expendable
        /// design: its stage still flies the barge attempt above for the lost line, but the rail plans no Boostback, Entry
        /// or Landing. True when the design is unknown (the rail's old "all stops planned" default).</summary>
        public bool LandingPlanned = true;
        public string FlightCode = "KH-1";
    }

    public static class AscentDecisions
    {
        public const double WindowS = 8;
        public const double WindowReducedS = 14;
        public const double TimePerfectStart = 0.45;
        public const double TimePerfectEnd = 0.70;
        public const double NudgeLimitDeg = 3;
        public const double NudgeStepDeg = 1;
        /// <summary>DECISIONS #80: the Engineer pitch nudge (and the pitch call that sets it) opens once the rocket is clear
        /// of the tower, the first time its speed reaches this (m/s). Every Starter and Home default is then 106 m or more
        /// up and past the sim's 60 m/s pitch kick; at T+10 s the slowest (m18) is still at 40 m and 9 m/s. Before the gate
        /// a nudge is not possible at all: not held, not queued.</summary>
        public const double NudgeGateMps = 100;
        public const double DefaultBucket = 0.70;
        public const double FuelPenalty = 0.97;
        public const double FuelWasteFraction = 0.25;
        const ulong FuelSalt = 0xF0E1BA1A5C6D7E8FUL;

        public static double OfferedThrottle(bool maxQSet, double raw, double throttleMin)
        {
            double fraction;
            if (!maxQSet || double.IsNaN(raw)) fraction = DefaultBucket;
            else if (raw > 1.5) fraction = raw / 100.0;
            else fraction = raw;
            if (fraction > 1) fraction = 1;
            else if (fraction < 0) fraction = 0;
            double min = throttleMin;
            if (double.IsNaN(min) || min < 0) min = 0;
            else if (min > 1) min = 1;
            if (fraction < min) fraction = min;
            return fraction;
        }

        /// <summary>§2.2. One engine out is survivable only with 7 or more engines, redundant avionics, and TWR after above 1.05.</summary>
        public static bool ToleratesEngineOut(int engines, bool redundant, double thrustN, double massKg)
        {
            if (engines < FailureModel.EngineOutMinCount || !redundant) return false;
            return TwrAfter(engines, thrustN, massKg) > FailureModel.EngineOutMinTwr;
        }

        public static double TwrAfter(int engines, double thrustN, double massKg)
        {
            if (engines < 1 || !(massKg > 0) || !(thrustN > 0)) return 0;
            return (thrustN * (engines - 1.0) / engines) / (massKg * FailureModel.G0);
        }

        /// <summary>½ρv³ from Atmosphere.At. The fairing call compares this with payload.maxHeatFlux.</summary>
        public static double HeatFlux(double altM, double speedMps)
        {
            if (altM < 0 || double.IsNaN(altM)) altM = 0;
            if (speedMps < 0 || double.IsNaN(speedMps)) speedMps = 0;
            double rho = Atmosphere.At(altM).rho;
            return 0.5 * rho * speedMps * speedMps * speedMps;
        }

        /// <summary>Drag and steering losses against gravity loss. Gravity is the part a throttle cannot erase.</summary>
        public static bool FuelEfficient(double gravity, double drag, double steering)
        {
            double waste = (drag > 0 ? drag : 0) + (steering > 0 ? steering : 0);
            double grav = gravity > 0 ? gravity : 0;
            double total = waste + grav;
            if (total < 1) return false;
            return waste / total <= FuelWasteFraction;
        }

        /// <summary>
        /// Separate stream from EventModel and FailureModel. Gentle and single-core rockets draw nothing.
        /// Crossfeed lowers the chance. It does not change the other seeds.
        /// </summary>
        public static bool FuelImbalance(ulong designHash, ulong missionSeed, int strapOns, bool crossfeed, bool gentle)
        {
            if (gentle || strapOns < 2) return false;
            ulong rng = EventModel.Seed(designHash, missionSeed) ^ FuelSalt;
            double u = EventModel.NextUniform(ref rng);
            double p = crossfeed ? 0.08 : 0.35;
            return u < p;
        }

        public static AscentGrade GradeTime(double age, double window)
        {
            if (!(window > 0) || age < 0) return AscentGrade.Late;
            double u = age / window;
            if (u >= 1) return AscentGrade.Late;
            if (u >= TimePerfectStart && u <= TimePerfectEnd) return AscentGrade.Perfect;
            return AscentGrade.Good;
        }

        public static AscentMedal MedalFrom(int perfect, int good, int late, bool playerFlew)
        {
            if (perfect + good + late <= 0) return AscentMedal.None;
            if (late > 0) return AscentMedal.Bronze;
            if (good == 0 && perfect > 0 && playerFlew) return AscentMedal.Gold;
            return AscentMedal.Silver;
        }

        public static AscentVehicle FromDesign(Design design, Catalog catalog, EventSchedule schedule, SeededWind wind, double qLimPa, double targetAltM, bool gentle, IList<BonusGoal> bonuses, ulong designHash, ulong missionSeed)
        {
            var v = new AscentVehicle
            {
                Gentle = gentle,
                QLimPa = qLimPa,
                TargetAltM = targetAltM > 1000 ? targetAltM : 200000,
                SafetyFactor = design != null && design.safetyFactor > 0 ? design.safetyFactor : EventModel.NominalSafetyFactor,
                Redundant = design != null && EventModel.Tier(design.avionicsTier) == "redundant",
                FlightCode = "KH-" + MissionBriefing.FlightNumberOf(missionSeed == 0 ? 1 : missionSeed).ToString(CultureInfo.InvariantCulture),
                CalmWind = wind == null || wind.Calm,
            };
            int cores = design != null && design.stages != null ? design.stages.Count : 0;
            int straps = design != null ? design.StrapOnCount : 0;
            v.StrapOns = straps;
            v.RecoveryMode = design == null ? null : RecoverySim.Offered(design.recoveryMode) ? design.recoveryMode : "barge";
            v.LandingPlanned = design == null || RecoverySim.Offered(design.recoveryMode);
            v.Stages = (cores > 0 ? cores : 1) + (straps > 0 ? 1 : 0);
            v.CanStage = v.Stages > 1;
            v.Crossfeed = straps >= 2 && design.strapOns != null && design.strapOns.crossfeed;
            v.HasFairing = design != null && design.fairingDiameter > 0 && design.fairingLength > 0;
            if (design != null && design.fairingJettisonAltitudeKm > 0) v.JettisonAltM = design.fairingJettisonAltitudeKm * 1000;
            if (design != null && design.guidance != null)
            {
                if (design.guidance.pitchKickDegSet) v.PitchKickDeg = design.guidance.pitchKickDeg;
                if (design.guidance.maxQThrottleSet)
                {
                    v.MaxQSet = true;
                    v.MaxQRaw = design.guidance.maxQThrottle;
                }
                if (design.guidance.gLimitSet) v.GLimit = design.guidance.gLimit;
            }
            StagePart first = null;
            if (straps > 0 && design.strapOns != null) first = design.strapOns;
            else if (cores > 0) first = design.stages[0];
            if (first != null)
            {
                v.Engines = first.engineCount > 0 ? first.engineCount : 1;
                if (first.count > 1) v.Engines *= first.count;
                v.ThrottleMin = ThrottleFloor(catalog, first);
                v.HotChamber = Hot(catalog, first);
            }
            if (schedule != null)
            {
                int n = schedule.stages;
                for (int i = 0; i < n; i++)
                {
                    if (!schedule.EngineAnomaly(i)) continue;
                    v.HasAnomaly = true;
                    v.AnomalyStage = i;
                    v.AnomalyEngine = schedule.EngineIndex(i);
                    StagePart part = PartAt(design, i);
                    if (part != null)
                    {
                        int engines = part.engineCount > 0 ? part.engineCount : 1;
                        if (part.count > 1) engines *= part.count;
                        v.Engines = engines;
                        v.HotChamber = Hot(catalog, part);
                        double floor = ThrottleFloor(catalog, part);
                        if (floor > v.ThrottleMin) v.ThrottleMin = floor;
                    }
                    break;
                }
            }
            if (catalog != null && design != null && !string.IsNullOrEmpty(design.payloadType)
                && catalog.PayloadById.TryGetValue(design.payloadType, out var payload) && payload.maxHeatFlux > 0)
                v.MaxHeatFlux = payload.maxHeatFlux;
            v.FuelEvent = FuelImbalance(designHash, missionSeed, v.StrapOns, v.Crossfeed, gentle);
            if (bonuses != null)
            {
                for (int i = 0; i < bonuses.Count; i++)
                {
                    var b = bonuses[i];
                    if (b == null || string.IsNullOrEmpty(b.Id)) continue;
                    if (b.MaxG > 0) { v.BonusPeakG = true; v.BonusMaxG = b.MaxG; }
                    string id = b.Id;
                    if (id.IndexOf("fuel", StringComparison.Ordinal) >= 0) v.BonusFuel = true;
                    if (id == "karman" || id.IndexOf("alt", StringComparison.Ordinal) >= 0)
                    {
                        v.BonusAltitude = true;
                        v.AltitudeTargetM = id == "karman" ? 100000 : (targetAltM > 1000 ? targetAltM : 100000);
                    }
                    if (id.IndexOf("speed", StringComparison.Ordinal) >= 0)
                    {
                        v.BonusSpeed = true;
                        if (!(v.SpeedTargetMps > 0)) v.SpeedTargetMps = 1500;
                    }
                    if (id == "window" || id.IndexOf("clean", StringComparison.Ordinal) >= 0 || id.IndexOf("stag", StringComparison.Ordinal) >= 0)
                        v.BonusClean = true;
                    if (id.IndexOf("peak", StringComparison.Ordinal) >= 0 || id.IndexOf("soft", StringComparison.Ordinal) >= 0)
                        v.BonusPeakG = true;
                }
            }
            return v;
        }

        static StagePart PartAt(Design design, int simStage)
        {
            if (design == null) return null;
            int i = simStage;
            if (design.StrapOnCount > 0)
            {
                if (i == 0) return design.strapOns;
                i -= 1;
            }
            if (design.stages == null || i < 0 || i >= design.stages.Count) return null;
            return design.stages[i];
        }

        static double ThrottleFloor(Catalog catalog, StagePart part)
        {
            if (part != null && part.engineParams != null && part.engineParams.throttleMinSet && part.engineParams.throttleMin > 0)
                return part.engineParams.throttleMin > 1 ? 1 : part.engineParams.throttleMin;
            if (catalog != null && part != null && catalog.EngineById.TryGetValue(part.engine ?? "", out var eng)
                && eng.throttle != null && eng.throttle.Length > 0 && eng.throttle[0] > 0)
                return eng.throttle[0] > 1 ? 1 : eng.throttle[0];
            return 0.4;
        }

        static bool Hot(Catalog catalog, StagePart part)
        {
            if (catalog == null || part == null || string.IsNullOrEmpty(part.engine)) return false;
            if (!catalog.EngineById.TryGetValue(part.engine, out var eng) || !(eng.pcRated > 0)) return false;
            double pc = part.engineParams != null && part.engineParams.pcSet ? part.engineParams.pc : eng.pc;
            return pc > eng.pcRated;
        }
    }

    public sealed class AscentDirector
    {
        enum Phase { Idle, Open, Done }

        sealed class Call
        {
            public AscentCall Kind;
            public int Stage;
            public Phase Phase;
            public bool Armed;
            public double Age;
            public AscentGrade Grade;
            public bool Accept, Touched;
            /// <summary>Tap-to-stage: the STAGE grade, and a hot-staging gain still to add at separation.</summary>
            public StageTapGrade StageGrade;
            public bool BonusPending;
            public double BonusMps;
        }

        /// <summary>When the fairing call resolved (sim s, m, m/s); NaN until then. The trajectory rail lights Fairing
        /// from it (#332): the flown AscentSim emits no "fairing" event (SimOptions.fairingJettisonAltM is unset).</summary>
        public double FairingT = double.NaN, FairingAltM = double.NaN, FairingSpeedMps = double.NaN;

        readonly AscentVehicle vehicle;
        readonly EventSchedule schedule;
        readonly SeededWind wind;
        readonly List<Call> calls = new List<Call>();
        readonly AscentTrack track = new AscentTrack();
        readonly FairingHeatGate fairingGate;
        /// <summary>The player pressed JETTISON FAIRING (see <see cref="AscentCommand.JettisonFairing"/>).</summary>
        bool fairingOrdered;
        AscentSample last;
        double lastTrackT = -1;
        double engineScale = 1;
        int engineStage = -1;
        double fuelScale = 1;
        int fuelStage = -1;
        bool lost, payloadDamaged, playerFlew;
        double peakAlt, peakSpeed, peakG, fairingFlux;
        string lossKind, lossKid, lossEngineer;
        /// <summary>Max-Q throttle (fun upgrade 3): the THROTTLE DOWN / THROTTLE UP prompt and its grade.</summary>
        readonly MaxQCall maxQ;
        int stageNowSerial, stageBonusSerial;
        double stageBonusMps, stagingBonusTotal;
        double lastThrustProp = double.NaN, finalPropLeft = double.NaN;
        bool wasThrusting;
        /// <summary>Counts STAGE taps and grades (any change), so a HUD can play a haptic or announce once per change.</summary>
        public int StageSerial { get; private set; }
        /// <summary>The latest STAGE grade (None before the first).</summary>
        public StageTapGrade LastStageGrade { get; private set; }
        /// <summary>Burn seconds left when the latest STAGE tap landed; NaN for a stage that separated by itself.</summary>
        public double LastStageBurnLeftS { get; private set; } = double.NaN;

        /// <summary>Fun pass (Dec 2026): the clamp release on the pad (ClampRelease), noted at liftoff. None before.</summary>
        public LiftoffGrade Liftoff { get; private set; }
        /// <summary>The RELEASE window was on screen this count, so the liftoff check applies.</summary>
        public bool LiftoffOffered { get; private set; }

        /// <summary>Records the clamp release for the skill stars. Once per flight; changes no command (the flight is the same).</summary>
        public void NoteLiftoff(LiftoffGrade grade, bool offered)
        {
            if (Liftoff != LiftoffGrade.None) return;
            Liftoff = grade;
            LiftoffOffered = offered && grade != LiftoffGrade.None && grade != LiftoffGrade.Skipped;
        }
        /// <summary>The max-Q throttle prompt (read-only for the HUD; taps go through <see cref="Choose"/>).</summary>
        public MaxQCall MaxQ => maxQ;

        public bool AutoAssist { get; set; }
        public bool Engineer { get; private set; }
        public bool ReduceMotion { get; private set; }
        public double NudgeDeg { get; private set; }
        public AscentCommand Command { get; private set; }

        /// <summary>
        /// DECISIONS #89: the max-Q moment, now that there is no max-Q call. Set from the sim's real throttle-law
        /// transitions (<see cref="AscentSample.MaxQThrottling"/>): <see cref="AscentNotes.MaxQThrottleDown"/> when the
        /// design's own law first throttles down, <see cref="AscentNotes.MaxQThrough"/> when it first throttles back up.
        /// Each fires once and shows for <see cref="MaxQBeatHoldS"/>. Null otherwise, and always null on a design with no
        /// max-Q setting (the narration only says what is true for this rocket).
        /// </summary>
        public string MaxQBeatText { get; private set; }
        /// <summary>Counts the beats fired (0, 1 or 2), so a HUD or narrator can react once per beat.</summary>
        public int MaxQBeatSerial { get; private set; }
        /// <summary>Sim time of the last beat, NaN before the first.</summary>
        public double MaxQBeatT { get; private set; } = double.NaN;
        public const double MaxQBeatHoldS = 3;
        bool maxQDownSeen, maxQUpSeen;

        void MaxQBeatStep(in AscentSample s)
        {
            if (MaxQBeatText != null && !(s.T - MaxQBeatT < MaxQBeatHoldS)) MaxQBeatText = null;
            if (!vehicle.MaxQSet) return;
            if (!maxQDownSeen && s.MaxQThrottling)
            {
                maxQDownSeen = true;
                Beat(AscentNotes.MaxQThrottleDown, s.T);
            }
            else if (maxQDownSeen && !maxQUpSeen && !s.MaxQThrottling && s.Thrusting)
            {
                maxQUpSeen = true;
                Beat(AscentNotes.MaxQThrough, s.T);
            }
        }

        /// <summary>DECISIONS #89: narration events for the two beats (Narrator Voice keys), gated on fact throttle.maxq.</summary>
        public const string MaxQThrottleEvent = "maxq-throttle", MaxQThroughEvent = "maxq-through";
        /// <summary>The narration event of the latest beat (changes with <see cref="MaxQBeatSerial"/>).</summary>
        public string MaxQBeatEvent { get; private set; }

        void Beat(string text, double t)
        {
            MaxQBeatEvent = text == AscentNotes.MaxQThrottleDown ? MaxQThrottleEvent : MaxQThroughEvent;
            MaxQBeatText = text;
            MaxQBeatT = t;
            MaxQBeatSerial++;
        }
        public AscentTrack Track => track;
        public double LiveAlt { get; private set; }
        public double LiveSpeed { get; private set; }
        public double LiveQ { get; private set; }
        public double LiveG { get; private set; }
        public double LiveTwr { get; private set; }
        public double LiveProp { get; private set; }
        public AscentVehicle Vehicle => vehicle;
        public string FlightCode => vehicle != null ? vehicle.FlightCode : "KH-1";

        double Window => ReduceMotion ? AscentDecisions.WindowReducedS : AscentDecisions.WindowS;

        AscentDirector(AscentVehicle vehicle, EventSchedule schedule, SeededWind wind, bool autoAssist, bool engineer, bool reduceMotion)
        {
            this.vehicle = vehicle ?? new AscentVehicle();
            fairingGate = new FairingHeatGate(this.vehicle.JettisonAltM, this.vehicle.MaxHeatFlux);
            this.schedule = schedule;
            this.wind = wind;
            AutoAssist = autoAssist;
            Engineer = engineer;
            ReduceMotion = reduceMotion;
            bool law = this.vehicle.MaxQSet && AscentDecisions.OfferedThrottle(true, this.vehicle.MaxQRaw, 0) < 1;
            maxQ = new MaxQCall(this.vehicle.QLimPa, law, this.vehicle.ThrottleMin, reduceMotion);
            BuildCalls();
            Command = new AscentCommand { ThrottleScale = 1 };
        }

        public static AscentDirector Start(AscentVehicle vehicle, EventSchedule schedule, SeededWind wind, bool autoAssist, bool engineer, bool reduceMotion)
            => new AscentDirector(vehicle, schedule, wind, autoAssist, engineer, reduceMotion);

        /// <summary>DECISIONS #80: true once the rocket has cleared the tower (<see cref="AscentDecisions.NudgeGateMps"/>).
        /// Latched, so a later slowdown never takes the row away again.</summary>
        public bool NudgeOpen { get; private set; }

        public void NudgePitch(double deltaDeg)
        {
            if (double.IsNaN(deltaDeg) || !NudgeOpen) return;
            SetNudge(NudgeDeg + deltaDeg);
        }

        public void SetNudge(double deg)
        {
            if (!NudgeOpen) return;
            if (double.IsNaN(deg)) deg = 0;
            if (deg > AscentDecisions.NudgeLimitDeg) deg = AscentDecisions.NudgeLimitDeg;
            else if (deg < -AscentDecisions.NudgeLimitDeg) deg = -AscentDecisions.NudgeLimitDeg;
            NudgeDeg = deg;
            Refresh(last);
        }

        public void Advance(in AscentSample sample, double dt)
        {
            if (double.IsNaN(dt) || dt < 0) dt = 0;
            else if (dt > 0.5) dt = 0.5;
            last = sample;
            LiveAlt = sample.AltM;
            LiveSpeed = sample.SpeedMps;
            if (!NudgeOpen && sample.SpeedMps >= AscentDecisions.NudgeGateMps) NudgeOpen = true;
            LiveQ = sample.QPa;
            LiveG = sample.G;
            LiveProp = sample.PropFraction;
            LiveTwr = sample.MassKg > 1 ? sample.ThrustN / (sample.MassKg * Atmosphere.G0) : 0;
            if (sample.AltM > peakAlt) peakAlt = sample.AltM;
            if (sample.SpeedMps > peakSpeed) peakSpeed = sample.SpeedMps;
            MaxQBeatStep(sample);
            maxQ.Step(sample);
            TrackFuel(sample);
            if (sample.G > peakG) peakG = sample.G;
            if (lastTrackT < 0 || sample.T - lastTrackT >= 0.4)
            {
                track.Push(sample.AltM, sample.DownrangeM, sample.QPa);
                lastTrackT = sample.T;
            }
            track.Nudged = Math.Abs(NudgeDeg) > 0.05;
            if (vehicle.MaxHeatFlux > 0 && vehicle.HasFairing) fairingGate.Update(sample.T, sample.AltM, sample.SpeedMps);
            Arm(sample);
            TryOpen();
            for (int i = 0; i < calls.Count; i++)
            {
                var c = calls[i];
                if (c.Kind == AscentCall.Staging) { StagingStep(c, sample, dt); continue; }
                if (c.Phase != Phase.Open) continue;
                c.Age += dt;
                // Physics (KH-7 follow-up): the fairing's green zone waits for the heat gate, the first time ½ρv³ drops
                // under the payload's limit and stays there for FairingHeatGate.CoolHoldS. Until then the clock holds
                // just short of the green zone, so neither Auto-assist nor the window running out jettisons it hot.
                // A player's own early tap stays live and is judged honestly in Resolve (damage when hot).
                bool gated = c.Kind == AscentCall.Fairing && FairingGated;
                if (gated && !fairingGate.Open)
                    c.Age = Math.Min(c.Age, AscentDecisions.TimePerfectStart * Window * (1 - 1e-9));
                var grade = GradeFor(c, sample);
                bool fire = AutoAssist && (gated ? fairingGate.Open
                    : c.Age >= AscentDecisions.TimePerfectStart * Window && grade == AscentGrade.Perfect);
                if (fire) Resolve(c, AutopilotAccept(c, sample), AscentGrade.Perfect, false, sample);
                else if (c.Age >= Window) Resolve(c, AutopilotAccept(c, sample), AscentGrade.Late, false, sample);
            }
            Refresh(sample);
        }

        public bool Choose(AscentCall kind, bool accept)
        {
            if (kind == AscentCall.MaxQ)
            {
                if (!maxQ.Toggle()) return false;
                playerFlew = true;
                Refresh(last);
                return true;
            }
            if (kind == AscentCall.Staging) return TapStage();
            var c = Find(kind, Phase.Open);
            if (c == null) return false;
            Resolve(c, accept, GradeFor(c, last), true, last);
            Refresh(last);
            return true;
        }

        /// <summary>True when the big button takes the call (accept). False only on an engine-out call the design
        /// cannot hold: the big button rides it out and the shutdown is the secondary button (DECISIONS #76).</summary>
        public bool PrimaryAccepts(AscentCall kind)
        {
            if (kind != AscentCall.EngineOut) return true;
            return AscentDecisions.ToleratesEngineOut(vehicle.Engines, vehicle.Redundant, last.ThrustN, last.MassKg);
        }

        /// <summary>The big (primary) button, whatever it means for this call.</summary>
        public bool ChoosePrimary(AscentCall kind) => Choose(kind, PrimaryAccepts(kind));

        /// <summary>The secondary (alternate) button: the opposite of <see cref="ChoosePrimary"/>.</summary>
        public bool ChooseAlternate(AscentCall kind) => Choose(kind, !PrimaryAccepts(kind));

        public bool Skip(AscentCall kind)
        {
            if (kind == AscentCall.MaxQ)
            {
                bool declined = maxQ.Decline();
                Refresh(last);
                return declined;
            }
            var c = Find(kind, Phase.Open);
            if (c == null) return false;
            if (c.Kind == AscentCall.Staging)
            {
                // AUTO: the stage separates by itself at burnout, as it always did. No bonus, never stuck.
                ResolveStage(c, StageTapGrade.Auto, false);
                Refresh(last);
                return true;
            }
            Resolve(c, AutopilotAccept(c, last), AscentGrade.Late, false, last);
            Refresh(last);
            return true;
        }

        /// <summary>Calls the player must decide: they block Skip and stop a skip. The soft prompts (STAGE and max-Q) are not
        /// counted: skipping flies through them and they resolve themselves (auto-stage, design throttle).</summary>
        public int OpenCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < calls.Count; i++) if (calls[i].Phase == Phase.Open && calls[i].Kind != AscentCall.Staging) n++;
                return n;
            }
        }

        /// <summary>Every prompt on the HUD, soft ones included. Coast warp holds ×1 while any is up, so a tap is always possible.</summary>
        public int PromptCount
        {
            get
            {
                int n = maxQ.PromptOpen ? 1 : 0;
                for (int i = 0; i < calls.Count; i++) if (calls[i].Phase == Phase.Open) n++;
                return n;
            }
        }

        /// <summary>True while a STAGE prompt is up.</summary>
        public bool StagingOpen => Find(AscentCall.Staging, Phase.Open) != null;

        public AscentPrompt[] OpenPrompts()
        {
            var list = new List<AscentPrompt>(AscentLayout.MaxPrompts);
            // Anomalies first (they can lose the rocket), then max-Q, then the rest in flight order.
            for (int i = 0; i < calls.Count && list.Count < AscentLayout.MaxPrompts; i++)
            {
                var c = calls[i];
                if (c.Phase != Phase.Open || (c.Kind != AscentCall.EngineOut && c.Kind != AscentCall.FuelBalance)) continue;
                list.Add(Describe(c, last));
            }
            if (maxQ.PromptOpen && list.Count < AscentLayout.MaxPrompts) list.Add(DescribeMaxQ(last));
            for (int i = 0; i < calls.Count && list.Count < AscentLayout.MaxPrompts; i++)
            {
                var c = calls[i];
                if (c.Phase != Phase.Open || c.Kind == AscentCall.EngineOut || c.Kind == AscentCall.FuelBalance) continue;
                list.Add(Describe(c, last));
            }
            return list.ToArray();
        }

        public AscentGrade GradeOf(AscentCall kind)
        {
            var c = Find(kind, Phase.Done);
            return c != null ? c.Grade : AscentGrade.None;
        }

        public bool IsOpen(AscentCall kind) => kind == AscentCall.MaxQ ? maxQ.PromptOpen : Find(kind, Phase.Open) != null;

        /// <summary>
        /// PR5 coast warp (read-only): sim seconds until the next call could arm, from the last sample and the caller's
        /// propellant burn rate (fraction per second) and climb rate (m/s). 0 while a call is armed or open, or while one
        /// can arm at any moment (early ascent: max-Q, pitch, fuel balance, engine-out). +Infinity when none is left.
        /// Mirrors the thresholds in Arm; an unknown rate (NaN) gives no estimate (+Infinity) for that call.
        /// </summary>
        public double SecondsToNextArm(double propRatePerS, double climbMps)
        {
            var s = last;
            double best = double.PositiveInfinity;
            // Max-Q: while the air load climbs toward the prompt, the estimate is the time to reach it at the load's
            // current rate, with a margin (MaxQCall.ArmLeadShare) (fun pass: this was 0, so the whole climb from the pitch
            // call to max-Q ran at ×1). The warped frame still stops on the step the prompt opens (WarpedFlightClock).
            if (maxQ.PromptOpen) return 0;
            if (maxQ.Phase == MaxQPhase.Waiting && maxQ.CanThrottle && s.StageIndex == 0 && s.AltM < MaxQCall.MaxArmAltM) best = maxQ.SecondsToArm();
            for (int i = 0; i < calls.Count; i++)
            {
                var c = calls[i];
                if (c.Phase == Phase.Done) continue;
                if (c.Armed || c.Phase == Phase.Open) return 0;
                double t = double.PositiveInfinity;
                switch (c.Kind)
                {
                    case AscentCall.MaxQ:
                        if (s.StageIndex == 0 && s.AltM < 20000) t = 0;
                        break;
                    case AscentCall.Pitch:
                        if (s.StageIndex == 0 && s.AltM < 50000) t = 0;
                        break;
                    case AscentCall.FuelBalance:
                    case AscentCall.WindShear:
                        if (s.StageIndex == 0) t = 0;
                        break;
                    case AscentCall.Staging:
                        if (c.Stage == s.StageIndex)
                            t = s.BurnLeftKnown && !double.IsNaN(s.BurnLeftS)
                                ? Math.Max(0, s.BurnLeftS - StagingWindow.Open(ReduceMotion))
                                : Until(s.PropFraction - 0.12, propRatePerS);
                        else if (c.Stage > s.StageIndex) t = Until(s.PropFraction, propRatePerS);
                        break;
                    case AscentCall.EngineOut:
                        if (c.Stage == s.StageIndex) t = 0;
                        else if (c.Stage > s.StageIndex) t = Until(s.PropFraction, propRatePerS);
                        break;
                    case AscentCall.Fairing:
                    {
                        double floor = FairingHeatGate.FloorFor(vehicle.JettisonAltM);
                        t = s.AltM >= floor ? 0 : climbMps > 0 ? (floor - s.AltM) / climbMps : double.PositiveInfinity;
                        break;
                    }
                }
                if (t < best) best = t;
            }
            return best;
        }

        static double Until(double amount, double ratePerS)
        {
            if (double.IsNaN(amount)) return double.PositiveInfinity;
            if (amount <= 0) return 0;
            return ratePerS > 0 ? amount / ratePerS : double.PositiveInfinity;
        }
        public bool IsDone(AscentCall kind) => Find(kind, Phase.Done) != null;

        public AscentFlightScore Score()
        {
            int perfect = 0, good = 0, late = 0;
            bool stagingLate = false, stagingOk = !vehicle.CanStage;
            for (int i = 0; i < calls.Count; i++)
            {
                var c = calls[i];
                if (c.Phase != Phase.Done) continue;
                if (c.Kind == AscentCall.Staging)
                {
                    // Tap-to-stage: a separation by itself (Auto) is not a decision, so it neither earns nor costs timing
                    // credit. Great/Perfect count as perfect, Good as good, a too-early tap as late.
                    var sg = c.StageGrade;
                    if (StagingWindow.Skilled(sg)) perfect++;
                    else if (sg == StageTapGrade.Good) good++;
                    else if (sg == StageTapGrade.Early) late++;
                    if (sg == StageTapGrade.Early) stagingLate = true;
                    else stagingOk = true;
                    continue;
                }
                if (c.Grade == AscentGrade.Perfect) perfect++;
                else if (c.Grade == AscentGrade.Good) good++;
                else if (c.Grade == AscentGrade.Late) late++;
            }
            var medal = AscentDecisions.MedalFrom(perfect, good, late, playerFlew);
            var score = new AscentFlightScore
            {
                Medal = medal,
                Perfect = perfect,
                Good = good,
                Late = late,
                Decided = perfect + good + late,
                PlayerFlew = playerFlew,
                PayloadDamaged = payloadDamaged,
                FairingFlux = fairingFlux,
                PeakAltM = peakAlt,
                PeakSpeed = peakSpeed,
                PeakG = peakG,
                CleanStaging = vehicle.BonusClean && stagingOk && !stagingLate,
                FuelHit = vehicle.BonusFuel && AscentDecisions.FuelEfficient(last.LossGravity, last.LossDrag, last.LossSteering),
                AltitudeHit = vehicle.BonusAltitude && vehicle.AltitudeTargetM > 0 && peakAlt >= vehicle.AltitudeTargetM,
                SpeedHit = vehicle.BonusSpeed && vehicle.SpeedTargetMps > 0 && peakSpeed >= vehicle.SpeedTargetMps,
                PeakGHit = vehicle.BonusPeakG && vehicle.BonusMaxG > 0 && peakG > 0.5 && peakG <= vehicle.BonusMaxG,
            };
            score.Summary = Summary(score);
            return score;
        }

        // ---- Tap-to-stage (fun upgrade 2) ----

        /// <summary>Burn seconds left for an open STAGE call: the sim's own figure, or (a hand-built sample) counted down from
        /// when the window opened.</summary>
        double BurnLeft(Call c, in AscentSample s)
        {
            if (s.BurnLeftKnown && !double.IsNaN(s.BurnLeftS)) return s.BurnLeftS;
            double left = StagingWindow.Open(ReduceMotion) - c.Age;
            return left > 0 ? left : 0;
        }

        void StagingStep(Call c, in AscentSample sample, double dt)
        {
            if (c.Phase == Phase.Done)
            {
                // A timed tap's hot-staging gain lands on the step the stage actually separated.
                if (c.BonusPending && (sample.StageIndex > c.Stage || !sample.Thrusting))
                {
                    c.BonusPending = false;
                    if (sample.StageIndex > c.Stage && sample.Thrusting)
                    {
                        double r = Gravity.R_EARTH + Math.Max(0, sample.AltM);
                        double g = Gravity.MU_EARTH / (r * r);
                        c.BonusMps = StagingWindow.BonusMps(c.StageGrade, g, sample.GammaRad);
                        if (c.BonusMps > 0)
                        {
                            stageBonusMps = c.BonusMps;
                            stageBonusSerial++;
                            stagingBonusTotal += c.BonusMps;
                        }
                    }
                }
                return;
            }
            if (c.Phase != Phase.Open) return;
            c.Age += dt;
            // No tap: the stage separated by itself at burnout (or the flight stopped burning). Auto, no bonus.
            bool over = sample.StageIndex > c.Stage || !sample.Thrusting
                || (!sample.BurnLeftKnown && c.Age >= StagingWindow.Open(ReduceMotion));
            if (over) ResolveStage(c, StageTapGrade.Auto, false);
        }

        /// <summary>The STAGE button. Good/Great/Perfect hot-stage at burnout (a small gain); earlier stages now and wastes the
        /// propellant left. False when no STAGE window is open.</summary>
        bool TapStage()
        {
            var c = Find(AscentCall.Staging, Phase.Open);
            if (c == null) return false;
            double burnLeft = BurnLeft(c, last);
            var grade = StagingWindow.Grade(burnLeft, ReduceMotion);
            LastStageBurnLeftS = burnLeft;
            if (grade == StageTapGrade.Early) stageNowSerial++;
            else c.BonusPending = true;
            ResolveStage(c, grade, true);
            Refresh(last);
            return true;
        }

        void ResolveStage(Call c, StageTapGrade grade, bool touched)
        {
            if (c.Phase == Phase.Done) return;
            c.StageGrade = grade;
            if (!touched) LastStageBurnLeftS = double.NaN;
            var mapped = StagingWindow.Skilled(grade) ? AscentGrade.Perfect : grade == StageTapGrade.Good ? AscentGrade.Good : AscentGrade.Late;
            Resolve(c, true, mapped, touched, last);
            LastStageGrade = grade;
            StageSerial++;
        }

        void TrackFuel(in AscentSample s)
        {
            if (s.Thrusting)
            {
                if (!double.IsNaN(s.PropFraction)) lastThrustProp = s.PropFraction;
                wasThrusting = true;
                return;
            }
            if (!wasThrusting || lost) return;
            wasThrusting = false;
            // Cutoff with propellant on board (the energy cutoff) keeps the last reading; running the top stage dry is 0.
            finalPropLeft = s.StageIndex < vehicle.Stages && !double.IsNaN(lastThrustProp) ? lastThrustProp : 0;
        }

        /// <summary>The flight's last state when it ended on a step the director was not advanced on (the sim stopped at the
        /// energy cutoff). Records the top stage's propellant at that cutoff for the fuel check; changes nothing else.</summary>
        public void NoteFinal(in AscentSample s)
        {
            if (!double.IsNaN(finalPropLeft) || lost) return;
            if (!s.Thrusting && !wasThrusting) return;
            // Once the engine is off the sim has no burning stage to read, and the sample's stand-in is a full tank (1). Taking
            // it gave every orbital flight 100% fuel to spare, so the last reading with the engine lit counts instead.
            finalPropLeft = s.Thrusting && !double.IsNaN(s.PropFraction) ? s.PropFraction : lastThrustProp;
        }

        /// <summary>What the player did, for the skill stars (SkillStars). Safe to call at any time; the card reads it at the end.</summary>
        public SkillFlight Skill()
        {
            var stages = new List<StageTapGrade>();
            int offered = 0, byHand = 0;
            for (int i = 0; i < calls.Count; i++)
            {
                var c = calls[i];
                if (c.Phase == Phase.Idle) continue;
                if (c.Kind != AscentCall.Staging)
                {
                    // The decision calls (pitch, fairing, wind, anomalies): made by hand in the green, before Auto-assist.
                    offered++;
                    if (c.Phase == Phase.Done && c.Touched && (c.Grade == AscentGrade.Perfect || c.Grade == AscentGrade.Good)) byHand++;
                    continue;
                }
                stages.Add(c.Phase == Phase.Done ? c.StageGrade : StageTapGrade.Auto);
            }
            // Fallback when the run stopped without NoteFinal (a caller stepping the sim itself): the last thrusting reading.
            double fuel = !double.IsNaN(finalPropLeft) ? finalPropLeft : wasThrusting ? lastThrustProp : double.NaN;
            return new SkillFlight
            {
                Stages = stages.ToArray(),
                MaxQOffered = maxQ.Offered,
                MaxQ = maxQ.Offered ? (maxQ.Grade == MaxQGrade.None ? MaxQGrade.Ignored : maxQ.Grade) : MaxQGrade.None,
                MaxQPeakStress = maxQ.PeakStress,
                FinalPropLeft = fuel,
                StagingBonusMps = stagingBonusTotal,
                CallsOffered = offered,
                CallsByHand = byHand,
                LiftoffOffered = LiftoffOffered,
                Liftoff = Liftoff,
            };
        }

        AscentPrompt DescribeMaxQ(in AscentSample s)
        {
            var inv = CultureInfo.InvariantCulture;
            var p = new AscentPrompt { Call = AscentCall.MaxQ, Soft = true, SkipLabel = "Skip" };
            string load = vehicle.QLimPa > 1000
                ? "Air load " + (maxQ.LiveStress * 100).ToString("0", inv) + "% of what the airframe holds."
                : "Air load " + Kpa(s.QPa) + " kPa.";
            const string history = " The Space Shuttle eased to about 70% through max-Q for the same reason.";
            if (maxQ.Phase == MaxQPhase.Through)
            {
                double since = s.T - maxQ.ThroughT;
                p.Eyebrow = "MAX-Q PASSED";
                p.Quote = "Max-Q passed. Throttle back up!";
                p.Primary = "THROTTLE UP";
                p.Detail = load + " Back to full power now.";
                p.Marker = maxQ.UpGood > 0 ? Math.Max(0, Math.Min(1, since / maxQ.UpGood)) : 1;
                p.GreenStart = 0;
                p.GreenEnd = maxQ.UpGood > 0 ? maxQ.UpPerfect / maxQ.UpGood : 0.5;
                p.InGreen = since <= maxQ.UpPerfect;
                p.LeftS = Math.Max(0, maxQ.UpGood - since);
                p.Spoken = "Max-Q passed. Throttle up.";
            }
            else if (maxQ.Down)
            {
                p.Eyebrow = "MAX-Q · THROTTLED DOWN";
                p.Quote = "Throttled down: easing the air load. Throttle up when max-Q passes.";
                p.Primary = "THROTTLE UP (TOO SOON)";
                p.Detail = load + history;
                p.Marker = Math.Max(0, Math.Min(1, maxQ.LiveStress));
                p.GreenStart = 0;
                p.GreenEnd = MaxQCall.SafeStress;
                // InGreen means "pressing now is right": held down, the press would throttle up too soon.
                p.InGreen = false;
                p.Spoken = "Throttled down.";
            }
            else
            {
                p.Eyebrow = "MAX-Q · AIR LOAD RISING";
                p.Quote = "The air load is climbing. Throttle down to ease it!";
                p.Primary = "THROTTLE DOWN";
                p.Detail = load + history;
                p.Marker = Math.Max(0, Math.Min(1, maxQ.LiveStress));
                p.GreenStart = 0;
                p.GreenEnd = MaxQCall.SafeStress;
                p.InGreen = true;
                p.Spoken = "Max-Q coming. Throttle down.";
            }
            return p;
        }

        void BuildCalls()
        {
            if (vehicle.HasAnomaly && !vehicle.Gentle)
                calls.Add(new Call { Kind = AscentCall.EngineOut, Stage = vehicle.AnomalyStage < 0 ? 0 : vehicle.AnomalyStage });
            // #338 (Physics, variant B): no wind-shear call. Its 12 s ease (85% throttle, -0.5° pitch) switched on only in
            // wind and moved the high point about 9%, flipping neighbouring designs in and out of the band. The wind still
            // flies through drag, q and alpha (and the structural q·alpha check, FailureMonitor).
            // DECISIONS #83 (Physics): no design max-Q throttle, no max-Q call. The design's guidance has nothing to throttle
            // to, and a director cap there was a dip that stuck (Home KH-5 and KH-14 cut off eccentric). Not offered, so it
            // never costs medal credit either.
            // DECISIONS #89 (Physics option b, for release): no max-Q call at all. The press never changed the throttle: a
            // design with a max-Q setting flies its own law (GuidanceProfile) whether the player presses or not, so the
            // call was a graded button with no effect. The law runs automatically, like a flight computer's throttle
            // bucket, and the HUD/narrator beat (MaxQBeat) marks it. No call, so no medal or timing credit either.
            if (vehicle.FuelEvent)
                calls.Add(new Call { Kind = AscentCall.FuelBalance });
            int seps = vehicle.Stages - 1;
            if (seps < 0) seps = 0;
            if (seps > 3) seps = 3;
            for (int i = 0; i < seps; i++)
                calls.Add(new Call { Kind = AscentCall.Staging, Stage = i });
            if (vehicle.HasFairing)
                calls.Add(new Call { Kind = AscentCall.Fairing });
            calls.Add(new Call { Kind = AscentCall.Pitch });
        }

        void Arm(in AscentSample s)
        {
            for (int i = 0; i < calls.Count; i++)
            {
                var c = calls[i];
                if (c.Armed || c.Phase != Phase.Idle) continue;
                bool ready = false;
                switch (c.Kind)
                {
                    case AscentCall.Pitch:
                        ready = s.Thrusting && s.StageIndex == 0 && NudgeOpen && s.SpeedMps > 70 && s.AltM > 1500 && s.AltM < 50000;
                        break;
                    case AscentCall.Staging:
                        // Tap-to-stage: the STAGE button appears StagingWindow.OpenS of burn before the stage runs dry. A
                        // hand-built sample without the burn time keeps the old 12 % propellant cue.
                        ready = s.Thrusting && s.StageIndex == c.Stage && (s.BurnLeftKnown
                            ? !double.IsNaN(s.BurnLeftS) && s.BurnLeftS <= StagingWindow.Open(ReduceMotion)
                            : s.PropFraction > 0 && s.PropFraction <= 0.12);
                        break;
                    case AscentCall.Fairing:
                        ready = s.AltM >= FairingHeatGate.FloorFor(vehicle.JettisonAltM);
                        break;
                    case AscentCall.EngineOut:
                        ready = s.Thrusting && s.StageIndex == c.Stage && s.T > 10 && s.AltM > 1500;
                        break;
                    case AscentCall.WindShear:
                        ready = s.QPa > 5000 && s.AltM > 5000 && s.AltM < 16000 && wind != null && Math.Abs(wind.ShearAt(s.AltM)) >= 0.002;
                        break;
                    case AscentCall.FuelBalance:
                        ready = s.Thrusting && s.StageIndex == 0 && s.AltM > 3000;
                        break;
                }
                if (ready) c.Armed = true;
            }
        }

        void TryOpen()
        {
            int open = 0;
            for (int i = 0; i < calls.Count; i++) if (calls[i].Phase == Phase.Open) open++;
            if (open >= AscentLayout.MaxPrompts) return;
            for (int i = 0; i < calls.Count; i++)
            {
                var c = calls[i];
                if (!c.Armed || c.Phase != Phase.Idle) continue;
                c.Phase = Phase.Open;
                c.Age = 0;
                // Tap-to-stage: the separation flies the impulse you built whatever the tap (Auto-assist always set it),
                // so a missed or skipped STAGE never turns into a seeded weak separation.
                if (c.Kind == AscentCall.Staging && schedule != null) schedule.SetSep(c.Stage + 1, 1);
                if (++open >= AscentLayout.MaxPrompts) return;
            }
        }

        AscentGrade GradeFor(Call c, in AscentSample s)
        {
            return AscentDecisions.GradeTime(c.Age, Window);
        }

        /// <summary>True when the fairing call waits on the heat gate: the vehicle has a fairing and the payload sets a limit.</summary>
        bool FairingGated => vehicle.HasFairing && vehicle.MaxHeatFlux > 0;

        /// <summary>The fairing heat gate this director runs on its own samples. The flown AscentSim runs the same
        /// <see cref="FairingHeatGate"/> on the same state for its "fairing" event (SimOptions.fairingMaxHeatFlux).</summary>
        public FairingHeatGate FairingGate => fairingGate;

        /// <summary>True while jettisoning the fairing now would put the payload past its heat limit
        /// (<see cref="AscentDecisions.HeatFlux"/> ≥ the payload's max). False when the payload sets no limit.</summary>
        public bool FairingHot(in AscentSample s)
            => vehicle.MaxHeatFlux > 0 && AscentDecisions.HeatFlux(s.AltM, s.SpeedMps) >= vehicle.MaxHeatFlux;

        bool AutopilotAccept(Call c, in AscentSample s)
        {
            // #313 option (b): the default player flies the design's own settings. The autopilot never takes the
            // open-loop nose-down nudge; a player tap (Choose) still does. (DECISIONS #89: no max-Q call to accept.)
            if (c.Kind == AscentCall.Pitch) return false;
            if (c.Kind != AscentCall.EngineOut) return true;
            if (AscentDecisions.ToleratesEngineOut(vehicle.Engines, vehicle.Redundant, s.ThrustN, s.MassKg)) return true;
            return vehicle.HotChamber;
        }

        void Resolve(Call c, bool accept, AscentGrade grade, bool touched, in AscentSample s)
        {
            if (c.Phase == Phase.Done) return;
            c.Phase = Phase.Done;
            c.Accept = accept;
            c.Grade = grade;
            c.Touched = touched;
            if (touched) playerFlew = true;
            switch (c.Kind)
            {
                case AscentCall.Pitch:
                    // DECISIONS #76: accept confirms the autopilot's pitch program. One-shot, no held offset: the flight
                    // is the same as no input or auto-assist. Manual steering stays on the Engineer nudge row.
                    break;
                case AscentCall.Staging:
                    break; // Tap-to-stage: the separation impulse was set when the STAGE window opened (TryOpen).
                case AscentCall.Fairing:
                    // Trevor 2026-11-09 (KH-3): a pressed jettison is the jettison. The press is already judged for heat
                    // here, so the sim drops the fairing at this state too (DirectedFlight.Apply), not at the release
                    // height or heat gate tens of seconds later. Auto-assist and a lapsed window keep the sim's own release.
                    if (touched && accept) fairingOrdered = true;
                    FairingT = s.T; FairingAltM = s.AltM; FairingSpeedMps = s.SpeedMps;
                    fairingFlux = AscentDecisions.HeatFlux(s.AltM, s.SpeedMps);
                    if (vehicle.MaxHeatFlux > 0 && fairingFlux >= vehicle.MaxHeatFlux) payloadDamaged = true;
                    break;
                case AscentCall.EngineOut:
                    ApplyEngine(accept, s);
                    break;
                case AscentCall.WindShear:
                    break; // #338: never built (BuildCalls), and no ease when taken.
                case AscentCall.FuelBalance:
                    // #313 (Kestrel Physics): the penalty throttles only the stage with the imbalance, and ends when
                    // that stage separates or shuts down.
                    fuelScale = accept && vehicle.Crossfeed ? 1 : AscentDecisions.FuelPenalty;
                    fuelStage = s.StageIndex;
                    break;
            }
        }

        void ApplyEngine(bool shutdown, in AscentSample s)
        {
            bool tolerate = AscentDecisions.ToleratesEngineOut(vehicle.Engines, vehicle.Redundant, s.ThrustN, s.MassKg);
            if (shutdown)
            {
                if (tolerate && vehicle.Engines > 1)
                {
                    // Like the fuel penalty (#313 ruling 3): the lost engine costs only its own stage's thrust.
                    engineScale = (vehicle.Engines - 1.0) / vehicle.Engines;
                    engineStage = s.StageIndex;
                }
                else
                    Lose("engine-out",
                        "One engine is out, and this rocket cannot fly on the rest.",
                        "engine-out needs N ≥ 7, redundant avionics, and TWR after > 1.05");
            }
            else if (vehicle.HotChamber)
            {
                Lose("engine-overpressure",
                    "That engine was running hot and came apart.",
                    "pc is above pc rated, so riding the pressure drop trips the overpressure hazard");
            }
        }

        void Lose(string kind, string kid, string engineer)
        {
            if (lost) return;
            lost = true;
            lossKind = kind;
            lossKid = kid;
            lossEngineer = engineer;
        }

        void Refresh(in AscentSample s)
        {
            // #313 (Kestrel Physics): no director bucket. A design with a max-Q throttle already flies it through its
            // guidance; a taken call on a design without one engages that same guidance law at the offered cap.
            // DECISIONS #83: the call is offered only on a design max-Q throttle, which its own guidance already flies, so the
            // director never engages a cap of its own (no dip that sticks).
            double scale = 1;
            if (engineStage >= 0 && s.Thrusting && s.StageIndex == engineStage) scale *= engineScale;
            if (fuelStage >= 0 && s.Thrusting && s.StageIndex == fuelStage) scale *= fuelScale;
            scale *= maxQ.Scale(s);
            if (scale < vehicle.ThrottleMin) scale = vehicle.ThrottleMin;
            if (scale > 1) scale = 1;
            double deg = NudgeDeg;
            if (deg > 4) deg = 4;
            else if (deg < -4) deg = -4;
            Command = new AscentCommand
            {
                ThrottleScale = scale,
                PitchOffsetRad = deg * Math.PI / 180.0,
                Lost = lost,
                LossKind = lossKind,
                LossKid = lossKid,
                LossEngineer = lossEngineer,
                JettisonFairing = fairingOrdered,
                StageNowSerial = stageNowSerial,
                StageBonusSerial = stageBonusSerial,
                StageBonusMps = stageBonusMps,
            };
        }

        double Lim()
        {
            if (vehicle.QLimPa > 1000) return vehicle.QLimPa;
            return GuidanceProfile.MaxQReferencePa;
        }

        Call Find(AscentCall kind, Phase phase)
        {
            for (int i = 0; i < calls.Count; i++)
                if (calls[i].Kind == kind && calls[i].Phase == phase) return calls[i];
            return null;
        }

        AscentPrompt Describe(Call c, in AscentSample s)
        {
            var inv = CultureInfo.InvariantCulture;
            double left = Window - c.Age;
            if (left < 0) left = 0;
            var p = new AscentPrompt
            {
                Call = c.Kind,
                LeftS = left,
                InGreen = GradeFor(c, s) == AscentGrade.Perfect,
            };
            string sf = vehicle.SafetyFactor.ToString("0.0", inv);
            switch (c.Kind)
            {
                case AscentCall.Pitch:
                    p.Eyebrow = "MISSION CONTROL · GRAVITY TURN";
                    p.Quote = "Gravity turn on the planned kick (" + vehicle.PitchKickDeg.ToString("0.0", inv) + "°). Confirm the pitch program?";
                    p.Detail = "Window " + Clock(left) + " · Confirming keeps the autopilot's program; it does not steer.";
                    p.Primary = "CONFIRM PITCH PROGRAM";
                    p.Marker = Marker(c);
                    p.GreenStart = AscentDecisions.TimePerfectStart;
                    p.GreenEnd = AscentDecisions.TimePerfectEnd;
                    break;
                case AscentCall.Staging:
                {
                    // Tap-to-stage ring: Good, Great and Perfect zones run up to burnout; before them is too early.
                    double burn = BurnLeft(c, s);
                    var now = StagingWindow.Grade(burn, ReduceMotion);
                    p.Eyebrow = "STAGE " + (c.Stage + 1).ToString(inv) + " RUNNING DRY";
                    p.Quote = now == StageTapGrade.Early
                        ? "Get ready to stage! Wait for the green."
                        : "STAGE NOW! " + StagingWindow.Word(now);
                    p.Detail = "Tap STAGE as the tank empties: Good, Great, Perfect. Too early wastes fuel; no tap stages by itself.";
                    p.Primary = "STAGE";
                    p.SkipLabel = "Auto";
                    p.Soft = true;
                    p.Zoned = true;
                    p.Marker = StagingWindow.Marker(burn, ReduceMotion);
                    p.GoodStart = StagingWindow.ZoneStart(StageTapGrade.Good, ReduceMotion);
                    p.GreatStart = StagingWindow.ZoneStart(StageTapGrade.Great, ReduceMotion);
                    p.PerfectStart = StagingWindow.ZoneStart(StageTapGrade.Perfect, ReduceMotion);
                    p.GreenStart = p.GreatStart;
                    p.GreenEnd = 1;
                    p.InGreen = StagingWindow.Skilled(now);
                    p.LeftS = burn;
                    p.Spoken = "Stage " + (c.Stage + 1).ToString(inv) + " running dry. Get ready to tap stage.";
                    break;
                }
                case AscentCall.Fairing:
                    p.Eyebrow = "MISSION CONTROL · FAIRING";
                    p.Quote = "Jettison the fairing near " + (vehicle.JettisonAltM / 1000).ToString("0", inv) + " km?";
                    p.Detail = FairingGated && !fairingGate.Open
                        ? "Waiting for the heat · ½ρv³ must stay under the payload limit for " + FairingHeatGate.CoolHoldS.ToString("0", inv) + " s."
                        : "Window " + Clock(left) + " · Heat after jettison is ½ρv³ against the payload limit.";
                    p.Primary = "JETTISON FAIRING";
                    p.Marker = Marker(c);
                    p.GreenStart = AscentDecisions.TimePerfectStart;
                    p.GreenEnd = AscentDecisions.TimePerfectEnd;
                    break;
                case AscentCall.EngineOut:
                    int shown = vehicle.AnomalyEngine >= 0 ? vehicle.AnomalyEngine + 1 : 1;
                    int leftEng = vehicle.Engines > 0 ? vehicle.Engines - 1 : 0;
                    double twr = AscentDecisions.TwrAfter(vehicle.Engines, s.ThrustN, s.MassKg);
                    bool ok = AscentDecisions.ToleratesEngineOut(vehicle.Engines, vehicle.Redundant, s.ThrustN, s.MassKg);
                    p.Eyebrow = "ANOMALY · ENGINE " + shown.ToString(inv) + " (seeded, fair)";
                    p.Quote = "Engine " + shown.ToString(inv) + " pressure drop. Shut it down?";
                    p.Detail = leftEng.ToString(inv) + " of " + vehicle.Engines.ToString(inv) + " still burning · TWR after "
                        + twr.ToString("0.00", inv) + (ok ? " > 1.05 · you chose redundant avionics" : " · this design cannot hold an engine-out");
                    if (ok)
                    {
                        p.Primary = "SHUT DOWN ENGINE " + shown.ToString(inv) + " (safe)";
                        p.Alternate = vehicle.HotChamber ? "RIDE IT OUT (hot engine will fail)" : "RIDE IT OUT (keep it burning)";
                    }
                    else
                    {
                        // DECISIONS #76: a shutdown this design cannot hold loses the rocket, so the big button rides it
                        // out. Riding is safe unless the engine runs hot (pc above rated), which the copy says.
                        p.Primary = vehicle.HotChamber ? "RIDE IT OUT (hot engine will fail)" : "RIDE IT OUT (keep it burning)";
                        p.Alternate = "SHUT DOWN ENGINE " + shown.ToString(inv) + " (will not hold)";
                        p.PrimaryDeclines = true;
                    }
                    p.ShowAlternate = true;
                    p.DangerAlternate = true;
                    p.Marker = Marker(c);
                    p.GreenStart = AscentDecisions.TimePerfectStart;
                    p.GreenEnd = AscentDecisions.TimePerfectEnd;
                    break;
                case AscentCall.WindShear:
                    p.Eyebrow = "MISSION CONTROL · WIND SHEAR";
                    p.Quote = "Shear on the way up. Ease the throttle and steer?";
                    p.Detail = "Window " + Clock(left) + " · The wind was on the briefing. Fins and throttle still set the limit.";
                    p.Primary = "EASE THROTTLE";
                    p.Alternate = "HOLD THROTTLE";
                    p.ShowAlternate = true;
                    p.Marker = Marker(c);
                    p.GreenStart = AscentDecisions.TimePerfectStart;
                    p.GreenEnd = AscentDecisions.TimePerfectEnd;
                    break;
                default:
                    p.Eyebrow = "ANOMALY · FUEL BALANCE";
                    p.Quote = vehicle.Crossfeed
                        ? "The boosters are burning unevenly. Open the crossfeed?"
                        : "The boosters are burning unevenly. There is no crossfeed line.";
                    p.Detail = vehicle.Crossfeed
                        ? "Window " + Clock(left) + " · You built a shared feed, so the tanks can even out."
                        : "Window " + Clock(left) + " · A button cannot move fuel the design did not plumb.";
                    p.Primary = vehicle.Crossfeed ? "OPEN THE CROSSFEED" : "NO SHARED LINE";
                    p.Alternate = "LEAVE IT";
                    p.ShowAlternate = vehicle.Crossfeed;
                    p.Marker = Marker(c);
                    p.GreenStart = AscentDecisions.TimePerfectStart;
                    p.GreenEnd = AscentDecisions.TimePerfectEnd;
                    break;
            }
            return p;
        }

        double Marker(Call c)
        {
            if (!(Window > 0)) return 0;
            double u = c.Age / Window;
            if (u < 0) return 0;
            if (u > 1) return 1;
            return u;
        }

        static string Summary(AscentFlightScore score)
        {
            // Arcade-clear: just the medal. The perfect/good/late breakdown was cryptic telemetry
            // (KH-3 playtest: "Medal timing: Bronze · 0 perfect · 0 good · 1 late" confused the player).
            string medal = score.Medal == AscentMedal.Gold ? "Gold medal!" : score.Medal == AscentMedal.Silver ? "Silver medal" : score.Medal == AscentMedal.Bronze ? "Bronze medal" : "No medal yet";
            return medal;
        }

        static string Kpa(double pa)
        {
            double k = pa / 1000.0;
            var inv = CultureInfo.InvariantCulture;
            return Math.Abs(k) >= 10 ? k.ToString("0", inv) : k.ToString("0.0", inv);
        }

        static string Clock(double seconds)
        {
            int s = (int)Math.Ceiling(seconds - 1e-9);
            if (s < 0) s = 0;
            int m = s / 60;
            int r = s % 60;
            var inv = CultureInfo.InvariantCulture;
            return m.ToString(inv) + ":" + r.ToString("00", inv);
        }
    }
    /// <summary>
    /// The fairing heat gate (Physics, KH-7 follow-up). It opens at the first time the payload's heat after jettison,
    /// ½ρv³ (<see cref="AscentDecisions.HeatFlux"/>), has dropped under its limit and stayed under it for
    /// <see cref="CoolHoldS"/>, counting only from <see cref="FloorFor"/> (the fairing call's arming height) up. Once open
    /// it stays open. The director times the fairing call's Auto-assist press with it, and the flown AscentSim gates its
    /// observational "fairing" event with it, both on the same (t, altitude, air-relative speed) state, so the two
    /// cannot disagree. Nothing in it is fitted: the limit is the payload catalog's maxHeatFlux.
    /// </summary>
    public sealed class FairingHeatGate
    {
        /// <summary>The fairing call arms this far below the design's jettison height (the director's long-standing rule).</summary>
        public const double ArmBelowM = 12000;
        /// <summary>How long ½ρv³ must stay under the limit before the gate opens (Physics: "~2 s").</summary>
        public const double CoolHoldS = 2.0;

        readonly double floorM, limit;
        double coolSince = double.NaN;

        public FairingHeatGate(double jettisonAltM, double maxHeatFlux)
        {
            floorM = FloorFor(jettisonAltM);
            limit = maxHeatFlux;
        }

        public static double FloorFor(double jettisonAltM) => jettisonAltM - ArmBelowM;

        public bool Open { get; private set; }
        public double OpenT { get; private set; } = double.NaN;
        public double LimitWm2 => limit;

        /// <summary>Feeds one state. Returns true once the gate is open. A payload with no limit (≤ 0) never opens it:
        /// callers fall back to the release height.</summary>
        public bool Update(double t, double altM, double airSpeedMps)
        {
            if (Open) return true;
            if (!(limit > 0) || altM < floorM || AscentDecisions.HeatFlux(altM, airSpeedMps) >= limit)
            {
                coolSince = double.NaN;
                return false;
            }
            if (double.IsNaN(coolSince)) coolSince = t;
            if (t - coolSince >= CoolHoldS - 1e-9)
            {
                Open = true;
                OpenT = t;
            }
            return Open;
        }
    }
}
