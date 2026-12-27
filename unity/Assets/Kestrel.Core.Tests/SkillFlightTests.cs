// Fun upgrades (Dec 2026): skill stars, tap-to-stage and the max-Q throttle. The default design flown hands-off earns
// exactly one star; the same design flown with good taps earns three (or the most its fuel allows); the STAGE window and
// the max-Q call grade honestly; a player who never taps is never stuck.
using System;
using System.Collections.Generic;
using System.Globalization;
using Kestrel.Core.Data;
using Kestrel.Core.Economy;
using Kestrel.Core.Flight;
using Kestrel.Core.Hangar;
using Kestrel.Core.Physics;
using Kestrel.Core.Vehicle;
using NUnit.Framework;

namespace Kestrel.Core.Tests
{
    public class SkillFlightTests
    {
        static Catalog catalog;
        static HangarData hangar;
        static Campaign campaign;

        [OneTimeSetUp]
        public void Load()
        {
            catalog = Catalog.LoadFromRepo(Golden.Root);
            hangar = HangarData.LoadFromRepo(Golden.Root);
            campaign = Campaign.Load(Golden.Root);
        }

        // ---------- pilots ----------

        /// <summary>A skilled player: STAGE in the Great/Perfect zone, throttle down when max-Q is called, back up as soon
        /// as the peak has passed.</summary>
        static void Skilled(AscentDirector d, AscentSim sim)
        {
            if (d.StagingOpen && StagingWindow.Skilled(StagingWindow.Grade(sim.StageBurnLeftS, d.ReduceMotion)))
                d.Choose(AscentCall.Staging, true);
            var q = d.MaxQ;
            if (q.Phase == MaxQPhase.Rising && !q.Down) d.Choose(AscentCall.MaxQ, true);
            else if (q.Phase == MaxQPhase.Through && q.Down) d.Choose(AscentCall.MaxQ, true);
            foreach (var p in d.OpenPrompts())
                if (p.Call != AscentCall.Staging && p.Call != AscentCall.MaxQ && p.Marker >= 0.3)
                {
                    // The call made by hand, just before Auto-assist would (the same choice it makes: no pitch nudge).
                    if (p.Call == AscentCall.Pitch) d.ChooseAlternate(p.Call); else d.ChoosePrimary(p.Call);
                }
        }

        /// <summary>Taps STAGE the moment it appears (too early).</summary>
        static void Eager(AscentDirector d, AscentSim sim)
        {
            if (d.StagingOpen) d.Choose(AscentCall.Staging, true);
        }

        static CampaignMission Mission(int index) => campaign.Mission(index);

        static Design DefaultDesign(CampaignMission mission)
            => Design.FromJson(HomeAutoBuild.Choose(catalog, hangar.templates, mission).Design);

        static CampaignFlight Fly(int index, Action<AscentDirector, AscentSim> pilot)
        {
            var mission = Mission(index);
            return FlightBatch.Fly(catalog, mission, DefaultDesign(mission), campaign.Seeds[0], pilot);
        }

        /// <summary>Stars for a batch flight, as the card scores them. A skilled pilot also steers the landing onto the
        /// bullseye (the #592 coach); the batch's autopilot landing is never by hand.</summary>
        static SkillStarResult Stars(CampaignMission mission, CampaignFlight f, bool steeredBullseye)
        {
            var skill = f.skill ?? new SkillFlight();
            return SkillStars.Evaluate(new SkillStarInputs
            {
                Passed = f.passed,
                Skill = skill,
                LandingApplies = mission.LandingRequired,
                LandingGrade = steeredBullseye && MissionScore.IsGood(f.landingGrade) ? "perfect" : f.landingGrade,
                LandingMissM = steeredBullseye ? 1.0 : f.landingMissM,
                LandingByHand = steeredBullseye,
                FuelSpare = skill.Hop ? double.NaN : skill.FinalPropLeft,
            });
        }

        // ---------- star rules ----------

