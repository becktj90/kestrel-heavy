// Failure model (§3). Pure and deterministic: Evaluate writes only the scratch struct.
// Random draws are splitmix64 seeded by (design hash, mission seed). Strings are built
// once, when the first hit is explained, not on the step.
// Gentle physics suppresses the three random kinds. Deterministic kinds stay on.
// EventModel (S5) discloses design-influenced odds on the predict risk list and
// applies staging jitter and landing gusts. It uses its own seed stream.
using System;
using System.Collections.Generic;
using System.Globalization;
using Kestrel.Core.Data;
using Kestrel.Core.Designer;
using Kestrel.Core.Physics;
using Kestrel.Core.Vehicle;

namespace Kestrel.Core.Flight
{
    public static class FailureKind
    {
        public const int None = 0;
        public const int StructuralMaxQ = 1;
        public const int OverG = 2;
        public const int Tumble = 3;
        public const int EngineOverpressure = 4;
        public const int BadMixture = 5;
        public const int Thermal = 6;
        public const int CryoMaterial = 7;
        public const int PropDepletion = 8;
        public const int SeparationCollision = 9;
        public const int LegCollapse = 10;
        public const int EngineOut = 11;
        /// <summary>#344: the axial load alone (mass above × acceleration, no bending) exceeded the wall's
        /// allowable. Distinct from StructuralMaxQ (q, or axial + bending together).</summary>
        public const int AxialOverload = 12;

        public static string Name(int kind)
        {
            switch (kind)
            {
                case StructuralMaxQ: return "structural-maxq";
                case OverG: return "overg";
                case Tumble: return "tumble";
                case EngineOverpressure: return "engine-overpressure";
                case BadMixture: return "bad-mixture";
                case Thermal: return "thermal";
                case CryoMaterial: return "cryo-material";
                case PropDepletion: return "prop-depletion";
                case SeparationCollision: return "separation-collision";
                case LegCollapse: return "leg-collapse";
                case EngineOut: return "engine-out";
                case AxialOverload: return "axial-overload";
                default: return "";
            }
        }
    }

    /// <summary>One step of inputs. Value types only, so the evaluator does not allocate.</summary>
    public struct FailureSample
    {
        public double t, qPa, qLimPa, margin, accelMps2, limitG;
        public double alphaRad, stability, car;
        public double pc, pcRated, hazardPerS, mixtureOffsetPct;
        public double noseT, maxTempK;
        public double sepRelSpeed, sepMinSpeed, sepAgeS;
        public double sinkRate, vLeg;
        /// <summary>#344: the axial load alone exceeded the wall's allowable (margin &lt; 0 from axial, not bending).</summary>
        public bool axialOverload;
        public double dt;
        public bool cryoFail, baseHeat, hotStaging, bulkhead;
        public bool propEmptyBelowTarget, sepArmed, legsArmed;
        public bool gentle, rollEngines;
        public int stage, engineCount;
        public double reliability;
        public bool redundant;
        public double thrustN, massKg;
    }

    public struct FailureHit
    {
        public bool on;
        public int kind, cause, stage, engine;
        public double value, limit;
    }

    /// <summary>Mutable step state. No heap traffic.</summary>
    public struct FailureScratch
    {
        public bool tumbleOn;
        public double tumbleT0;
        public ulong rng;
        public bool closed;
        public int rolledStage;
        public double thrustFactor;
        public int enginesOut;
        public double qPeak, gPeak, minStability, minCar;
    }

    public sealed class FailureEvent
    {
        public double t;
        public string kind, cause, fixHint, kid, engineer;
        /// <summary>A separation collision caused by the seeded staging jitter (the scaled push fell short where the nominal one
        /// would have cleared). A nominal collision, or any collision with random events off, is a certain failure and leaves this
        /// false.</summary>
        public bool jittered;
        /// <summary>A leg collapse caused only by the seeded recovery gust (the unaugmented sink was within the leg limit).
        /// A nominal collapse, or any collapse with random events off, is a certain failure and leaves this false.</summary>
        public bool gusted;
        public int stage;
        public int engineIndex = -1;
        public double value, limit;
    }

    /// <summary>
    /// #338 (Physics): a warning-only structural-margin note. The flight's q·alpha bending passed
    /// <see cref="FailureMonitor.BendWarnFraction"/> of what the walls could still take sideways at that moment
    /// (the allowable load left after thrust and drag, FailureMonitor.Consider). It never changes the throttle,
    /// the pitch or the outcome; a breakup is still the margin-of-safety check (ms &lt; 0).
    /// </summary>
    public sealed class StructuralWarning
    {
        public double t, fraction, qPa, alphaDeg;
        public int stage;
        public string kid, engineer;

        /// <summary>q·alpha in kPa·deg.</summary>
        public double QAlphaKPaDeg => qPa / 1000.0 * alphaDeg;

        public static StructuralWarning Make(double t, double fraction, double qPa, double alphaRad, int stage)
        {
            var inv = CultureInfo.InvariantCulture;
            double deg = alphaRad * 180.0 / Math.PI;
            int pct = (int)Math.Floor(fraction * 100.0);
            var w = new StructuralWarning { t = t, fraction = fraction, qPa = qPa, alphaDeg = deg, stage = stage };
            w.kid = "Close call at T+" + t.ToString("0", inv) + " s: the wind pushed sideways on your rocket and used "
                + pct.ToString(inv) + "% of the bend your tanks can take. It held. A higher safety factor gives more room.";
            w.engineer = "q·alpha " + w.QAlphaKPaDeg.ToString("0.0", inv) + " kPa·deg (q " + (qPa / 1000.0).ToString("0.0", inv)
                + " kPa, alpha " + deg.ToString("0.00", inv) + "°) at T+" + t.ToString("0.00", inv) + " s, stage " + stage.ToString(inv)
                + ": " + pct.ToString(inv) + "% of the bending allowance left after axial load. Warning at "
                + (FailureMonitor.BendWarnFraction * 100).ToString("0", inv) + "%, breakup at 100%.";
            return w;
        }
    }

    public sealed class FlightRisk
    {
        public string kind, level, tab, field, kid, engineer;
        public double margin, value, limit;
        public int stage = -1;
        public int engineIndex = -1;
        /// <summary>Seeded event probability in [0, 1]. Negative when this row is not one of the three fair events.</summary>
        public double odds = -1;
        /// <summary>Review line for that probability. Empty until predict discloses it.</summary>
        public string oddsLine;
    }

    public static class FailureModel
    {
        public const double TumbleHoldS = 0.5;
        public const double TumbleAlphaRad = 15.0 * Math.PI / 180.0;
        public const double TumbleQPa = 20000;
        public const double OverpressureFactor = 1.15;
        public const double MixtureHazardPct = 6;
        public const double EngineOutMinCount = 7;
        public const double EngineOutMinTwr = 1.05;
        public const double G0 = 9.80665;

        public static FailureScratch Fresh(ulong designHash, ulong missionSeed)
        {
            ulong rng = designHash ^ (missionSeed * 0x9E3779B97F4A7C15UL);
            if (rng == 0) rng = 0xA5A5A5A5A5A5A5A5UL;
            return new FailureScratch
            {
                rng = rng,
                rolledStage = -1,
                thrustFactor = 1,
                minStability = double.PositiveInfinity,
                minCar = double.PositiveInfinity,
            };
        }

