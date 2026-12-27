// The designer predicted every flight in the seed-1 briefing wind, but the pad flies the session's seed, which on a Daily
// is the day's (FlightSeed.ForAscent). So on a windy Daily the designer read YES for rockets that broke up at max-Q:
// KH-3's Starter default passed the designer on 2026-12-27 and tore apart at 10 km. The predictor now flies the pad's seed.
// These gates hold the two together the way NavLaunchGateTests holds the campaign winners.
using System;
using System.Collections.Generic;
using Kestrel.Core.Designer;
using Kestrel.Core.Flight;
using Kestrel.Core.Json;
using Kestrel.Core.Physics;
using Kestrel.Core.Vehicle;
using NUnit.Framework;

namespace Kestrel.Core.Tests
{
    public class DailyPredictionGateTests
    {
        static ulong DaySeed(int day) => DailyChallenge.SeedFor(new DateTime(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc).AddDays(day));

        MissionContext before;

        [SetUp]
        public void Save() => before = GameSession.Current;

        [TearDown]
        public void Restore() => GameSession.Carry(before);

        static void Fly(string missionId, ulong seed) => GameSession.Carry(MissionContext.FromCampaign(StarterFixture.Campaign, missionId, seed));

        [Test]
        public void StarterDefault_OnADaily_PredictsWhatTheLivePadFlies()
        {
            var wrong = new List<string>();
            int no = 0, yes = 0;
            foreach (int day in new[] { 0, 3, 4 })
                foreach (string id in new[] { "m1", "m3", "m5", "m9", "m12", "m17" })
                {
                    ulong seed = DaySeed(day);
                    Fly(id, seed);
                    var mission = StarterFixture.Campaign.ById(id);
                    var rocket = StarterFixture.Rocket(id);
                    var verdict = rocket.Verdict();
                    var design = Design.FromJson(rocket.BuildDesign());
                    var live = LivePadLoop.Fly(StarterFixture.Catalog, mission, design, true, seed);
                    // A seeded engine-out is chance, not weather: the designer discloses its odds and never promises it.
                    if (live.failure != null && StarterVerdict.CauseOf(live.failure) == null) continue;
                    bool lands = LivePadLoop.Passes(StarterFixture.Catalog, mission, design, live);
                    if (verdict.Passes) yes++; else no++;
                    if (verdict.Passes != lands)
                        wrong.Add(id + " day " + day + " designer " + (verdict.Passes ? "YES" : verdict.Cause ?? verdict.Miss) + ", pad " + LivePadLoop.Text(live));
                }
            Assert.That(wrong, Is.Empty, string.Join(" | ", wrong));
            Assert.That(yes, Is.GreaterThan(0), "some of these Dailies are flown and won");
            Assert.That(no, Is.GreaterThan(0), "some of these Dailies are too windy for the default rocket");
        }

        [Test]
        public void Kh3_OnTheDailyOf27December_IsNotReady_AndNamesTheWind()
        {
            Fly("m3", DaySeed(0));
            var rocket = StarterFixture.Rocket("m3");
            var meter = SimpleDesigner.Read(rocket, fly: true);
            Assert.AreEqual(SimpleMeterState.No, meter.State);
            Assert.AreEqual(StarterVerdict.MaxQ, meter.Cause);
            Assert.AreEqual(SimpleDesigner.Reason(StarterVerdict.MaxQ), meter.Problem, "the problem line still says what goes wrong");
            Assert.That(meter.Legend, Does.Contain("today's wind"));
            Assert.That(meter.Legend, Does.Contain(MissionBriefing.Load(Golden.Root, 3, 1, DaySeed(0)).WindLine), "the briefing's own wind line");
        }

        [Test]
        public void ChangingSeed_DropsTheOldVerdicts()
        {
            Fly("m3", 1);
            var rocket = StarterFixture.Rocket("m3");
            Assert.IsTrue(rocket.Verdict().Passes, "the campaign flight");
            Assert.AreEqual("", rocket.DailyWindLine);

            Fly("m3", DaySeed(0));
            Assert.IsFalse(rocket.TryVerdict(out _), "the same rocket is unjudged in new weather");
            Assert.IsFalse(rocket.Verdict().Passes);

            Fly("m3", 1);
            Assert.IsTrue(rocket.Verdict().Passes, "and back");
            Assert.AreEqual("", rocket.DailyWindLine);
        }

        /// <summary>The launch timeline and the parsed-design inputs flew seed 1's briefing on every Daily.</summary>
        [Test]
        public void Timeline_OnADaily_FliesTheSessionsBriefing()
        {
            var catalog = StarterFixture.Catalog;
            var json = StarterFixture.Rocket("m3").BuildDesign();
            var design = Design.FromJson(json);
            GameSession.Clear();
            Assert.IsTrue(LaunchPredictor.Predict(catalog, design).Success, "seed 1 when there is no session");

            Fly("m3", DaySeed(0));
            var daily = LaunchPredictor.Predict(catalog, design);
            var pad = ReferenceAscent.Flight(catalog, design, DaySeed(0)).Run();
            Assert.IsNotNull(pad.failure, "today's wind breaks this rocket");
            Assert.IsFalse(daily.Success);
            Assert.That(daily.Failure, Does.StartWith(pad.failure.kind + " at T+" + pad.failure.t.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)));

            // The batch inputs, flown bare: the same flight as the designer's JSON path, and not seed 1's.
            double PeakQ((List<SimStage> stages, SimOptions opts) i) => Headless.Simulate(i.stages, i.opts).maxQ;
            double day = PeakQ(LaunchPredictor.Inputs(catalog, design));
            Assert.AreEqual(PeakQ(ReferenceAscent.Inputs(catalog, json)), day, 0);
            Fly("m3", 1);
            Assert.AreNotEqual(PeakQ(LaunchPredictor.Inputs(catalog, design)), day);
        }

        [Test]
        public void PredictionKey_FollowsThePadSeed()
        {
            var catalog = StarterFixture.Catalog;
            var design = StarterFixture.Rocket("m3").BuildDesign();
            GameSession.Clear();
            string bare = ReferenceAscent.CanonicalKey(catalog, design);
            Fly("m3", 1);
            Assert.AreEqual(bare, ReferenceAscent.CanonicalKey(catalog, design), "no session flies seed 1");
            Fly("m3", DaySeed(0));
            Assert.AreNotEqual(bare, ReferenceAscent.CanonicalKey(catalog, design), "a Daily never reads the campaign's cached flight");
            Assert.AreEqual(DaySeed(0), ReferenceAscent.PadSeed(design));
            JsonMut.Set(design, "missionSeed", 7.0);
            Assert.AreEqual(7UL, ReferenceAscent.PadSeed(design), "a seed on the design wins, as it does on the pad");
        }
    }
}
