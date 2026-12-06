// The transfer / departure burn flown after the parking orbit (Kestrel.Core.Flight.DepartureBurn): the burn math, the
// show's phases (hold the report, play, skip), the result-card wording, and that a burn is "covered" exactly when the
// campaign's own departure check says so, for every departure mission's default design.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Kestrel.Core.Data;
using Kestrel.Core.Flight;
using Kestrel.Core.Hangar;
using Kestrel.Core.Json;
using Kestrel.Core.Physics;
using Kestrel.Core.Vehicle;
using NUnit.Framework;

namespace Kestrel.Core.Tests
{
    public class DepartureBurnTests
    {
        static Catalog catalog;
        static Campaign campaign;
        static HangarData hangar;

        static readonly string[] Departing = { "m7", "m9", "m10", "m15", "m17", "m18", "m19", "m20" };

        [OneTimeSetUp]
        public void Load()
        {
            catalog = Catalog.LoadFromRepo(Golden.Root);
            campaign = Campaign.Load(Golden.Root);
            hangar = HangarData.LoadFromRepo(Golden.Root);
        }

        const double G0 = Atmosphere.G0;

        static DepartureStage[] OneStage(double m0, double prop, double isp, double thrust)
            => new[] { new DepartureStage(m0, prop, isp, thrust) };

        static double Dv(double m0, double prop, double isp) => isp * G0 * Math.Log(m0 / (m0 - prop));

        static DepartureBurn Gto(double available, double tw = 1.0, IReadOnlyList<DepartureStage> stages = null)
            => DepartureBurn.Compute("ellipse", 35786, 0, 200e3, available, tw, stages);

        static DepartureBurn Tli(double available, double tw = 1.0)
            => DepartureBurn.Compute("c3", 0, -2, 200e3, available, tw, null);

        // ---- burn math ----

        [Test]
        public void Need_IsTheScoresOwnRequiredDv()
        {
            var gto = Gto(5000);
            Assert.That(gto.NeedMps / 1.015, Is.InRange(2450, 2460), "200 km to GTO");
            Assert.AreEqual(MissionScore.DepartureRequiredMps("ellipse", 35786, 0, 200e3, 1.0), gto.NeedMps, 1e-9);
            var tli = Tli(5000);
            Assert.That(tli.NeedMps / 1.015, Is.InRange(3100, 3160), "200 km to C3 -2");
            Assert.AreEqual(MissionScore.DepartureRequiredMps("c3", 0, -2, 200e3, 1.0), tli.NeedMps, 1e-9);
            Assert.AreEqual(MissionScore.DepartureRequiredMps("ellipse", 35786, 0, 200e3, 0.2), Gto(5000, 0.2).NeedMps, 1e-9, "low T/W loss");
        }

        [Test]
        public void AtExactlyTheRequiredDv_TheTargetIsReached()
        {
            var gto = Gto(Gto(0).NeedMps);
            Assert.IsTrue(gto.Covered);
            Assert.AreEqual(35786, gto.ReachedApoKm, 1e-6);
            Assert.AreEqual(0, gto.ShortMps, 1e-9);
            Assert.AreEqual(0, gto.LeftMps, 1e-9);
            var tli = Tli(Tli(0).NeedMps);
            Assert.IsTrue(tli.Covered);
            Assert.AreEqual(-2, tli.ReachedC3, 1e-9);
            Assert.IsFalse(tli.Escape);
            Assert.IsTrue(tli.ReachesMoon, "C3 -2 climbs past the Moon's distance");
        }

        [Test]
        public void SpareDv_IsNotSpent()
        {
            var gto = Gto(4000);
            Assert.AreEqual(gto.NeedMps, gto.SpentMps, 1e-9);
            Assert.AreEqual(4000 - gto.NeedMps, gto.LeftMps, 1e-9);
            Assert.AreEqual(35786, gto.ReachedApoKm, 1e-6);
        }

