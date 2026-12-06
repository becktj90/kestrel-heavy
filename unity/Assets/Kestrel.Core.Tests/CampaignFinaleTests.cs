// Playtest KH-20 (2026-12-05): the last pass card showed two "Missions" buttons (Next fell back to the list label, and the
// Missions exit was still there). The finale is a short campaign-complete beat with ONE primary exit.
using System.IO;
using Kestrel.Core.Flight;
using NUnit.Framework;

namespace Kestrel.Core.Tests
{
    public class CampaignFinaleTests
    {
        static Campaign Load() => Campaign.Load(Golden.Root);

        [Test]
        public void OnlyAPassOfTheLastCampaignMission_IsTheFinale()
        {
            var c = Load();
            var last = c.Missions[c.Missions.Count - 1];
            Assert.IsTrue(ReportRoutes.IsFinale(c, MissionContext.FromCampaign(c, last.Id), true));
            Assert.IsFalse(ReportRoutes.IsFinale(c, MissionContext.FromCampaign(c, last.Id), false), "a miss retries");
            Assert.IsFalse(ReportRoutes.IsFinale(c, MissionContext.FromCampaign(c, c.Missions[0].Id), true), "KH-1 has a next");
            Assert.IsFalse(ReportRoutes.IsFinale(c, MissionContext.FromCampaign(c, c.Missions[c.Missions.Count - 2].Id), true));
            Assert.IsFalse(ReportRoutes.IsFinale(c, MissionContext.Free(), true), "free build");
            Assert.IsFalse(ReportRoutes.IsFinale(null, MissionContext.FromCampaign(c, last.Id), true));
            Assert.IsFalse(ReportRoutes.IsFinale(c, null, true));
        }

        [Test]
        public void FinaleCopy_IsShort_AndNamesTheCount()
        {
            Assert.AreEqual("CAMPAIGN COMPLETE", ReportRoutes.FinaleHero);
            StringAssert.StartsWith("All 20 missions flown.", ReportRoutes.FinaleLine(20));
            Assert.Less(ReportRoutes.FinaleLine(20).Length, 60);
            Assert.AreEqual("Home", ReportRoutes.HomeLabel);
        }

        [Test]
        public void FinaleCard_DropsNextAndMissions_AndMakesHomeThePrimary()
        {
            string root = Kestrel.Core.Data.Catalog.FindRepoRoot(Directory.GetCurrentDirectory());
            string nm = File.ReadAllText(Path.Combine(root, "unity/Assets/Kestrel.Slice/Runtime/Report/NextMission.cs"));
            int fin = nm.IndexOf("if (IsFinale(passed))", System.StringComparison.Ordinal);
            int ret = nm.IndexOf("return;", fin, System.StringComparison.Ordinal);
            int next = nm.IndexOf("\"report-next\"", System.StringComparison.Ordinal);
            Assert.Greater(fin, 0);
            Assert.Less(ret, next, "the finale returns before Next and the Missions row are added");
            string block = nm.Substring(fin, ret - fin);
            StringAssert.Contains("FinaleHomeId", block);
            StringAssert.DoesNotContain("Missions", block);
            string chrome = File.ReadAllText(Path.Combine(root, "unity/Assets/Kestrel.Slice/Runtime/Report/ReportCardChrome.cs"));
            StringAssert.Contains("name == NextMission.FinaleHomeId ? \"primary\"", chrome);
        }
    }
}
