// The briefing's optional goals, judged on the flown flight. Before this a bonus was read out on the briefing card and
// never mentioned again. A bonus pays nothing and never gates a mission, a star or a medal.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Kestrel.Core.Flight
{
    /// <summary>What a bonus is judged on. NaN or null means the flight did not measure it, so the bonus is not reported.</summary>
    public sealed class BonusFacts
    {
        public double PeakG = double.NaN, MaxQKpa = double.NaN, ApoKm = double.NaN, PeriKm = double.NaN;
        public double CostKc = double.NaN, Margin = double.NaN, LandingMissM = double.NaN;
        public string LandingGrade;
        public int? StrapOns;
        public StageTapGrade[] StageTaps;
    }

    public sealed class BonusResult
    {
        public string Id, Label;
        public bool Hit;
        /// <summary>The flown number, such as "3.8 g". Empty when the goal has none.</summary>
        public string Flown = "";
        public string Line => (Hit ? "Bonus hit: " : "Bonus missed: ") + Label + (Flown.Length > 0 ? " (" + Flown + ")." : ".");
    }

    public static class BonusJudge
    {
        /// <summary>Every id a mission may use. A test keeps data/campaign.json inside this list, so no bonus goes unjudged.</summary>
        public static readonly IReadOnlyList<string> Ids = new[]
        {
            "soft-ride", "peak-g", "air-load", "round", "cost", "karman", "margin", "land-booster", "perfect-pad", "bullseye",
            "strap-ons", "clean-staging",
        };

        public static List<BonusResult> Judge(IReadOnlyList<BonusGoal> goals, BonusFacts f)
        {
            var list = new List<BonusResult>();
            if (goals == null || f == null) return list;
            for (int i = 0; i < goals.Count; i++)
            {
                var g = goals[i];
                if (g == null || string.IsNullOrEmpty(g.Id) || string.IsNullOrEmpty(g.Label)) continue;
                var hit = One(g, f, out string flown);
                if (hit.HasValue) list.Add(new BonusResult { Id = g.Id, Label = g.Label, Hit = hit.Value, Flown = flown });
            }
            return list;
        }

        static bool? One(BonusGoal g, BonusFacts f, out string flown)
        {
            flown = "";
            switch (g.Id)
            {
                case "soft-ride":
                case "peak-g": return Under(f.PeakG, g.MaxG, "0.0", " g", out flown);
                case "air-load": return Under(f.MaxQKpa, g.MaxQKpa, "0.0", " kPa", out flown);
                case "round": return Under(f.ApoKm - f.PeriKm, g.RoundKm, "0.0", " km", out flown);
                case "cost": return Under(f.CostKc, g.MaxCostKc, "#,0", " Kc", out flown);
                case "karman":
                    if (double.IsNaN(f.ApoKm)) return null;
                    flown = Text(f.ApoKm, "0.0") + " km";
                    return f.ApoKm >= 100;
                case "margin": return double.IsNaN(f.Margin) ? (bool?)null : f.Margin >= 0;
                case "land-booster": return MissionScore.IsGood(f.LandingGrade);
                case "perfect-pad": return MissionScore.IsPerfect(f.LandingGrade);
                case "bullseye":
                    if (double.IsNaN(f.LandingMissM)) return null;
                    flown = Text(f.LandingMissM, "0.0") + " m off";
                    return f.LandingMissM <= LandingSkill.BullseyeM;
                case "strap-ons": return f.StrapOns.HasValue ? f.StrapOns.Value > 0 : (bool?)null;
                case "clean-staging":
                    if (f.StageTaps == null || f.StageTaps.Length == 0) return null;
                    foreach (var tap in f.StageTaps) if (!StagingWindow.Skilled(tap)) return false;
                    return true;
            }
            return null;
        }

        static bool? Under(double value, double limit, string format, string unit, out string flown)
        {
            flown = "";
            if (double.IsNaN(value) || double.IsNaN(limit)) return null;
            bool hit = value < limit;
            // A near miss must not print the limit itself: "under 4 (4.0 g)" would read as a wrong verdict.
            string text = Text(value, format);
            if (value != limit && text == Text(limit, format))
                text = format == "0.0" ? Text(hit ? Math.Floor(value * 100) / 100 : value, "0.00") : Text(hit ? Math.Ceiling(value) - 1 : Math.Ceiling(value), format);
            flown = text + unit;
            return hit;
        }

        static string Text(double v, string format) => v.ToString(format, CultureInfo.InvariantCulture);
    }
}