        [Test]
        public void ShortDv_ReachesLess_AndSaysByHowMuch()
        {
            var full = Gto(Gto(0).NeedMps);
            var gto = Gto(full.NeedMps - 500);
            Assert.IsFalse(gto.Covered);
            Assert.AreEqual(500, gto.ShortMps, 1e-9);
            Assert.AreEqual(gto.AvailableMps, gto.SpentMps, 1e-9);
            Assert.Less(gto.ReachedApoKm, 20000);
            Assert.Greater(gto.ReachedApoKm, 200);
            // Vis-viva by hand: the effective impulsive Δv is the spent Δv over (1 + loss).
            double r = Gravity.R_EARTH + 200e3, v = Math.Sqrt(Gravity.MU_EARTH / r) + gto.SpentMps / 1.015;
            double a = 1 / (2 / r - v * v / Gravity.MU_EARTH);
            Assert.AreEqual((2 * a - r - Gravity.R_EARTH) / 1000, gto.ReachedApoKm, 1e-6);
            Assert.AreEqual((v * v - 2 * Gravity.MU_EARTH / r) / 1e6, gto.ReachedC3, 1e-9);
            var tli = Tli(Tli(0).NeedMps - 100);
            Assert.Less(tli.ReachedC3, -2);
        }

        [Test]
        public void AlmostEnough_IsStillShort_AndTheCheckAgrees()
        {
            double need = Gto(0).NeedMps;
            Assert.IsFalse(Gto(need - 0.01).Covered);
            Assert.IsTrue(Gto(need - 5e-7).Covered, "the score's own 1e-6 tolerance");
        }

        [Test]
        public void AnEscapeTarget_AboveZeroC3_HasNoApogee()
        {
            var b = DepartureBurn.Compute("c3", 0, 1.0, 200e3, 6000, 1.0, null);
            Assert.IsTrue(b.Escape);
            Assert.IsTrue(double.IsPositiveInfinity(b.ReachedApoKm));
        }

        [Test]
        public void BurnTime_IsTheRocketEquationByHand()
        {
            // 20 t stack, 15 t propellant, Isp 450 s, 100 kN.
            const double m0 = 20000, prop = 15000, isp = 450, f = 100e3;
            double available = Dv(m0, prop, isp);
            var b = Gto(available, f / (m0 * G0), OneStage(m0, prop, isp, f));
            double used = m0 * (1 - Math.Exp(-b.NeedMps / (isp * G0)));
            Assert.AreEqual(used, b.PropellantKg, 1e-6);
            Assert.AreEqual(used * isp * G0 / f, b.BurnSeconds, 1e-6);
            Assert.Less(b.PropellantKg, prop);
        }

        [Test]
        public void BurnTime_RunsOnThroughTheNextStage()
        {
            var stages = new[] { new DepartureStage(30000, 1000, 340, 400e3), new DepartureStage(12000, 9000, 450, 100e3) };
            double first = Dv(30000, 1000, 340);
            var b = Gto(first + Dv(12000, 9000, 450), 1.2, stages);
            double rest = b.NeedMps - first;
            double prop2 = 12000 * (1 - Math.Exp(-rest / (450 * G0)));
            Assert.AreEqual(1000 + prop2, b.PropellantKg, 1e-6);
            Assert.AreEqual(1000 * 340 * G0 / 400e3 + prop2 * 450 * G0 / 100e3, b.BurnSeconds, 1e-6);
        }

        [Test]
        public void WithoutStageDetail_TheBurnTimeIsUnknown()
        {
            Assert.IsTrue(double.IsNaN(Gto(3000).BurnSeconds));
            Assert.IsTrue(double.IsNaN(Gto(3000).PropellantKg));
        }

        [TestCase(3000.0)]
        [TestCase(1500.0)]
        public void Profile_ClimbsMonotonically_AndEndsAtTheFinalValues(double available)
        {
            var stages = OneStage(20000, 20000 * (1 - Math.Exp(-available / (450 * G0))), 450, 100e3);
            foreach (var b in new[] { Gto(available, 0.5, stages), Gto(available) })
            {
                Assert.GreaterOrEqual(b.Profile.Count, 60);
                var start = b.At(0);
                Assert.AreEqual(0, start.SpentMps, 1e-9);
                Assert.AreEqual(200, start.ApoKm, 1e-6);
                var prev = start;
                for (int i = 1; i <= 500; i++)
                {
                    var s = b.At(i / 500.0);
                    Assert.GreaterOrEqual(s.SpentMps, prev.SpentMps - 1e-9);
                    Assert.GreaterOrEqual(s.ApoKm, prev.ApoKm - 1e-9);
                    Assert.GreaterOrEqual(s.C3Km2PerS2, prev.C3Km2PerS2 - 1e-9);
                    prev = s;
                }
                Assert.AreEqual(b.SpentMps, prev.SpentMps, 1e-9);
                Assert.AreEqual(b.ReachedApoKm, prev.ApoKm, 1e-9);
                Assert.AreEqual(b.ReachedC3, prev.C3Km2PerS2, 1e-9);
                Assert.AreEqual(b.SpentMps, b.At(2).SpentMps, 1e-9, "clamped");
                Assert.AreEqual(0, b.At(-1).SpentMps, 1e-9, "clamped");
            }
        }

