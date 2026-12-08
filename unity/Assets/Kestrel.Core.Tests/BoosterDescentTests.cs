// TestFlight 2.1.0 build 66 (booster return after SECO): the clock sat at T+ 323.0 for a minute while a "GRID FINS
// T+245.3" callout showed, the ladder highlighted SECO, and the player had a minute of passive fall. These pin the fixes:
// one mission clock for the HUD and the callouts, a warped booster return that is bit-identical to real time, Skip to
// landing burn, grid-fin trim with a visible MISS, the booster ladder, and the procedural fins and legs.
using System;
using System.Collections.Generic;
using System.Globalization;
using Kestrel.Core.Flight;
using NUnit.Framework;

namespace Kestrel.Core.Tests
{
    public class BoosterDescentTests
    {
        const double Frame = 1.0 / 60.0;
        const double SepT = 150.0;
        static Dictionary<string, LandingBullseyeTests.Handover> handovers;

        [SetUp]
        public void Load()
        {
            RecoveryLog.Clear();
            if (handovers == null) handovers = LandingBullseyeTests.LoadHandovers();
        }

        [TearDown]
        public void Drop() => RecoveryLog.Clear();

        // ---- the mission clock ----

        [Test]
        public void Build66_BoosterFocus_ReadsTheBoosterMissionTime_NotTheStoppedAscentClock()
        {
            // The ascent sim stopped at insertion (T+323.0); the booster let go at T+150 and is 245.3 s into its return.
            double shown = MissionClock.Shown(FlightHudFocus.Booster, 323.0, true, 150.0, 245.3);
            Assert.That(shown, Is.EqualTo(395.3).Within(1e-9));
            Assert.That(MissionClock.Text(shown), Is.EqualTo("T+ 395.3"));
            // Ascent focus with the ascent over is carried on by the booster, never frozen while a stage flies.
            Assert.That(MissionClock.Shown(FlightHudFocus.Ascent, 323.0, true, 150.0, 245.3), Is.EqualTo(395.3).Within(1e-9));
            // While the ascent still runs, ascent focus reads the ascent's own clock.
            Assert.That(MissionClock.Shown(FlightHudFocus.Ascent, 200.0, false, 150.0, 60.0), Is.EqualTo(200.0));
            Assert.That(MissionClock.Shown(FlightHudFocus.Ascent, 200.0, false, 150.0, 80.0), Is.EqualTo(200.0), "a booster that skipped ahead does not move the ascent's clock");
            // No separation yet: the ascent clock in either focus.
            Assert.That(MissionClock.Shown(FlightHudFocus.Booster, 90.0, false, double.NaN, double.NaN), Is.EqualTo(90.0));
        }

        [Test]
        public void BoosterClock_IsContinuousAndMonotonic_FromSeparation()
        {
            double last = SepT;
            for (double t = 0; t <= 300; t += 0.37)
            {
                double shown = MissionClock.Shown(FlightHudFocus.Booster, 323, true, SepT, t);
                Assert.That(shown, Is.GreaterThanOrEqualTo(last));
                Assert.That(shown - last, Is.LessThan(0.38));
                last = shown;
            }
            Assert.That(MissionClock.Text(double.NaN), Is.EqualTo("T+ 0.0"));
            Assert.That(MissionClock.Text(12.04), Is.EqualTo("T+ 12.0"));
        }

        [Test]
        public void Callouts_QuoteMissionTime_AndAgreeWithTheClock()
        {
            var h = handovers["m7"];
            var landing = Start(h);
            string seen = null;
            double clockAtCall = double.NaN;
            int guard = 0;
            while (!landing.Touched && guard++ < 400000)
            {
                var s = landing.Step(Frame, RecoveryStick.Assisted);
                var call = landing.Callout(s);
                if (call.Visible && call.Title == "GRID FINS" && seen == null)
                {
                    seen = call.Line;
                    clockAtCall = MissionClock.Shown(FlightHudFocus.Booster, 0, false, landing.SeparatedAt, s.T);
                }
            }
            Assert.IsNotNull(seen, "a GRID FINS callout shows");
            var marks = landing.TrimMarks();
            var fins = Array.Find(marks, m => m.Phase == RecoveryPhase.Descent);
            string want = "T+" + (fins.T + SepT).ToString("0.0", CultureInfo.InvariantCulture);
            StringAssert.Contains(want, seen, "the callout quotes mission time");
            Assert.That(clockAtCall, Is.GreaterThanOrEqualTo(fins.T + SepT - 1e-6), "the clock is at or past the event it calls");
            Assert.That(clockAtCall - (fins.T + SepT), Is.LessThan(RecoveryViews.CalloutSec + 0.1), "...and only just past it");
        }

