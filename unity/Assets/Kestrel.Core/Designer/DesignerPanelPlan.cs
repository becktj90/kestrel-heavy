// Pure decisions behind the portrait build panel: the friendly header name, the speed headline, the warning rows
// with their Fix buttons, and the order "Fix all" works in. No UnityEngine and no new physics: every repair is still
// DesignerRepair.Fix, run by the panel. These helpers only decide what to show and what to try next.
using System;
using System.Collections.Generic;
using System.Globalization;
using Kestrel.Core.Flight;

namespace Kestrel.Core.Designer
{
    public enum SpeedState { Enough, Tight, Short }

    /// <summary>The one-line answer to "can this rocket do the trip?", with the numbers underneath.</summary>
    public sealed class SpeedHeadline
    {
        public SpeedState State;
        public string Text;
        public string Detail;
    }

    /// <summary>One warning row. <see cref="Risk"/> is the live risk the Fix button repairs; null means the row can only open its tab.</summary>
    public sealed class FixRow
    {
        public DesignerNotice Notice;
        public FlightRisk Risk;
        public bool Fixable => Risk != null;
    }

    public static class DesignerPanelPlan
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>The spare below this share of the need reads "Just enough" (the strip's Speed cell turns amber at 5%).</summary>
        public const double TightShare = 0.05;
        /// <summary>Fix all stops after this many repairs. A repair can move other numbers, so it re-reads the list each time.</summary>
        public const int MaxFixAllSteps = 6;

        // ---- header name ----

        /// <summary>
        /// A generated design id ("n5-200000-k6", "m1a-520", "b20-p646-m208-u50-s27") is not a name a player chose.
        /// Lowercase, no spaces, dashes between parts, and at least two parts with digits. "my-rocket-2" has one, so it stays.
        /// </summary>
        public static bool LooksLikeId(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            if (name.IndexOf(' ') >= 0) return false;
            int digitParts = 0, parts = 0;
            bool digit = false;
            foreach (char c in name)
            {
                if (c == '-')
                {
                    parts++;
                    if (digit) digitParts++;
                    digit = false;
                    continue;
                }
                if (c >= '0' && c <= '9') { digit = true; continue; }
                if ((c >= 'a' && c <= 'z') || c == '.' || c == '_') continue;
                return false;
            }
            parts++;
            if (digit) digitParts++;
            return parts >= 2 && digitParts >= 2;
        }

        /// <summary>
        /// The header name. A name the player chose is kept as is. A raw id becomes "KH-4 Weather Eye rocket" when the
        /// mission is known, else "Campaign rocket". <paramref name="missionIndex"/> is the mission's number (0 when unknown).
        /// </summary>
        public static string FriendlyTitle(string name, string missionName, int missionIndex)
        {
            if (!LooksLikeId(name)) return string.IsNullOrWhiteSpace(name) ? "Your rocket" : name.Trim();
            if (string.IsNullOrWhiteSpace(missionName)) return "Campaign rocket";
            string tag = missionIndex > 0 ? "KH-" + missionIndex.ToString(Inv) + " " : "";
            return tag + missionName.Trim() + " rocket";
        }

        // ---- speed headline ----

        public static SpeedHeadline Speed(double haveMps, double needMps)
        {
            string have = N0(haveMps), need = N0(needMps);
            string detail = "Have " + have + " m/s. Need " + need + " m/s.";
            if (haveMps + 1 < needMps)
                return new SpeedHeadline { State = SpeedState.Short, Text = "Not enough speed: " + N0(needMps - haveMps) + " m/s short", Detail = detail };
            double spare = Math.Max(0, haveMps - needMps);
            bool tight = needMps > 0 && spare < needMps * TightShare;
            return new SpeedHeadline
            {
                State = tight ? SpeedState.Tight : SpeedState.Enough,
                Text = (tight ? "Just enough speed: " : "Enough speed: ") + N0(spare) + " m/s to spare",
                Detail = detail,
            };
        }

        // ---- warning rows ----

        /// <summary>Same list as the pill (<see cref="DesignerNotices.Collect"/>), each row paired with the risk its Fix repairs.</summary>
        public static List<FixRow> Rows(IList<DesignerNotice> notices, IList<FlightRisk> risks)
        {
            var rows = new List<FixRow>();
            if (notices == null) return rows;
            for (int i = 0; i < notices.Count; i++)
            {
                var notice = notices[i];
                if (notice == null) continue;
                rows.Add(new FixRow { Notice = notice, Risk = RiskFor(notice, risks) });
            }
            return rows;
        }

        public static FlightRisk RiskFor(DesignerNotice notice, IList<FlightRisk> risks)
        {
            if (notice == null || risks == null) return null;
            string key = DesignerNotices.Key(notice.code);
            for (int i = 0; i < risks.Count; i++)
            {
                var risk = risks[i];
                if (risk != null && DesignerNotices.Key(risk.kind) == key) return risk;
            }
            return null;
        }

        public static int FixableCount(IList<FixRow> rows)
        {
            int n = 0;
            if (rows != null) for (int i = 0; i < rows.Count; i++) if (rows[i].Fixable) n++;
            return n;
        }

        /// <summary>"Fix all" shows when two or more rows have a repair. One row has its own Fix button.</summary>
        public static bool ShowFixAll(IList<FixRow> rows) => FixableCount(rows) >= 2;

        /// <summary>
        /// The next row Fix all repairs, or null when none is left. A speed or fuel shortfall goes first, because adding
        /// propellant changes the numbers the others read. Rows already tried this run are skipped so it cannot loop.
        /// </summary>
        public static FixRow NextFix(IList<FixRow> rows, ISet<string> tried)
        {
            if (rows == null) return null;
            FixRow first = null;
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                if (!row.Fixable) continue;
                string key = DesignerNotices.Key(row.Risk.kind);
                if (tried != null && tried.Contains(key)) continue;
                if (DesignerRepair.NeedsDeltaV(row.Risk.kind)) return row;
                if (first == null) first = row;
            }
            return first;
        }

        /// <summary>The line under the list after Fix all: what it did and what it left for the player.</summary>
        public static string FixAllNote(int repaired, int remaining)
        {
            if (repaired <= 0) return remaining > 0 ? "Fix all could not change this rocket. Open the tabs to fix it by hand." : "";
            string did = repaired == 1 ? "Fixed 1 thing." : "Fixed " + repaired.ToString(Inv) + " things.";
            if (remaining <= 0) return did + " Ready to check.";
            string left = remaining == 1 ? "1 is left for you." : remaining.ToString(Inv) + " are left for you.";
            return did + " " + left;
        }

        static string N0(double v) => Math.Round(v).ToString("N0", Inv);
    }
}
