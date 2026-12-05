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

        static FlightRisk Red(string kind, string kid) => new FlightRisk { kind = kind, level = "red", kid = kid, engineer = kind, tab = "aero" };

        static EngineeringReport Report(QuickReadout r) => new EngineeringReport { ok = true, readout = r };

        static QuickReadout Readout0(double margin = 0.2, params FlightRisk[] risks)
            => new QuickReadout { margin = margin, fairingFits = true, maxQStale = false, minCar = 3, risks = new List<FlightRisk>(risks) };

        [Test]
        public void Simple_StillReadsReady_WhenNothingWillFail()
        {
            Assert.AreEqual(Experience.Ready, Experience.Present(Report(Readout0()), "simple").next);
            Assert.AreEqual(Experience.Ready, Experience.Present(new EngineeringReport { ok = true }, "simple").next, "no readout: nothing to stop on");
            var warned = new EngineeringReport { ok = true, readout = Readout0() };
            warned.warnings.Add(new Issue { code = "twr-marginal", tab = "engines", msg = "slow" });
            var p = Experience.Present(warned, "simple");
            Assert.AreEqual(Experience.Ready, p.next);
            Assert.IsFalse(p.stop);
            Assert.IsEmpty(p.warnings);
        }

        [Test]
        public void Simple_ShowsOnePlainStop_ForACertainRedPrediction()
        {
            var report = Report(Readout0(0.2, Red("structural-maxq", "Too much air push breaks it."), Red("thermal", "It overheats.")));
            report.warnings.Add(new Issue { code = "unstable", tab = "aero", msg = "1.0 cal" });
            var p = Experience.Present(report, "simple");
            Assert.IsTrue(p.stop);
            Assert.AreEqual("Too much air push breaks it.", p.next, "kid words");
            Assert.AreEqual(1, p.warnings.Count, "a single stop");
            Assert.AreEqual("structural-maxq", p.warnings[0].code);
            Assert.IsTrue(p.ok, "presentation only: the report is unchanged, Launch stays enabled");
            Assert.IsTrue(LaunchGate.Evaluate(report, report.readout).CanLaunch);
        }

        [Test]
        public void Simple_DoesNotStop_ForATumbleTheGimbalHolds_OrASeededEvent()
        {
            var held = Readout0(0.2, Red("tumble", "It flips."));   // minCar 3 and a fresh ascent: control holds it
            Assert.AreEqual(Experience.Ready, Experience.Present(Report(held), "simple").next);
            var weak = Readout0(0.2, Red("tumble", "It flips.")); weak.minCar = 0.6;
            Assert.AreEqual("It flips.", Experience.Present(Report(weak), "simple").next, "real loss of control is still a stop");
            var seeded = Readout0(0.2, new FlightRisk { kind = "engine-out", level = "red", kid = "An engine quits.", odds = 0.1 });
            Assert.AreEqual(Experience.Ready, Experience.Present(Report(seeded), "simple").next, "a fair random event is not certain");
            foreach (var kind in new[] { "engine-out", "separation-collision" })
            {
                var cached = Readout0(0.2, new FlightRisk { kind = kind, level = "red", kid = "Bad luck.", odds = 0.1 });
                cached.predictedFailure = new FailureEvent { kind = kind, kid = "Bad luck.", jittered = kind == "separation-collision" };
                var p = Experience.Present(Report(cached), "simple");
                Assert.AreEqual(Experience.Ready, p.next, kind + ": the cached seeded flight is not certain");
                Assert.IsFalse(p.stop, kind);
                Assert.IsNotNull(cached.predictedFailure, "the cached readout is not edited");
                Assert.AreEqual(1, cached.risks.Count);
            }
            // A nominal separation collision (no jitter scaled the push, e.g. random events off) is certain: still a stop.
            var nominalSep = Readout0(0.2, new FlightRisk { kind = "separation-collision", level = "red", kid = "The stages bump.", odds = 0 });
            nominalSep.predictedFailure = new FailureEvent { kind = "separation-collision", kid = "The stages bump." };
            var nominal = Experience.Present(Report(nominalSep), "simple");
            Assert.IsTrue(nominal.stop);
            Assert.AreEqual("The stages bump.", nominal.next);
            var masked = Readout0(0.2, Red("bad-mixture", "It sputters."), Red("thermal", "It overheats."));
            Assert.AreEqual("It overheats.", Experience.Present(Report(masked), "simple").next, "a random row does not hide a certain one");
            var certain = Readout0();
            certain.predictedFailure = new FailureEvent { kind = "structural-maxq", kid = "It breaks." };
            var stopped = Experience.Present(Report(certain), "simple");
            Assert.IsTrue(stopped.stop, "a deterministic predicted failure is still a stop");
            Assert.AreEqual("It breaks.", stopped.next);
        }

        [Test]
        public void Simple_DoesNotStop_ForAGustOnlyLegCollapse_ButStopsForANominalOne()
        {
            var gusted = Readout0(0.2, new FlightRisk { kind = "leg-collapse", level = "red", kid = "A gust folded the legs.", odds = 0.1 });
            gusted.predictedFailure = new FailureEvent { kind = "leg-collapse", kid = "A gust folded the legs.", gusted = true };
            var p = Experience.Present(Report(gusted), "simple");
            Assert.AreEqual(Experience.Ready, p.next, "a cached gust-only collapse is not certain");
            Assert.IsFalse(p.stop);
            Assert.IsNotNull(gusted.predictedFailure, "the cached readout is not edited");
            Assert.IsTrue(gusted.predictedFailure.gusted);

            var nominal = Readout0(0.2, new FlightRisk { kind = "leg-collapse", level = "red", kid = "The legs folded.", odds = 0 });
            nominal.predictedFailure = new FailureEvent { kind = "leg-collapse", kid = "The legs folded." };
            var stopped = Experience.Present(Report(nominal), "simple");
            Assert.IsTrue(stopped.stop, "a nominal leg collapse is still a stop");
            Assert.AreEqual("The legs folded.", stopped.next);
        }

        [Test]
        public void Simple_StopsWhenDeltaVIsShort_ExceptAHopThatReachesItsApogee()
        {
            var shortDv = Experience.Present(Report(Readout0(-0.1)), "simple");
            Assert.AreEqual(LaunchGate.TooSlow, shortDv.next);
            Assert.IsTrue(shortDv.stop);
            var hop = Readout0(-0.1); hop.suborbital = true; hop.targetAlt = 100000; hop.predictedApo_m = 120000;
            Assert.IsTrue(hop.ReachesApogee);
            Assert.AreEqual(Experience.Ready, Experience.Present(Report(hop), "simple").next, "the cached ascent reaches the band, so it is not too slow");
            Assert.AreEqual(Experience.Ready, Experience.Present(Report(Readout0(0.03)), "simple").next, "a thin positive margin still flies");
        }

        [Test]
        public void Simple_StopsWhenTheCargoDoesNotFit()
        {
            var r = Readout0(); r.fairingFits = false;
            Assert.AreEqual(LaunchGate.NoFit, Experience.Present(Report(r), "simple").next);
        }

        [Test]
        public void Simple_NeverReplacesAHardBlock_AndFollowsTheGateOnAStaleAscent()
        {
            var stale = Readout0(0.2, Red("structural-maxq", "Too much air push breaks it.")); stale.maxQStale = true;
            Assert.AreEqual(LaunchGate.Evaluate(Report(stale), stale).Line, Experience.Present(Report(stale), "simple").next, "same line as the launch gate");
            var checking = Readout0(); checking.maxQStale = true;
            Assert.AreEqual(Experience.Ready, Experience.Present(Report(checking), "simple").next, "a stale ascent with nothing red is Checking, not a stop");
            var blocked = Report(Readout0(0.2, Red("thermal", "It overheats.")));
            blocked.ok = false;
            blocked.blocks.Add(new Issue { code = "zero-engines", tab = "engines", msg = "Every stage needs an engine." });
            var p = Experience.Present(blocked, "simple");
            Assert.IsFalse(p.stop, "blocks keep their own words");
            Assert.AreEqual("Every stage needs an engine.", p.next);
        }

        [Test]
        public void Standard_AndEngineer_AreUnchanged()
        {
            var report = Report(Readout0(0.2, Red("thermal", "Too hot.")));
            report.warnings.Add(new Issue { code = "risk-thermal", tab = "engines", msg = "Thermal failure", kid = "Too hot." });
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
            Assert.IsTrue(simple.stop, "readout " + (report.readout == null ? "missing" : report.readout.risks == null ? "no risks" : report.readout.risks.Count + " risks"));
            Assert.AreEqual(1, simple.warnings.Count);
        }
    }
}