        // ---- warp ----

        [Test]
        public void Warp_BanksPartSteps_SoTheChipFactorIsReal()
        {
            // Codex #597: a ×10 request of 144 ms per 16 ms frame used to fly two 50 ms steps and drop 44 ms (≈×7.25).
            var landing = Start(handovers["m7"]);
            int guard = 0;
            while (guard++ < 400000)
            {
                var s = landing.Sample();
                if (BoosterWarp.Factor(s, landing.PhaseAge, false) > CoastWarp.Off && s.Phase == RecoveryPhase.Coast) break;
                landing.Step(Frame, RecoveryStick.Assisted);
            }
            Assert.AreEqual(RecoveryPhase.Coast, landing.Sample().Phase, "reached a warped coast");
            double asked = 0, flown = 0;
            for (int i = 0; i < 20 && landing.Sample().Phase == RecoveryPhase.Coast; i++)
            {
                asked += 0.144;
                flown += landing.Warp(0.144, RecoveryStick.Assisted);
            }
            Assert.That(asked - flown, Is.LessThan(0.1), "less than one step is left in the bank");
        }


        [Test]
        public void WarpPolicy_HoldsTheBurnsIgnition_TheGridFinWindow_AndTheLandingBurnAtX1()
        {
            Assert.That(BoosterWarp.Factor(RecoveryPhase.Coast, 80000, 10, false), Is.EqualTo(CoastWarp.Fast));
            Assert.That(BoosterWarp.Factor(RecoveryPhase.Entry, 40000, 0.5, false), Is.EqualTo(CoastWarp.Off), "ignition at ×1");
            Assert.That(BoosterWarp.Factor(RecoveryPhase.Entry, 38000, 5, false), Is.EqualTo(CoastWarp.Fast));
            Assert.That(BoosterWarp.Factor(RecoveryPhase.Descent, 12000, 20, false), Is.EqualTo(CoastWarp.Fast));
            Assert.That(BoosterWarp.Factor(RecoveryPhase.Descent, RecoverySim.FinWindowTopM - 1, 40, false), Is.EqualTo(CoastWarp.Off), "grid-fin window");
            Assert.That(BoosterWarp.Factor(RecoveryPhase.Landing, 200, 1, false), Is.EqualTo(CoastWarp.Off));
            Assert.That(BoosterWarp.Factor(RecoveryPhase.Down, 0, 1, false), Is.EqualTo(CoastWarp.Off));
            Assert.That(BoosterWarp.Factor(RecoveryPhase.Coast, 80000, 10, true), Is.EqualTo(CoastWarp.Off), "time warp off");
        }

        [Test]
        public void AscentWarp_KeepsTheBoostersPace_WhileTheCameraFollowsIt()
        {
            var far = new CoastWarpState { CameraOnBooster = true, SecondsToNext = 100 };
            Assert.That(CoastWarp.Factor(far), Is.EqualTo(CoastWarp.Off), "unset booster warp holds ×1 as before");
            far.BoosterWarp = CoastWarp.Off;
            Assert.That(CoastWarp.Factor(far), Is.EqualTo(CoastWarp.Off));
            far.BoosterWarp = CoastWarp.Fast;
            Assert.That(CoastWarp.Factor(far), Is.EqualTo(CoastWarp.Fast));
            var near = new CoastWarpState { CameraOnBooster = true, BoosterWarp = CoastWarp.Fast, SecondsToNext = 10 };
            Assert.That(CoastWarp.Factor(near), Is.EqualTo(CoastWarp.Slow), "the ascent's own event still slows it");
            near.OpenCalls = 1;
            Assert.That(CoastWarp.Factor(near), Is.EqualTo(CoastWarp.Off), "an open call holds ×1");
        }

