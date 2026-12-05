// QA-only: "-khStartMission KH-17" / "-khUnlockAll" (or env KH_START_MISSION=KH-17 / KH_UNLOCK_ALL=1) jump a fresh career to a campaign mission so a
// Revyl cloud simulator session (fresh install, 1 h cap) can reach KH-17..KH-20 without replaying KH-1..16.
// Compiled only in the editor, development players, and the Revyl simulator export (BuildScript.BuildIOSSimulator
// adds KH_DEBUG_UNLOCK for that one build). The App Store / TestFlight export (BuildIOS) has none of these defines,
// so this file is empty there and the command line is never read for it.
#if UNITY_EDITOR || DEVELOPMENT_BUILD || KH_DEBUG_UNLOCK
using System;
using System.IO;
using Kestrel.Core.Economy;
using Kestrel.Core.Hangar;
using Kestrel.Core.Save;
using Kestrel.Game.MissionSelect;
using UnityEngine;

namespace Kestrel.Game.Shell
{
    static class DebugMissionUnlockBoot
    {
        static bool ran;

        // BeforeSceneLoad: Home and Mission Select read the save only after the first scene loads.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Boot()
        {
            if (ran || !Application.isPlaying) return;
            ran = true;
            try { Run(); }
            catch (Exception e) { Debug.LogWarning("[Kestrel] debug unlock skipped: " + e.Message); }
        }

        static void Run()
        {
            // iOS players do not forward launch arguments to GetCommandLineArgs, so the env vars
            // (KH_START_MISSION / KH_UNLOCK_ALL, e.g. Revyl --launch-env) are read as well.
            var args = DebugMissionUnlock.WithEnvironment(Environment.GetCommandLineArgs(), Environment.GetEnvironmentVariable);
            if (!DebugMissionUnlock.Asked(args)) return;

            var campaign = ScreenStub.LoadCampaign();
            if (campaign == null) { Debug.Log("[Kestrel] debug unlock: no campaign, nothing done"); return; }
            int target = DebugMissionUnlock.ParseTarget(args, campaign.Missions.Count);
            if (target < 1) { Debug.Log("[Kestrel] debug unlock: no valid mission in " + string.Join(" ", args) + ", nothing done"); return; }
            var mission = campaign.Mission(target);

            // Same store and directory the game uses; also attaches the credits wallet to the career load.
            CreditsPlay.Boot();
            NativeStore store = CreditsPlay.Store;
            if (store == null)
            {
                Directory.CreateDirectory(CreditsPlay.SaveDir());
                store = new NativeStore(CreditsPlay.SaveDir(), () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), () => 0.5);
            }
            var career = CareerStore.Load(store, campaign, MinorPerKc());
            int before = career.Career.Cleared;
            var cleared = DebugMissionUnlock.Apply(career.Career, target);
            if (cleared.Count == 0)
            {
                Debug.Log($"[Kestrel] debug unlock: KH-{target} requested, career already at Cleared={before}; nothing changed");
                return;
            }
            career.Save();
            // Credits: the same per-mission clear + first-clear award a real pass pays (no medals).
            if (career.Wallet != null)
                foreach (int i in cleared)
                {
                    var row = campaign.Mission(i);
                    if (row != null) career.Wallet.Award(row.Id, i, true, null);
                }
            if (mission != null)
            {
                // Point resume at the target, as Settings → Restart career does for KH-1.
                try { new DesignLibrary(store).RebindResumeMission(mission.Id); }
                catch (Exception e) { Debug.LogWarning("[Kestrel] debug unlock: resume rebind skipped: " + e.Message); }
                try { career.NoteMission(mission.Id); }
                catch (Exception e) { Debug.LogWarning("[Kestrel] debug unlock: lastMissionId skipped: " + e.Message); }
            }
            Debug.Log($"[Kestrel] debug unlock: KH-{target} open, cleared KH-{cleared[0]}..KH-{cleared[cleared.Count - 1]} (Cleared {before} -> {career.Career.Cleared}), bank {career.Career.BankMinor} minor, unlocks {career.Career.Unlocks.Count}, credits {(career.Wallet != null ? career.Wallet.Balance.ToString() : "n/a")}");
        }

        /// <summary>minorPerKc from data/campaign.json (repo in the editor, Resources copy on device), as ScreenStub does.</summary>
        static long MinorPerKc()
        {
            long minor = MissionMapCopy.MinorPerKcFallback;
            try
            {
                string root = ScreenStub.RepoRoot();
                if (!string.IsNullOrEmpty(root))
                {
                    string path = Path.Combine(root, "data", "campaign.json");
                    if (File.Exists(path)) minor = MissionMapText.MinorPerKc(File.ReadAllText(path));
                }
                else
                {
                    var asset = Resources.Load<TextAsset>("KestrelData/campaign");
                    if (asset != null) minor = MissionMapText.MinorPerKc(asset.text);
                }
            }
            catch (Exception) { minor = MissionMapCopy.MinorPerKcFallback; }
            return minor < 1 ? MissionMapCopy.MinorPerKcFallback : minor;
        }
    }
}
#endif
