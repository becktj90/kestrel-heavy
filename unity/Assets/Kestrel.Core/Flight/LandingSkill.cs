// Bullseye landing (fun review 2026-12): a 0-100 touchdown skill score and named moments for a
// planned Haven landing, read from the verdict RecoveryScore already judged. It never changes the
// grade, the medal, the cause or the mission score: those stay RecoveryScore's and data/landing.json's.
//
// Why it is a skill: the autopilot lands soft and upright but does not correct the surface wind
// (RecoverySim.WindDriftM), so a hands-off burn is a GOOD LANDING about that far off the deck's centre.
// Steering the drift out with TILT (LandingCoach says which way) is what turns it into a bullseye.
using System;
using System.Globalization;
using System.Text;

namespace Kestrel.Core.Flight
{
    public sealed class LandingSkillResult
    {
        /// <summary>True when the stage came down on the deck, soft and upright (no RecoveryScore cause).</summary>
        public bool Landed;
        public int Points, Accuracy, Softness, Upright;
        public bool Bullseye, Feather, Clutch, ByHand;
        /// <summary>"BULLSEYE!", "GREAT LANDING", "GOOD LANDING" or "ON THE DECK". Empty when not landed.</summary>
        public string Headline = "";
        /// <summary>The moments row: "FEATHER · BY HAND", or empty.</summary>
        public string Moments = "";

        /// <summary>One line for the touchdown banner: "BULLSEYE! 97/100".</summary>
        public string Line => Landed ? Headline + " " + Points.ToString(CultureInfo.InvariantCulture) + "/100" : "";
    }

    public static class LandingSkill
    {
        /// <summary>Within this distance of the moving deck's centre the touchdown is a bullseye (full accuracy).</summary>
        public const double BullseyeM = 2.0;
        /// <summary>Accuracy points reach zero at half the deck radius: still a landing, but no aim.</summary>
        public static double AccuracyZeroM => RecoverySim.DeckRadiusM / 2;
        /// <summary>At or below this sink the touchdown is a feather (full softness). The autopilot tracks 1.0 m/s.</summary>
        public const double FeatherMps = 1.0;
        /// <summary>At or below this lean the stage is plumb (full upright points).</summary>
        public const double PlumbDeg = 1.0;
        /// <summary>Clutch: landed with less than this share of the landing-burn propellant left.</summary>
        public const double ClutchShare = 0.10;

        public const int AccuracyMax = 50, SoftnessMax = 30, UprightMax = 20;

        // ---- the hand-flown bonus (Trevor 2026-12-03: "Yes, make the x2 bonus need real skill") ----
        // #79 paid MissionScore's hand-flown landing multiplier (x2 Perfect, x1.5 Good) for any input during
        // the burn, so one tap of TILT earned it. Now it takes both a real share of the burn hand-flown and
        // a decent touchdown. The grade and medal never read this; only the score's landing bonus does.

        /// <summary>A step counts as hand-flown up to this long after the last input: letting go to hold
        /// steady on target is still flying, one tap is still only about a second.</summary>
        public const double EngagedWindowSec = 1.0;
        /// <summary>The bonus needs at least this share of the burn hand-flown...</summary>
        public const double MinFlownShare = 0.30;
        /// <summary>...and at least this many seconds of it, so a burn of a few seconds is not won by one tap.</summary>
        public const double MinFlownSec = 2.0;
        /// <summary>...and a touchdown score of at least this (out of 100): GOOD LANDING is 60, GREAT 85. Above what a
        /// hands-off landing scores (60 to 75), so the bonus is for steering that made the landing better.</summary>
        public const int MinBonusPoints = 80;