        static SkillFlight Flight(StageTapGrade[] stages, MaxQGrade q, double fuel)
            => new SkillFlight { Stages = stages, MaxQOffered = q != MaxQGrade.None, MaxQ = q, FinalPropLeft = fuel };

        static int StarsOf(SkillFlight s, bool passed = true, bool landing = false, bool byHand = false, double missM = double.NaN, string grade = null)
            => SkillStars.Evaluate(new SkillStarInputs
            {
                Passed = passed, Skill = s, LandingApplies = landing, LandingByHand = byHand, LandingMissM = missM, LandingGrade = grade,
                FuelSpare = s.Hop ? double.NaN : s.FinalPropLeft,
            }).Stars;

        [Test]
        public void Rules_OneStarForAPass_NoneForAFailOrTest()
        {
            var auto = Flight(new[] { StageTapGrade.Auto }, MaxQGrade.Ignored, 0.30);
            Assert.AreEqual(1, StarsOf(auto));
            Assert.AreEqual(0, StarsOf(auto, passed: false));
            var r = SkillStars.Evaluate(new SkillStarInputs { Passed = true, TestFlight = true, Skill = auto });
            Assert.AreEqual(0, r.Stars, "a test flight earns no stars");
        }

        [Test]
        public void Rules_TwoStarsAtHalfTheChecks_ThreeNeedsAllPlusFuel()
        {
            Assert.AreEqual(2, StarsOf(Flight(new[] { StageTapGrade.Perfect }, MaxQGrade.Ignored, 0.30)), "1 of 2");
            Assert.AreEqual(3, StarsOf(Flight(new[] { StageTapGrade.Perfect }, MaxQGrade.Good, 0.30)), "2 of 2 + fuel");
            Assert.AreEqual(2, StarsOf(Flight(new[] { StageTapGrade.Great }, MaxQGrade.Perfect, 0.02)), "all hit but under 5% fuel");
            Assert.AreEqual(1, StarsOf(Flight(new[] { StageTapGrade.Good }, MaxQGrade.Late, 0.30)), "Good taps and a late throttle miss");
            Assert.AreEqual(2, StarsOf(Flight(new[] { StageTapGrade.Perfect, StageTapGrade.Early }, MaxQGrade.Perfect, 0.30)),
                "one early tap misses staging: 1 of 2");
            Assert.AreEqual(1, StarsOf(Flight(new[] { StageTapGrade.Perfect }, MaxQGrade.Ignored, 0.30), landing: true),
                "1 of 3 is under half");
            Assert.AreEqual(3, StarsOf(Flight(new[] { StageTapGrade.Perfect }, MaxQGrade.Good, 0.30), landing: true, byHand: true, missM: 1.5, grade: "good"));
            Assert.AreEqual(2, StarsOf(Flight(new[] { StageTapGrade.Perfect }, MaxQGrade.Good, 0.30), landing: true, byHand: false, missM: 0.5, grade: "perfect"),
                "an autopilot bullseye is not a skill hit");
        }

        [Test]
        public void Rules_AHopHasNoFuelCheck_AndAFlightWithNoMomentsStaysAtOne()
        {
            var hop = Flight(new[] { StageTapGrade.Perfect }, MaxQGrade.None, 0.0);
            hop.Hop = true;
            Assert.AreEqual(3, StarsOf(hop));
            Assert.AreEqual(1, StarsOf(Flight(Array.Empty<StageTapGrade>(), MaxQGrade.None, 0.4)), "no skill moments: the pass star only");
        }

        [Test]
        public void Rules_TheCardSaysWhyEachStarWasEarnedOrMissed()
        {
            var r = SkillStars.Evaluate(new SkillStarInputs { Passed = true, Skill = Flight(new[] { StageTapGrade.Perfect }, MaxQGrade.Ignored, 0.02), FuelSpare = 0.02 });
            Assert.AreEqual(2, r.Stars);
            StringAssert.StartsWith("2 stars: 1 of 2 skill checks.", r.Line);
            StringAssert.Contains("Earned · Staging:", r.Line);
            StringAssert.Contains("Missed · Max-Q:", r.Line);
            StringAssert.Contains("Missed · Fuel: only 2% to spare. Star 3 needs 5%.", r.Line);
            Assert.IsFalse(r.Line.Contains("★"), "the report font has no star glyph");
        }

