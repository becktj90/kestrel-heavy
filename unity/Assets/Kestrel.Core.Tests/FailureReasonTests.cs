// A2: every failure the physics or the played checks can produce gets its own title, moment, numbers and one first fix,
// and Fix it repairs the failure that happened. Several failures share the structural-maxq kind; the report used to call
// all of them an air-load breakup and raise the safety factor.
using System;
using System.Collections.Generic;
using Kestrel.Core.Designer;
using Kestrel.Core.Flight;
using Kestrel.Core.Hangar;
using Kestrel.Core.Json;
using Kestrel.Core.Physics;
using Kestrel.Core.Vehicle;
using NUnit.Framework;

namespace Kestrel.Core.Tests
{
    public class FailureReasonTests
    {
        static FailureEvent Hit(int kind, int cause, double value, double limit, double t)
            => FailureModel.Explain(new FailureHit { on = true, kind = kind, cause = cause, value = value, limit = limit, engine = -1, stage = 1 }, t, 0);

        static IEnumerable<FailureEvent> Every()
        {
            yield return Hit(FailureKind.CryoMaterial, 0, 1, 0, 0);
            yield return Hit(FailureKind.StructuralMaxQ, 0, 41000, 33000, 62);
            yield return Hit(FailureKind.StructuralMaxQ, 1, -0.12, 0, 41);
            yield return Hit(FailureKind.StructuralMaxQ, 2, 900, 33000, 120);
            yield return Hit(FailureKind.StructuralMaxQ, 3, 1, 33000, 0);
            yield return Hit(FailureKind.AxialOverload, 0, -0.08, 0, 95);
            yield return Hit(FailureKind.OverG, 0, 8.4, 8, 130);
            yield return Hit(FailureKind.Tumble, 0, -0.4, 0, 33);
            yield return Hit(FailureKind.Tumble, 1, 23, 15, 30);
            yield return Hit(FailureKind.Thermal, 0, 1400, 1200, 70);
            yield return Hit(FailureKind.Thermal, 1, 12, 9, 25);
            yield return Hit(FailureKind.PropDepletion, 0, 400, 0, 400);
            yield return Hit(FailureKind.SeparationCollision, 0, 1.2, 2.5, 122);
            yield return Hit(FailureKind.LegCollapse, 0, 7, 5, 480);
            yield return Hit(FailureKind.EngineOverpressure, 0, 100, 100, 44);
            yield return Hit(FailureKind.EngineOverpressure, 1, 130, 100, 1);
            yield return Hit(FailureKind.BadMixture, 0, 8, 6, 20);
            yield return Hit(FailureKind.EngineOut, 0, 1, 5, 12);
            yield return PlayedBreakup.At(new PlayedBreakup.Sample { T = 2.1, LiftoffTwr = 0.8, Thrusting = true, QLimPa = 35000 });
            yield return PlayedBreakup.At(new PlayedBreakup.Sample { T = 50, AltM = 9000, QPa = 90000, QLimPa = 20000, LiftoffTwr = 1.4, Thrusting = true });
            yield return PlayedBreakup.Short(140, -0.12);
            yield return PlayedBreakup.Impact(60);
        }

        static FlightDebrief Card(FailureEvent ev, Func<string, bool> can = null)
            => FlightDebrief.Compose(null, null, new FlightFacts { Failure = ev, Seed = 2, ApoKm = 20, GoalKm = 200, StarterCan = can }, NarrationPool.Load(Golden.Root), 100000, null);

        [Test]
        public void EveryFailure_SaysWhatWhenAndOneFix()
        {
            foreach (var ev in Every())
            {
                string who = ev.kind + "/" + ev.cause;
                var card = Card(ev);
                TestContext.WriteLine(who + " | " + card.CauseTitle + " | " + card.Numbers + " | " + card.Kid + " | " + card.Engineer + " | " + card.FixLine + " | " + card.NarratorKid);
                Assert.AreNotEqual("Flight ended", card.CauseTitle, who);
                Assert.AreEqual(FlightDebrief.TitleOf(ev), card.CauseTitle, who + ": card and callout agree");
                Assert.AreNotEqual("LOST", FlightFailure.CueOf(ev).Title, who);
                Assert.IsTrue(card.Kid.Contains("T+") || card.Kid.Contains("on the pad") || card.Kid.Contains("at touchdown"), who + ": when: " + card.Kid);
                Assert.IsNotEmpty(card.FixLine, who);
                foreach (var line in new[] { card.Numbers, card.Kid, card.Engineer, card.FixLine, card.NarratorKid })
                {
                    Assert.That(line, Does.Not.StartWith("Value "), who);
                    Assert.That(line, Does.Not.StartWith("Reading "), who);
                    Assert.IsFalse(line.Contains("{"), who + ": " + line);
                }
            }
        }