        [TestCase("m6")]
        [TestCase("m7")]
        [TestCase("m15")]
        public void WarpedReturn_IsBitIdenticalToRealTime_AndPlaysInAboutHalfAMinute(string id)
        {
            var h = handovers[id];
            var real = Start(h);
            double realFollow = 0;
            int guard = 0;
            while (!real.Touched && guard++ < 400000)
            {
                var s = real.Step(Frame, RecoveryStick.Assisted);
                if (Followed(s.Phase)) realFollow += Frame;
            }
            var a = real.Verdict;
            RecoveryLog.Clear();

            var warped = Start(h);
            double wall = 0, fin1x = 0;
            guard = 0;
            while (!warped.Touched && guard++ < 400000)
            {
                var before = warped.Sample();
                double f = BoosterWarp.Factor(before, warped.PhaseAge, false);
                if (f > CoastWarp.Off) warped.Warp(Frame * (f - 1), RecoveryStick.Assisted);
                var s = warped.Step(Frame, RecoveryStick.Assisted);
                if (Followed(s.Phase)) wall += Frame;
                if (BoosterDescent.Stage(before) == BoosterDescentStage.FinSteer)
                {
                    Assert.That(f, Is.EqualTo(CoastWarp.Off), id + " the grid-fin window plays at ×1");
                    fin1x += Frame;
                }
                if (before.Phase == RecoveryPhase.Landing) Assert.That(f, Is.EqualTo(CoastWarp.Off), id + " the landing burn plays at ×1");
            }
            var b = warped.Verdict;
            Assert.AreEqual(a.MissM, b.MissM, 0, id);
            Assert.AreEqual(a.Sink, b.Sink, 0, id);
            Assert.AreEqual(a.T, b.T, 0, id);
            Assert.AreEqual(a.PropLeft, b.PropLeft, 0, id);
            Assert.AreEqual(a.GradeName, b.GradeName, id);
            TestContext.WriteLine(id + " followed real " + realFollow.ToString("0.0") + " s, warped " + wall.ToString("0.0") + " s, fin window " + fin1x.ToString("0.0") + " s");
            Assert.That(wall, Is.LessThanOrEqualTo(36), id + " entry burn to touchdown in about half a minute (was " + realFollow.ToString("0") + " s)");
            Assert.That(wall, Is.LessThan(realFollow * 0.5), id);
            Assert.That(fin1x, Is.GreaterThan(4), id + " the player gets several seconds of fin steering at ×1");
        }

        // ---- skip to landing burn ----

        [TestCase("m7")]
        [TestCase("m6")]
        public void SkipToLandingBurn_StopsAtTheBurn_AndLandsAsRealTimeWould(string id)
        {
            var h = handovers[id];
            var real = Drive(Start(h));
            RecoveryLog.Clear();
            var skipped = Start(h);
            for (int i = 0; i < 600; i++) skipped.Step(Frame, RecoveryStick.Assisted);
            Assert.IsTrue(skipped.SkipToLandingBurn(RecoveryStick.Assisted));
            Assert.That(skipped.Body.Phase, Is.EqualTo(RecoveryPhase.Landing), id + " stops at the landing burn, not touchdown");
            Assert.IsFalse(skipped.SkipToLandingBurn(RecoveryStick.Assisted), "nothing left to skip once burning");
            var dock = BoosterDescent.Dock(skipped.Sample(), h.Craft.Mode);
            Assert.IsFalse(dock.ShowSkip, "the button goes once the burn is open");
            Drive(skipped);
            Assert.AreEqual(real.Verdict.MissM, skipped.Verdict.MissM, 0, id);
            Assert.AreEqual(real.Verdict.Sink, skipped.Verdict.Sink, 0, id);
            Assert.AreEqual(real.Verdict.T, skipped.Verdict.T, 0, id);
        }

        // ---- grid fins ----

