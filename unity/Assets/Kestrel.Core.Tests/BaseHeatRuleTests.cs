using System.IO;
using Kestrel.Core.Designer;
using Kestrel.Core.Flight;
using Kestrel.Core.Hangar;
using Kestrel.Core.Json;
using Kestrel.Core.Save;
using Kestrel.Core.Vehicle;
using NUnit.Framework;

namespace Kestrel.Core.Tests
{
    /// <summary>
    /// Audit B-07: more than 9 engines on one stage (a strap-on group counts all its engines) with no heat shield
    /// fails on base heating once q passes 5 kPa. The designer must say so with the same rule, and the player
    /// must be able to turn the heat shield on.
    /// </summary>
    public class BaseHeatRuleTests
    {
        static JsonObject Preset(string id)
        {
            foreach (JsonObject p in MiniJson.ParseObject(File.ReadAllText(Path.Combine(Golden.Root, "data", "presets.json"))).Arr("presets"))
                if (p.Str("id") == id) return DesignMigration.Migrate(JsonMut.CloneObject(p));
            Assert.Fail("preset " + id);
            return null;
        }

        static Issue Find(EngineeringReport r, string code) => r.warnings.Find(w => w.code == code) ?? r.blocks.Find(b => b.code == code);

        [Test]
        public void EngineCount_MatchesTheMonitor_StrapOnsCountEveryEngine()
        {
            var stock = Design.FromJson(Preset("stock"));
            Assert.AreEqual(18, FailureMonitor.StageEngines(stock.strapOns), "2 strap-ons × 9 engines");
            Assert.AreEqual(9, FailureMonitor.StageEngines(stock.stages[0]), "9 on the core is at the limit, not over");
            Assert.AreEqual(18, FailureMonitor.BaseHeatEngines(stock));
            Assert.AreEqual(33, FailureMonitor.BaseHeatEngines(Design.FromJson(Preset("super-heavy"))));
            Assert.AreEqual(0, FailureMonitor.BaseHeatEngines(Design.FromJson(Preset("scout"))), "9 engines on one stage is fine");
            Assert.IsFalse(FailureMonitor.BaseHeats(stock, FailureMonitor.BaseHeatEngineLimit));
            Assert.IsTrue(FailureMonitor.BaseHeats(stock, FailureMonitor.BaseHeatEngineLimit + 1));
        }

        [TestCase("stock")]
        [TestCase("super-heavy")]
        public void Designer_WarnsOnBaseHeat_UntilTheShieldIsOn(string id)
        {
            var cat = Golden.Catalog;
            var design = Preset(id);
            var issue = Find(Validate.Engineering(cat, design), "base-heat");
            Assert.IsNotNull(issue, id + " names base heating before launch");
            Assert.AreEqual("engines", issue.tab);
            StringAssert.Contains("heat shield", issue.msg);
            StringAssert.Contains("heat shield", issue.kid);
            Assert.IsTrue(HangarEditor.ShowsHeatShield(design), "the Hangar offers the switch");

            var edit = HangarEditor.SetHeatShield(design, true);
            Assert.IsTrue(edit.changed);
            Assert.AreEqual("Heat shield", edit.what);
            Assert.IsTrue(design.Bool("heatShield"));
            Assert.AreEqual(0, FailureMonitor.BaseHeatEngines(Design.FromJson(design)));
            Assert.IsNull(Find(Validate.Engineering(cat, design), "base-heat"), id + " with the shield on has no base-heat warning");
            Assert.IsTrue(HangarEditor.ShowsHeatShield(design), "the switch stays visible while it is on");
            Assert.IsFalse(HangarEditor.SetHeatShield(design, true).changed, "setting it again changes nothing");
        }

        [Test]
        public void Designer_IsQuiet_AtNineEnginesPerStage()
        {
            var scout = Preset("scout");
            Assert.IsNull(Find(Validate.Engineering(Golden.Catalog, scout), "base-heat"));
            Assert.IsFalse(HangarEditor.ShowsHeatShield(scout), "no switch when nothing needs it");
        }

        [Test]
        public void Flight_BaseHeatFailure_GoesAwayWithTheShield()
        {
            var cat = Golden.Catalog;
            // A mission flight engages the failure model (FailureMonitor.Engages: any missionId), as in the campaign.
            var bareJson = Preset("super-heavy");
            JsonMut.Set(bareJson, "missionId", "kh-m4");
            var bare = Design.FromJson(bareJson);
            Assert.IsTrue(FailureMonitor.Engages(bare), "a mission design flies the failure model");
            var sim = ReferenceAscent.Flight(cat, bare).Run();
            Assert.IsNotNull(sim.failure, "33 engines with no shield fail");
            Assert.AreEqual("thermal", sim.failure.kind);
            Assert.AreEqual("base-heating", sim.failure.cause);

            var shielded = JsonMut.CloneObject(bareJson);
            HangarEditor.SetHeatShield(shielded, true);
            var sim2 = ReferenceAscent.Flight(cat, Design.FromJson(shielded)).Run();
            Assert.IsFalse(sim2.failure != null && sim2.failure.cause == "base-heating", "the shield removes the base-heating failure");
        }

        [Test]
        public void FixIt_TurnsOnTheHeatShield()
        {
            var json = Preset("stock");
            Assert.IsNotNull(Find(Validate.Engineering(Golden.Catalog, json), "base-heat"));
            var check = new Kestrel.Core.Designer.Stepper.StepCheck { Code = "base-heat", Field = "heatShield" };
            var result = Kestrel.Core.Designer.Stepper.StepperFix.Apply(Golden.Catalog, json, check);
            Assert.IsTrue(result.Edit.changed, result.Instruction);
            Assert.IsTrue(json.Bool("heatShield"), result.Instruction);
            Assert.IsNull(Find(Validate.Engineering(Golden.Catalog, json), "base-heat"));
        }

        [Test]
        public void FixIt_ReFliesTheShieldedDesign_InsteadOfCarryingTheTruncatedAscent()
        {
            var cat = Golden.Catalog;
            ReferenceAscent.Reset();
            var json = Preset("super-heavy");
            JsonMut.Set(json, "missionId", "kh-m4");
            ReferenceAscent.Run(cat, json);
            Assert.IsTrue(ReferenceAscent.TryGet(ReferenceAscent.CanonicalKey(cat, json), out ReferenceAscent.CachedFlight bare));
            Assert.AreEqual("base-heating", bare.failure?.cause, "the cached ascent ended at base heating");

            var check = new Kestrel.Core.Designer.Stepper.StepCheck { Code = "base-heat", Field = "heatShield" };
            var result = Kestrel.Core.Designer.Stepper.StepperFix.Apply(cat, json, check);
            Assert.IsTrue(json.Bool("heatShield"), result.Instruction);

            ReferenceAscent.Run(cat, json);
            Assert.IsTrue(ReferenceAscent.TryGet(ReferenceAscent.CanonicalKey(cat, json), out ReferenceAscent.CachedFlight shielded));
            Assert.IsTrue(shielded.flown, "the shielded design was flown, not seeded from the old ascent: " + result.Instruction);
            Assert.AreNotEqual("base-heating", shielded.failure?.cause, "no stale base-heating failure");
            var fresh = ReferenceAscent.Simulate(cat, json);
            Assert.AreEqual(fresh.maxQ, shielded.qPa, 1e-6, "the peak is the longer flight's, not the truncated one");
        }
    }
}