        [Test]
        public void DesignCeiling_IsTheDesignersStarTarget()
        {
            Assert.AreEqual(0, SkillStars.DesignCeiling(false, 0.3));
            Assert.AreEqual(2, SkillStars.DesignCeiling(true, 0.04));
            Assert.AreEqual(3, SkillStars.DesignCeiling(true, SkillStars.FuelSpareTarget));
            Assert.AreEqual(3, SkillStars.DesignCeiling(true, 0, hop: true));
        }

        // ---------- the default designs, hands-off and skilled ----------

        static readonly int[] Sample = { 1, 2, 3, 5, 6, 7, 9, 10, 11, 12 };

        [Test]
        public void DefaultDesign_FlownHandsOff_EarnsOneStar()
        {
            int passes = 0;
            foreach (int i in Sample)
            {
                var f = Fly(i, null);
                if (!f.passed) continue;
                passes++;
                Assert.AreEqual(1, f.stars, "KH-" + i + " hands-off");
                Assert.AreEqual(1, Stars(Mission(i), f, false).Stars, "KH-" + i + " hands-off (card rules)");
            }
            Assert.That(passes, Is.GreaterThanOrEqualTo(6), "most default designs pass hands-off");
        }

        [Test]
        public void DefaultDesign_FlownWithSkill_EarnsThreeStars_OrTheDesignCeiling()
        {
            var log = new List<string>();
            int threes = 0;
            foreach (int i in Sample)
            {
                var mission = Mission(i);
                var hands = Fly(i, null);
                if (!hands.passed) continue;
                var f = Fly(i, Skilled);
                Assert.IsTrue(f.passed, "KH-" + i + ": skilled input never loses a mission the hands-off flight passed");
                var r = Stars(mission, f, true);
                int ceiling = SkillStars.DesignCeiling(true, f.skill.Hop ? double.NaN : f.skill.FinalPropLeft, f.skill.Hop);
                log.Add(string.Format(CultureInfo.InvariantCulture, "KH-{0}: hands-off {1}, skilled {2} (ceiling {3}, stages {4}, maxQ {5}, fuel {6:0.000}, bonus {7:0.0} m/s)",
                    i, hands.stars, r.Stars, ceiling, string.Join("/", f.skill.Stages), f.skill.MaxQ, f.skill.FinalPropLeft, f.skill.StagingBonusMps));
                Assert.AreEqual(r.Active, r.Hits, "KH-" + i + ": every skill check hit\n" + r.Line);
                Assert.AreEqual(Math.Max(ceiling, 1) == 3 && r.Active > 0 ? 3 : r.Active > 0 ? 2 : 1, r.Stars, "KH-" + i + "\n" + r.Line);
                if (r.Stars == 3) threes++;
            }
            TestContext.WriteLine(string.Join("\n", log));
            Assert.That(threes, Is.GreaterThanOrEqualTo(4), "skill earns three stars on most default designs\n" + string.Join("\n", log));
        }

        // ---------- tap-to-stage ----------

        [Test]
        public void StagingWindow_GradesByBurnLeft()
        {
            Assert.AreEqual(StageTapGrade.Early, StagingWindow.Grade(4.0, false));
            Assert.AreEqual(StageTapGrade.Good, StagingWindow.Grade(2.0, false));
            Assert.AreEqual(StageTapGrade.Great, StagingWindow.Grade(1.0, false));
            Assert.AreEqual(StageTapGrade.Perfect, StagingWindow.Grade(0.3, false));
            Assert.AreEqual(StageTapGrade.Perfect, StagingWindow.Grade(0.8, true), "Reduce Motion widens the zones");
            Assert.IsTrue(StagingWindow.Skilled(StageTapGrade.Great) && StagingWindow.Skilled(StageTapGrade.Perfect));
            Assert.IsFalse(StagingWindow.Skilled(StageTapGrade.Good) || StagingWindow.Skilled(StageTapGrade.Auto));
        }

