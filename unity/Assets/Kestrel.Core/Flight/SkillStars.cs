// Skill-based stars (fun upgrade 1, Dec 2026): the ONE source of the star rules. The result card (FlightDebrief), the
// campaign batch (FlightBatch) and the Simple designer's meter all read this file, so a star target is never restated.
//
//   ★      Mission complete.
//   ★★     At least half of this flight's skill checks hit (and at least one).
//   ★★★    Every skill check hit, plus fuel to spare when the flight has a fuel check.
//
// Skill checks (each applies only when the flight had that moment):
//   Staging  every STAGE tap Great or Perfect (StagingWindow). Staged by itself (Auto) or too early is a miss.
//   Max-Q    throttled down before the peak and back up in time (MaxQCall Perfect or Good).
//   Calls    every decision call (pitch, fairing, wind, anomaly) made by hand in the green, before Auto-assist.
//   Landing  the booster came down on the bullseye with the player steering (LandingSkill.BullseyeM, the hand-flown bonus).
//   Liftoff  RELEASE tapped at full thrust, before the sequencer's own release at T-0 (ClampRelease Perfect or Good).
//   Burn     the transfer / departure burn cut off in the Great or Perfect zone (DepartureBurnShow), only when it plays.
// Fuel (not a skill check on its own; it only completes ★★★): at least FuelSpareTarget left, measured as the top
// stage's propellant at cutoff, or the Δv to spare over a GTO/departure burn. A hop burns to empty, so it has none.
//
// None of these can be earned without input: auto-staging, an ignored max-Q and a hands-off landing all miss, so the
// default design flown hands-off always earns exactly ★ (SkillStarsTests). Design choices still matter through the fuel
// check (a design with no spare cannot reach ★★★) and, of course, through passing at all.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Kestrel.Core.Flight
{
    /// <summary>What the ascent director saw the player do (AscentDirector.Skill). Null on the card means no live input.</summary>
    public sealed class SkillFlight
    {
        /// <summary>One grade per STAGE prompt that opened, in flight order.</summary>
        public StageTapGrade[] Stages = Array.Empty<StageTapGrade>();
        public bool MaxQOffered;
        public MaxQGrade MaxQ;
        /// <summary>Peak q over the structural limit while the max-Q prompt ran (0 when unknown).</summary>
        public double MaxQPeakStress;
        /// <summary>Propellant left in the top stage when the engine cut off (0..1). 0 when it ran dry, NaN when unknown.</summary>
        public double FinalPropLeft = double.NaN;
        /// <summary>The flight is a hop (apogee target): it burns to empty, so there is no fuel check.</summary>
        public bool Hop;
        /// <summary>Hot-staging gain the taps added, m/s, and propellant thrown away by early taps, kg.</summary>
        public double StagingBonusMps, EarlyPropKg;
        /// <summary>Decision calls that opened, and how many the player made by hand in the green (Perfect or Good).</summary>
        public int CallsOffered, CallsByHand;
        /// <summary>Fun pass: the RELEASE window was on screen (the count reached the engines lighting), and its grade.</summary>
        public bool LiftoffOffered;
        public LiftoffGrade Liftoff;
        /// <summary>Fun pass: the transfer / departure burn's CUT OFF prompt opened (DepartureBurnShow), its grade (Auto when
        /// guidance cut off or the burn was skipped) and the Δv still to go at the player's cut, m/s.</summary>
        public bool BurnOffered;
        public StageTapGrade BurnCutoff;
        public double BurnShortMps;
    }

    public enum SkillCheckKind { Staging, MaxQ, Calls, Landing, Fuel, Liftoff, Burn }

    public struct SkillCheck
    {
        public SkillCheckKind Kind;
        public bool Applies, Hit;
        /// <summary>Plain words: why it hit or missed ("Staging: every stage tapped Great or Perfect.").</summary>
        public string Line;
    }

    /// <summary>Everything the star rules read. Built by <see cref="SkillStars.Inputs"/> from the flight's facts.</summary>
    public sealed class SkillStarInputs
    {
        public bool Passed, TestFlight;
        public SkillFlight Skill;
        /// <summary>A booster landing counts on this flight (the mission asks for one, or one was graded).</summary>
        public bool LandingApplies;
        public string LandingGrade;
        public double LandingMissM = double.NaN;
        /// <summary>The player steered the landing burn (RecoveryVerdict.FlownBonus / FlightFacts.PlayerFlownBurn).</summary>
        public bool LandingByHand;
        /// <summary>Fuel spare as a fraction (top-stage propellant left, or departure Δv spare). NaN: no fuel check.</summary>
        public double FuelSpare = double.NaN;
    }

    public sealed class SkillStarResult
    {
        public int Stars;
        public int Hits, Active;
        public bool FuelApplies, FuelHit;
        public SkillCheck[] Checks = Array.Empty<SkillCheck>();
        /// <summary>The card's one stars paragraph: the count, then each check in plain words.</summary>
        public string Line = "";
    }

    public static class SkillStars
    {
        /// <summary>Fuel check: at least this share left (top-stage propellant at cutoff, or departure Δv spare).</summary>
        public const double FuelSpareTarget = 0.05;
        /// <summary>Landing check: the touchdown within this of the deck centre (the bullseye), steered by the player.</summary>
        public static double LandingHitMissM => LandingSkill.BullseyeM;
        /// <summary>★★ needs at least this share of the flight's skill checks.</summary>
        public const double TwoStarShare = 0.5;

        /// <summary>The rules in plain words, for help sheets and the designer meter's legend.</summary>
        public static readonly string[] Rules =
        {
            "1 star: complete the mission.",
            "2 stars: hit at least half of the flight's skill checks.",
            "3 stars: hit every skill check, with at least 5% fuel to spare.",
            "Skill checks: release the clamps at full thrust, tap STAGE in the Great or Perfect zone, throttle down through max-Q and back up, make each call in the green yourself, steer the booster onto the bullseye, cut off the transfer burn on target.",
        };

        /// <summary>
        /// The most stars a design can earn before any skill: 0 if it cannot pass, 3 if it passes with the fuel target to
        /// spare (or flies a hop, which has no fuel check), else 2. The Simple designer meter marks this; the flight's skill
        /// decides how many of them the player actually gets.
        /// </summary>
        public static int DesignCeiling(bool passes, double fuelSpare, bool hop = false)
        {
            if (!passes) return 0;
            if (hop || double.IsNaN(fuelSpare)) return 3;
            return fuelSpare + 1e-9 >= FuelSpareTarget ? 3 : 2;
        }

        /// <summary>The star inputs for a flight's facts (the result card and the batch both build them here).</summary>
        public static SkillStarInputs Inputs(FlightFacts facts, bool passed, bool test)
        {
            var skill = facts != null ? facts.Skill : null;
            var inputs = new SkillStarInputs
            {
                Passed = passed,
                TestFlight = test,
                Skill = skill,
            };
            if (facts == null) return inputs;
            inputs.LandingApplies = facts.LandingRequired || !double.IsNaN(facts.LandingOffsetM);
            inputs.LandingGrade = facts.LandingGrade;
            inputs.LandingMissM = facts.LandingOffsetM;
            inputs.LandingByHand = facts.PlayerFlownBurn;
            inputs.FuelSpare = FuelSpareOf(facts);
            return inputs;
        }

        /// <summary>Fuel spare for the fuel check. A parked GTO/C3 flight: the Δv left over the burn it must fly. Otherwise the
        /// top stage's propellant at cutoff. NaN for a hop or when the flight left no measurement.</summary>
        public static double FuelSpareOf(FlightFacts facts)
        {
            if (facts == null) return double.NaN;
            var skill = facts.Skill;
            if (skill != null && skill.Hop) return double.NaN;
            if (facts.Parked && facts.DepartureNeedMps > 0)
                return (facts.DepartureDvLeft - facts.DepartureNeedMps) / facts.DepartureNeedMps;
            return skill != null ? skill.FinalPropLeft : double.NaN;
        }

        public static SkillStarResult Evaluate(SkillStarInputs inputs)
        {
            var result = new SkillStarResult();
            if (inputs == null || !inputs.Passed || inputs.TestFlight) return result;
            var skill = inputs.Skill ?? new SkillFlight();
            var checks = new List<SkillCheck>(6);

            if (skill.LiftoffOffered)
            {
                bool hit = skill.Liftoff == LiftoffGrade.Perfect || skill.Liftoff == LiftoffGrade.Good;
                checks.Add(new SkillCheck { Kind = SkillCheckKind.Liftoff, Applies = true, Hit = hit, Line = LiftoffLine(skill.Liftoff) });
            }

            var stages = skill.Stages ?? Array.Empty<StageTapGrade>();
            if (stages.Length > 0)
            {
                bool all = true;
                StageTapGrade worst = StageTapGrade.Perfect;
                for (int i = 0; i < stages.Length; i++)
                {
                    if (!StagingWindow.Skilled(stages[i])) all = false;
                    if (Rank(stages[i]) > Rank(worst)) worst = stages[i];
                }
                checks.Add(new SkillCheck { Kind = SkillCheckKind.Staging, Applies = true, Hit = all, Line = StagingLine(all, worst, stages.Length) });
            }

            if (skill.MaxQOffered)
            {
                bool hit = skill.MaxQ == MaxQGrade.Perfect || skill.MaxQ == MaxQGrade.Good;
                checks.Add(new SkillCheck { Kind = SkillCheckKind.MaxQ, Applies = true, Hit = hit, Line = MaxQLine(skill.MaxQ, skill.MaxQPeakStress) });
            }

            if (skill.CallsOffered > 0)
            {
                bool hit = skill.CallsByHand >= skill.CallsOffered;
                checks.Add(new SkillCheck { Kind = SkillCheckKind.Calls, Applies = true, Hit = hit, Line = CallsLine(hit, skill.CallsByHand, skill.CallsOffered) });
            }

            if (inputs.LandingApplies)
            {
                bool landed = MissionScore.IsGood(inputs.LandingGrade);
                bool bull = landed && !double.IsNaN(inputs.LandingMissM) && Math.Abs(inputs.LandingMissM) <= LandingHitMissM + 1e-9;
                bool hit = bull && inputs.LandingByHand;
                checks.Add(new SkillCheck { Kind = SkillCheckKind.Landing, Applies = true, Hit = hit, Line = LandingLine(landed, bull, inputs.LandingByHand, inputs.LandingMissM) });
            }

            if (skill.BurnOffered)
            {
                bool hit = StagingWindow.Skilled(skill.BurnCutoff);
                checks.Add(new SkillCheck { Kind = SkillCheckKind.Burn, Applies = true, Hit = hit, Line = BurnLine(skill.BurnCutoff, skill.BurnShortMps) });
            }

            result.Active = checks.Count;
            for (int i = 0; i < checks.Count; i++) if (checks[i].Hit) result.Hits++;

            result.FuelApplies = !double.IsNaN(inputs.FuelSpare);
            if (result.FuelApplies)
            {
                result.FuelHit = inputs.FuelSpare + 1e-9 >= FuelSpareTarget;
                checks.Add(new SkillCheck { Kind = SkillCheckKind.Fuel, Applies = true, Hit = result.FuelHit, Line = FuelLine(result.FuelHit, inputs.FuelSpare) });
            }
            result.Checks = checks.ToArray();

            bool two = result.Hits >= 1 && result.Hits >= TwoStarShare * result.Active - 1e-9;
            bool three = two && result.Active >= 1 && result.Hits == result.Active && (!result.FuelApplies || result.FuelHit);
            result.Stars = 1 + (two ? 1 : 0) + (three ? 1 : 0);
            result.Line = Compose(result);
            return result;
        }

        /// <summary>Stars for a hands-off flight (no SkillFlight): 1 on a pass, 0 otherwise. The batch and the predictor
        /// fly hands-off, so this is what they report.</summary>
        public static int HandsOff(bool passed) => passed ? 1 : 0;

        static int Rank(StageTapGrade g)
        {
            switch (g)
            {
                case StageTapGrade.Perfect: return 0;
                case StageTapGrade.Great: return 1;
                case StageTapGrade.Good: return 2;
                case StageTapGrade.Early: return 3;
                default: return 4; // Auto / None
            }
        }

        static string StagingLine(bool hit, StageTapGrade worst, int count)
        {
            if (hit) return count > 1 ? "Staging: every stage tapped Great or Perfect." : "Staging: tapped STAGE in the Great or Perfect zone.";
            switch (worst)
            {
                case StageTapGrade.Good: return "Staging: a tap was only Good. Wait for the Great or Perfect zone.";
                case StageTapGrade.Early: return "Staging: a tap came too early and threw away fuel.";
                default: return "Staging: a stage separated by itself. Tap STAGE as the tank runs dry.";
            }
        }

        static string MaxQLine(MaxQGrade g, double stress)
        {
            switch (g)
            {
                case MaxQGrade.Perfect: return "Max-Q: eased off before the peak and straight back up.";
                case MaxQGrade.Good: return "Max-Q: eased off before the peak and back up in time.";
                case MaxQGrade.Early: return "Max-Q: throttled back up before the peak.";
                case MaxQGrade.Late: return "Max-Q: throttled down too late or back up too slowly.";
                default:
                    return stress > 0
                        ? "Max-Q: no throttle-down. The air load hit " + Pct(stress) + " of what the rocket holds."
                        : "Max-Q: no throttle-down through the peak air load.";
            }
        }

        static string CallsLine(bool hit, int byHand, int offered)
        {
            if (hit) return offered > 1 ? "Calls: you made every call in the green yourself." : "Calls: you made the call in the green yourself.";
            return "Calls: " + byHand.ToString(CultureInfo.InvariantCulture) + " of " + offered.ToString(CultureInfo.InvariantCulture)
                + " made by hand in the green. Tap before Auto-assist does.";
        }

        static string LandingLine(bool landed, bool bull, bool byHand, double missM)
        {
            if (bull && byHand) return "Landing: you steered it onto the bullseye.";
            if (!landed) return "Landing: the booster did not land.";
            string miss = double.IsNaN(missM) ? "" : " (" + Math.Abs(missM).ToString("0", CultureInfo.InvariantCulture) + " m off)";
            if (bull) return "Landing: bullseye, but on autopilot. Steer it yourself.";
            return byHand ? "Landing: steer onto the bullseye" + miss + "." : "Landing: hands-off" + miss + ". Steer it onto the bullseye.";
        }

        static string LiftoffLine(LiftoffGrade g)
        {
            switch (g)
            {
                case LiftoffGrade.Perfect: return "Liftoff: released the clamps right at full thrust.";
                case LiftoffGrade.Good: return "Liftoff: released at full thrust. Sooner after the green is Perfect.";
                case LiftoffGrade.Early: return "Liftoff: tapped before full thrust. Wait for the green.";
                default: return "Liftoff: released by itself. Tap RELEASE at full thrust.";
            }
        }

        static string BurnLine(StageTapGrade g, double shortMps)
        {
            string trim = double.IsNaN(shortMps) ? "" : " (" + Math.Max(0, shortMps).ToString("#,0", CultureInfo.InvariantCulture) + " m/s short)";
            switch (g)
            {
                case StageTapGrade.Perfect:
                case StageTapGrade.Great: return "Burn: cut off right on target" + trim + ".";
                case StageTapGrade.Good: return "Burn: cut off close" + trim + ". Wait for the Great zone.";
                case StageTapGrade.Early: return "Burn: cut off early" + trim + ". Wait for the green.";
                default: return "Burn: guidance cut off. Tap CUT OFF just before the target.";
            }
        }

        static string FuelLine(bool hit, double spare)
        {
            string target = Pct(FuelSpareTarget);
            return hit ? "Fuel: " + Pct(spare) + " to spare."
                : "Fuel: only " + Pct(Math.Max(0, spare)) + " to spare. Star 3 needs " + target + ".";
        }

        static string Pct(double f)
        {
            double p = f * 100;
            if (double.IsNaN(p)) return "?";
            return p.ToString("0", CultureInfo.InvariantCulture) + "%";
        }

        static string Compose(SkillStarResult r)
        {
            var sb = new StringBuilder();
            sb.Append(r.Stars == 1 ? "1 star" : r.Stars.ToString(CultureInfo.InvariantCulture) + " stars");
            if (r.Active == 0) sb.Append(". Mission complete. No skill moments this flight.");
            else
            {
                sb.Append(": ").Append(r.Hits.ToString(CultureInfo.InvariantCulture)).Append(" of ")
                  .Append(r.Active.ToString(CultureInfo.InvariantCulture)).Append(r.Active == 1 ? " skill check." : " skill checks.");
            }
            for (int i = 0; i < r.Checks.Length; i++)
            {
                var c = r.Checks[i];
                sb.Append('\n').Append(c.Hit ? "Earned · " : "Missed · ").Append(c.Line);
            }
            // Fun pass: one thing to try next flight, from the first skill moment missed (in flight order).
            string tip = NextTip(r.Checks);
            if (tip != null) sb.Append('\n').Append("Next time: ").Append(tip);
            return sb.ToString();
        }

        /// <summary>The first missed skill check's one-line tip, or null when every skill check hit (fuel is the design's,
        /// not a thumb's, so it never gets a tip here).</summary>
        public static string NextTip(SkillCheck[] checks)
        {
            if (checks == null) return null;
            for (int i = 0; i < checks.Length; i++)
            {
                if (checks[i].Hit || !checks[i].Applies) continue;
                switch (checks[i].Kind)
                {
                    case SkillCheckKind.Liftoff: return "tap RELEASE the moment thrust goes green.";
                    case SkillCheckKind.Staging: return "tap STAGE in the last second of the burn.";
                    case SkillCheckKind.MaxQ: return "throttle down as the load climbs, up once it passes.";
                    case SkillCheckKind.Calls: return "make each call yourself, before Auto-assist.";
                    case SkillCheckKind.Landing: return "steer the booster onto the bullseye.";
                    case SkillCheckKind.Burn: return "tap CUT OFF just before the target.";
                }
            }
            return null;
        }
    }
}
