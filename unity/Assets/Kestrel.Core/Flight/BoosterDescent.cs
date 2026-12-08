// Booster return pacing and the HUD it drives (TestFlight 2.1.0 build 66 playtest, "boring" minute after SECO).
// Pure, engine-free: RecoveryShow, SliceApp and AscentHud read these.
//   MissionClock  the HUD clock reads the mission time of the stage the HUD shows. Before, it read the ascent sim
//                 (FlightDriver.SimTime), which stops at insertion, so it sat at "T+ 323.0" for the whole booster
//                 return while the booster callouts quoted booster seconds since separation ("GRID FINS T+245.3").
//   BoosterWarp   the unpowered coast and fall play at ×10, the bulk of an entry burn too; ×1 for each burn's
//                 ignition, the grid-fin window and the landing burn. Warp only changes how many of the same fixed
//                 recovery steps run per frame, so the landing and its verdict are the ones real time would fly.
//   BoosterDescent the phase the booster is in, the line that says what to do, and the dock's buttons
//                 (Skip to landing burn, Fins ◀ / Fins ▶).
//   BoosterRail   the milestone ladder while the HUD reads the booster: Boostback, Entry, Grid fins, Landing burn,
//                 Haven (or Pad), with the current one highlighted.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Kestrel.Core.Flight
{
    /// <summary>The HUD clock: mission seconds since liftoff, for whichever stage the HUD is showing.</summary>
    public static class MissionClock
    {
        /// <summary>
        /// Mission time to show. <paramref name="ascentT"/> is the upper stage's sim clock (stops at insertion);
        /// <paramref name="separatedAt"/> the mission clock at stage separation (NaN before) and
        /// <paramref name="boosterT"/> the booster's own clock, 0 at separation. Booster focus reads the booster's mission
        /// time, the clock the booster callouts quote. Ascent focus reads the ascent clock, carried on by the booster once
        /// the ascent sim has stopped (<paramref name="ascentOver"/>) so it never sits frozen while a stage still flies.
        /// </summary>
        public static double Shown(FlightHudFocus focus, double ascentT, bool ascentOver, double separatedAt, double boosterT)
        {
            if (!Finite(ascentT) || ascentT < 0) ascentT = 0;
            bool sep = Finite(separatedAt) && Finite(boosterT);
            double booster = sep ? separatedAt + Math.Max(0, boosterT) : double.NaN;
            if (focus == FlightHudFocus.Booster && sep) return booster;
            if (ascentOver && sep && booster > ascentT) return booster;
            return ascentT;
        }

        /// <summary>The clock's text: "T+ 395.4" (invariant culture, one decimal).</summary>
        public static string Text(double t)
        {
            if (!Finite(t) || t < 0) t = 0;
            return "T+ " + t.ToString("0.0", CultureInfo.InvariantCulture);
        }

        static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
    }

    /// <summary>
    /// The booster return's presentation warp. Same factors and chip as the ascent's coast warp (CoastWarp ×4 / ×10),
    /// so the HUD chip reads the same. Measured on the landing starters (KH-6 RTLS, KH-7 Haven, both seed 1): the
    /// camera follows the booster from the entry burn to touchdown for about 105 s of mission time; with this policy
    /// that plays in about 30 real seconds, of which the grid-fin window and the landing burn are ×1.
    /// </summary>
    public static class BoosterWarp
    {
        /// <summary>Each burn's ignition plays at ×1 for this long (body seconds), so the player sees it light.</summary>
        public const double IgnitionHoldSec = 1.5;

        /// <summary>The warp for a stage in <paramref name="phase"/> at <paramref name="altM"/>, <paramref name="phaseAgeSec"/>
        /// into the phase. <paramref name="disabled"/> is the player's time-warp Off setting.</summary>
        public static double Factor(RecoveryPhase phase, double altM, double phaseAgeSec, bool disabled)
        {
            if (disabled) return CoastWarp.Off;
            if (double.IsNaN(phaseAgeSec)) phaseAgeSec = 0;
            switch (phase)
            {
                case RecoveryPhase.Coast:
                    return CoastWarp.Fast;
                case RecoveryPhase.Boostback:
                case RecoveryPhase.Entry:
                    return phaseAgeSec < IgnitionHoldSec ? CoastWarp.Off : CoastWarp.Fast;
                case RecoveryPhase.Descent:
                    // The grid-fin window is the player's: ×1 from its top down through the landing burn.
                    return altM < RecoverySim.FinWindowTopM ? CoastWarp.Off : CoastWarp.Fast;
                default:
                    return CoastWarp.Off;
            }
        }

        public static double Factor(in RecoverySample s, double phaseAgeSec, bool disabled) => Factor(s.Phase, s.Alt, phaseAgeSec, disabled);
    }

    /// <summary>What the booster is doing, as the player reads it.</summary>
    public enum BoosterDescentStage
    {
        None = 0,
        Boostback,
        Coast,
        Entry,
        /// <summary>Unpowered fall above the grid-fin window (fins out, nothing to do yet).</summary>
        Fall,
        /// <summary>The grid-fin window: Fins ◀ / ▶ trim the aim.</summary>
        FinSteer,
        LandingBurn,
        Down,
    }

    /// <summary>The dock while the HUD reads a planned landing's booster: the status line and which buttons it offers.</summary>
    public struct BoosterDock
    {
        public BoosterDescentStage Stage;
        public string Status;
        public bool ShowSkip, ShowFins;
        /// <summary>Where the landing burn will fly to, metres from the deck's centre (+ east): wind drift plus fin trim.
        /// NaN before the grid-fin window fixes the wind.</summary>
        public double AimM;
    }

    public static class BoosterDescent
    {
        public const string SkipLabel = "Skip to landing burn";
        public const string FinsLeft = "Fins ◀";
        public const string FinsRight = "Fins ▶";
        public const string FinsLeftTip = "Grid fins: move the landing aim point 4 m west.";
        public const string FinsRightTip = "Grid fins: move the landing aim point 4 m east.";
        public const string SkipTip = "Skip to the landing burn. The same fall plays out on the same steps; the clock jumps ahead.";
        /// <summary>The HUD's MISS cell key: where the burn will put the stage, from the deck's centre.</summary>
        public const string MissKey = "MISS";

        public static BoosterDescentStage Stage(in RecoverySample s)
        {
            switch (s.Phase)
            {
                case RecoveryPhase.Boostback: return BoosterDescentStage.Boostback;
                case RecoveryPhase.Coast: return BoosterDescentStage.Coast;
                case RecoveryPhase.Entry: return BoosterDescentStage.Entry;
                case RecoveryPhase.Descent:
                    return s.Alt < RecoverySim.FinWindowTopM ? BoosterDescentStage.FinSteer : BoosterDescentStage.Fall;
                case RecoveryPhase.Landing: return BoosterDescentStage.LandingBurn;
                case RecoveryPhase.Down: return BoosterDescentStage.Down;
                default: return BoosterDescentStage.None;
            }
        }

        /// <summary>The status line under the readouts (replaces "Flying the plan." while the HUD reads the booster).</summary>
        public static string Status(BoosterDescentStage stage, string mode)
        {
            string target = mode == "rtls" ? "the pad" : "Haven";
            switch (stage)
            {
                case BoosterDescentStage.Boostback: return "Boostback burn: turning back toward " + target + ".";
                case BoosterDescentStage.Coast: return "Coasting to the entry burn.";
                case BoosterDescentStage.Entry: return "Entry burn: slowing before the thick air.";
                case BoosterDescentStage.Fall: return "Falling on grid fins. Fin steering soon.";
                case BoosterDescentStage.FinSteer: return "Grid fins: tap Fins ◀ ▶ to line up your aim.";
                case BoosterDescentStage.LandingBurn: return "Landing burn: follow the call above.";
                case BoosterDescentStage.Down: return "Booster down.";
                default: return FlightVerdict.InFlightMedalLine;
            }
        }

        /// <summary>The burn's aim point from the deck's centre (m, + east): the burn's own once it has opened, else the
        /// wind side fixed at the grid-fin window plus the fin trim. NaN while the wind side is not known yet.</summary>
        public static double AimM(in RecoverySample s)
        {
            if (s.HasAim) return s.AimM;
            if (s.WindSide == 0) return double.NaN;
            double aim = s.WindSide * RecoverySim.WindDriftM + s.FinTrimM;
            if (aim > RecoverySim.TrimLimitM) aim = RecoverySim.TrimLimitM;
            else if (aim < -RecoverySim.TrimLimitM) aim = -RecoverySim.TrimLimitM;
            return aim;
        }

        public static BoosterDock Dock(in RecoverySample s, string mode)
        {
            var stage = Stage(s);
            return new BoosterDock
            {
                Stage = stage,
                Status = Status(stage, mode),
                // Nothing left to skip once the burn has opened.
                ShowSkip = stage == BoosterDescentStage.Boostback || stage == BoosterDescentStage.Coast
                    || stage == BoosterDescentStage.Entry || stage == BoosterDescentStage.Fall || stage == BoosterDescentStage.FinSteer,
                ShowFins = stage == BoosterDescentStage.FinSteer,
                AimM = AimM(s),
            };
        }

        /// <summary>The MISS cell value: "13 m ▶" (east of the centre), "4 m ◀" (west), "0 m" (on it).</summary>
        public static string MissText(double aimM)
        {
            if (double.IsNaN(aimM) || double.IsInfinity(aimM)) return "—";
            var inv = CultureInfo.InvariantCulture;
            double a = Math.Abs(aimM);
            string m = a.ToString("0", inv) + " m";
            if (a < 0.5) return m;
            return m + (aimM > 0 ? " ▶" : " ◀");
        }
    }

    /// <summary>
    /// The milestone ladder while the HUD reads the booster. The ascent ladder (TrajectoryWatch) keeps its stops; this
    /// one lists the booster's: Boostback (when flown, or planned on a pad return), Entry, Grid fins, Landing burn and
    /// Haven (Pad on a return to the launch site). The current stop is the highlight (TrajectoryMark.Upcoming), the ones
    /// before it are passed, and the highlight never moves back (several entry burns stay on Entry until the fall that
    /// follows the last one). Times are mission time.
    /// </summary>
    public sealed class BoosterRail
    {
        static readonly TrajectoryStop[] Order =
        {
            TrajectoryStop.Boostback, TrajectoryStop.Entry, TrajectoryStop.GridFins, TrajectoryStop.LandingBurn, TrajectoryStop.Landing,
        };

        int highest = -1;
        bool highestReached;

        public void Reset() { highest = -1; highestReached = false; }

        /// <summary>The stop the booster is at (index into Order) and whether it has been reached (false: next one).</summary>
        static int Current(in RecoverySample s, RecoveryMark[] marks, out bool reached)
        {
            reached = true;
            switch (s.Phase)
            {
                case RecoveryPhase.Boostback: return 0;
                case RecoveryPhase.Coast: reached = false; return 1;
                case RecoveryPhase.Entry: return 1;
                case RecoveryPhase.Descent:
                    if (Has(marks, RecoveryPhase.Entry) || s.Alt <= RecoveryGuidance.EntryFloorM) return 2;
                    reached = false; return 1;
                case RecoveryPhase.Landing: return 3;
                case RecoveryPhase.Down: return 4;
                default: reached = false; return 0;
            }
        }

        public TrajectoryPlan Plan(RecoveryMark[] marks, double separatedAt, in RecoverySample s, string mode)
        {
            marks = marks ?? Array.Empty<RecoveryMark>();
            if (double.IsNaN(separatedAt)) separatedAt = 0;
            int cur = Current(s, marks, out bool reached);
            if (cur > highest || (cur == highest && reached && !highestReached)) { highest = cur; highestReached = reached; }
            cur = highest;
            reached = highestReached;

            bool rtls = mode == "rtls";
            var stops = new List<int>(5);
            for (int i = 0; i < Order.Length; i++)
            {
                if (i == 0 && !rtls && !Has(marks, RecoveryPhase.Boostback)) continue;
                // A stop this booster never flew (no entry burn on a gentle fall) goes once a later one is current.
                if (i == 1 && cur > 1 && !Has(marks, RecoveryPhase.Entry)) continue;
                stops.Add(i);
            }
            int n = stops.Count;
            var plan = new TrajectoryMark[n];
            int hi = -1;
            for (int k = 0; k < n; k++)
            {
                int i = stops[k];
                bool hasMark = MarkOf(i, marks, out var m);
                bool passed = i < cur || (i == cur && i == 4 && reached);
                bool current = i == cur;
                var mark = new TrajectoryMark
                {
                    Stop = Order[i],
                    Label = Label(Order[i], rtls),
                    Passed = passed && !current,
                    Upcoming = current,
                    Along = n == 1 ? 0f : k / (float)(n - 1),
                    TimeS = double.NaN, AltM = double.NaN, SpeedMps = double.NaN,
                };
                if (hasMark && (passed || (current && reached)))
                {
                    mark.HasNumbers = true;
                    mark.TimeS = m.T + separatedAt;
                    mark.AltM = m.Alt;
                    mark.SpeedMps = m.Speed;
                    mark.Clock = TrajectoryWatch.Clock(mark.TimeS);
                    mark.Altitude = TrajectoryWatch.Altitude(m.Alt);
                    mark.Speed = TrajectoryWatch.Speed(m.Speed);
                }
                if (current) hi = k;
                plan[k] = mark;
            }
            float progress = 0f;
            if (hi >= 0)
            {
                float at = plan[hi].Along;
                float before = hi > 0 ? plan[hi - 1].Along : 0f;
                progress = reached ? at : before + 0.5f * (at - before);
            }
            return new TrajectoryPlan { Marks = plan, Progress = progress, Upcoming = hi };
        }

        public static string Label(TrajectoryStop stop, bool rtls)
        {
            switch (stop)
            {
                case TrajectoryStop.Boostback: return "Boostback";
                case TrajectoryStop.Entry: return "Entry";
                case TrajectoryStop.GridFins: return "Grid fins";
                case TrajectoryStop.LandingBurn: return "Landing burn";
                default: return rtls ? "Pad" : "Haven";
            }
        }

        static bool Has(RecoveryMark[] marks, RecoveryPhase phase)
        {
            for (int i = 0; i < marks.Length; i++) if (marks[i].Phase == phase) return true;
            return false;
        }

        /// <summary>The mark that opened stop <paramref name="i"/>: the first boostback, entry, landing and touchdown mark;
        /// for Grid fins the first fall after the first entry burn (or the first fall when no entry burn was flown).</summary>
        static bool MarkOf(int i, RecoveryMark[] marks, out RecoveryMark mark)
        {
            mark = default;
            RecoveryPhase want = i == 0 ? RecoveryPhase.Boostback : i == 1 ? RecoveryPhase.Entry : i == 3 ? RecoveryPhase.Landing : i == 4 ? RecoveryPhase.Down : RecoveryPhase.Descent;
            bool afterEntry = i == 2 && Has(marks, RecoveryPhase.Entry);
            bool seenEntry = false;
            for (int k = 0; k < marks.Length; k++)
            {
                if (marks[k].Phase == RecoveryPhase.Entry) seenEntry = true;
                if (marks[k].Phase != want) continue;
                if (afterEntry && !seenEntry) continue;
                mark = marks[k];
                return true;
            }
            return false;
        }
    }
}

