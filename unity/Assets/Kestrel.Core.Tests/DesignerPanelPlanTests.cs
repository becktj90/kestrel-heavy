// The build panel's decisions: friendly header name, speed headline, warning rows, Fix all order.
using System.Collections.Generic;
using Kestrel.Core.Designer;
using Kestrel.Core.Flight;
using NUnit.Framework;

namespace Kestrel.Core.Tests
{
    public class DesignerPanelPlanTests
    {
        static DesignerNotice Notice(string code, string text = "Words.") => new DesignerNotice { code = code, text = text, level = "amber", tab = "stages" };
        static FlightRisk Risk(string kind) => new FlightRisk { kind = kind, level = "amber", tab = "stages" };

        [TestCase("n5-200000-k6", true)]
        [TestCase("m1a-520", true)]
        [TestCase("h-n5-k8-23500-2500", true)]
        [TestCase("b20-p646-m208-u50-s27", true)]
        [TestCase("My rocket", false)]
        [TestCase("Weather Eye", false)]
        [TestCase("workhorse", false)]
        [TestCase("my-rocket-2", false)]
        [TestCase("Rocket 2", false)]
        [TestCase("", false)]
        [TestCase(null, false)]
        public void LooksLikeId_OnlyGeneratedIds(string name, bool expected) =>
            Assert.AreEqual(expected, DesignerPanelPlan.LooksLikeId(name), name);

        [Test]
        public void FriendlyTitle_KeepsPlayerNames_AndRewritesIds()
        {
            Assert.AreEqual("Moon Hopper", DesignerPanelPlan.FriendlyTitle("Moon Hopper", "Weather Eye", 4));
            Assert.AreEqual("KH-4 Weather Eye rocket", DesignerPanelPlan.FriendlyTitle("n5-200000-k6", "Weather Eye", 4));
            Assert.AreEqual("Weather Eye rocket", DesignerPanelPlan.FriendlyTitle("n5-200000-k6", "Weather Eye", 0));
            Assert.AreEqual("Campaign rocket", DesignerPanelPlan.FriendlyTitle("n5-200000-k6", null, 0));
            Assert.AreEqual("Your rocket", DesignerPanelPlan.FriendlyTitle("", "Weather Eye", 4));
            Assert.IsFalse(PlayerText.Leak(DesignerPanelPlan.FriendlyTitle("n5-200000-k6", "Weather Eye", 4)));
        }

        [Test]
        public void Speed_NamesTheState_AndKeepsTheNumbers()
        {
            var ok = DesignerPanelPlan.Speed(12802, 8704);
            Assert.AreEqual(SpeedState.Enough, ok.State);
            Assert.AreEqual("Enough speed: 4,098 m/s to spare", ok.Text);
            Assert.AreEqual("Have 12,802 m/s. Need 8,704 m/s.", ok.Detail);

            var tight = DesignerPanelPlan.Speed(9000, 8900);
            Assert.AreEqual(SpeedState.Tight, tight.State);
            StringAssert.StartsWith("Just enough speed", tight.Text);

            var shortfall = DesignerPanelPlan.Speed(8000, 9000);
            Assert.AreEqual(SpeedState.Short, shortfall.State);
            Assert.AreEqual("Not enough speed: 1,000 m/s short", shortfall.Text);

            // The same one-metre tolerance as the old budget line: 1 m/s under is still "enough".
            Assert.AreEqual(SpeedState.Tight, DesignerPanelPlan.Speed(8999.5, 9000).State);
            Assert.AreEqual(SpeedState.Enough, DesignerPanelPlan.Speed(500, 0).State);
            foreach (var h in new[] { ok, tight, shortfall }) Assert.IsFalse(PlayerText.Leak(h.Text + " " + h.Detail));
        }

        [Test]
        public void Rows_FollowTheNoticeList_AndPairEachWithItsRisk()
        {
            var notices = new List<DesignerNotice> { Notice("risk-overg"), Notice("advisory-x"), Notice("prop-depletion") };
            var risks = new List<FlightRisk> { Risk("prop-depletion"), Risk("overg") };
            var rows = DesignerPanelPlan.Rows(notices, risks);
            Assert.AreEqual(notices.Count, rows.Count, "one row per pill count");
            Assert.AreEqual(DesignerNotices.Chip(notices), ShownTextCount(rows.Count));
            Assert.IsTrue(rows[0].Fixable);
            Assert.IsFalse(rows[1].Fixable, "an advisory with no risk can only open its tab");
            Assert.IsTrue(rows[2].Fixable);
            Assert.AreEqual(2, DesignerPanelPlan.FixableCount(rows));
            Assert.IsTrue(DesignerPanelPlan.ShowFixAll(rows));
        }

        static string ShownTextCount(int n) => Kestrel.Core.Designer.ShownText.CountLabel(n);

        [Test]
        public void FixAll_NeedsTwoFixableRows()
        {
            var one = DesignerPanelPlan.Rows(new[] { Notice("overg") }, new[] { Risk("overg") });
            Assert.IsFalse(DesignerPanelPlan.ShowFixAll(one));
            Assert.IsFalse(DesignerPanelPlan.ShowFixAll(DesignerPanelPlan.Rows(null, null)));
        }

        [Test]
        public void NextFix_TakesSpeedFirst_ThenListOrder_AndNeverRepeats()
        {
            var notices = new[] { Notice("overg"), Notice("engine-overpressure"), Notice("prop-depletion") };
            var risks = new[] { Risk("overg"), Risk("engine-overpressure"), Risk("prop-depletion") };
            var rows = DesignerPanelPlan.Rows(notices, risks);
            var tried = new HashSet<string>();
            var first = DesignerPanelPlan.NextFix(rows, tried);
            Assert.AreEqual("prop-depletion", first.Risk.kind, "fuel shortfall changes the other numbers, so it goes first");
            tried.Add(DesignerNotices.Key(first.Risk.kind));
            Assert.AreEqual("overg", DesignerPanelPlan.NextFix(rows, tried).Risk.kind);
            tried.Add(DesignerNotices.Key("overg"));
            Assert.AreEqual("engine-overpressure", DesignerPanelPlan.NextFix(rows, tried).Risk.kind);
            tried.Add(DesignerNotices.Key("engine-overpressure"));
            Assert.IsNull(DesignerPanelPlan.NextFix(rows, tried));
        }

        [Test]
        public void NextFix_SkipsRowsWithoutARepair()
        {
            var rows = DesignerPanelPlan.Rows(new[] { Notice("advisory-x") }, new FlightRisk[0]);
            Assert.IsNull(DesignerPanelPlan.NextFix(rows, new HashSet<string>()));
        }

        [Test]
        public void FixAllNote_SaysWhatHappened()
        {
            Assert.AreEqual("Fixed 3 things. Ready to check.", DesignerPanelPlan.FixAllNote(3, 0));
            Assert.AreEqual("Fixed 1 thing. 1 is left for you.", DesignerPanelPlan.FixAllNote(1, 1));
            Assert.AreEqual("Fixed 2 things. 2 are left for you.", DesignerPanelPlan.FixAllNote(2, 2));
            StringAssert.Contains("could not change", DesignerPanelPlan.FixAllNote(0, 2));
            Assert.AreEqual("", DesignerPanelPlan.FixAllNote(0, 0));
        }
    }
}