        /// <summary>First matching kind, or none. Updates the tumble timer and the engine-out draw.</summary>
        public static FailureHit Evaluate(in FailureSample s, ref FailureScratch scratch)
        {
            if (s.qPa > scratch.qPeak) scratch.qPeak = s.qPa;
            double g = s.accelMps2 / G0;
            if (g > scratch.gPeak) scratch.gPeak = g;
            if (s.stability < scratch.minStability) scratch.minStability = s.stability;
            if (s.car < scratch.minCar) scratch.minCar = s.car;

            if (scratch.closed) return default;

            if (s.cryoFail) return Seal(ref scratch, Hit(FailureKind.CryoMaterial, 0, s, 1, 0));
            if (s.bulkhead) return Seal(ref scratch, Hit(FailureKind.StructuralMaxQ, 3, s, s.qPa, s.qLimPa));
            if (s.hotStaging) return Seal(ref scratch, Hit(FailureKind.StructuralMaxQ, 2, s, s.qPa, s.qLimPa));
            if (s.qLimPa > 0 && s.qPa > s.qLimPa)
                return Seal(ref scratch, Hit(FailureKind.StructuralMaxQ, 0, s, s.qPa, s.qLimPa));
            if (s.margin < 0 && !double.IsPositiveInfinity(s.margin))
            {
                // #344: axial alone over the allowable is its own kind; axial + bending together stays structural-maxq.
                if (s.axialOverload) return Seal(ref scratch, Hit(FailureKind.AxialOverload, 0, s, s.margin, 0));
                return Seal(ref scratch, Hit(FailureKind.StructuralMaxQ, 1, s, s.margin, 0));
            }
            if (s.limitG > 0 && s.accelMps2 > s.limitG * G0)
                return Seal(ref scratch, Hit(FailureKind.OverG, 0, s, s.accelMps2 / G0, s.limitG));
            if (s.alphaRad > TumbleAlphaRad && s.qPa > TumbleQPa)
                return Seal(ref scratch, Hit(FailureKind.Tumble, 1, s, s.alphaRad * 180.0 / Math.PI, 15));
            if (s.stability < 0 && s.car < 1)
            {
                if (!scratch.tumbleOn) { scratch.tumbleOn = true; scratch.tumbleT0 = s.t; }
                if (s.t - scratch.tumbleT0 >= TumbleHoldS)
                    return Seal(ref scratch, Hit(FailureKind.Tumble, 0, s, s.stability, 0));
            }
            else scratch.tumbleOn = false;
            if (s.baseHeat || (s.maxTempK > 0 && s.noseT > s.maxTempK))
                return Seal(ref scratch, Hit(FailureKind.Thermal, s.baseHeat ? 1 : 0, s, s.baseHeat ? s.engineCount : s.noseT, s.baseHeat ? 9 : s.maxTempK));
            if (s.propEmptyBelowTarget)
                return Seal(ref scratch, Hit(FailureKind.PropDepletion, 0, s, s.t, 0));
            if (s.sepArmed && s.sepAgeS >= 0 && s.sepAgeS <= RecoveryModel.SeparationWindowS && s.sepRelSpeed < s.sepMinSpeed)
                return Seal(ref scratch, Hit(FailureKind.SeparationCollision, 0, s, s.sepRelSpeed, s.sepMinSpeed));
            if (s.legsArmed && s.sinkRate > s.vLeg)
                return Seal(ref scratch, Hit(FailureKind.LegCollapse, 0, s, s.sinkRate, s.vLeg));
            if (s.pcRated > 0 && s.pc > OverpressureFactor * s.pcRated)
                return Seal(ref scratch, Hit(FailureKind.EngineOverpressure, 1, s, s.pc, s.pcRated));

            if (!s.gentle)
            {
                double dt = s.dt > 0 ? s.dt : 0.05;
                if (s.hazardPerS > 0 && Draw(ref scratch) < 1 - Math.Exp(-s.hazardPerS * dt))
                    return Seal(ref scratch, Hit(FailureKind.EngineOverpressure, 0, s, s.pc, s.pcRated));
                if (Math.Abs(s.mixtureOffsetPct) > MixtureHazardPct)
                {
                    double x = Math.Abs(s.mixtureOffsetPct) / MixtureHazardPct - 1;
                    double lambda = 0.02 * x * x;
                    if (lambda > 0 && Draw(ref scratch) < 1 - Math.Exp(-lambda * dt))
                        return Seal(ref scratch, Hit(FailureKind.BadMixture, 0, s, s.mixtureOffsetPct, MixtureHazardPct));
                }
                if (s.rollEngines && scratch.rolledStage != s.stage && s.engineCount > 0 && s.reliability > 0 && s.reliability < 1)
                {
                    scratch.rolledStage = s.stage;
                    int dead = 0;
                    int first = -1;
                    for (int i = 0; i < s.engineCount; i++)
                    {
                        if (Draw(ref scratch) > s.reliability) { if (first < 0) first = i; dead++; }
                    }
                    scratch.enginesOut = dead;
                    if (dead > 0)
                    {
                        bool tolerate = dead == 1 && s.engineCount >= EngineOutMinCount && s.redundant
                            && s.massKg > 0 && (s.thrustN * (s.engineCount - 1) / s.engineCount) / (s.massKg * G0) > EngineOutMinTwr;
                        if (tolerate) scratch.thrustFactor = (s.engineCount - 1.0) / s.engineCount;
                        else
                        {
                            var hit = Hit(FailureKind.EngineOut, 0, s, dead, s.engineCount);
                            hit.engine = first < 0 ? 0 : first;
                            return Seal(ref scratch, hit);
                        }
                    }
                }
            }
            else if (s.rollEngines)
                scratch.rolledStage = s.stage;

            return default;
        }

        public static FailureEvent Explain(FailureHit hit, double t, double qPeakPa)
        {
            var ev = new FailureEvent
            {
                t = t,
                kind = FailureKind.Name(hit.kind),
                stage = hit.stage,
                engineIndex = hit.engine,
                value = hit.value,
                limit = hit.limit,
                cause = Cause(hit),
            };
            // #314: the load AT the breakup, not a later or larger peak. qPeakPa is kept for callers and ignored.
            double qShow = hit.value;
            ev.kid = Kid(hit, t, qShow);
            ev.engineer = Engineer(hit, t, qShow);
            ev.fixHint = Fix(hit.kind);
            return ev;
        }

        static FailureHit Seal(ref FailureScratch scratch, FailureHit hit)
        {
            scratch.closed = true;
            return hit;
        }

        static FailureHit Hit(int kind, int cause, in FailureSample s, double value, double limit)
        {
            return new FailureHit
            {
                on = true,
                kind = kind,
                cause = cause,
                stage = s.stage,
                engine = -1,
                value = value,
                limit = limit,
            };
        }

        static double Draw(ref FailureScratch scratch)
        {
            ulong z = scratch.rng += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            z ^= z >> 31;
            return (z >> 11) * (1.0 / 9007199254740992.0);
        }

        static string Cause(FailureHit hit)
        {
            switch (hit.kind)
            {
                case FailureKind.StructuralMaxQ:
                    if (hit.cause == 1) return "margin";
                    if (hit.cause == 2) return "hot-staging";
                    if (hit.cause == 3) return "common-bulkhead";
                    return "q";
                case FailureKind.Tumble: return hit.cause == 1 ? "alpha" : "stability";
                case FailureKind.EngineOverpressure: return hit.cause == 1 ? "pc-cap" : "hazard";
                case FailureKind.Thermal: return hit.cause == 1 ? "base-heating" : "nose";
                default: return FailureKind.Name(hit.kind);
            }
        }

