// Continue from Home: the draft first, then the newest saved rocket, then Design first.
using System;
using System.IO;
using Kestrel.Core.Flight;
using Kestrel.Core.Hangar;
using Kestrel.Core.Json;
using Kestrel.Core.Save;
using UnityEngine;

namespace Kestrel.Game.Shell
{
    public static class ResumeActions
    {
        public static bool HasContinue()
        {
            bool draft = false;
            int designs = 0;
            string dir = CreditsPlay.SaveDir();
            if (Directory.Exists(dir))
            {
                try
                {
                    var library = new DesignLibrary(Open(dir));
                    draft = library.HasDraft();
                    designs = library.Count;
                }
                catch (Exception) { }
            }
            return ResumeOffer.Show(draft, designs, ScreenStub.ClearedCount());
        }

        /// <summary>The rocket CONTINUE opens and the mission it carries: the draft, else the newest save; the draft's
        /// mission, else the career's last mission. One choice for <see cref="Open"/> and <see cref="Caption"/>.</summary>
        static JsonObject Pick(out string missionId, out string name, out bool fromDraft)
        {
            JsonObject design = null;
            missionId = null;
            name = null;
            fromDraft = false;
            string dir = CreditsPlay.SaveDir();
            if (!Directory.Exists(dir)) return null;
            try
            {
                var store = Open(dir);
                var library = new DesignLibrary(store);
                design = library.LoadDraft(out missionId, out name);
                fromDraft = design != null;
                if (design == null)
                {
                    var list = library.List();
                    if (list.Count > 0)
                    {
                        design = library.Load(list[0].id);
                        name = list[0].name;
                    }
                }
                if (string.IsNullOrEmpty(missionId))
                {
                    var progress = store.GetProgress();
                    missionId = progress != null ? progress.Str("lastMissionId") : null;
                }
                if (design != null && string.IsNullOrEmpty(name)) name = design.Str("name");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Kestrel] continue: " + e.Message);
                design = null;
            }
            return design;
        }

        /// <summary>CONTINUE's sub-line: what <see cref="Open"/> will open (ResumeOffer.Caption). Null with nothing saved.</summary>
        public static string Caption()
        {
            try
            {
                var design = Pick(out var missionId, out var name, out var fromDraft);
                if (design == null) return null;
                var mission = ResumeMission(ScreenStub.LoadCampaign(), missionId, out var movedOn);
                string line = mission != null && !string.IsNullOrEmpty(mission.Name) ? MissionContext.LabelFor(mission.Index) + " \u00B7 " + mission.Name : null;
                // Moved on to the next mission: the saved rocket's name is not what opens, so the line names the mission.
                return ResumeOffer.Caption(fromDraft || movedOn, line, name);
            }
            catch (Exception) { return null; }
        }

        /// <summary>The mission CONTINUE carries (HomeRoutes.ContinueMission), the same for the caption and <see cref="Open"/>.</summary>
        static CampaignMission ResumeMission(Campaign campaign, string missionId, out bool movedOn)
            => HomeRoutes.ContinueMission(campaign, missionId, ScreenStub.ClearedCount(), out movedOn);

        /// <summary>Arm the pad with the rocket to resume and open the designer. A fresh career uses Design first.
        /// A saved mission already passed opens the next mission with its starter.</summary>
        public static RouteResult Open()
        {
            var design = Pick(out var missionId, out _, out _);
            if (design == null)
                return HomeRoutes.DesignFirst(ScreenStub.LoadCampaign(), ScreenStub.ClearedCount(), ScreenStub.LoadCatalog(), ScreenStub.LoadHangar()?.templates);

            var campaign = ScreenStub.LoadCampaign();
            var mission = ResumeMission(campaign, missionId, out var movedOn);
            var ctx = mission != null ? MissionContext.FromMission(campaign, mission) : null;
            if (ctx != null && movedOn)
            {
                // No starter for the next mission: the saved rocket still opens on it.
                var choice = HomeAutoBuild.Choose(ScreenStub.LoadCatalog(), ScreenStub.LoadHangar()?.templates, mission);
                if (choice != null && choice.Design != null)
                {
                    design = choice.Design;
                    ctx.VehicleLine = choice.VehicleLine;
                    ctx.ReachLine = choice.ReachLine;
                    ctx.AutoPad = false;
                }
            }
            PadHandoff.Arm(design, false, true);
            if (ctx != null)
            {
                GameSession.Carry(ctx);
                return new RouteResult(SessionScreens.Design, SessionScreens.None, ctx);
            }
            GameSession.Clear();
            return new RouteResult(SessionScreens.Design, SessionScreens.None, null);
        }

        /// <summary>The career bank in whole Kc, the one the report card prints (HomeRecord.BankKc). 0 on a fresh career.</summary>
        public static long BankKc() => ScreenStub.CareerBankKc();

        static NativeStore Open(string dir)
            => new NativeStore(dir, () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), () => 0.5);
    }
}