        [TestCase("m7")]
        [TestCase("m15")]
        public void FinTrim_MovesTheMiss_VisiblyPerTap_AndTrimmingOutTheWindLandsNearTheCentre(string id)
        {
            var h = handovers[id];
            var handsOff = Drive(Start(h));
            RecoveryLog.Clear();

            var landing = Start(h);
            Assert.IsFalse(landing.TrimFins(-1), "no fin trim before the grid-fin window");
            int guard = 0;
            while (BoosterDescent.Stage(landing.Sample()) != BoosterDescentStage.FinSteer && !landing.Touched && guard++ < 400000)
                landing.Step(Frame, RecoveryStick.Assisted);
            var s0 = landing.Sample();
            Assert.That(BoosterDescent.Stage(s0), Is.EqualTo(BoosterDescentStage.FinSteer), id + " reaches the grid-fin window");
            Assert.That(s0.WindSide, Is.Not.EqualTo(0), "the wind side is known in the window");
            var dock = BoosterDescent.Dock(s0, h.Craft.Mode);
            Assert.IsTrue(dock.ShowFins && dock.ShowSkip);
            StringAssert.Contains("Fins", dock.Status);
            var cell = BoosterHud.Read(s0, h.Craft).Target;
            Assert.That(cell.Key, Is.EqualTo(BoosterDescent.MissKey));
            Assert.That(cell.Value, Is.EqualTo(BoosterDescent.MissText(s0.WindSide * RecoverySim.WindDriftM)));

            // Three taps against the wind: the MISS cell moves 4 m a tap, to 1 m.
            int against = -s0.WindSide;
            double before = BoosterDescent.AimM(landing.Sample());
            for (int i = 0; i < 3; i++)
            {
                Assert.IsTrue(landing.TrimFins(against));
                double after = BoosterDescent.AimM(landing.Sample());
                Assert.That(Math.Abs(after - before), Is.EqualTo(RecoverySim.FinTrimStepM).Within(1e-9), "each tap shows on MISS");
                before = after;
            }
            Assert.That(Math.Abs(before), Is.EqualTo(RecoverySim.WindDriftM - 3 * RecoverySim.FinTrimStepM).Within(1e-9));
            Drive(landing);
            var v = landing.Verdict;
            Assert.IsNull(v.Cause, id + " still lands");
            Assert.That(Math.Abs(v.MissM), Is.LessThan(Math.Abs(handsOff.Verdict.MissM) - 6), id + " the fins moved the touchdown toward the centre ("
                + handsOff.Verdict.MissM.ToString("0.0") + " → " + v.MissM.ToString("0.0") + " m)");
        }

        // ---- the booster ladder ----

        [TestCase("m7")]
        [TestCase("m6")]
        public void BoosterLadder_TracksTheBoostersPhases_InOrder_NeverSeco(string id)
        {
            var h = handovers[id];
            var landing = Start(h);
            var rail = new BoosterRail();
            var order = new List<string>();
            float progress = 0f;
            int guard = 0;
            while (guard++ < 400000)
            {
                var s = landing.Step(Frame, RecoveryStick.Assisted);
                var plan = rail.Plan(landing.TrimMarks(), landing.SeparatedAt, s, h.Craft.Mode);
                Assert.That(plan.Upcoming, Is.GreaterThanOrEqualTo(0), "one stop is always highlighted");
                string label = plan.Marks[plan.Upcoming].Label;
                Assert.That(label, Is.Not.EqualTo("SECO"));
                if (order.Count == 0 || order[order.Count - 1] != label) order.Add(label);
                Assert.That(plan.Progress, Is.GreaterThanOrEqualTo(progress - 1e-6), "the marker never moves back");
                progress = plan.Progress;
                if (BoosterDescent.Stage(s) == BoosterDescentStage.FinSteer) Assert.That(label, Is.EqualTo("Grid fins"));
                if (s.Phase == RecoveryPhase.Landing) Assert.That(label, Is.EqualTo("Landing burn"));
                if (landing.Touched) break;
            }
            string touchdown = h.Craft.Mode == "rtls" ? "Pad" : "Haven";
            Assert.That(order, Is.SupersetOf(new[] { "Entry", "Grid fins", "Landing burn", touchdown }), string.Join(", ", order));
            int e = order.IndexOf("Entry"), g = order.IndexOf("Grid fins"), l = order.IndexOf("Landing burn"), t = order.IndexOf(touchdown);
            Assert.That(e < g && g < l && l < t, Is.True, "in flight order: " + string.Join(", ", order));
            Assert.That(order.Count, Is.EqualTo(new HashSet<string>(order).Count), "no stop is highlighted twice: " + string.Join(", ", order));
            var done = rail.Plan(landing.TrimMarks(), landing.SeparatedAt, landing.Sample(), h.Craft.Mode);
            var entry = Array.Find(done.Marks, m => m.Stop == TrajectoryStop.Entry);
            Assert.IsTrue(entry.Passed && entry.HasNumbers, "passed stops keep their numbers");
            Assert.That(entry.TimeS, Is.GreaterThan(SepT), "ladder times are mission time");
        }

        // ---- hardware and framing ----