        static string Fix(int kind)
        {
            switch (kind)
            {
                case FailureKind.StructuralMaxQ: return "raise SF, use a stronger material, lower maxQThrottle";
                case FailureKind.OverG: return "throttle down, add gLimit";
                case FailureKind.Tumble: return "bigger fins, more gimbal, move the mass up";
                case FailureKind.EngineOverpressure: return "lower pc";
                case FailureKind.BadMixture: return "return to nominal MR";
                case FailureKind.Thermal: return "heat shield, different nose";
                case FailureKind.CryoMaterial: return "change material";
                case FailureKind.PropDepletion: return "more propellant / stage";
                case FailureKind.SeparationCollision: return "more sepImpulse, springs";
                case FailureKind.LegCollapse: return "heavier legs, more reserve";
                case FailureKind.EngineOut: return "more engines + redundant avionics";
                case FailureKind.AxialOverload: return "raise SF, use a stronger material, lighten the upper stack";
                default: return "";
            }
        }

        /// <summary>One side of the hit's value/limit pair, as <see cref="FlightDebrief.PairText(double, double, int, out string, out string)"/> prints it.</summary>
        static string Pair(FailureHit hit, int decimals, bool value)
        {
            FlightDebrief.PairText(hit.value, hit.limit, decimals, out var v, out var l);
            return value ? v : l;
        }

        static string Kid(FailureHit hit, double t, double qPa)
        {
            string ts = N0(t);
            switch (hit.kind)
            {
                case FailureKind.StructuralMaxQ when hit.cause == 2:
                    return "The stages slammed together at T+" + ts + " s. The upper engines lit before the stages were clear. Hot staging needs a vented interstage.";
                case FailureKind.StructuralMaxQ when hit.cause == 3:
                    return "The shared tank wall failed on the pad. The pressure across it is too high. Split the tanks or lower the pressure.";
                case FailureKind.StructuralMaxQ when hit.cause == 1:
                    return "Your rocket bent in half at T+" + ts + " s. The stack was loaded past what the tanks can hold. Try a higher safety factor or a stronger material.";
                case FailureKind.StructuralMaxQ:
                    FlightDebrief.KpaPair(qPa, hit.limit, out var airQ, out var wallQ);
                    return "Your rocket bent in half at T+" + ts + " s. The air pushed " + airQ + " kPa, but your tanks could only take " + wallQ + " kPa. Try a higher safety factor or a lower max-Q throttle.";
                case FailureKind.OverG:
                    FlightDebrief.PairText(hit.value, hit.limit, 1, out var peak, out var lim);
                    return "The payload felt " + peak + " g at T+" + ts + " s. It is rated " + lim + " g. Throttle down, or set a g limit under " + lim + " g.";
                case FailureKind.Tumble when hit.cause == 1:
                    return "Your rocket flipped at T+" + ts + " s. It was flying " + N0(hit.value) + "° sideways in thick air. Add fins or ease the turn.";
                case FailureKind.Tumble:
                    return "Your rocket flipped at T+" + ts + " s. The heavy end was the wrong way around (stability " + N2(hit.value) + " cal). Add fins, more gimbal, or move mass up.";
                case FailureKind.EngineOverpressure:
                    return "An engine blew its nozzle at T+" + ts + " s. Chamber pressure was " + Pair(hit, 0, true) + " bar against a rated " + Pair(hit, 0, false) + " bar. Lower the chamber pressure.";
                case FailureKind.BadMixture:
                    return "An engine sputtered out at T+" + ts + " s. The mixture was " + N1(Math.Abs(hit.value)) + "% off. Put it back near the normal mix.";
                case FailureKind.Thermal when hit.cause == 1:
                    return "The base of the rocket overheated at T+" + ts + " s. More than nine engines need a heat shield.";
                case FailureKind.Thermal:
                    return "The skin burned through at T+" + ts + " s. It reached " + Pair(hit, 0, true) + " K and the material handles " + Pair(hit, 0, false) + " K. Add a heat shield or a cooler nose.";
                case FailureKind.CryoMaterial:
                    return "The tanks cracked on the pad. This fuel is far too cold for that material. Pick a tank that can take the cold.";
                case FailureKind.PropDepletion:
                    return "Your rocket ran out of fuel at T+" + ts + " s, short of the target. Load more propellant or add a stage.";
                case FailureKind.SeparationCollision:
                    return "The stages bumped at T+" + ts + " s. They only moved apart at " + Pair(hit, 2, true) + " m/s and needed " + Pair(hit, 2, false) + " m/s. Use a stronger separation push.";
                case FailureKind.LegCollapse:
                    return "The legs folded at touchdown. The booster was falling at " + Pair(hit, 1, true) + " m/s and the legs take " + Pair(hit, 1, false) + " m/s. Use heavier legs or save more fuel for landing.";
                case FailureKind.EngineOut:
                    return "An engine quit at T+" + ts + " s. The stage could not stay up on the ones left. Add engines and redundant avionics.";
                case FailureKind.AxialOverload:
                    return "Your rocket crushed at T+" + ts + " s. The weight above pushed harder than the tanks can hold. Try a higher safety factor, a stronger material, or a lighter upper stack.";
                default:
                    return "";
            }
        }

        static string Engineer(FailureHit hit, double t, double qPa)
        {
            var inv = CultureInfo.InvariantCulture;
            switch (hit.kind)
            {
                case FailureKind.StructuralMaxQ when hit.cause == 0:
                    return "Air load " + qPa.ToString("0.0", inv) + " Pa, past the " + hit.limit.ToString("0.0", inv) + " Pa limit, at T+" + t.ToString("0.00", inv) + " s.";
                case FailureKind.StructuralMaxQ when hit.cause == 1:
                    return "Load margin " + hit.value.ToString("0.000", inv) + " at T+" + t.ToString("0.00", inv) + " s. It is below zero.";
                case FailureKind.OverG:
                    return "Peak " + hit.value.ToString("0.00", inv) + " g, past the " + hit.limit.ToString("0.00", inv) + " g limit.";
                case FailureKind.StructuralMaxQ when hit.cause == 2:
                    return "Hot staging into a closed interstage at T+" + t.ToString("0.00", inv) + " s. The upper engines' exhaust had no vent.";
                case FailureKind.StructuralMaxQ:
                    return "Common bulkhead overpressure at T+" + t.ToString("0.00", inv) + " s.";
                case FailureKind.Tumble when hit.cause == 1:
                    return "Angle of attack " + hit.value.ToString("0.0", inv) + " deg, past the " + hit.limit.ToString("0", inv) + " deg limit in dense air, at T+" + t.ToString("0.00", inv) + " s.";
                case FailureKind.PropDepletion:
                    return "Propellant ran out at T+" + t.ToString("0.00", inv) + " s, below the target.";
                case FailureKind.CryoMaterial:
                    return "Cryogenic propellant in a tank material not rated for it, at T+" + t.ToString("0.00", inv) + " s.";
                case FailureKind.Thermal when hit.cause == 1:
                    return N0(hit.value) + " engines in one group with no heat shield. The limit without one is " + N0(hit.limit) + ".";
                case FailureKind.Tumble:
                    return "Stability " + hit.value.ToString("0.000", inv) + " at T+" + t.ToString("0.00", inv) + " s.";
                case FailureKind.EngineOut:
                    // Playthrough 2026-11-11: this read "Reading 1.000, limit 6.000". value is the engines that quit, limit the
                    // engines lit (the roll above); the ride-through rule is EngineOutMinCount, redundant avionics and EngineOutMinTwr.
                    return N0(hit.value) + " of " + N0(hit.limit) + " engines quit at T+" + t.ToString("0.0", inv) + " s. A stage rides through one out only with "
                        + N0(EngineOutMinCount) + " or more engines, redundant avionics, and a thrust-to-weight above " + EngineOutMinTwr.ToString("0.00", inv) + " on the rest.";
                case FailureKind.AxialOverload:
                    return "Axial load margin " + hit.value.ToString("0.000", inv) + " at T+" + t.ToString("0.00", inv) + " s. The mass above, on its own, is past the wall's allowable.";
                case FailureKind.SeparationCollision:
                    return "Separation speed " + hit.value.ToString("0.00", inv) + " m/s, under the " + hit.limit.ToString("0.00", inv) + " m/s needed, at T+" + t.ToString("0.00", inv) + " s.";
                case FailureKind.LegCollapse:
                    return "Touchdown sink rate " + hit.value.ToString("0.0", inv) + " m/s, past the legs' " + hit.limit.ToString("0.0", inv) + " m/s rating.";
                case FailureKind.EngineOverpressure:
                    return "Chamber pressure " + hit.value.ToString("0.0", inv) + " bar, rated " + hit.limit.ToString("0.0", inv) + " bar, at T+" + t.ToString("0.00", inv) + " s.";
                case FailureKind.BadMixture:
                    return "Mixture ratio " + hit.value.ToString("0.0", inv) + "% off nominal, outside the " + hit.limit.ToString("0.0", inv) + "% band, at T+" + t.ToString("0.00", inv) + " s.";
                case FailureKind.Thermal:
                    return "Nose skin " + hit.value.ToString("0", inv) + " K, past the material's " + hit.limit.ToString("0", inv) + " K, at T+" + t.ToString("0.00", inv) + " s.";
                default:
                    return "Reading " + hit.value.ToString("0.000", inv) + ", limit " + hit.limit.ToString("0.000", inv) + ", at T+" + t.ToString("0.00", inv) + " s.";
            }
        }