        [Test]
        public void StagingBonus_IsSmallAndOrdered()
        {
            double g = 9.6, gamma = 0.5;
            double p = StagingWindow.BonusMps(StageTapGrade.Perfect, g, gamma);
            double gr = StagingWindow.BonusMps(StageTapGrade.Great, g, gamma);
            double gd = StagingWindow.BonusMps(StageTapGrade.Good, g, gamma);
            Assert.That(p, Is.GreaterThan(gr));
            Assert.That(gr, Is.GreaterThan(gd));
            Assert.That(gd, Is.GreaterThan(0));
            Assert.That(p, Is.LessThan(20), "a hot-staging gain, not a cheat");
            Assert.AreEqual(0, StagingWindow.BonusMps(StageTapGrade.Early, g, gamma));
            Assert.AreEqual(0, StagingWindow.BonusMps(StageTapGrade.Auto, g, gamma));
        }

        [Test]
        public void TimedTaps_AddTheHotStagingGain()
        {
            var f = Fly(3, Skilled);
            Assert.That(f.skill.Stages, Is.Not.Empty);
            Assert.That(f.skill.Stages, Has.All.Matches<StageTapGrade>(StagingWindow.Skilled));
            Assert.That(f.skill.StagingBonusMps, Is.GreaterThan(0).And.LessThan(30));
        }

        [Test]
        public void AnEarlyTap_WastesPropellant()
        {
            var f = Fly(3, Eager);
            Assert.That(f.skill.Stages, Has.Some.EqualTo(StageTapGrade.Early));
            Assert.That(f.skill.EarlyPropKg, Is.GreaterThan(0), "the propellant left in the dropped stage is thrown away");
            Assert.AreEqual(0, f.skill.StagingBonusMps, 1e-9);
        }

        [Test]
        public void NeverTapping_AutoStagesEveryStage_AndTheFlightEnds()
        {
            var mission = Mission(3);
            int stagingSteps = 0, longest = 0;
            var f = FlightBatch.Fly(catalog, mission, DefaultDesign(mission), campaign.Seeds[0], (d, sim) =>
            {
                if (d.StagingOpen) { stagingSteps++; longest = Math.Max(longest, stagingSteps); }
                else stagingSteps = 0;
            });
            Assert.IsTrue(f.passed, "hands-off still flies the mission");
            Assert.That(f.skill.Stages, Is.Not.Empty);
            Assert.That(f.skill.Stages, Has.All.EqualTo(StageTapGrade.Auto), "no tap: the stage separates by itself");
            double maxOpenS = longest * MissionFlightSetup.BatchDt;
            Assert.That(maxOpenS, Is.LessThanOrEqualTo(StagingWindow.OpenS + 1.0), "a STAGE prompt never outlives its window");
            Assert.That(f.skill.MaxQ, Is.Not.EqualTo(MaxQGrade.Perfect).And.Not.EqualTo(MaxQGrade.Good));
        }

        // ---------- max-Q ----------

        static AscentSample Q(double t, double qPa, int stage = 0, bool thrusting = true)
            => new AscentSample { T = t, QPa = qPa, AltM = 9000, StageIndex = stage, Thrusting = thrusting };

        /// <summary>q rises to 40 kPa at t = 50 s and falls away (qLim 50 kPa).</summary>
        static double Curve(double t) => 40000 * Math.Exp(-((t - 50) * (t - 50)) / 200.0);

        static MaxQCall Run(double qLimPa, Func<MaxQCall, double, bool> tap, double end = 90)
        {
            var m = new MaxQCall(qLimPa, false, 0.4, false);
            for (double t = 20; t <= end; t += 0.1)
            {
                m.Step(Q(t, Curve(t)));
                if (tap(m, t)) m.Toggle();
            }
            return m;
        }