        [Test]
        public void Hardware_FinsFoldUpAndSwingOut_LegsLandOnTheirFeet_AllOutsideTheSkin()
        {
            var size = BoosterHardware.Size(1.85f, 42f);
            Assert.That(BoosterHardware.FinAngleDeg(0), Is.EqualTo(90f));
            Assert.That(BoosterHardware.FinAngleDeg(1), Is.EqualTo(0f));
            Assert.That(BoosterHardware.LegAngleDeg(0), Is.EqualTo(0f));
            Assert.That(BoosterHardware.FootAboveBase(size, 1), Is.EqualTo(0f).Within(1e-3), "deployed feet are level with the engine");
            Assert.That(BoosterHardware.FootAboveBase(size, 0), Is.GreaterThan(size.LegLen), "stowed legs lie up the skin");
            Assert.That(size.FinLen, Is.InRange(0.8f, 1.6f), "a grid fin about a third of a 3.7 m diameter");
            foreach (var bar in BoosterHardware.FinBars(size))
            {
                Assert.That(bar.CX - bar.SX * 0.5f, Is.GreaterThanOrEqualTo(-1e-4f), "the lattice starts at the skin, not inside the tube");
                Assert.That(bar.CY + bar.SY * 0.5f, Is.LessThanOrEqualTo(1e-4f), "folded, it lies just outside the skin");
            }
            Assert.That(BoosterHardware.FinBars(size).Length, Is.EqualTo(8));
            Assert.That(BoosterHardware.FinYawDeg(0) % 90f, Is.EqualTo(45f), "fins between the legs");
        }

        [Test]
        public void Framing_PhonesFrameTheDeckOnTheFinalApproach()
        {
            Assert.IsTrue(RecoveryCameraFloor.FrameDeck(true, 9000, 5000), "iPad always");
            Assert.IsFalse(RecoveryCameraFloor.FrameDeck(false, 3000, 50), "a phone keeps the tight follow high up");
            Assert.IsTrue(RecoveryCameraFloor.FrameDeck(false, 400, 30), "...and frames the deck and the sea on the final approach");
            Assert.IsFalse(RecoveryCameraFloor.FrameDeck(false, 400, 2000), "not a deck far off");
            Assert.IsFalse(RecoveryCameraFloor.FrameDeck(false, double.NaN, 0));
        }

        [Test]
        public void StatusLine_SaysThePhaseAndWhatToDo_NotFlyingThePlan()
        {
            foreach (BoosterDescentStage st in Enum.GetValues(typeof(BoosterDescentStage)))
            {
                if (st == BoosterDescentStage.None) continue;
                string line = BoosterDescent.Status(st, "barge");
                Assert.That(line, Is.Not.EqualTo(FlightVerdict.InFlightMedalLine), st.ToString());
                Assert.That(line.Length, Is.LessThanOrEqualTo(48), st + " fits the medal line: " + line);
                Assert.IsTrue(TrajectoryWatch.Plain(line), line);
            }
            StringAssert.Contains("pad", BoosterDescent.Status(BoosterDescentStage.Boostback, "rtls"));
            StringAssert.Contains("Haven", BoosterDescent.Status(BoosterDescentStage.Boostback, "barge"));
            Assert.That(BoosterDescent.MissText(13), Is.EqualTo("13 m ▶"));
            Assert.That(BoosterDescent.MissText(-5), Is.EqualTo("5 m ◀"));
            Assert.That(BoosterDescent.MissText(0.2), Is.EqualTo("0 m"));
        }

        // ---- helpers ----

        static bool Followed(RecoveryPhase p) => p == RecoveryPhase.Entry || p == RecoveryPhase.Descent || p == RecoveryPhase.Landing;

        static BoosterLanding Start(LandingBullseyeTests.Handover h)
        {
            var landing = BoosterLanding.Arm(LandingBullseyeTests.catalog, h.Design, LandingBurnDirector.DefaultSwellAmpM);
            Assert.IsTrue(landing.Armed);
            double speed = Math.Sqrt(h.East * h.East + h.Up * h.Up);
            double pitch = Math.Atan2(h.Up, h.East) * 180.0 / Math.PI;
            landing.Watch(SepT - 0.1, landing.CoreSerial, h.Down, h.Alt, speed, pitch, true, false);
            landing.Watch(SepT, landing.CoreSerial + 1, h.Down, h.Alt, speed, pitch, true, false);
            Assert.IsTrue(landing.Started);
            Assert.That(landing.SeparatedAt, Is.EqualTo(SepT));
            return landing;
        }

        static BoosterLanding Drive(BoosterLanding landing)
        {
            int guard = 0;
            while (!landing.Touched && guard++ < 400000) landing.Step(Frame, RecoveryStick.Assisted);
            Assert.IsTrue(landing.Touched);
            return landing;
        }
    }
}