        static string N0(double x) => Math.Round(x).ToString(CultureInfo.InvariantCulture);
        static string N1(double x) => x.ToString("0.0", CultureInfo.InvariantCulture);
        static string N2(double x) => x.ToString("0.00", CultureInfo.InvariantCulture);
    }

    /// <summary>Design-side adapter. The integrator calls <see cref="Consider"/> once per step.</summary>
    public sealed class FailureMonitor
    {
        struct Info
        {
            public bool cryo, sepCheck, hotStaging, bulkhead, baseHeat, redundant;
            public double sepImpulse, pc, pcRated, hazard, mixture, reliability, thrustN, fAllow, radius;
            public int engines, designIndex;
            /// <summary>#344: the section's own dry and propellant mass (kg). The strap-on's own axial load is
            /// its own mass × acceleration, so Consider needs these to carry the strap-on against itself.</summary>
            public double dryMassKg, propMassKg;
            /// <summary>#344: the section's own reference area (pi*r^2), for its own q·alpha bending moment.</summary>
            public double area;
        }

        struct Knot { public double frac, stability, carCoeff, cn, cg, cp, mCtrl; }

        readonly Info[] infos;
        readonly Knot[] knots;
        readonly int stages;
        readonly double qLimPa, limitG, maxTempK, heatFactor, vLeg;
        readonly bool legs, gentle;
        /// <summary>#344: infos[0] is the strap-on section (infos[1] the core) when true.</summary>
        readonly bool hasStrapOn;
        readonly EventSchedule schedule;
        FailureScratch scratch;
        double sepV, sepNominalV, sepT;
        bool sepLive;
        int sepStage;
        public bool Predict;
        public bool Gentle;
        public FailureEvent Event;
        public List<FlightRisk> Risks;
        /// <summary>#338 (Physics): warn, never act, once q·alpha bending passes this share of the walls' sideways allowance.</summary>
        public const double BendWarnFraction = 0.8;
        /// <summary>Peak share of the sideways (q·alpha) allowance used while whole and thrusting. 0 in calm air with no alpha.</summary>
        public double PeakBendFraction { get; private set; }
        /// <summary>The first moment the share reached <see cref="BendWarnFraction"/>; null when it never did. Warning only.</summary>
        public StructuralWarning BendWarning { get; private set; }
        // #314: q and axial g at the latest step flown while the vehicle was whole. Frozen once Event is set, so a
        // breakup reports the load at that moment and not the debris' fall.
        double qNow, gNow;
        bool sawStep;

        FailureMonitor(Info[] infos, Knot[] knots, double qLimPa, double limitG, double maxTempK, double heatFactor, double vLeg, bool legs, bool gentle, ulong hash, ulong seed, EventSchedule schedule, bool hasStrapOn = false)
        {
            this.infos = infos;
            this.knots = knots;
            stages = infos.Length;
            this.qLimPa = qLimPa;
            this.limitG = limitG;
            this.maxTempK = maxTempK;
            this.heatFactor = heatFactor;
            this.vLeg = vLeg;
            this.legs = legs;
            this.gentle = gentle;
            this.hasStrapOn = hasStrapOn;
            Gentle = gentle;
            this.schedule = schedule;
            scratch = FailureModel.Fresh(hash, seed);
        }

        /// <summary>Replayable engine, staging, and gust draw for this design hash and mission seed.</summary>
        public EventSchedule Events => schedule;

        public double ThrustFactor => scratch.thrustFactor > 0 ? scratch.thrustFactor : 1;
        public double QLimPa => qLimPa;

        /// <summary>The chance that the engine rolls end this flight, 0..1, from the same per-stage engines and reliability
        /// <see cref="Evaluate"/> rolls against. A cluster is credited with riding through one engine out only when the live
        /// rule would (<see cref="AscentDecisions.ToleratesEngineOut"/>) at the stage's ignition mass; without a mass it gets no credit.
        /// 0 when gentle: no engine is rolled there.</summary>
        public double EngineLossOdds(IReadOnlyList<double> ignitionMassKg)
        {
            if (gentle || infos == null) return 0;
            double keep = 1;
            for (int i = 0; i < infos.Length; i++)
            {
                var s = infos[i];
                if (s.engines <= 0 || !(s.reliability > 0) || s.reliability >= 1) continue;
                double all = Math.Pow(s.reliability, s.engines);
                double mass = ignitionMassKg != null && i < ignitionMassKg.Count ? ignitionMassKg[i] : 0;
                if (AscentDecisions.ToleratesEngineOut(s.engines, s.redundant, s.thrustN, mass))
                    all += s.engines * Math.Pow(s.reliability, s.engines - 1) * (1 - s.reliability);
                keep *= Math.Min(1, all);
            }
            return 1 - keep;
        }

        /// <summary>As <see cref="EngineLossOdds(IReadOnlyList{double})"/>, for a design on the pad.</summary>
        public static double EngineLossOdds(Catalog c, Design d)
            => Engages(d) ? Create(c, d, 0).EngineLossOdds(IgnitionMassesKg(c, d)) : 0;

        /// <summary>The whole stack's mass as each stage lights, in the sim's stage order. The fairing is counted all the way up, so
        /// an upper stage can only read heavier than it flies.</summary>
        public static IReadOnlyList<double> IgnitionMassesKg(Catalog c, Design d)
        {
            var (serial, payload) = Stack.SerialStages(c, d);
            var mass = new double[serial.Count];
            double above = payload;
            for (int i = serial.Count - 1; i >= 0; i--) mass[i] = above += serial[i].propMass + serial[i].dryMass;
            return mass;
        }

        public double MinStability => scratch.minStability;
        public double MinCar => scratch.minCar;

        public static bool GentleTier(Design d)
        {
            var t = d?.tier;
            return t == "1" || t == "2" || t == "3" || t == "kid";
        }

        /// <summary>B-07: more than this many engines on one stage (a strap-on group counts all its engines) with no
        /// heat shield fails on base heating.</summary>
        public const int BaseHeatEngineLimit = 9;
        /// <summary>B-07: base heating fails the flight once dynamic pressure passes this. Pascals.</summary>
        public const double BaseHeatQPa = 5000;