        [Test]
        public void FailuresFiledAsAirLoad_NoLongerReadAsAirLoad()
        {
            var titles = new HashSet<string>();
            foreach (var ev in new[]
            {
                PlayedBreakup.At(new PlayedBreakup.Sample { T = 2.1, LiftoffTwr = 0.8, Thrusting = true, QLimPa = 35000 }),
                PlayedBreakup.Short(140, -0.12), PlayedBreakup.Impact(60),
                Hit(FailureKind.StructuralMaxQ, 0, 41000, 33000, 62), Hit(FailureKind.StructuralMaxQ, 1, -0.1, 0, 41),
                Hit(FailureKind.StructuralMaxQ, 2, 900, 33000, 120), Hit(FailureKind.StructuralMaxQ, 3, 1, 33000, 0),
            })
            {
                Assert.AreEqual("structural-maxq", ev.kind, "the sim's kind does not change");
                Assert.IsTrue(titles.Add(Card(ev).CauseTitle), ev.cause);
                if (ev.cause != "margin") Assert.That(Card(ev).Numbers, Does.Not.Contain("Load margin"), ev.cause);
            }
            Assert.That(Card(PlayedBreakup.Short(140, -0.12)).Numbers, Does.Contain("12% short"));
            Assert.That(Card(PlayedBreakup.Short(140, -0.004)).Numbers, Does.Contain("under 1% short"));
            Assert.AreEqual("prop-depletion", Card(PlayedBreakup.Short(140, -0.12)).Kind, "the guide and narrator talk about fuel");
        }

        [Test]
        public void ATumbleByAngle_IsNotReportedAsStability()
            => Assert.That(Hit(FailureKind.Tumble, 1, 23, 15, 30).engineer, Does.StartWith("Angle of attack 23.0 deg"));

        [Test]
        public void AChanceFailure_IsNotBlamedOnTheDesign()
        {
            Assert.That(Card(Hit(FailureKind.EngineOut, 0, 1, 5, 12)).FixLine, Does.StartWith("Bad luck").And.Contain("Change the fuel"));
            var bump = Hit(FailureKind.SeparationCollision, 0, 1.2, 2.5, 122);
            Assert.That(Card(bump).FixLine, Does.Contain("separation push"));
            bump.jittered = true;
            Assert.That(Card(bump).FixLine, Does.StartWith("Bad luck").And.Contain("Change the fuel"));
        }

        /// <summary>A gust folding the legs is chance, but heavier legs are the obvious fix, so the landing card says that. A Simple
        /// rocket with no legs control still gets the fuel line: Reset would build the same legs.</summary>
        [Test]
        public void AGustedLanding_AsksForHeavierLegs()
        {
            var ev = Hit(FailureKind.LegCollapse, 0, 3.4, 3, 400);
            Assert.AreEqual("Try this first: fit heavier legs.", Card(ev).FixLine);
            ev.gusted = true;
            Assert.IsTrue(FailureReason.ByChance(ev));
            Assert.AreEqual("Try this first: fit heavier legs.", Card(ev).FixLine);
            var was = StarterReadinessCopy.Active;
            StarterReadinessCopy.Active = StarterReadinessCopy.Load(Golden.Root);
            try { Assert.That(Card(ev, _ => false).FixLine, Does.StartWith("Bad luck")); }
            finally { StarterReadinessCopy.Active = was; }
        }

        /// <summary>Why the chance line says to change something: the pad's roll comes from the design and the seed, so the
        /// same rocket loses the same engine at the same second, and a small fuel change draws again.</summary>
        [Test]
        public void AChanceFault_RepeatsOnTheSameRocket_AndClearsWithASmallFuelChange()
        {
            var cat = Golden.Catalog;
            var mission = Campaign.Load(Golden.Root).Mission(10);
            var home = HomeAutoBuild.Choose(cat, HangarData.LoadFromRepo(Golden.Root).templates, mission).Design;
            Design Trim(int step)
            {
                var json = JsonMut.CloneObject(home);
                var s0 = (JsonObject)json.Arr("stages")[0];
                JsonMut.Set(s0, "propMass", s0.Num("propMass") * (1 - 0.002 * step));
                return Design.FromJson(json);
            }
            bool Quits(SimResult r) => r.failure != null && r.failure.kind == "engine-out";
            int hit = -1;
            SimResult first = null;
            for (int i = 0; i < 60 && hit < 0; i++)
            {
                first = LivePadLoop.Fly(cat, mission, Trim(i), true);
                if (Quits(first)) hit = i;
            }
            Assert.That(hit, Is.GreaterThanOrEqualTo(0), "a trim that loses an engine");
            var again = LivePadLoop.Fly(cat, mission, Trim(hit), true);
            Assert.IsTrue(Quits(again));
            Assert.AreEqual(first.failure.t, again.failure.t, 0, "same rocket, same fault, same second");
            bool cleared = false;
            for (int i = 1; i <= 4 && !cleared; i++) cleared = !Quits(LivePadLoop.Fly(cat, mission, Trim(hit + i), true));
            Assert.IsTrue(cleared, "a small fuel change draws again");
        }

