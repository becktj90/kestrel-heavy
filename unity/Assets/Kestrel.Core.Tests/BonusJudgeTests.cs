// A5: the briefing's optional goals are judged on the result card, and each measured limit is a real choice: the
// mission's default rocket misses it and another Simple rocket that also passes the mission reaches it, on the live pad.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Kestrel.Core.Designer;
using Kestrel.Core.Flight;
using Kestrel.Core.Hangar;
using Kestrel.Core.Physics;
using Kestrel.Core.Vehicle;
using NUnit.Framework;

namespace Kestrel.Core.Tests
{
    public class BonusJudgeTests
    {
        static MissionBriefing Card(int index) => MissionBriefing.Load(Golden.Root, index, 0, 1);

        [Test]
        public void EveryCampaignBonus_CanBeJudged()
        {
            var full = new BonusFacts
            {
                PeakG = 3, MaxQKpa = 20, ApoKm = 200, PeriKm = 200, CostKc = 10000, Margin = 0.1, LandingMissM = 1,
                LandingGrade = "perfect", StrapOns = 2, StageTaps = new[] { StageTapGrade.Great },
            };
            for (int i = 1; i <= 20; i++)
            {
                var goals = Card(i).Bonuses;
                foreach (var g in goals) CollectionAssert.Contains(BonusJudge.Ids, g.Id, "KH-" + i);
                Assert.AreEqual(goals.Count, BonusJudge.Judge(goals, full).Count, "KH-" + i + ": no bonus goes unjudged");
            }
        }

        [Test]
        public void ABonus_NeverRepeatsWhatTheMissionAlreadyRequires()
        {
            foreach (var m in StarterFixture.Campaign.Missions)
                foreach (var g in Card(m.Index).Bonuses)
                {
                    if (g.Id == "land-booster") Assert.IsFalse(m.LandingRequired, m.Id);
                    if (!double.IsNaN(g.MaxG) && !double.IsNaN(m.MaxG)) Assert.Less(g.MaxG, m.MaxG, m.Id);
                    if (!double.IsNaN(g.MaxCostKc)) Assert.Less(g.MaxCostKc, m.BudgetKc, m.Id);
                    if (g.Id == "bullseye") Assert.AreEqual("barge", m.LandingMode, m.Id + ": Haven is the barge");
                }
        }

        [Test]
        public void MeasuredLimits_AreAChoice_NotAutomaticAndNotOutOfReach()
        {
            // KH-1 and KH-2 are the first flights: their gentle bonuses are meant to come easily.
            var missions = StarterFixture.Campaign.Missions.Where(m => m.Index > 2).ToList();
            foreach (var m in missions) StarterFixture.Rocket(m.Id);
            var fails = new string[missions.Count];
            Parallel.For(0, missions.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
            {
                var m = missions[i];
                var goals = Card(m.Index).Bonuses.Where(g => !double.IsNaN(g.MaxG) || !double.IsNaN(g.MaxQKpa)
                    || !double.IsNaN(g.MaxCostKc) || !double.IsNaN(g.RoundKm)).ToList();
                if (goals.Count == 0) return;
                var r = StarterFixture.Rocket(m.Id);
                var open = new HashSet<string>(goals.Select(g => g.Id));
                foreach (var hit in BonusJudge.Judge(goals, Fly(r, m, r.Default, false)))
                    if (hit.Hit) fails[i] += m.Id + ": the default already gets it: " + hit.Line + " ";
                foreach (var c in Grid(r))
                {
                    if (open.Count == 0) break;
                    var facts = Fly(r, m, c, true);
                    if (facts == null) continue;
                    foreach (var b in BonusJudge.Judge(goals, facts)) if (b.Hit) open.Remove(b.Id);
                }
                foreach (var id in open) fails[i] += m.Id + ": no Simple rocket reaches " + id + " ";
            });
            Assert.That(string.Join("\n", fails.Where(f => f != null)), Is.Empty);
        }

        static IEnumerable<StarterChoice> Grid(StarterRocket r)
        {
            foreach (var main in StarterRocket.MainOrder)
                foreach (int stages in SimpleDesigner.StageOrder)
                    foreach (var tank in SimpleDesigner.TankOrder)
                        yield return SimpleDesigner.With(r.Default.WithMain(main).WithStages(stages), tank);
        }