        /// <summary>The base-heating rule the monitor flies: no heat shield and more than <see cref="BaseHeatEngineLimit"/> engines.</summary>
        public static bool BaseHeats(Design d, int engines) => d != null && !d.heatShield && engines > BaseHeatEngineLimit;

        /// <summary>Engines on one stage or strap-on group, counted the way the monitor counts them (a group is engines × count).</summary>
        public static int StageEngines(StagePart s)
        {
            if (s == null) return 0;
            int n = s.engineCount > 0 ? s.engineCount : 1;
            if (s.count > 1) n *= s.count;
            return n;
        }

        /// <summary>The largest engine count that would fail on base heating, or 0 when nothing would (shielded or ≤ 9 everywhere).
        /// The designer reads this so its warning uses the same rule as flight.</summary>
        public static int BaseHeatEngines(Design d)
        {
            if (d == null || d.heatShield) return 0;
            int worst = 0;
            void One(StagePart s) { int n = StageEngines(s); if (BaseHeats(d, n) && n > worst) worst = n; }
            for (int i = 0; i < d.stages.Count; i++) One(d.stages[i]);
            if (d.StrapOnCount > 0) One(d.strapOns);
            return worst;
        }

        public static bool Engages(Design d)
        {
            if (d == null) return false;
            if (d.version >= 3) return true;
            if (d.guidance != null && d.guidance.Any) return true;
            if (d.legsKind != null || !string.IsNullOrEmpty(d.recoveryMode) || d.heatShieldSet || d.boosterSepSet || d.landingReserveSet) return true;
            if (d.gridFinDeployAltSet || !string.IsNullOrEmpty(d.finPlanform) || d.finRootChordSet || d.missionId != null) return true;
            if (StageOn(d.strapOns)) return true;
            for (int i = 0; i < d.stages.Count; i++) if (StageOn(d.stages[i])) return true;
            return false;
        }

        static bool StageOn(StagePart s)
        {
            if (s == null) return false;
            if (s.mixtureOffsetSet || s.sepImpulseSet || s.sepMode != null) return true;
            if (s.engineParams != null && s.engineParams.Any) return true;
            return s.tank != null && s.tank.Any;
        }

        public static FailureMonitor Create(Catalog c, Design d, double targetAlt, ulong designHash = 1, ulong missionSeed = 1)
        {
            var list = new List<Info>();
            var masses = c != null && d != null ? Mass.StageMasses(c, d) : null;
            if (d != null && d.StrapOnCount > 0 && d.stages.Count > 0)
            {
                var so = Mass.StrapOnMasses(c, d);
                // #344: fAllow is one strap-on's section, so its load mass is one strap-on's own mass
                // (eachDry/eachProp), not the total across all strap-ons.
                list.Add(Make(c, d, d.strapOns, false, so.eachDry, so.eachProp));
                list.Add(Make(c, d, d.stages[0], true, masses != null && masses.Count > 0 ? masses[0].dry : 0, masses != null && masses.Count > 0 ? masses[0].usableProp : 0));
                for (int i = 1; i < d.stages.Count; i++) list.Add(Make(c, d, d.stages[i], true, masses != null && masses.Count > i ? masses[i].dry : 0, masses != null && masses.Count > i ? masses[i].usableProp : 0));
            }
            else if (d != null)
            {
                for (int i = 0; i < d.stages.Count; i++) list.Add(Make(c, d, d.stages[i], i > 0, masses != null && masses.Count > i ? masses[i].dry : 0, masses != null && masses.Count > i ? masses[i].usableProp : 0));
            }
            if (list.Count == 0) list.Add(new Info());
            double qLim = StructuralQLimPa(c, d);
            double maxG = GLimit(c, d);
            double maxT = 0;
            if (c != null && d != null && d.fairingMaterial != null && c.MaterialById.TryGetValue(d.fairingMaterial, out var fm))
                maxT = fm.maxTempK;
            double heat = d == null ? 1 : AeroModel.NoseHeatingFactor(d.nose);
            bool land = d != null && d.legs && d.recoveryMode != null && d.recoveryMode != "expendable";
            double vleg = land ? RecoveryModel.VLeg(d.legsKind) : 0;
            var knots = Knots(c, d);
            var built = list.ToArray();
            var schedule = ScheduleOf(built, d, land, designHash, missionSeed);
            return new FailureMonitor(built, knots, qLim, maxG, maxT, heat, vleg, land, GentleTier(d), designHash, missionSeed, schedule, d != null && d.StrapOnCount > 0);
        }

        /// <summary>The g that ends the flight: 8, or the payload's own rating when lower.</summary>
        public static double GLimit(Catalog c, Design d)
        {
            double maxG = 8;
            if (c != null && d != null && d.payloadType != null && c.PayloadById.TryGetValue(d.payloadType, out var pl) && pl.maxG > 0 && pl.maxG < maxG)
                maxG = pl.maxG;
            return maxG;
        }

        static EventSchedule ScheduleOf(Info[] infos, Design d, bool landing, ulong designHash, ulong missionSeed)
        {
            var stages = new EventStage[infos.Length];
            for (int i = 0; i < infos.Length; i++)
                stages[i] = new EventStage { engineCount = infos[i].engines, pc = infos[i].pc, pcRated = infos[i].pcRated };
            var vehicle = new EventVehicle
            {
                avionicsTier = d != null ? d.avionicsTier : "standard",
                safetyFactor = d != null ? d.safetyFactor : 1.4,
                reserveFraction = ReserveFraction(d),
                landing = landing,
                canStage = infos.Length > 1,
            };
            // The draw is the Review odds and the replayable schedule. It does not replace
            // the per-step reliability roll inside Evaluate, so existing golden flights keep their seeds.
            return EventModel.Roll(designHash, missionSeed, stages, vehicle, GentleTier(d));
        }

        static double ReserveFraction(Design d)
        {
            if (d == null) return 0;
            if (d.landingReserveSet) return d.landingReserveFraction;
            if (d.stages != null && d.stages.Count > 0 && d.stages[0] != null && d.stages[0].propMass > 0)
                return d.stages[0].landingPropMass / d.stages[0].propMass;
            return 0;
        }

        /// <summary>Lowest structural q_lim on the stack, including the fairing. Pascals. 0 when the design has none.</summary>
        public static double StructuralQLimPa(Catalog c, Design d)
        {
            double qLim = 0;
            if (d == null || c == null) return 0;
            for (int i = 0; i < d.stages.Count; i++)
            {
                double q = StageQ(c, d, d.stages[i]);
                if (q > 0 && (qLim <= 0 || q < qLim)) qLim = q;
            }
            if (d.StrapOnCount > 0)
            {
                double q = StageQ(c, d, d.strapOns);
                if (q > 0 && (qLim <= 0 || q < qLim)) qLim = q;
            }
            double fair = StructureModel.FairingQLimPa(c, d);
            if (fair > 0 && (qLim <= 0 || fair < qLim)) qLim = fair;
            return qLim;
        }

        static double StageQ(Catalog c, Design d, StagePart s)
        {
            if (s == null || !c.MaterialById.TryGetValue(s.material ?? "", out var m)) return 0;
            return StructureModel.QLimPa(d.safetyFactor, m.yieldMPa);
        }

