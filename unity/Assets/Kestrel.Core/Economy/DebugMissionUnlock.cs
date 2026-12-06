// QA-only campaign jump: parse -khStartMission / -khUnlockAll and clear the missions before the target
// the same way a real pass would (Career.Settle), so the bank and part unlocks match a played career.
// This file is pure and does nothing on its own. The only caller that reads the command line and writes
// the save is Kestrel.Game.Shell.DebugMissionUnlockBoot, which is compiled only under
// UNITY_EDITOR || DEVELOPMENT_BUILD || KH_DEBUG_UNLOCK (the Revyl simulator export), never in BuildIOS.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Kestrel.Core.Economy
{
    public static class DebugMissionUnlock
    {
        public const string StartArg = "-khStartMission", UnlockAllArg = "-khUnlockAll";
        /// <summary>Environment fallbacks. Unity's iOS player does not pass launch arguments to
        /// Environment.GetCommandLineArgs, but simulator launch environment variables do reach the process.</summary>
        public const string StartEnv = "KH_START_MISSION", UnlockAllEnv = "KH_UNLOCK_ALL";

        /// <summary>
        /// The command line plus the environment fallbacks as argument tokens:
        /// KH_START_MISSION=KH-17 adds "-khStartMission KH-17"; KH_UNLOCK_ALL=1 (or true/yes) adds "-khUnlockAll".
        /// </summary>
        public static IReadOnlyList<string> WithEnvironment(IReadOnlyList<string> args, Func<string, string> getEnv)
        {
            var list = new List<string>();
            if (args != null) list.AddRange(args);
            if (getEnv == null) return list;
            string start = getEnv(StartEnv);
            if (!string.IsNullOrWhiteSpace(start)) { list.Add(StartArg); list.Add(start.Trim()); }
            string all = getEnv(UnlockAllEnv);
            if (all != null)
            {
                string v = all.Trim();
                if (v == "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase) || string.Equals(v, "yes", StringComparison.OrdinalIgnoreCase))
                    list.Add(UnlockAllArg);
            }
            return list;
        }

        /// <summary>True when any token asks for a jump (cheap check before the save is touched).</summary>
        public static bool Asked(IReadOnlyList<string> args)
        {
            if (args == null) return false;
            foreach (var a in args)
                if (a != null && (a.StartsWith(StartArg, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(a, UnlockAllArg, StringComparison.OrdinalIgnoreCase))) return true;
            return false;
        }

        /// <summary>
        /// The mission index (1-based) the command line asks to open, or 0 for none.
        /// Accepts "-khStartMission KH-17", "-khStartMission=KH-17" (any case), a bare index "17", or the campaign id "m17".
        /// "-khUnlockAll" asks for the last mission. Unknown or out-of-range values are ignored. The highest request wins.
        /// </summary>
        public static int ParseTarget(IReadOnlyList<string> args, int missionCount)
        {
            if (args == null || missionCount < 1) return 0;
            int target = 0;
            for (int i = 0; i < args.Count; i++)
            {
                string a = args[i];
                if (string.IsNullOrEmpty(a)) continue;
                if (string.Equals(a, UnlockAllArg, StringComparison.OrdinalIgnoreCase))
                {
                    target = missionCount;
                    continue;
                }
                string value = null;
                if (string.Equals(a, StartArg, StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 < args.Count) value = args[++i];
                }
                else if (a.StartsWith(StartArg + "=", StringComparison.OrdinalIgnoreCase))
                    value = a.Substring(StartArg.Length + 1);
                else continue;
                if (TryParseMission(value, missionCount, out int index) && index > target) target = index;
            }
            return target;
        }

        /// <summary>"KH-17", "kh17", "17" or "m17" to 17 when it is within 1..missionCount.</summary>
        public static bool TryParseMission(string value, int missionCount, out int index)
        {
            index = 0;
            if (string.IsNullOrWhiteSpace(value)) return false;
            string s = value.Trim();
            if (s.StartsWith("KH", StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring(2);
                if (s.StartsWith("-")) s = s.Substring(1);
            }
            else if (s.StartsWith("m", StringComparison.OrdinalIgnoreCase)) s = s.Substring(1);
            if (s.Length == 0 || s[0] == '+' || s[0] == '-') return false;
            if (!int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out int n)) return false;
            if (n < 1 || n > missionCount) return false;
            index = n;
            return true;
        }

        /// <summary>
        /// Mission indices to settle as passes so <paramref name="target"/> is the open mission.
        /// Empty when the career already reached it (progress is never lowered) or the target is invalid.
        /// </summary>
        public static IReadOnlyList<int> Plan(int cleared, int target, int missionCount)
        {
            var list = new List<int>();
            if (target < 1 || target > missionCount) return list;
            int from = cleared < 0 ? 1 : cleared + 1;
            for (int i = from; i <= target - 1; i++) list.Add(i);
            return list;
        }

        /// <summary>
        /// Clear missions Cleared+1..target-1 on <paramref name="career"/> with a free passing flight each
        /// (Settle(i, pass:true, cost 0, no recovered hardware, no article)). Returns the indices that settled.
        /// Does not save; the caller owns the store.
        /// </summary>
        public static IReadOnlyList<int> Apply(Career career, int target)
        {
            var done = new List<int>();
            if (career == null || career.Campaign == null) return done;
            foreach (int i in Plan(career.Cleared, target, career.Campaign.Missions.Count))
            {
                var result = career.Settle(i, pass: true, costMinor: 0, recoveredHardwareMinor: 0, articleKey: null);
                if (!result.accepted) break;
                done.Add(i);
            }
            return done;
        }
    }
}