        static BonusFacts Fly(StarterRocket r, CampaignMission m, StarterChoice c, bool mustPass)
        {
            r.SetChoice(c);
            var v = r.Verdict();
            if (mustPass && (v == null || !v.Passes)) return null;
            var json = r.BuildDesign();
            var design = Design.FromJson(json);
            var sim = LivePadLoop.Fly(StarterFixture.Catalog, m, design, true);
            if (mustPass && (sim.failure != null || !LivePadLoop.Passes(StarterFixture.Catalog, m, design, sim))) return null;
            return new BonusFacts
            {
                PeakG = sim.maxG, MaxQKpa = sim.maxQ / 1000, ApoKm = MissionScore.FlownApoAltM(sim) / 1000, PeriKm = sim.orbit.periAlt / 1000,
                CostKc = StarterManufacturing.CostKc(StarterFixture.Catalog, json),
            };
        }

        [Test]
        public void TheCard_SaysHitOrMissed_WithTheNumber_OnlyOnAPass()
        {
            var ctx = new MissionContext { MissionId = "m10", Mode = MissionMode.Campaign };
            ctx.ApplyBriefing(Card(10));
            var facts = new FlightFacts { Passed = true, Bonus = new BonusFacts { PeakG = 3.62, CostKc = 43120 } };
            var pass = FlightDebrief.Compose(null, ctx, facts, null, 1, null);
            Assert.AreEqual("Bonus hit: Keep peak g under 4 (3.6 g).\nBonus missed: Build it for under 42,000 Kc (43,120 Kc).", pass.BonusLine);
            Assert.AreEqual(0, pass.RewardMinor, "a bonus pays nothing");
            facts.Passed = false;
            Assert.AreEqual("", FlightDebrief.Compose(null, ctx, facts, null, 1, null).BonusLine, "a miss explains the miss, not the extras");
        }

        [Test]
        public void ANearMiss_NeverPrintsTheLimitItself()
        {
            var g = new[] { new BonusGoal { Id = "peak-g", Label = "Keep peak g under 4", MaxG = 4 } };
            Assert.AreEqual("Bonus missed: Keep peak g under 4 (4.02 g).", BonusJudge.Judge(g, new BonusFacts { PeakG = 4.02 })[0].Line);
            Assert.AreEqual("Bonus hit: Keep peak g under 4 (3.97 g).", BonusJudge.Judge(g, new BonusFacts { PeakG = 3.97 })[0].Line);
            Assert.AreEqual("Bonus hit: Keep peak g under 4 (3.99 g).", BonusJudge.Judge(g, new BonusFacts { PeakG = 3.999 })[0].Line);
            var cost = new[] { new BonusGoal { Id = "cost", Label = "Build it for under 42,000 Kc", MaxCostKc = 42000 } };
            Assert.AreEqual("Bonus hit: Build it for under 42,000 Kc (41,999 Kc).", BonusJudge.Judge(cost, new BonusFacts { CostKc = 41999.6 })[0].Line);
            Assert.AreEqual("Bonus missed: Build it for under 42,000 Kc (42,000 Kc).", BonusJudge.Judge(cost, new BonusFacts { CostKc = 42000 })[0].Line);
            Assert.IsEmpty(BonusJudge.Judge(g, new BonusFacts()), "an unmeasured goal is not reported");
        }

        [Test]
        public void CleanStaging_NeedsEveryTap()
        {
            var g = new[] { new BonusGoal { Id = "clean-staging", Label = "x" } };
            bool Hit(params StageTapGrade[] taps) => BonusJudge.Judge(g, new BonusFacts { StageTaps = taps })[0].Hit;
            Assert.IsTrue(Hit(StageTapGrade.Great, StageTapGrade.Perfect));
            Assert.IsFalse(Hit(StageTapGrade.Great, StageTapGrade.Auto), "a stage that separated by itself was not timed");
            Assert.IsEmpty(BonusJudge.Judge(g, new BonusFacts { StageTaps = Array.Empty<StageTapGrade>() }));
        }
    }
}