namespace Kestrel.Core.Flight
{
    /// <summary>A box in a hinge's frame: x radial (out from the skin), y up the stage, z across.</summary>
    public struct HardwareBar
    {
        public float CX, CY, CZ, SX, SY, SZ;
        public HardwareBar(float cx, float cy, float cz, float sx, float sy, float sz) { CX = cx; CY = cy; CZ = cz; SX = sx; SY = sy; SZ = sz; }
    }

    public struct HardwareSize
    {
        /// <summary>Grid fin: radial length, width across, lattice bar thickness, and its hinge's gap under the stage top.</summary>
        public float FinLen, FinWidth, FinThick, FinBelowTop;
        /// <summary>Leg: length, thickness, foot pad width, and the hinge's height above the stage's base.</summary>
        public float LegLen, LegThick, FootSize, LegHingeAboveBase;
    }

    /// <summary>
    /// The returning booster's grid fins and landing legs, built procedurally by RecoveryShow (no art asset). Sized from the
    /// stage: four lattice fins near the top (about a third of the diameter out from the skin, as on flown boosters), four
    /// legs hinged low on the skin. Fins fold flat up the skin and swing out to horizontal as they deploy (the sample's
    /// Fins, 0..1); legs lie up the skin and swing down and out to <see cref="LegSplayDeg"/> from vertical, their feet level
    /// with the engine, as they deploy (Legs01). Pure numbers; RecoveryShow turns them into transforms.
    /// </summary>
    public static class BoosterHardware
    {
        public const float FinStowedDeg = 90f, FinDeployedDeg = 0f;
        /// <summary>A deployed leg leans out this far from straight down.</summary>
        public const float LegSplayDeg = 28f;

