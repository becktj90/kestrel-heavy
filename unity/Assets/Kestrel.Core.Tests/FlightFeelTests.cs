// A3 (gameplay brief 2026-12-27): speed and danger are felt, and the danger cues read the load that breaks the
// airframe. Before, they read the predicted peak, so all 20 starters turned "scorched" at max-Q, at 22% of the
// real limit or at 98%.
using System;
using Kestrel.Core.Designer;
using Kestrel.Core.Feel;
using Kestrel.Core.Flight;
using Kestrel.Core.Hangar;
using Kestrel.Core.Physics;
using Kestrel.Core.Vehicle;
using NUnit.Framework;

namespace Kestrel.Core.Tests
{
    public class FlightFeelTests
    {
        const double Dt = 1.0 / 60.0;

        static FlightSample Climb(double qShare, double g = 1.5) => new FlightSample
        {
            Running = true, HasAttitude = true, AttitudeDeg = 80, VehicleHeight = 70, Altitude = 9000, Speed = 400, Mach = 1.3,
            Health01 = 1, Fuel01 = 0.6, ThrustFraction = 1, QLimitPa = 60000, DynPressure = 60000 * qShare, FeltG = g,
        };

        static double Tremble(double qShare, bool reduced = false)
        {
            var p = new FlightPresenter(4);
            var s = Climb(qShare);
            double most = 0;
            for (int i = 0; i < 120; i++)
            {
                p.Step(s, Dt, reduced);
                if (i > 30) most = Math.Max(most, Math.Max(Math.Abs(p.ShakeX), Math.Abs(p.ShakeY)));
            }
            return most;
        }

        /// <summary>KH-6's starter peaks at about a quarter of its limit, KH-4's at 98%. Only the second may look hurt.</summary>
        [Test]
        public void DangerColour_TellsASafeStarterFromAMarginalOne()
        {
            Assert.AreEqual("nominal", PeakBand(6));
            Assert.AreEqual("scorched", PeakBand(4));
        }

        static string PeakBand(int index)
        {
            var cat = Golden.Catalog;
            var mission = Campaign.Load(Golden.Root).Mission(index);
            var json = HomeAutoBuild.Choose(cat, HangarData.LoadFromRepo(Golden.Root).templates, mission).Design;
            ReferenceAscent.Reset();
            var r = ReferenceAscent.Simulate(cat, json);
            Assert.IsNull(r.failure, "KH-" + index + " flies intact");
            double limit = FailureMonitor.StructuralQLimPa(cat, Design.FromJson(json));
            return AirframeBand.Of(AirframeBand.Integrity(r.maxQ, limit, 1));
        }

        [Test]
        public void Band_ClimbsToCriticalAtTheLimit()
        {
            string At(double share) => AirframeBand.Of(AirframeBand.Integrity(share * 50000, 50000, 1));
            Assert.AreEqual("nominal", At(0.75));
            Assert.AreEqual("warm", At(0.85));
            Assert.AreEqual("scorched", At(0.95));
            Assert.AreEqual("critical", At(1.0));
        }

        [Test]
        public void Buffet_OnlyNearTheLimit_AndBuilds()
        {
            Assert.AreEqual(0, Tremble(0.5), 1e-9, "room to spare: steady picture");
            double mid = Tremble(0.8), high = Tremble(0.98);
            Assert.That(mid, Is.GreaterThan(0));
            Assert.That(high, Is.GreaterThan(mid * 2));
            Assert.That(high, Is.LessThanOrEqualTo(70 * CameraRig.BuffetScale + 1e-9), "bounded");
            Assert.AreEqual(0, Tremble(0.98, reduced: true), 0, "reduce motion: none");
        }

        [Test]
        public void HardPush_OpensTheView_AndCutoffLetsItSettle()
        {
            var p = new FlightPresenter(4);
            var s = Climb(0.1, 1.2);
            for (int i = 0; i < 180; i++) p.Step(s, Dt, false);
            double gentle = p.FovScale;
            s.FeltG = 4.5;
            double before = p.FovScale;
            p.Step(s, Dt, false);
            Assert.That(Math.Abs(p.FovScale - before), Is.LessThan(0.004), "no pop");
            for (int i = 0; i < 180; i++) p.Step(s, Dt, false);
            double hard = p.FovScale;
            Assert.That(hard, Is.GreaterThan(gentle + 0.02));
            Assert.That(hard, Is.LessThan(1.15), "inside FlightJuice's clamp");

            s.ThrustFraction = 0; s.FeltG = 0;
            p.Step(s, Dt, false);
            Assert.AreEqual(10, p.HapticMs, "engine cutoff is felt");
            p.Step(s, Dt, false);
            Assert.AreEqual(0, p.HapticMs, "once");
            for (int i = 0; i < 240; i++) p.Step(s, Dt, false);
            Assert.That(p.FovScale, Is.LessThan(gentle));
        }

        /// <summary>A real flight to orbit: the sim still holds its last powered thrust after cutoff, and the coast plays on.</summary>
        [Test]
        public void LiveCutoff_LetsTheViewSettleThroughTheCoast()
        {
            var campaign = StarterFixture.Campaign;
            var mission = campaign.Mission(6);
            var hangar = HangarData.LoadFromRepo(Golden.Root);
            var design = Design.FromJson(HomeAutoBuild.Choose(StarterFixture.Catalog, hangar.templates, mission).Design);
            AscentSim sim = null;
            double powered = 0;
            FlightBatch.Fly(StarterFixture.Catalog, mission, design, campaign.Seeds[0], (d, s) =>
            {
                sim = s;
                if (s.Thrusting) powered = CameraRig.FeltG(s.Thrusting, s.LastThrust, s.Y[4]);
            });
            Assert.IsNotNull(sim);
            Assert.IsTrue(sim.Done);
            Assert.IsFalse(sim.Thrusting, "engine cut off");
            Assert.That(sim.LastThrust, Is.GreaterThan(0), "the reading that must not leak into the coast");
            Assert.That(powered, Is.GreaterThan(1), "pushed hard just before cutoff");

            var p = new FlightPresenter(4);
            var sample = Climb(0.0, powered);
            sample.Mach = 0;
            for (int i = 0; i < 240; i++) p.Step(sample, Dt, false);
            double pushed = p.FovScale;
            sample.ThrustFraction = 0;
            sample.FeltG = CameraRig.FeltG(sim.Thrusting, sim.LastThrust, sim.Y[4]);
            Assert.AreEqual(0, sample.FeltG, 0, "no push in the coast");
            for (int i = 0; i < 240; i++) p.Step(sample, Dt, false);
            Assert.That(p.FovScale, Is.LessThan(pushed - 0.005), "the view settles");
        }

        [Test]
        public void ReduceMotion_HoldsTheViewStill()
        {
            var p = new FlightPresenter(4);
            var s = Climb(0.98, 5);
            for (int i = 0; i < 60; i++) p.Step(s, Dt, true);
            s.ThrustFraction = 0;
            p.Step(s, Dt, true);
            Assert.AreEqual(1, p.FovScale, 0);
            Assert.AreEqual(0, p.Buffet, 0);
            Assert.AreEqual(0, p.HapticMs);
        }
    }
}