        /// <summary>A call opened on a load climbing slowly (1% a second) at 30 kPa.</summary>
        static MaxQCall Armed(double qLimPa = 50000)
        {
            var m = new MaxQCall(qLimPa, false, 0.4, false);
            m.Step(Q(28, 29400));
            m.Step(Q(29, 29700));
            m.Step(Q(30, 30000));
            return m;
        }

        [Test]
        public void MaxQ_OnATightDesign_IgnoringItPassesTheLimit()
        {
            var ignored = Run(38000, (c, t) => false);
            Assert.That(ignored.PeakStress, Is.GreaterThan(1.0), "40 kPa on a 38 kPa airframe: FailureModel's StructuralMaxQ breaks it up");
            Assert.That(MaxQCall.ArmFor(38000, false), Is.LessThan(38000 * 0.6), "the prompt comes well before the limit");
        }

        [Test]
        public void MaxQ_DownBeforeThePeakAndStraightBackUp_IsPerfect()
        {
            var m = Run(50000, (c, t) => (c.Phase == MaxQPhase.Rising && !c.Down) || (c.Phase == MaxQPhase.Through && c.Down));
            Assert.IsTrue(m.Offered);
            Assert.AreEqual(MaxQGrade.Perfect, m.Grade);
            Assert.IsTrue(m.Hit);
        }

        [Test]
        public void MaxQ_BackUpAfterTwoSeconds_IsGood_AndNeverUp_AutoUpsLate()
        {
            double through = double.NaN;
            var good = Run(50000, (c, t) =>
            {
                if (c.Phase == MaxQPhase.Rising && !c.Down) return true;
                if (c.Phase == MaxQPhase.Through && c.Down)
                {
                    if (double.IsNaN(through)) through = t;
                    return t - through >= 2.0;
                }
                return false;
            });
            Assert.AreEqual(MaxQGrade.Good, good.Grade);

            var held = Run(50000, (c, t) => c.Phase == MaxQPhase.Rising && !c.Down);
            Assert.AreEqual(MaxQGrade.Late, held.Grade, "held down: the throttle comes back up by itself (no softlock)");
            Assert.IsFalse(held.Down);
            Assert.AreEqual(MaxQPhase.Done, held.Phase);
        }

        [Test]
        public void MaxQ_Ignored_RecordsTheStress_AndScaleOnlyAppliesWhileHeld()
        {
            var m = Run(50000, (c, t) => false);
            Assert.AreEqual(MaxQGrade.Ignored, m.Grade);
            Assert.AreEqual(0.8, m.PeakStress, 0.01, "40 of 50 kPa");
            Assert.IsFalse(m.Hit);

            // Held down on a roomy airframe (30 of 50 kPa) the q-limiter has nothing to ease: full thrust, same climb.
            var roomy = Armed();
            roomy.Toggle();
            Assert.AreEqual(1.0, roomy.Scale(Q(30, 30000)), 1e-12);

            // On a tight one (30 of 32 kPa, past the 85% target) it eases off, never below the down floor.
            var live = Armed(32000);
            Assert.IsTrue(live.PromptOpen);
            Assert.AreEqual(1.0, live.Scale(Q(30, 30000)), "nothing changes until the player throttles down");
            live.Toggle();
            Assert.AreEqual(MaxQCall.DownThrottle, live.Scale(Q(30, 30000)), 1e-9);
            var lawThrottling = Q(30, 30000); lawThrottling.MaxQThrottling = true;
            Assert.AreEqual(1.0, live.Scale(lawThrottling), "never stacks with the design's own max-Q law");
            Assert.AreEqual(1.0, live.Scale(Q(30, 30000, stage: 1)));
        }