        public static HardwareSize Size(float radius, float stageHeight)
        {
            if (!(radius > 0.1f)) radius = 0.1f;
            float d = 2f * radius;
            float legLen = Math.Min(1.6f * d, Math.Max(d, 0.3f * Math.Max(stageHeight, d)));
            return new HardwareSize
            {
                FinLen = 0.32f * d,
                FinWidth = 0.42f * d,
                FinThick = Math.Max(0.05f, 0.03f * d),
                FinBelowTop = 0.06f * d,
                LegLen = legLen,
                LegThick = Math.Max(0.08f, 0.07f * d),
                FootSize = Math.Max(0.2f, 0.22f * d),
                LegHingeAboveBase = legLen * (float)Math.Cos(LegSplayDeg * Math.PI / 180.0),
            };
        }

        /// <summary>Fins sit between the legs (45° off), so a side view shows both.</summary>
        public static float FinYawDeg(int i) => 45f + 90f * i;
        public static float LegYawDeg(int i) => 90f * i;

        /// <summary>The fin's hinge angle about its tangent axis: 90° folded up the skin, 0° straight out.</summary>
        public static float FinAngleDeg(double deploy01) => Lerp(FinStowedDeg, FinDeployedDeg, deploy01);

        /// <summary>The leg's swing from pointing up the skin (0°) to deployed (180° − splay: down and out).</summary>
        public static float LegAngleDeg(double deploy01) => Lerp(0f, 180f - LegSplayDeg, deploy01);