        [Test]
        public void ASimpleRocket_IsOnlyToldToMoveSimpleControls()
        {
            var was = StarterReadinessCopy.Active;
            StarterReadinessCopy.Active = StarterReadinessCopy.Load(Golden.Root);
            try
            {
                var heavy = PlayedBreakup.At(new PlayedBreakup.Sample { T = 2.1, LiftoffTwr = 0.8, Thrusting = true, QLimPa = 35000 });
                Assert.AreEqual("Try this first: less fuel.", Card(heavy, _ => true).FixLine);
                Assert.AreEqual("Try this first: more boosters.", Card(heavy, f => f == "boosters+").FixLine);
                Assert.That(Card(heavy, _ => false).FixLine, Does.Contain("Reset"));
                Assert.That(Card(Hit(FailureKind.CryoMaterial, 0, 1, 0, 0), _ => true).FixLine, Does.Contain("Reset"));
            }
            finally { StarterReadinessCopy.Active = was; }
        }

        [Test]
        public void ReportFixKind_RepairsWhatHappened()
        {
            Assert.AreEqual("dv-margin", DesignerRepair.ReportFixKind(PlayedBreakup.Short(140, -0.12), null));
            Assert.AreEqual("twr-low", DesignerRepair.ReportFixKind(PlayedBreakup.Impact(60), null));
            Assert.AreEqual("structural-maxq", DesignerRepair.ReportFixKind(Hit(FailureKind.StructuralMaxQ, 0, 41000, 33000, 62), null));
            Assert.AreEqual("dv-margin", DesignerRepair.ReportFixKind(null, "miss"));
        }

        /// <summary>KH-6's rocket at half fuel runs out of speed. Fix it from that event adds fuel; before A2 the event
        /// asked for strength, and the repaired rocket still ran dry.</summary>
        [Test]
        public void FixIt_OnAFlightShortOfSpeed_AddsFuel()
        {
            ReferenceAscent.Reset();
            try
            {
                var cat = Golden.Catalog;
                var mission = Campaign.Load(Golden.Root).Mission(6);
                var json = JsonMut.CloneObject(HomeAutoBuild.Choose(cat, HangarData.LoadFromRepo(Golden.Root).templates, mission).Design);
                JsonMut.Set(json, "safetyFactor", json.Num("safetyFactor") + 0.3);
                foreach (JsonObject s in json.Arr("stages")) JsonMut.Set(s, "propMass", s.Num("propMass") * 0.5);
                var flown = ReferenceAscent.Simulate(cat, json).failure;
                Assert.AreEqual(FailureReason.ShortSpeed, FailureReason.Of(flown));
                double had = Fuel(json);
                var outcome = DesignerRepair.Fix(cat, json, DesignerRepair.ReportFixKind(flown, null), mission);
                Assert.IsTrue(outcome.Changed, outcome.Note);
                Assert.Greater(Fuel(json), had, outcome.Note);
                ReferenceAscent.Reset();
                string after = FailureReason.Of(ReferenceAscent.Simulate(cat, json).failure);
                Assert.AreNotEqual(FailureReason.ShortSpeed, after);
                Assert.AreNotEqual("prop-depletion", after);
            }
            finally { ReferenceAscent.Reset(); }
        }

        static double Fuel(JsonObject json)
        {
            double kg = 0;
            foreach (JsonObject s in json.Arr("stages")) kg += s.Num("propMass");
            return kg;
        }

        [Test]
        public void FixIt_TurnsOffTheStagingAndTankWallThatFailed()
        {
            var d = MiniJson.ParseObject("{\"stages\":[{\"sepMode\":\"hot\",\"interstageShape\":\"cylinder\",\"tank\":{\"commonBulkhead\":true}},{\"sepMode\":\"hot\",\"interstageShape\":\"hot-staging\"}]}");
            Assert.IsTrue(DesignerRepair.Apply(null, d, FailureReason.FixKind(Hit(FailureKind.StructuralMaxQ, 2, 1, 0, 9))).changed);
            var stages = d.Arr("stages");
            Assert.AreEqual("cold", ((JsonObject)stages[0]).Str("sepMode"));
            Assert.AreEqual("hot", ((JsonObject)stages[1]).Str("sepMode"), "a vented hot-staging ring was never the fault");
            Assert.IsTrue(DesignerRepair.Apply(null, d, FailureReason.FixKind(Hit(FailureKind.StructuralMaxQ, 3, 1, 0, 0))).changed);
            Assert.IsFalse(((JsonObject)stages[0]).Obj("tank").Bool("commonBulkhead"));
            Assert.IsTrue(DesignerRepair.Apply(null, d, FailureReason.FixKind(Hit(FailureKind.Thermal, 1, 12, 9, 5))).changed);
            Assert.IsTrue(d.Bool("heatShield"));
        }
    }
}
