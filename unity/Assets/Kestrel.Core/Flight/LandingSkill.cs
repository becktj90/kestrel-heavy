// Bullseye landing (fun review 2026-12): a 0-100 touchdown skill score and named moments for a
// planned Haven landing, read from the verdict RecoveryScore already judged. It never changes the
// grade, the medal, the cause or the mission score: those stay RecoveryScore's and data/landing.json's.
//
// Why it is a skill: the autopilot flies to the deck's charted centre and ignores the swell
// (LandingBurnTests.SwellDeck_MovesTheTouchdownMiss_ButKeepsTheGrade), so a hands-off burn lands soft
// but up to the swell amplitude off the moving deck. Steering with the swell (LandingCoach says which
// way) is what turns a safe landing into a bullseye.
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
        /// <summary>At or below this sink the touchdown is a feather (full softness). The autopilot tracks 0.8 m/s.</summary>
        public const double FeatherMps = 1.0;
        /// <summary>At or below this lean the stage is plumb (full upright points).</summary>
        public const double PlumbDeg = 1.0;
        /// <summary>Clutch: landed with less than this share of the landing-burn propellant left.</summary>
        public const double ClutchShare = 0.10;

        public const int AccuracyMax = 50, SoftnessMax = 30, UprightMax = 20;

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
            r.ByHand = v.PlayerFlown;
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