        /// <summary>A deployed leg's foot relative to the stage's base (m, + up): 0 with the hinge at
        /// <see cref="HardwareSize.LegHingeAboveBase"/>, so the stage stands on its feet at touchdown.</summary>
        public static float FootAboveBase(in HardwareSize s, double deploy01)
        {
            double a = LegAngleDeg(deploy01) * Math.PI / 180.0;
            return s.LegHingeAboveBase + (float)(s.LegLen * Math.Cos(a));
        }

        /// <summary>The lattice: an outer frame and two inner bars each way, in the hinge frame (x out, z across), just
        /// outside the skin when folded.</summary>
        public static HardwareBar[] FinBars(in HardwareSize s)
        {
            float l = s.FinLen, w = s.FinWidth, t = s.FinThick, y = -t * 0.5f;
            var bars = new List<HardwareBar>(8);
            foreach (float z in new[] { -w * 0.5f, -w / 6f, w / 6f, w * 0.5f })
                bars.Add(new HardwareBar(l * 0.5f, y, z, l, t, t));
            foreach (float x in new[] { t * 0.5f, l / 3f, 2f * l / 3f, l - t * 0.5f })
                bars.Add(new HardwareBar(x, y, 0f, t, t, w));
            return bars.ToArray();
        }

        static float Lerp(float a, float b, double u)
        {
            if (double.IsNaN(u) || u < 0) u = 0;
            if (u > 1) u = 1;
            return a + (b - a) * (float)u;
        }
    }
}