        static Info Make(Catalog c, Design d, StagePart s, bool sep, double dryMassKg, double propMassKg)
        {
            var info = new Info { designIndex = -1, dryMassKg = dryMassKg, propMassKg = propMassKg };
            if (s == null || c == null) return info;
            c.EngineById.TryGetValue(s.engine ?? "", out var eng);
            var point = EnginePoint.Of(c, s);
            info.engines = StageEngines(s);
            info.reliability = eng != null ? eng.reliability : 1;
            // Starter manufacturing (shop scrap): engines are a little more likely to quit. Standard / missing key: unchanged.
            if (d != null && !string.IsNullOrEmpty(d.manufacturing) && d.manufacturing != "standard")
            {
                double scale = Designer.StarterManufacturing.EngineReliabilityScale(d.manufacturing);
                info.reliability *= scale;
                if (info.reliability > 1) info.reliability = 1;
                if (info.reliability < 0) info.reliability = 0;
            }
            info.thrustN = point.known ? point.thrustVac * info.engines : 0;
            info.pc = point.known && eng != null ? (s.engineParams != null && s.engineParams.pcSet ? s.engineParams.pc : eng.pc) : 0;
            if (eng != null)
            {
                var env = EngineModel.EnvelopeFor(eng);
                info.pcRated = env.pcRated;
                info.hazard = EngineModel.OverpressurePerSecond(info.pc > 0 ? info.pc : env.pcRated, env.pcRated);
            }
            info.mixture = s.MixtureOffsetPctOrZero;
            info.cryo = Cryo(c, s);
            info.bulkhead = s.tank != null && s.tank.commonBulkhead && TankModel.CommonBulkheadHazard(true, s.tank.pressureBar);
            info.hotStaging = sep && RecoveryModel.HotStagingOverpressure(s.sepMode, s.interstageShape);
            info.sepCheck = sep && (s.sepImpulseSet || s.sepMode != null || info.hotStaging);
            info.sepImpulse = s.SepImpulseOrZero;
            info.redundant = d != null && d.avionicsTier == "redundant";
            info.baseHeat = BaseHeats(d, info.engines);
            // #344: every stage gets an axial allowable now, not just pressurized ones. A pressurized stage keeps
            // the hoop-based F_allow (yield + pressure). An unpressurized stage gets min(yield, SP-8007 buckling),
            // so wind alpha can bend it short of the tumble rule. The old pressure gate (fAllow = 0) was hiding
            // the strap-on load-path bug below; with a real allowable the load path has to be right, so Consider
            // now loads each section against its own mass (mass above, or its own mass for a strap-on).
            bool pressure = s.tank != null && s.tank.pressureSet && s.tank.pressureBar > 0;
            double sf = d != null ? d.safetyFactor : 1.4;
            var section = StructureModel.Section(c, s, sf);
            info.fAllow = pressure
                ? StructureModel.Allowables(section).fAllowN
                : StructureModel.UnpressurizedFAllowN(section, TankModel.ElasticGPa(s.material ?? ""));
            info.radius = s.diameter > 0 ? s.diameter / 2 : 0;
            info.area = Math.PI * info.radius * info.radius;
            return info;
        }

        static bool Cryo(Catalog c, StagePart s)
        {
            if (s == null || !c.PropellantById.TryGetValue(s.propellant ?? "", out var p)) return false;
            if (p.storability == null || p.storability.IndexOf("cryo", StringComparison.Ordinal) < 0) return false;
            if (!c.MaterialById.TryGetValue(s.material ?? "", out var m)) return false;
            return !m.cryoOK;
        }

        static Knot[] Knots(Catalog c, Design d)
        {
            var k = new Knot[5];
            double[] frac = { 1, 0.75, 0.5, 0.25, 0.05 };
            for (int i = 0; i < frac.Length; i++)
            {
                k[i].frac = frac[i];
                if (c == null || d == null || d.stages.Count == 0) continue;
                var b = Balance.Along(c, d, frac[i], 1, 0);
                k[i].stability = b.stabilityCal;
                k[i].cn = b.cnAlpha;
                k[i].cg = b.cg_m;
                k[i].cp = b.cpRaw_m;
                k[i].mCtrl = b.controlMoment;
                k[i].carCoeff = b.aeroMoment;
            }
            return k;
        }

        void Interp(double frac, out double stability, out double car, out double cn, out double cg, out double cp, double qPa)
        {
            stability = 0; car = 0; cn = 0; cg = 0; cp = 0;
            if (knots == null || knots.Length == 0) return;
            int hi = knots.Length - 1;
            int n = -1;
            if (frac >= knots[0].frac) n = 0;
            else if (frac <= knots[hi].frac) n = hi;
            else
            {
                int i = 0;
                while (i < hi && !(frac <= knots[i].frac && frac >= knots[i + 1].frac)) i++;
                if (i >= hi) n = hi;
                else
                {
                    double span = knots[i].frac - knots[i + 1].frac;
                    double u = span > 0 ? (knots[i].frac - frac) / span : 0;
                    stability = knots[i].stability + (knots[i + 1].stability - knots[i].stability) * u;
                    cn = knots[i].cn + (knots[i + 1].cn - knots[i].cn) * u;
                    cg = knots[i].cg + (knots[i + 1].cg - knots[i].cg) * u;
                    cp = knots[i].cp + (knots[i + 1].cp - knots[i].cp) * u;
                    double mCtrl = knots[i].mCtrl + (knots[i + 1].mCtrl - knots[i].mCtrl) * u;
                    double coeff = knots[i].carCoeff + (knots[i + 1].carCoeff - knots[i].carCoeff) * u;
                    car = CarOf(mCtrl, coeff, qPa);
                    return;
                }
            }
            stability = knots[n].stability;
            cn = knots[n].cn;
            cg = knots[n].cg;
            cp = knots[n].cp;
            car = CarOf(knots[n].mCtrl, knots[n].carCoeff, qPa);
        }

        static double CarOf(double mCtrl, double coeff, double qPa)
        {
            double mAero = coeff * (qPa > 0 ? qPa : 0);
            return mAero > 0 ? mCtrl / mAero : (mCtrl > 0 ? double.PositiveInfinity : 0);
        }

        public struct Step
        {
            public double t, dt, alt, qPa, accel, alphaRad, mass, area, cd, vDown;
            public int stageIndex;
            public double propFraction;
            public bool thrusting, emptyLast;
            public double targetAlt;
            /// <summary>#344: mass above the current stage's section (kg), for the axial load (mass above ×
            /// acceleration). The integrator sets it from its upper-mass table; 0 falls back to <see cref="mass"/>.</summary>
            public double massAboveKg;
            /// <summary>#344: mass above the core (kg) while the strap-ons are attached, for the extra core check
            /// in the strap-on phase. 0 means no strap-on phase (no extra check).</summary>
            public double massAboveCoreKg;
        }

        /// <summary>#344: the load mass for one section's axial check. A strap-on carries only itself (its own dry
        /// mass plus the propellant still on board); any other section carries the mass above it, which the
        /// integrator passes in the step (0 falls back to the whole-stack mass for callers that do not set it).</summary>
        double LoadMassFor(int secIdx, in Step s)
        {
            if (hasStrapOn && secIdx == 0)
            {
                var so = infos[0];
                double prop = Math.Max(0, Math.Min(1, s.propFraction)) * so.propMassKg;
                return so.dryMassKg + prop;
            }
            if (s.massAboveKg > 0) return s.massAboveKg;
            return s.mass;
        }