        [Test]
        public void Profile_IsSampledInBurnTime_SoALighteningStageGainsFaster()
        {
            var b = Gto(3000, 0.5, OneStage(20000, 20000 * (1 - Math.Exp(-3000 / (450 * G0))), 450, 100e3));
            Assert.Less(b.At(0.5).SpentMps, b.SpentMps * 0.5);
        }

        // ---- when there is a burn ----

        [Test]
        public void Plan_OnlyForAParkedDepartureWithFuel()
        {
            var gto = campaign.ById("m7");
            Assert.IsNotNull(DepartureBurn.Plan(gto, 204e3, 197e3, -60, 3000, 1.0, null));
            Assert.IsNull(DepartureBurn.Plan(campaign.ById("m3"), 200e3, 200e3, -60, 3000, 1.0, null), "not a departure mission");
            Assert.IsNull(DepartureBurn.Plan(gto, 204e3, 120e3, -60, 3000, 1.0, null), "parking perigee out of band");
            Assert.IsNull(DepartureBurn.Plan(gto, 35786e3, 200e3, -16, 3000, 1.0, null), "already on the transfer");
            Assert.IsNull(DepartureBurn.Plan(gto, 200e3, 200e3, -60, 0.4, 1.0, null), "nothing left to light");
            Assert.IsNull(DepartureBurn.Plan(gto, 200e3, 200e3, -60, double.NaN, 1.0, null));
            Assert.IsNull(DepartureBurn.Plan(null, 200e3, 200e3, -60, 3000, 1.0, null));
        }

        // ---- the missions: a covered burn is a pass, by the campaign's own rule ----

        static Design Winner(string id)
        {
            var file = MiniJson.ParseObject(File.ReadAllText(Path.Combine(Golden.Root, "data", "golden", "campaign-winners.json")));
            foreach (JsonObject row in file.Arr("missions"))
                if (row.Str("id") == id) return Design.FromJson((JsonObject)row.Arr("designs")[0]);
            return null;
        }

        static IEnumerable<string> DepartureMissions() => Departing;

