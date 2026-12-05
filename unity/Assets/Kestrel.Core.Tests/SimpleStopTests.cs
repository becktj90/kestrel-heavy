// Audit B-10: the Simple layer hides warnings, but must never read "This design is ready to fly." over a flight
// that will fail. It shows one plain-language stop instead. Launch stays enabled (warnings never disable it).
using System.Collections.Generic;
using Kestrel.Core.Data;
using Kestrel.Core.Designer;
using Kestrel.Core.Flight;
using Kestrel.Core.Hangar;
using Kestrel.Core.Json;
using Kestrel.Core.Vehicle;
using NUnit.Framework;

namespace Kestrel.Core.Tests
{
    public class SimpleStopTests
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

        static EngineeringReport Report(params Issue[] warnings)
            => new EngineeringReport { ok = true, blocks = new List<Issue>(), warnings = new List<Issue>(warnings) };

        [Test]
        public void Simple_StillReadsReady_WhenNoWarningStopsTheFlight()
        {
            var p = Experience.Present(Report(new Issue { code = "twr-marginal", tab = "engines", msg = "slow" }), "simple");
            Assert.AreEqual(Experience.Ready, p.next);
            Assert.IsFalse(p.stop);
            Assert.IsEmpty(p.warnings);
        }

        [Test]
        public void Simple_ShowsOnePlainStop_ForARedRisk()
        {
            var p = Experience.Present(Report(
                new Issue { code = "unstable", tab = "aero", msg = "1.0 cal" },
                new Issue { code = "risk-structural-maxq", tab = "aero", msg = "Structural break-up at 48 kPa", kid = "Too much air push breaks it.", stop = true },
                new Issue { code = "risk-tumble", tab = "aero", msg = "Tumble", kid = "It flips.", stop = true }), "simple");
            Assert.IsTrue(p.stop);
            Assert.AreEqual("Too much air push breaks it.", p.next, "kid words, not engineer words");
            Assert.AreEqual(1, p.warnings.Count, "a single stop");
            Assert.AreEqual("risk-structural-maxq", p.warnings[0].code);
            Assert.IsTrue(p.ok, "presentation only: the report is unchanged");
        }

        [Test]
        public void Simple_StopsOnDeltaVShortOfTheGoal_AndOnBaseHeating()
        {
            var shortDv = Experience.Present(Report(new Issue { code = "dv-margin", tab = "propellants", msg = "About 300 m/s short of LEO.", stop = true }), "simple");
            Assert.AreEqual(Experience.ShortStop, shortDv.next);
            var thinMargin = Experience.Present(Report(new Issue { code = "dv-margin", tab = "propellants", msg = "Only 3% margin." }), "simple");
            Assert.AreEqual(Experience.Ready, thinMargin.next, "a thin but positive margin can still fly");
            var heat = Experience.Present(Report(new Issue { code = "base-heat", tab = "engines", msg = "18 engines", kid = "Too hot." }), "simple");
            Assert.AreEqual("Too hot.", heat.next);
        }

        [Test]
        public void Validate_MarksNegativeDeltaVMargin_AsAStop()
        {
            var j = HangarEditor.ForkTemplate(hangar.Template("workhorse"));
            JsonMut.Set(j.Obj("payload"), "mass", 30000.0);
            var r = Validate.Engineering(catalog, j);
            var dv = r.warnings.Find(w => w.code == "dv-margin");
            Assert.IsNotNull(dv, "a 30 t payload is short of orbit: " + string.Join(",", r.warnings.ConvertAll(w => w.code)) + " blocks " + string.Join(",", r.blocks.ConvertAll(b => b.code)) + " margin " + r.readout?.margin);
            Assert.IsTrue(dv.stop);
            Assert.AreNotEqual(Experience.Ready, Experience.Present(r, "simple").next);
        }

        [Test]
        public void Standard_AndEngineer_AreUnchanged()
        {
            var report = Report(new Issue { code = "risk-thermal", tab = "engines", msg = "Thermal failure", kid = "Too hot.", stop = true });
            Assert.IsFalse(Experience.Present(report, "standard").stop);
            Assert.AreEqual("Too hot.", Experience.Present(report, "standard").next);
            Assert.AreEqual("Thermal failure", Experience.Present(report, "engineer").next);
        }

        /// <summary>The audit B-10 repro: the lander template with a no-op mixture edit (which switches the failure model
        /// on) breaks up at max-Q on every FlightBatch seed. Simple used to read Ready on it.</summary>
        [Test]
        public void Simple_DoesNotSayReady_OnADesignTheBatchScoresZero()
        {
            var j = HangarEditor.ForkTemplate(hangar.Template("lander"));
            DesignerKnobs.SetMixtureOffset(j, 0, 0);
            Readout.Reference(catalog, j);
            var report = Validate.Engineering(catalog, j);
            Assert.IsTrue(report.ok, "warnings only: launch stays enabled");

            var mission = campaign.Mission(3);
            var design = Design.FromJson(j);
            int passed = 0;
            foreach (var seed in campaign.Seeds)
            {
                var f = FlightBatch.Fly(catalog, mission, design, seed);
                if (f.passed) passed++;
                Assert.AreEqual("structural-maxq", f.failure, "seed " + seed + ": a deterministic failure");
            }
            Assert.AreEqual(0, passed, "FlightBatch scores it 0/" + campaign.Seeds.Count);

            var simple = Experience.Present(report, "simple");
            Assert.AreNotEqual(Experience.Ready, simple.next);
            Assert.IsTrue(simple.stop);
            Assert.AreEqual(1, simple.warnings.Count);
            StringAssert.StartsWith("risk-", simple.warnings[0].code);
        }
    }
}