        /// <summary>#344: one section's margin of safety under the shared vehicle bending moment. Returns the
        /// margin (fAllow / (axial + bending) - 1) and whether the axial load alone is past the allowable.
        /// A side-mounted strap-on does not carry the stack's bending moment (the core does); its own local
        /// q·alpha moment is negligible next to its axial load, so the strap-on is checked axial-only
        /// (useBend = false) while the core and every plain stage carry the vehicle moment.</summary>
        (double ms, bool axialOverload) SectionMargin(Info sec, double loadMassKg, in Step s, double cn, double cp, double cg, int secIdx, bool useBend = true)
        {
            double ms = double.PositiveInfinity;
            bool axialOverload = false;
            if (!(sec.fAllow > 0) || !(loadMassKg > 0) || !(s.qPa > 0)) return (ms, axialOverload);
            // #344: the linear CN-alpha model is only valid for small alpha; past the 15 deg tumble threshold
            // the flow is separated and CN saturates, so the bending moment is capped there. Past 15 deg the
            // tumble rule (alpha > 15 deg and q > 20 kPa) governs breakup, not this bending check. Without the
            // cap a 78 deg stage-transition transient at q = 2.4 kPa (m10 S1 burnout) reads as a 6.5 MN·m
            // moment and falsely breaks a core that is at 89% of its buckling allowable on axial alone.
            double alphaEff = Math.Min(s.alphaRad, FailureModel.TumbleAlphaRad);
            double bend = useBend ? s.qPa * sec.area * cn * alphaEff * Math.Abs(cp - cg) : 0;
            double feq = sec.radius > 0 ? Math.Abs(2 * bend / sec.radius) : 0;
            // #344: the axial load is the mass above × the axial acceleration. That acceleration already nets
            // the drag (aAxial = thrust/mass − drag/mass), so no separate drag term is added: the step's
            // q·area·cd is the CURRENT stage's own drag, and a stage's own drag does not load the interface
            // above it (it is carried by the stage's own skin to the thrust structure). Adding it double-counts
            // it and overstates the axial load — it was enough to break the SF 1.35 KH-6 "runs dry" scenario
            // (a lighter rocket flies faster through thick air, so the spurious drag term grows). The drag on
            // the mass above is real but small next to the inertial term, and loadMass × aAxial already carries
            // the drag's share through the net acceleration.
            double axial = loadMassKg * s.accel;
            double load = axial + feq;
            if (load > 0) ms = sec.fAllow / load - 1;
            if (axial > sec.fAllow) axialOverload = true;
            // #338: the q·alpha share of what is left after axial load (1 is ms = 0). Read only; no control change.
            if (Event == null && s.thrusting && feq > 0)
            {
                double left = sec.fAllow - axial;
                double frac = left > 0 ? feq / left : double.PositiveInfinity;
                if (frac > PeakBendFraction) PeakBendFraction = frac;
                if (BendWarning == null && frac >= BendWarnFraction && frac < 1)
                    BendWarning = StructuralWarning.Make(s.t, frac, s.qPa, s.alphaRad, secIdx + 1);
            }
            return (ms, axialOverload);
        }

        /// <summary>True when thrust should stop. Predict records the hit and returns false.</summary>
        public bool Consider(in Step step)
        {
            int idx = step.stageIndex;
            if (idx < 0) idx = 0;
            if (idx >= stages) idx = stages - 1;
            var info = infos[idx];
            Interp(step.propFraction, out double stability, out double car, out double cn, out double cg, out double cp, step.qPa);
            double ms = double.PositiveInfinity;
            bool axialOverload = false;
            if (step.qPa > 0)
            {
                // #344: each section is loaded against its own mass, not the whole stack. A strap-on carries
                // only itself; any other section carries the mass above it (the integrator passes massAboveKg).
                // The strap-on is axial-only (it does not carry the stack's bending moment; see SectionMargin).
                (ms, axialOverload) = SectionMargin(info, LoadMassFor(idx, step), step, cn, cp, cg, idx, useBend: !(hasStrapOn && idx == 0));
                // During the strap-on phase the core is burning too, so check it as well (infos[1], against the
                // mass above the core). The worst margin across the two sections is the flight's margin.
                if (hasStrapOn && idx == 0 && step.massAboveCoreKg > 0 && stages > 1)
                {
                    var (coreMs, coreAxial) = SectionMargin(infos[1], step.massAboveCoreKg, step, cn, cp, cg, 1);
                    if (coreMs < ms) { ms = coreMs; axialOverload = coreAxial; }
                    else if (coreMs == ms) axialOverload = axialOverload || coreAxial;
                }
            }
            double tAtm = step.alt < 11000 ? 288.15 - 0.0065 * Math.Max(0, step.alt) : 216.65;
            double nose = tAtm + heatFactor * (step.qPa / 1000.0) * 2.0;
            bool sepHitArmed = false;
            double sepVnow = 0, sepMin = 0, sepAge = 0;
            if (sepLive)
            {
                sepAge = step.t - sepT;
                sepVnow = sepV;
                sepMin = RecoveryModel.MinRelSpeed(step.qPa / 1000.0);
                sepHitArmed = true;
                if (sepAge > RecoveryModel.SeparationWindowS) sepLive = false;
            }
            var sample = new FailureSample
            {
                t = step.t,
                dt = step.dt,
                qPa = step.qPa,
                qLimPa = qLimPa,
                margin = ms,
                axialOverload = axialOverload,
                accelMps2 = step.accel,
                limitG = limitG,
                alphaRad = step.alphaRad,
                stability = stability,
                car = car,
                pc = info.pc,
                pcRated = info.pcRated,
                hazardPerS = info.hazard,
                mixtureOffsetPct = info.mixture,
                noseT = nose,
                maxTempK = maxTempK,
                sepRelSpeed = sepVnow,
                sepMinSpeed = sepMin,
                sepAgeS = sepAge,
                sinkRate = step.vDown,
                vLeg = vLeg,
                cryoFail = info.cryo && step.t <= step.dt,
                baseHeat = info.baseHeat && step.qPa > BaseHeatQPa,
                hotStaging = false,
                bulkhead = info.bulkhead && step.t <= step.dt,
                propEmptyBelowTarget = step.emptyLast && step.alt < step.targetAlt,
                sepArmed = sepHitArmed,
                legsArmed = false,
                gentle = Gentle || gentle,
                rollEngines = step.thrusting,
                stage = idx + 1,
                engineCount = info.engines,
                reliability = info.reliability,
                redundant = info.redundant,
                thrustN = info.thrustN,
                massKg = step.mass,
            };
            if (Event == null && !step.emptyLast)
            {
                qNow = step.qPa;
                gNow = step.accel / FailureModel.G0;
                sawStep = true;
            }
            var hit = FailureModel.Evaluate(sample, ref scratch);
            if (!hit.on) return false;
            if (Event == null)
            {
                Event = FailureModel.Explain(hit, step.t, scratch.qPeak);
                // Any step in the separation window: jitter caused it only if the unscaled push would have cleared here.
                if (hit.kind == FailureKind.SeparationCollision) Event.jittered = sepNominalV >= sepMin;
            }
            return !Predict;
        }

        public bool OnEmpty(double t, double alt, bool last, double targetAlt)
        {
            if (!last || !(targetAlt > 0) || !(alt < targetAlt)) return false;
            var step = new Step { t = t, dt = 0.05, alt = alt, targetAlt = targetAlt, emptyLast = true, stageIndex = stages - 1, propFraction = 0 };
            return Consider(step);
        }

        public bool OnSeparation(double t, double alt, double qPa, int spentIndex, double massAft, double massForward)
        {
            int next = spentIndex + 1;
            if (next < 0 || next >= stages) return false;
            var info = infos[next];
            if (info.hotStaging)
            {
                var sample = new FailureSample { t = t, qPa = qPa, qLimPa = qLimPa, hotStaging = true, stage = next + 1, margin = double.PositiveInfinity, car = double.PositiveInfinity };
                var hit = FailureModel.Evaluate(sample, ref scratch);
                if (hit.on && Event == null) Event = FailureModel.Explain(hit, t, scratch.qPeak);
                if (hit.on && !Predict) return true;
            }
            if (!info.sepCheck) return false;
            double scale = Gentle || gentle || schedule == null ? 1 : schedule.SepScale(next);
            sepV = RecoveryModel.SeparationRelSpeed(info.sepImpulse * scale, massAft, massForward);
            sepNominalV = RecoveryModel.SeparationRelSpeed(info.sepImpulse, massAft, massForward);
            sepT = t;
            sepLive = true;
            sepStage = next;
            var s = new Step { t = t, dt = 0.05, alt = alt, qPa = qPa, stageIndex = next, propFraction = 1, targetAlt = 1e9 };
            return Consider(s);
        }

