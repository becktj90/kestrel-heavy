// Fun pass (Dec 2026): what the player sees right after a skill moment. Before this, a STAGE tap or the max-Q throttle was
// graded but the grade was only spoken (SkillCues) and turned up on the result card; on screen the prompt just vanished.
// Now each grade takes the webcast banner for a moment: a short title ("PERFECT STAGE!") and one line saying how close
// it was and what to try next ("1.1 s before burnout. Perfect is the last 0.6 s."). Times are the player's own timing on
// the flight clock, never a made-up physics number. Pure: the caller passes the wall clock.
using System;
using System.Globalization;

namespace Kestrel.Core.Flight
{
    public struct SkillToastLine
    {
        public string Title, Detail;
        /// <summary>The moment earned its skill check (green banner); false reads as a near miss or a tip.</summary>
        public bool Hit;
        public bool Empty => string.IsNullOrEmpty(Title);
    }

    public static class SkillToastText
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        static string S(double seconds) => Math.Max(0, seconds).ToString("0.0", Inv) + " s";

        /// <summary>A STAGE grade. <paramref name="burnLeftS"/> is the burn left at the tap (NaN for Auto).</summary>
        public static SkillToastLine Stage(StageTapGrade g, double burnLeftS, bool reduced)
        {
            string left = double.IsNaN(burnLeftS) ? "" : S(burnLeftS);
            switch (g)
            {
                case StageTapGrade.Perfect:
                    return new SkillToastLine { Title = "PERFECT STAGE!", Detail = left + " before burnout. Hot-staged.", Hit = true };
                case StageTapGrade.Great:
                    return new SkillToastLine { Title = "GREAT STAGE", Detail = left + " before burnout. Hot-staged.", Hit = true };
                case StageTapGrade.Good:
                    return new SkillToastLine { Title = "GOOD STAGE", Detail = left + " before burnout. Great is the last " + S(StagingWindow.Great(reduced)) + "." };
                case StageTapGrade.Early:
                    return new SkillToastLine { Title = "STAGED TOO EARLY", Detail = left + " of burn thrown away. Wait for the green." };
                case StageTapGrade.Auto:
                    return new SkillToastLine { Title = "STAGED BY ITSELF", Detail = "Tap STAGE as the tank runs dry for a bonus." };
                default:
                    return default;
            }
        }

        /// <summary>A finished max-Q prompt. <paramref name="upAfterS"/>: seconds after max-Q passed that the throttle came back up.</summary>
        public static SkillToastLine MaxQ(MaxQGrade g, double upAfterS)
        {
            switch (g)
            {
                case MaxQGrade.Perfect:
                    return new SkillToastLine { Title = "PERFECT MAX-Q!", Detail = "Back to full power " + S(upAfterS) + " after the peak.", Hit = true };
                case MaxQGrade.Good:
                    return new SkillToastLine { Title = "GOOD MAX-Q", Detail = "Back up " + S(upAfterS) + " after the peak. Faster is Perfect.", Hit = true };
                case MaxQGrade.Late:
                    return new SkillToastLine { Title = "MAX-Q: LATE", Detail = "Throttle down before the peak, up right after." };
                case MaxQGrade.Early:
                    return new SkillToastLine { Title = "MAX-Q: UP TOO SOON", Detail = "Hold it down until the air load falls." };
                case MaxQGrade.Ignored:
                    return new SkillToastLine { Title = "MAX-Q PASSED", Detail = "No throttle-down. Ease off next time." };
                default:
                    return default;
            }
        }

        /// <summary>The clamp release. <paramref name="afterFullS"/>: seconds after full thrust the clamps let go.</summary>
        public static SkillToastLine Liftoff(LiftoffGrade g, double afterFullS)
        {
            switch (g)
            {
                case LiftoffGrade.Perfect:
                    return new SkillToastLine { Title = "CLEAN RELEASE!", Detail = "Let go " + S(afterFullS) + " after full thrust.", Hit = true };
                case LiftoffGrade.Good:
                    return new SkillToastLine { Title = "GOOD RELEASE", Detail = "Let go " + S(afterFullS) + " after full thrust.", Hit = true };
                case LiftoffGrade.Early:
                    return new SkillToastLine { Title = "HELD FOR THRUST", Detail = "Tapped before full thrust. Wait for the green." };
                case LiftoffGrade.Auto:
                    return new SkillToastLine { Title = "AUTO RELEASE", Detail = "Tap RELEASE at full thrust next time." };
                default:
                    return default;
            }
        }

        /// <summary>The transfer / departure burn cutoff. <paramref name="shortMps"/>: Δv still to go at the cut.</summary>
        public static SkillToastLine Cutoff(StageTapGrade g, double shortMps)
        {
            string trim = DepartureBurnText.Whole(Math.Max(0, shortMps)) + " m/s short. A trim burn adds it.";
            switch (g)
            {
                case StageTapGrade.Perfect: return new SkillToastLine { Title = "PERFECT CUTOFF!", Detail = trim, Hit = true };
                case StageTapGrade.Great: return new SkillToastLine { Title = "GREAT CUTOFF", Detail = trim, Hit = true };
                case StageTapGrade.Good: return new SkillToastLine { Title = "GOOD CUTOFF", Detail = trim };
                case StageTapGrade.Early: return new SkillToastLine { Title = "CUT OFF EARLY", Detail = trim };
                case StageTapGrade.Auto: return new SkillToastLine { Title = "GUIDANCE CUT OFF", Detail = "Tap CUT OFF just before the target." };
                default: return default;
            }
        }
    }

    /// <summary>
    /// Watches the director for new grades and holds each toast on the banner for <see cref="HoldS"/> wall seconds. One
    /// toast at a time; a newer grade replaces an older one. Reset per flight.
    /// </summary>
    public sealed class SkillToasts
    {
        public const double HoldS = 2.4;

        AscentDirector seen;
        int stageSerial, maxQSerial;
        SkillToastLine current;
        double until = double.NegativeInfinity;

        public void Reset()
        {
            seen = null;
            current = default;
            until = double.NegativeInfinity;
        }

        public void Push(SkillToastLine line, double wallNow)
        {
            if (line.Empty) return;
            current = line;
            until = wallNow + HoldS;
        }

        /// <summary>Picks up a STAGE grade or a finished max-Q prompt since the last call.</summary>
        public void Watch(AscentDirector d, double wallNow)
        {
            if (d == null) return;
            if (!ReferenceEquals(d, seen))
            {
                seen = d;
                stageSerial = d.StageSerial;
                maxQSerial = d.MaxQ.Serial;
                return;
            }
            if (d.StageSerial != stageSerial)
            {
                stageSerial = d.StageSerial;
                Push(SkillToastText.Stage(d.LastStageGrade, d.LastStageBurnLeftS, d.ReduceMotion), wallNow);
            }
            var q = d.MaxQ;
            if (q.Serial != maxQSerial)
            {
                maxQSerial = q.Serial;
                if (q.Phase == MaxQPhase.Done && q.Offered) Push(SkillToastText.MaxQ(q.Grade, q.UpAfterS), wallNow);
            }
        }

        public bool TryCurrent(double wallNow, out SkillToastLine line)
        {
            line = current;
            return !current.Empty && wallNow < until;
        }
    }
}
