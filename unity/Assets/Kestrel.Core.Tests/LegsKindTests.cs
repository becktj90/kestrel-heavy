using System.IO;
using Kestrel.Core.Data;
using Kestrel.Core.Designer;
using Kestrel.Core.Flight;
using Kestrel.Core.Hangar;
using Kestrel.Core.Json;
using Kestrel.Core.Save;
using Kestrel.Core.Vehicle;
using NUnit.Framework;

namespace Kestrel.Core.Tests
{
    /// <summary>Audit M-17: the legs chip must write the key physics reads (<c>legs.kind</c>), and the kind must change
    /// leg mass and the landing-speed limit.</summary>
    public class LegsKindTests
    {
        static JsonObject Stock()
        {
            foreach (JsonObject p in MiniJson.ParseObject(File.ReadAllText(Path.Combine(Golden.Root, "data", "presets.json"))).Arr("presets"))
                if (p.Str("id") == "stock") return DesignMigration.Migrate(JsonMut.CloneObject(p));
            Assert.Fail("stock preset");
            return null;
        }

        static double Stage0Dry(JsonObject json) => Mass.StageMasses(Golden.Catalog, Design.FromJson(json))[0].dry;

        [Test]
        public void HeavyLegs_ReachThePhysics()
        {
            var light = Stock();
            JsonMut.Set(light.Obj("landing"), "legs", false); // the stock preset already has legs; start without
            Assert.IsTrue(HangarEditor.SetLegsKind(light, "light").changed, "arms legs on a design that had none");
            Assert.IsTrue(light.Obj("landing").Bool("legs"), "SetLegsKind arms the legs");
            var heavy = JsonMut.CloneObject(light);
            var edit = HangarEditor.SetLegsKind(heavy, "heavy");
            Assert.IsTrue(edit.changed);
            Assert.AreEqual("light", edit.from);
            Assert.AreEqual("heavy", edit.to);

            Assert.AreEqual("heavy", heavy.Obj("legs").Str("kind"), "writes legs.kind");
            Assert.IsFalse(heavy.Obj("landing").ContainsKey("legsKind"), "no stray landing.legsKind");
            var d = Design.FromJson(heavy);
            Assert.AreEqual("heavy", d.legsKind, "Design.FromJson sees the kind");
            Assert.IsTrue(d.legs);
            Assert.AreEqual(RecoveryModel.HeavyVLeg, RecoveryModel.VLeg(d.legsKind), "landing-speed limit is 4 m/s, not the 2 m/s default");
            Assert.AreEqual(RecoveryModel.LightVLeg, RecoveryModel.VLeg(Design.FromJson(light).legsKind));

            double dl = Stage0Dry(light), dh = Stage0Dry(heavy);
            // Stage-1 dry = base × (1 + leg fraction) + grid fins + RCS, so heavy adds 3% of the base (9% vs 6%), as in Balance.
            double ratio = (1 + RecoveryModel.HeavyLegFraction) / (1 + RecoveryModel.LightLegFraction);
            Assert.Greater(dh, dl, "heavy legs weigh more");
            Assert.LessOrEqual(dh / dl, ratio + 1e-9, "never more than the 9%/6% ratio (fins and RCS are not scaled)");
            Assert.Greater(dh / dl, 1.02, "close to the 9%/6% ratio");
        }

        [Test]
        public void LightLegs_KeepTheOldMass()
        {
            var noKind = Stock();
            JsonMut.Set(noKind.Obj("landing") ?? new JsonObject(), "legs", true);
            if (noKind.Obj("landing") == null) JsonMut.Set(noKind, "landing", MiniJson.ParseObject("{\"legs\":true}"));
            var light = JsonMut.CloneObject(noKind);
            HangarEditor.SetLegsKind(light, "light");
            Assert.AreEqual(Stage0Dry(noKind), Stage0Dry(light), 1e-9, "absent kind and light are both the v2 +6%");
        }

        [Test]
        public void OldChipKey_IsReadAndMigrated()
        {
            var old = Stock();
            JsonMut.Set(old, "landing", MiniJson.ParseObject("{\"legs\":true,\"gridFins\":false,\"rcs\":false,\"legsKind\":\"heavy\"}"));
            Assert.AreEqual("heavy", Design.FromJson(old).legsKind, "a save from the old chip keeps heavy legs");
            Assert.AreEqual("heavy", HangarEditor.LegsKind(old));
            var edit = HangarEditor.SetLegsKind(old, "heavy");
            Assert.IsTrue(edit.changed, "moves the stale key");
            Assert.AreEqual("heavy", old.Obj("legs").Str("kind"));
            Assert.IsFalse(old.Obj("landing").ContainsKey("legsKind"));
            CollectionAssert.DoesNotContain(old.Obj("landing").Order, "legsKind", "gone from the key order too");
            Assert.DoesNotThrow(() => JsonWriter.Stringify(old), "the edited save still serializes");
            Assert.DoesNotThrow(() => JsonMut.CloneObject(old), "and clones (HangarSession.Apply snapshots it)");
            Assert.IsFalse(HangarEditor.SetLegsKind(old, "heavy").changed, "nothing left to change");
        }
    }
}