        public static LandingSkillResult Score(RecoveryVerdict v, in RecoveryCraft craft)
        {
            var r = new LandingSkillResult();
            if (v == null || !v.Attempted) return r;
            if (v.Expendable || v.Cause != null) return r;
            if (!MissionScore.IsGood(v.GradeName)) return r;
            double vLeg = craft.VLeg;
            if (!(vLeg > FeatherMps)) vLeg = RecoveryModel.LightVLeg;
            double miss = Math.Abs(v.MissM);
            r.Landed = true;
            r.Accuracy = Points(miss, BullseyeM, AccuracyZeroM, AccuracyMax);
            r.Softness = Points(v.Sink, FeatherMps, vLeg, SoftnessMax);
            r.Upright = Points(v.TiltDeg, PlumbDeg, RecoverySim.TiltLimitDeg, UprightMax);
            r.Points = r.Accuracy + r.Softness + r.Upright;
            r.Bullseye = miss <= BullseyeM;
            r.Feather = v.Sink <= FeatherMps;
            // BY HAND is the bonus itself now, so the moment and the score agree.
            r.ByHand = v.FlownBonus;
            double burnProp = BurnStartProp(v);
            r.Clutch = burnProp > 0 && v.PropLeft >= 0 && v.PropLeft < ClutchShare * burnProp;
            if (r.Bullseye && r.Points >= 95) r.Headline = "BULLSEYE!";
            else if (r.Points >= 85) r.Headline = "GREAT LANDING";
            else if (r.Points >= 60) r.Headline = "GOOD LANDING";
            else r.Headline = "ON THE DECK";
            var sb = new StringBuilder();
            if (r.Bullseye && r.Headline != "BULLSEYE!") Add(sb, "BULLSEYE");
            if (r.Feather) Add(sb, "FEATHER TOUCH");
            if (r.Clutch) Add(sb, "CLUTCH");
            if (r.ByHand) Add(sb, "BY HAND");
            r.Moments = sb.ToString();
            return r;
        }

        /// <summary>The hand-flown share of the burn (0..1). 0 when the burn length is unknown.</summary>
        public static double FlownShare(RecoveryVerdict v)
        {
            if (v == null || !(v.BurnSec > 0) || !(v.HandFlownSec > 0)) return 0;
            double share = v.HandFlownSec / v.BurnSec;
            return share > 1 ? 1 : share;
        }

        /// <summary>Whether the burn earns MissionScore's hand-flown landing bonus: player input
        /// (<see cref="RecoveryVerdict.PlayerFlown"/>), at least <see cref="MinFlownShare"/> and <see cref="MinFlownSec"/>
        /// of the burn hand-flown, and a landed touchdown scoring at least <see cref="MinBonusPoints"/>.</summary>
        public static bool EarnsFlownBonus(RecoveryVerdict v, in RecoveryCraft craft)
        {
            if (v == null || !v.PlayerFlown) return false;
            if (v.HandFlownSec + 1e-9 < MinFlownSec || FlownShare(v) + 1e-9 < MinFlownShare) return false;
            var r = Score(v, craft);
            return r.Landed && r.Points >= MinBonusPoints;
        }

        /// <summary>Full points at or below <paramref name="full"/>, none at or past <paramref name="zero"/>, linear between.</summary>
        public static int Points(double value, double full, double zero, int max)
        {
            if (double.IsNaN(value)) return 0;
            if (value <= full) return max;
            if (value >= zero || !(zero > full)) return 0;
            return (int)Math.Floor(max * (1 - (value - full) / (zero - full)));
        }

        /// <summary>Propellant on board when the landing burn began, from the verdict's phase marks. 0 when unknown.</summary>
        public static double BurnStartProp(RecoveryVerdict v)
        {
            if (v?.Marks == null) return 0;
            for (int i = 0; i < v.Marks.Length; i++)
                if (v.Marks[i].Phase == RecoveryPhase.Landing) return v.Marks[i].Prop;
            return 0;
        }

        static void Add(StringBuilder sb, string s)
        {
            if (sb.Length > 0) sb.Append(" · ");
            sb.Append(s);
        }
    }
}