        [Test]
        public void MaxQ_ReleasedBeforeThePeak_AndHeldAgainAfter_IsNotPerfect()
        {
            bool released = false;
            var m = Run(50000, (c, t) =>
            {
                if (c.Phase == MaxQPhase.Rising && !c.Down && double.IsNaN(c.DownT)) return true;   // down early
                if (c.Phase == MaxQPhase.Rising && c.Down && !released) { released = true; return true; } // up before the peak
                if (c.Phase == MaxQPhase.Rising && !c.Down && released && t > c.PeakT + MaxQCall.DownGraceS + 0.5 && c.PeakT < t - 1) return true; // down after
                if (c.Phase == MaxQPhase.Through && c.Down) return true;
                return false;
            });
            Assert.AreNotEqual(MaxQGrade.Perfect, m.Grade);
            Assert.AreNotEqual(MaxQGrade.Good, m.Grade);
        }

        [Test]
        public void FuelCheck_ReadsThePropellantAtTheActualCutoff()
        {
            var d = AscentDirector.Start(new AscentVehicle { Stages = 1 }, null, null, false, false, false);
            d.Advance(new AscentSample { T = 100, AltM = 150000, SpeedMps = 7000, Thrusting = true, PropFraction = 0.08 }, 0.2);
            d.NoteFinal(new AscentSample { T = 100.2, AltM = 150500, SpeedMps = 7010, Thrusting = true, PropFraction = 0.04 });
            Assert.AreEqual(0.04, d.Skill().FinalPropLeft, 1e-12, "the cutoff step's 4%, not the 8% a step earlier");
        }

        /// <summary>What a real flight sends: the engine is already off at the final state, so the sample carries the full-tank
        /// stand-in (DirectedFlight.Sample). That read as 100% fuel to spare on every orbital flight.</summary>
        [Test]
        public void FuelCheck_WithTheEngineAlreadyOff_KeepsTheLastBurningReading()
        {
            var d = AscentDirector.Start(new AscentVehicle { Stages = 1 }, null, null, false, false, false);
            d.Advance(new AscentSample { T = 100, AltM = 150000, SpeedMps = 7000, Thrusting = true, PropFraction = 0.04 }, 0.2);
            d.NoteFinal(new AscentSample { T = 100.2, AltM = 150500, SpeedMps = 7010, Thrusting = false, PropFraction = 1 });
            Assert.AreEqual(0.04, d.Skill().FinalPropLeft, 1e-12);
        }

        [Test]
        public void FuelCheck_ReadsARealMargin_OnEveryOrbitalDefault()
        {
            foreach (var m in StarterFixture.Campaign.Missions)
            {
                if (m.TargetKind == "apogee") continue;
                var r = StarterFixture.Rocket(m.Id);
                r.SetChoice(r.Default);
                Assert.That(r.Verdict().FuelSpare, Is.InRange(0.0, 0.6), m.Id + ": a rocket in orbit has burned most of its top stage");
            }
        }

        [Test]
        public void MaxQ_SkipDeclines_WithoutAGrade()
        {
            var m = Armed();
            Assert.IsTrue(m.Decline());
            Assert.AreEqual(MaxQGrade.Ignored, m.Grade);
            Assert.IsFalse(m.PromptOpen);
        }

        [Test]
        public void ThrottlingThroughMaxQ_LowersThePeakAirLoad()
        {
            // KH-5's workhorse peaks at about 98% of what its airframe holds hands-off: a tight design.
            var hands = Fly(5, null);
            var skilled = Fly(5, Skilled);
            Assert.That(hands.skill.MaxQPeakStress, Is.GreaterThan(MaxQCall.TargetStress));
            Assert.AreEqual(MaxQGrade.Perfect, skilled.skill.MaxQ, "the call is offered and flown");
            Assert.IsTrue(skilled.passed, "easing off keeps the mission");
            Assert.That(skilled.qPeakKPa, Is.LessThan(hands.qPeakKPa * 0.97),
                string.Format(CultureInfo.InvariantCulture, "peak q {0:0.0} kPa hands-off vs {1:0.0} throttled", hands.qPeakKPa, skilled.qPeakKPa));
            Assert.That(skilled.skill.MaxQPeakStress, Is.LessThan(hands.skill.MaxQPeakStress));
        }
    }
}