        [TestCaseSource(nameof(DepartureMissions))]
        public void TheDefaultDesign_FliesItsBurn_AndPasses(string id)
        {
            var row = campaign.ById(id);
            var starter = Winner(id);
            var home = Design.FromJson(HomeAutoBuild.Choose(catalog, hangar.templates, row).Design);
            foreach (var (name, design) in new[] { ("starter", starter), ("home", home) })
            {
                var flight = FlightBatch.Fly(catalog, row, design, 1);
                var extra = FlightDebrief.FromFlight(flight);
                var burn = DepartureBurn.Plan(row, flight.apoKm * 1000, flight.periKm * 1000, flight.c3Km2PerS2, flight.departDv, flight.departTW, flight.departStages);
                Assert.IsNotNull(burn, id + " " + name + " parks and has a burn: " + flight.outcome + " " + flight.failure);
                TestContext.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "{0} {1}: park {2:0}x{3:0} km, need {4:0} m/s, have {5:0} m/s, T/W {6:0.00}, burn {7:0} s, {8:0} kg, apo {9:0} km, C3 {10:0.00}, passed {11}",
                    id, name, flight.periKm, flight.apoKm, burn.NeedMps, burn.AvailableMps, flight.departTW, burn.BurnSeconds, burn.PropellantKg, burn.ReachedApoKm, burn.ReachedC3, flight.passed));
                Assert.AreEqual(flight.departReqDv, burn.NeedMps, 1e-9, id + " " + name);
                Assert.AreEqual(FlightDebrief.DepartureMet(row, extra), burn.Covered, id + " " + name);
                Assert.AreEqual(MissionScore.TargetMet(row.TargetKind, row.ApoKm, row.PeriKm, row.C3Km2PerS2, flight.apoKm * 1000,
                    flight.periKm * 1000, flight.c3Km2PerS2, burn.Covered, out _), burn.Covered, id + " " + name);
                Assert.IsTrue(burn.Covered, id + " " + name + " covers the burn");
                Assert.Greater(burn.BurnSeconds, 10, id);
                if (name == "starter") Assert.IsTrue(flight.passed, id + " starter passes the mission");
            }
        }

        [TestCaseSource(nameof(DepartureMissions))]
        public void EitherSideOfTheRequiredDv_BurnAndScoreFlipTogether(string id)
        {
            var row = campaign.ById(id);
            var flight = FlightBatch.Fly(catalog, row, Winner(id), 1);
            foreach (double margin in new[] { -500.0, -1, -0.01, 0, 0.01, 500 })
            {
                var extra = FlightDebrief.FromFlight(flight);
                extra.DepartureDv = flight.departReqDv + margin;
                var burn = DepartureBurn.Plan(row, flight.apoKm * 1000, flight.periKm * 1000, flight.c3Km2PerS2, extra.DepartureDv, flight.departTW, flight.departStages);
                Assert.AreEqual(margin >= 0, burn.Covered, id + " " + margin);
                Assert.AreEqual(burn.Covered, FlightDebrief.GoalMet(row, true, flight.apoKm * 1000, flight.periKm * 1000, flight.maxG, flight.landingGrade, extra), id + " " + margin);
            }
        }

        [TestCase("m7")]
        [TestCase("m19")]
        [TestCase("m20")]
        public void AHeavierPayload_FallsShortOfTheBurn_AndTheScoreAgrees(string id)
        {
            var row = campaign.ById(id);
            bool sawShort = false;
            // Dead weight costs the departure Δv first: add it until the burn comes up short.
            for (double scale = 1.05; scale <= 1.8 && !sawShort; scale += 0.05)
            {
                var design = Winner(id);
                design.payloadMass *= scale;
                var flight = FlightBatch.Fly(catalog, row, design, 1);
                var burn = DepartureBurn.Plan(row, flight.apoKm * 1000, flight.periKm * 1000, flight.c3Km2PerS2, flight.departDv, flight.departTW, flight.departStages);
                if (burn == null) continue;
                var extra = FlightDebrief.FromFlight(flight);
                Assert.AreEqual(FlightDebrief.DepartureMet(row, extra), burn.Covered, id + " x" + scale);
                if (burn.Covered) continue;
                sawShort = true;
                Assert.IsFalse(flight.passed, id + " x" + scale);
                Assert.IsFalse(MissionScore.TargetMet(row.TargetKind, row.ApoKm, row.PeriKm, row.C3Km2PerS2, flight.apoKm * 1000,
                    flight.periKm * 1000, flight.c3Km2PerS2, false, out _), id + " x" + scale);
                TestContext.WriteLine(id + " x" + scale.ToString("0.00", CultureInfo.InvariantCulture) + ": " + DepartureBurnText.CardLine(burn));
            }
            Assert.IsTrue(sawShort, id + ": a parked flight that falls short of the burn");
        }

        [TestCaseSource(nameof(DepartureMissions))]
        public void TheFinishedSimRun_HasTheBurnTheFlightScenePlays(string id)
        {
            // The pad's own path: the directed sim run, then DepartureBurn.For on its result (FlightDriver.PublishResult).
            var row = campaign.ById(id);
            var design = Winner(id);
            var setup = MissionFlightSetup.Build(catalog, row, design, MissionFlightSetup.LiveDt);
            var sim = MissionFlightSetup.Fly(setup, MissionFlightSetup.Director(catalog, setup, design, FlightBatch.DesignHash(design), 1));
            var burn = DepartureBurn.For(row, sim);
            Assert.IsNotNull(burn, id + ": " + sim.outcome + " " + sim.orbit.periAlt);
            Assert.IsTrue(burn.Covered, id);
            Assert.IsTrue(FlightVerdict.ResultPasses(catalog, row, design, sim), id + " passes the result screen's gates");
        }

        [Test]
        public void ANonDepartureMission_HasNoBurnToPlay()
        {
            var row = campaign.ById("m8");
            var design = Winner("m8");
            var setup = MissionFlightSetup.Build(catalog, row, design, MissionFlightSetup.BatchDt);
            var sim = MissionFlightSetup.Fly(setup, MissionFlightSetup.Director(catalog, setup, design, FlightBatch.DesignHash(design), 1));
            Assert.IsNull(DepartureBurn.For(row, sim));
        }

        [Test]
        public void TheSimResultsStageBudget_AddsUpToItsDepartureDv()
        {
            var row = campaign.ById("m7");
            var setup = MissionFlightSetup.Build(catalog, row, Winner("m7"), MissionFlightSetup.BatchDt);
            var sim = MissionFlightSetup.Fly(setup, null);
            Assert.IsNotNull(sim.departureStages);
            double sum = 0;
            foreach (var s in sim.departureStages) sum += Dv(s.StackMassKg, s.PropKg, s.IspVac);
            Assert.AreEqual(sim.departureDv, sum, 1e-6);
        }

        // ---- the show: hold the report, play, skip ----

        static void Run(DepartureBurnShow show, double seconds, bool blocked = false)
        {
            for (double t = 0; t < seconds - 1e-9; t += 0.05) show.Tick(0.05, blocked);
        }

        [Test]
        public void Show_PlaysIgnitionBurnCutoff_ThenLetsTheReportOpen()
        {
            var show = new DepartureBurnShow();
            Assert.IsFalse(show.HoldsReport);
            show.Arm(Gto(3000), false);
            Assert.AreEqual(DepartureShowPhase.Waiting, show.Phase);
            Assert.IsTrue(show.HoldsReport);
            show.Tick(0.05, false);
            Assert.AreEqual(DepartureShowPhase.Ignition, show.Phase);
            Assert.IsTrue(show.Playing);
            Assert.AreEqual("TRANSFER BURN", show.Title);
            Run(show, DepartureBurnShow.IgnitionSeconds);
            Assert.AreEqual(DepartureShowPhase.Burning, show.Phase);
            Assert.AreEqual(1, show.Throttle, 1e-9);
            Run(show, DepartureBurnShow.BurningSeconds * 0.5);
            Assert.That(show.Now.SpentMps, Is.GreaterThan(500).And.LessThan(show.Burn.SpentMps));
            StringAssert.Contains(" / " + show.Burn.NeedMps.ToString("#,0", CultureInfo.InvariantCulture) + " m/s", show.Detail);
            StringAssert.Contains("apogee", show.Detail);
            Run(show, DepartureBurnShow.BurningSeconds * 0.5 + 0.05);
            Assert.AreEqual(DepartureShowPhase.Cutoff, show.Phase);
            Assert.AreEqual(0, show.Throttle, 1e-9);
            Assert.AreEqual("SECO-2 · GTO reached", show.Title);
            Assert.AreEqual(35786, show.Now.ApoKm, 1e-6);
            Assert.IsTrue(show.HoldsReport);
            Run(show, DepartureBurnShow.CutoffSeconds + 0.05);
            Assert.AreEqual(DepartureShowPhase.Done, show.Phase);
            Assert.IsFalse(show.HoldsReport);
            Assert.IsFalse(show.Playing);
            Assert.AreEqual("played", show.End);
        }

        [Test]
        public void Show_IsShortEnoughToWatch()
        {
            double total = DepartureBurnShow.IgnitionSeconds + DepartureBurnShow.BurningSeconds + DepartureBurnShow.CutoffSeconds;
            Assert.AreEqual(total, DepartureBurnShow.WallSeconds, 1e-9);
            Assert.That(total, Is.InRange(6, 10));
        }

        [Test]
        public void Show_Skip_JumpsToTheEndState_AndOpensTheReport()
        {
            var show = new DepartureBurnShow();
            show.Arm(Gto(3000), false);
            show.Tick(0.05, false);
            Assert.IsTrue(show.Skip());
            Assert.AreEqual(DepartureShowPhase.Done, show.Phase);
            Assert.AreEqual("skipped", show.End);
            Assert.IsFalse(show.HoldsReport);
            Assert.AreEqual(show.Burn.SpentMps, show.Now.SpentMps, 1e-9);
            Assert.AreEqual(show.Burn.ReachedApoKm, show.Now.ApoKm, 1e-9);
            Assert.AreEqual(0, show.Throttle, 1e-9);
            Assert.IsFalse(show.Skip(), "once");
        }

        [Test]
        public void Show_WaitsForTheBooster_AndCannotBeSkippedBeforeItStarts()
        {
            var show = new DepartureBurnShow();
            show.Arm(Gto(3000), false);
            Run(show, 30, blocked: true);
            Assert.AreEqual(DepartureShowPhase.Waiting, show.Phase);
            Assert.IsTrue(show.HoldsReport);
            Assert.IsFalse(show.Playing);
            Assert.IsFalse(show.Skip());
            show.Tick(0.05, false);
            Assert.IsTrue(show.Playing);
        }

        [Test]
        public void Show_NoBurn_OrReduceMotion_NeverHoldsTheReport()
        {
            var show = new DepartureBurnShow();
            show.Arm(null, false);
            Assert.AreEqual(DepartureShowPhase.Idle, show.Phase);
            Assert.IsFalse(show.HoldsReport);
            show.Arm(Gto(3000), true);
            Assert.AreEqual(DepartureShowPhase.Done, show.Phase);
            Assert.AreEqual("reduced", show.End);
            Assert.IsFalse(show.HoldsReport);
            show.Arm(Gto(3000), false);
            show.Reset();
            Assert.AreEqual(DepartureShowPhase.Idle, show.Phase);
            Assert.IsNull(show.Burn);
        }

        [Test]
        public void Show_AHitchIsOneStep_AndAStalledShowIsReleasedByTheWatchdog()
        {
            var show = new DepartureBurnShow();
            show.Arm(Gto(3000), false);
            show.Tick(0.05, false);
            show.Tick(60, false);
            Assert.IsTrue(show.Playing, "one long frame does not eat the burn");
            double t = 100;
            for (int i = 0; i < 100 && show.HoldsReport; i++) { show.Watch(t); t += 0.25; }
            Assert.AreEqual("watchdog", show.End);
            Assert.IsFalse(show.HoldsReport);
        }

        [Test]
        public void Show_AWaitingBurnNobodyTicks_IsReleasedOnceTheBoosterIsDown()
        {
            var show = new DepartureBurnShow();
            show.Arm(Gto(3000), false);
            double t = 100;
            // The booster is still flying: the wait is legitimate and the watchdog does not count it.
            for (int i = 0; i < 200; i++) { show.Watch(t, true); t += 0.25; }
            Assert.AreEqual(DepartureShowPhase.Waiting, show.Phase);
            Assert.IsTrue(show.HoldsReport);
            // The booster is down but the driver never ticks again: the watchdog releases the card.
            for (int i = 0; i < 100 && show.HoldsReport; i++) { show.Watch(t, false); t += 0.25; }
            Assert.AreEqual("watchdog", show.End);
            Assert.IsFalse(show.HoldsReport);
        }

        [Test]
        public void Show_BannersFollowTheMission()
        {
            var show = new DepartureBurnShow();
            show.Arm(Tli(4000), false);
            show.Tick(0.05, false);
            Assert.AreEqual("TRANS-LUNAR INJECTION", show.Title);
            Run(show, DepartureBurnShow.IgnitionSeconds + DepartureBurnShow.BurningSeconds + 0.05);
            Assert.AreEqual("SECO-2 · Moon-bound", show.Title);
            StringAssert.Contains("C3 -2.0", show.Detail);

            show.Arm(DepartureBurn.Compute("c3", 0, -0.4, 200e3, 4000, 1, null), false);
            show.Tick(0.05, false);
            Assert.AreEqual("DEPARTURE BURN", show.Title);
            Run(show, DepartureBurnShow.IgnitionSeconds + DepartureBurnShow.BurningSeconds + 0.05);
            Assert.AreEqual("SECO-2 · departure set", show.Title);

            show.Arm(Gto(Gto(0).NeedMps - 536), false);
            show.Tick(0.05, false);
            Run(show, DepartureBurnShow.IgnitionSeconds + DepartureBurnShow.BurningSeconds + 0.05);
            Assert.AreEqual("Tanks dry · 536 m/s short", show.Title);
        }

        [Test]
        public void Show_BannersFitTheNarrowestPhone()
        {
            const float width = 320f;
            float content = width - 2f * FlightHudLayout.SideMarginPt;
            foreach (var title in new[] { "TRANSFER BURN", "TRANS-LUNAR INJECTION", "DEPARTURE BURN", "SECO-2 · GTO reached",
                "SECO-2 · Moon-bound", "SECO-2 · departure set", "Tanks dry · 2,491 m/s short" })
            {
                var fit = FlightHudLayout.BannerFit(title, content);
                Assert.LessOrEqual(FlightHudLayout.BannerLinesAt(fit, content), FlightHudLayout.BannerCardLines, title);
            }
        }

        // ---- the card ----

        [Test]
        public void Card_APassSaysTheBurnAndWhereItGot()
        {
            const double m0 = 20000, isp = 450, f = 100e3;
            var b = Gto(2532.4, 0.5, OneStage(m0, m0 * (1 - Math.Exp(-2532.4 / (isp * G0))), isp, f));
            Assert.AreEqual("Transfer burn 2,491 m/s in " + DepartureBurnText.Duration(b.BurnSeconds) + ". Apogee 35,786 km (GTO). 40 m/s left.",
                DepartureBurnText.CardLine(b));
            Assert.AreEqual("Departure burn 3,180 m/s. C3 -2.0 km²/s², on a path to the Moon.", DepartureBurnText.CardLine(Tli(Tli(0).NeedMps)));
            var far = DepartureBurn.Compute("c3", 0, -0.25, 200e3, 9000, 1, null);
            StringAssert.Contains("C3 -0.25 km²/s², on its departure path.", DepartureBurnText.CardLine(far));
        }

        [Test]
        public void Card_AShortBurnSaysItRanDry()
        {
            var b = Gto(1950);
            string apo = Math.Floor(b.ReachedApoKm).ToString("#,0", CultureInfo.InvariantCulture);
            Assert.AreEqual("Transfer burn ran dry after 1,950 m/s, 541 m/s short. Apogee " + apo + " km, short of 35,786 km.", DepartureBurnText.CardLine(b));
            var c = Tli(2900);
            StringAssert.StartsWith("Departure burn ran dry after 2,900 m/s, 280 m/s short. C3 -", DepartureBurnText.CardLine(c));
            StringAssert.EndsWith("km²/s², short of -2.0.", DepartureBurnText.CardLine(c));
        }

        [Test]
        public void Card_ABarelyShortBurnNeverReadsAsReached()
        {
            var line = DepartureBurnText.CardLine(Gto(Gto(0).NeedMps - 0.01));
            StringAssert.Contains("1 m/s short", line);
            StringAssert.Contains("Apogee 35,785 km, short of 35,786 km.", line);
            StringAssert.Contains("C3 -2.01 km²/s², short of -2.0.", DepartureBurnText.CardLine(Tli(Tli(0).NeedMps - 0.01)));
        }

        [Test]
        public void Duration_ReadsInMinutesAndSeconds()
        {
            Assert.AreEqual("45 s", DepartureBurnText.Duration(45.2));
            Assert.AreEqual("3 min 12 s", DepartureBurnText.Duration(192.4));
            Assert.AreEqual("2 min", DepartureBurnText.Duration(119.8));
        }

        [Test]
        public void AShortDeparture_IsTheMissTheCardExplains()
        {
            var row = campaign.ById("m7");
            var extra = new GoalCheck { IdealDv = 20000, DepartureDv = 1950, DepartureTW = 1.0, C3Km2PerS2 = -60 };
            var miss = MissReason.Explain(row, new MissInput { Intact = true, ApoM = 204e3, PeriM = 197e3, MaxG = 3, LandingGrade = "good", Extra = extra, Stages = 2 });
            Assert.IsNotNull(miss);
            Assert.AreEqual("speed", miss.Code);
            StringAssert.StartsWith("Transfer burn ran dry after 1,950 m/s", miss.Reason);
            Assert.AreEqual("Add fuel to stage 2, or another stage.", miss.Advice);

            var facts = new FlightFacts { Passed = false, Miss = miss, ApoKm = 204, GoalKm = row.ApoKm };
            facts.FillDeparture(row, 204e3, 197e3, extra);
            var card = FlightDebrief.Compose(null, MissionContext.Free(), facts, NarrationPool.Empty, 100000, null);
            StringAssert.StartsWith("Transfer burn ran dry", card.Numbers);

            extra.DepartureDv = 3000;
            extra.IdealDv = 100;
            Assert.IsNull(FlightDebrief.DepartureMet(row, extra)
                ? MissReason.Explain(row, new MissInput { Intact = true, ApoM = 204e3, PeriM = 197e3, MaxG = 3, LandingGrade = "good", Extra = extra })
                : null, "a covered departure is not explained as short of speed");
        }
    }
}