        public bool OnImpact(double t, double sink)
        {
            if (!legs || !(vLeg > 0)) return false;
            double gust = Gentle || gentle || schedule == null ? 0 : schedule.GustMps;
            var sample = new FailureSample
            {
                t = t,
                sinkRate = sink + gust,
                vLeg = vLeg,
                legsArmed = true,
                stage = 1,
                margin = double.PositiveInfinity,
                car = double.PositiveInfinity,
                stability = scratch.minStability,
            };
            var hit = FailureModel.Evaluate(sample, ref scratch);
            if (hit.on && Event == null)
            {
                Event = FailureModel.Explain(hit, t, scratch.qPeak);
                // Gust alone: the unaugmented sink would have held. A sink already over the limit is certain.
                if (hit.kind == FailureKind.LegCollapse)
                    Event.gusted = gust > 0 && !RecoveryModel.LegCollapse(sink, vLeg);
            }
            return hit.on && !Predict;
        }

        /// <summary>
        /// Close the flight and build the risk rows. <paramref name="qPeakPa"/> is the sim's peak over the whole run,
        /// fall included; since #314 it no longer rewrites a structural breakup, which keeps the load at that moment.
        /// </summary>
        public void Finish(double qPeakPa)
        {
            Risks = BuildRisks();
        }

        public List<FlightRisk> BuildRisks()
        {
            var list = new List<FlightRisk>(11);
            // A breakup reads q and g at that moment (#314); a whole flight reads its peaks.
            bool broke = Event != null && sawStep;
            double q = broke ? (Event.kind == FailureKind.Name(FailureKind.StructuralMaxQ) && Event.cause == "q" ? Event.value : qNow) : scratch.qPeak;
            double g = broke ? (Event.kind == FailureKind.Name(FailureKind.OverG) ? Event.value : gNow) : scratch.gPeak;
            Add(list, FailureKind.StructuralMaxQ, qLimPa <= 0 ? 1 : (qLimPa - q) / qLimPa, q, qLimPa, "structure", "safetyFactor", EventKind(FailureKind.StructuralMaxQ));
            double gLim = limitG > 0 ? limitG : 8;
            Add(list, FailureKind.OverG, (gLim - g) / gLim, g, gLim, "guidance", "gLimit", EventKind(FailureKind.OverG));
            double sMin = double.IsPositiveInfinity(scratch.minStability) ? 0 : scratch.minStability;
            double carMin = double.IsPositiveInfinity(scratch.minCar) ? 1 : scratch.minCar;
            bool tumble = EventKind(FailureKind.Tumble) || (sMin < 0 && carMin < 1);
            Add(list, FailureKind.Tumble, tumble ? -1 : Math.Min(sMin, carMin - 1), sMin, 0, "aero", "fins", tumble);
            bool op = false;
            double pc = 0, rated = 1;
            for (int i = 0; i < stages; i++)
            {
                if (infos[i].pcRated <= 0) continue;
                pc = infos[i].pc;
                rated = infos[i].pcRated;
                if (infos[i].hazard > 0 || pc > rated) op = true;
            }
            Add(list, FailureKind.EngineOverpressure, rated > 0 ? (FailureModel.OverpressureFactor * rated - pc) / rated : 1, pc, rated, "engines", "engineParams.pc", op || EventKind(FailureKind.EngineOverpressure));
            bool mix = false;
            double off = 0;
            for (int i = 0; i < stages; i++) if (Math.Abs(infos[i].mixture) > Math.Abs(off)) { off = infos[i].mixture; if (Math.Abs(off) > FailureModel.MixtureHazardPct) mix = true; }
            Add(list, FailureKind.BadMixture, (FailureModel.MixtureHazardPct - Math.Abs(off)) / FailureModel.MixtureHazardPct, off, FailureModel.MixtureHazardPct, "propellants", "mixtureOffsetPct", mix || EventKind(FailureKind.BadMixture));
            bool heat = EventKind(FailureKind.Thermal);
            for (int i = 0; i < stages && !heat; i++) if (infos[i].baseHeat) heat = true;
            Add(list, FailureKind.Thermal, heat ? -1 : 1, heat ? 1 : 0, maxTempK, "aero", "nose", heat);
            bool cryo = false;
            int cryoStage = -1;
            for (int i = 0; i < stages; i++) if (infos[i].cryo) { cryo = true; cryoStage = infos[i].designIndex; }
            var cryoRisk = Risk(FailureKind.CryoMaterial, cryo ? -1 : 1, cryo ? 1 : 0, 0, "tanks", "material", cryo || EventKind(FailureKind.CryoMaterial));
            cryoRisk.stage = cryoStage;
            list.Add(cryoRisk);
            Add(list, FailureKind.PropDepletion, EventKind(FailureKind.PropDepletion) ? -1 : 1, 0, 0, "propellants", "propMass", EventKind(FailureKind.PropDepletion));
            Add(list, FailureKind.SeparationCollision, EventKind(FailureKind.SeparationCollision) ? -1 : 1, sepV, 0, "stages", "sepImpulse", EventKind(FailureKind.SeparationCollision));
            Add(list, FailureKind.LegCollapse, EventKind(FailureKind.LegCollapse) ? -1 : (legs ? 0.2 : 1), vLeg, vLeg, "recovery", "legs.kind", EventKind(FailureKind.LegCollapse));
            bool fatalOut = EventKind(FailureKind.EngineOut);
            Add(list, FailureKind.EngineOut, fatalOut ? -1 : 0.5, scratch.enginesOut, 0, "engines", "engineCount", fatalOut);
            // The row for the failure that actually happened says when it happened. Risk() explains a row at
            // T+0, so a burnout at T+58 s read "ran out of fuel at T+0 s" (F1).
            if (Event != null)
                for (int i = 0; i < list.Count; i++)
                    if (list[i].kind == Event.kind && list[i].level == "red")
                    {
                        if (!string.IsNullOrEmpty(Event.kid)) list[i].kid = Event.kid;
                        if (!string.IsNullOrEmpty(Event.engineer)) list[i].engineer = Event.engineer;
                    }
            EventModel.Disclose(list, schedule, Gentle || gentle);
            return list;
        }

        bool EventKind(int kind) => Event != null && Event.kind == FailureKind.Name(kind);

        static void Add(List<FlightRisk> list, int kind, double margin, double value, double limit, string tab, string field, bool red)
        {
            list.Add(Risk(kind, margin, value, limit, tab, field, red));
        }

        static FlightRisk Risk(int kind, double margin, double value, double limit, string tab, string field, bool forceRed)
        {
            string level = forceRed || margin < 0 ? "red" : (margin < 0.2 ? "amber" : "green");
            var fake = new FailureHit { on = true, kind = kind, value = value, limit = limit, engine = -1, stage = 1 };
            var explained = level == "red" ? FailureModel.Explain(fake, 0, value) : null;
            return new FlightRisk
            {
                kind = FailureKind.Name(kind),
                level = level,
                margin = margin,
                value = value,
                limit = limit,
                tab = tab,
                field = field,
                kid = explained != null ? explained.kid : "",
                engineer = explained != null ? explained.engineer : FailureKind.Name(kind) + " margin " + margin.ToString("0.00", CultureInfo.InvariantCulture),
            };
        }
    }
}
