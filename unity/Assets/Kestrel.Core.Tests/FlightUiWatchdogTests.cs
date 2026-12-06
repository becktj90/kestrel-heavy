// Trevor 2026-12-05 (TF 2.1.0 (65), "It's stuck here"): the upper stage hung in space, plume running, and no UI at
// all. FlightUiWatchdog is the outcome guard (something tappable must be on screen while a flight owns it); these
// pin its rules, and the source checks pin how SliceApp wires it and the pause fix.
using System.IO;
using Kestrel.Core.Flight;
using NUnit.Framework;

namespace Kestrel.Core.Tests
{
    public class FlightUiWatchdogTests
    {
        static FlightUiState Empty(bool running = true, bool reportSeen = false) => new FlightUiState
        {
            FlightOwnsScreen = true,
            AscentRunning = running,
            ReportWasShown = reportSeen,
        };

        [Test]
        public void TheStuckFrame_UpperStageFlyingWithNoHud_RestoresTheHudAfterThreeSeconds()
        {
            var dog = new FlightUiWatchdog();
            var s = Empty(running: true);
            Assert.AreEqual(FlightUiRescue.None, dog.Tick(s, 100.0), "the first empty frame only arms");
            Assert.AreEqual(FlightUiRescue.None, dog.Tick(s, 100.0 + FlightUiWatchdog.StuckAfterSeconds - 0.01));
            Assert.AreEqual(FlightUiRescue.RestoreHud, dog.Tick(s, 100.0 + FlightUiWatchdog.StuckAfterSeconds));
            Assert.AreEqual(1, dog.Fired);
        }

        [Test]
        public void ARescueThatDoesNotTakeEscalatesToTheDesigner()
        {
            var dog = new FlightUiWatchdog();
            var s = Empty(running: true);
            dog.Tick(s, 0);
            Assert.AreEqual(FlightUiRescue.RestoreHud, dog.Tick(s, 3));
            Assert.AreEqual(FlightUiRescue.None, dog.Tick(s, 5.9), "the rescue gets its own window");
            Assert.AreEqual(FlightUiRescue.ToDesigner, dog.Tick(s, 6));
            Assert.AreEqual(FlightUiRescue.ToDesigner, dog.Tick(s, 9), "keeps landing in the designer until something shows");
        }

        [Test]
        public void AFinishedFlightWhoseCardNeverOpened_OpensTheCard()
        {
            var dog = new FlightUiWatchdog();
            var s = Empty(running: false, reportSeen: false);
            dog.Tick(s, 0);
            Assert.AreEqual(FlightUiRescue.OpenReport, dog.Tick(s, 3));
        }

        [Test]
        public void AFinishedFlightWhoseCardWasDismissed_LandsInTheDesigner()
        {
            // The "Next mission" freeze shape: the card was used, then the screen was left empty over the old flight.
            var dog = new FlightUiWatchdog();
            var s = Empty(running: false, reportSeen: true);
            dog.Tick(s, 0);
            Assert.AreEqual(FlightUiRescue.ToDesigner, dog.Tick(s, 3));
        }

        [TestCase("hud")]
        [TestCase("report")]
        [TestCase("designer")]
        [TestCase("other")]
        public void NeverFiresWhileSomethingTappableIsUp(string which)
        {
            var dog = new FlightUiWatchdog();
            var s = Empty();
            s.HudShown = which == "hud";
            s.ReportShown = which == "report";
            s.DesignerShown = which == "designer";
            s.OtherScreenShown = which == "other";
            for (double t = 0; t < 60; t += 0.5)
                Assert.AreEqual(FlightUiRescue.None, dog.Tick(s, t));
            Assert.AreEqual(0, dog.Fired);
        }

        [Test]
        public void NeverFiresWhenNoFlightOwnsTheScreen()
        {
            var dog = new FlightUiWatchdog();
            var s = Empty();
            s.FlightOwnsScreen = false;
            for (double t = 0; t < 30; t += 1) Assert.AreEqual(FlightUiRescue.None, dog.Tick(s, t));
        }

        [Test]
        public void AnyInputSurfaceRestartsTheWindow()
        {
            var dog = new FlightUiWatchdog();
            var empty = Empty();
            var hud = Empty(); hud.HudShown = true;
            dog.Tick(empty, 0);
            dog.Tick(empty, 2.9);
            dog.Tick(hud, 2.95);   // a one-frame flicker of the HUD (a camera handoff) is not "stuck"
            Assert.AreEqual(FlightUiRescue.None, dog.Tick(empty, 3.0));
            Assert.AreEqual(FlightUiRescue.None, dog.Tick(empty, 5.9));
            Assert.AreEqual(FlightUiRescue.RestoreHud, dog.Tick(empty, 6.0));
        }

        [Test]
        public void ResetAndNaNTimesNeverFire()
        {
            var dog = new FlightUiWatchdog();
            var s = Empty();
            dog.Tick(s, 0);
            dog.Reset();
            Assert.AreEqual(FlightUiRescue.None, dog.Tick(s, 3), "reset re-arms");
            Assert.AreEqual(FlightUiRescue.None, dog.Tick(s, double.NaN));
            Assert.AreEqual(FlightUiRescue.None, dog.Tick(s, 1), "a clock that went backwards re-arms");
        }

        [Test]
        public void PauseMayOnlyHoldWhenItsMenuCanBeSeen()
        {
            Assert.IsTrue(FlightUiWatchdog.MayHoldForPause(true));
            Assert.IsFalse(FlightUiWatchdog.MayHoldForPause(false), "the pause menu lives in the HUD: no HUD, no hold");
        }

        static string Slice() => File.ReadAllText(Path.Combine(Golden.Root, "unity", "Assets", "Kestrel.Slice", "Runtime", "SliceApp.cs"));

        [Test]
        public void SliceApp_RefusesAPauseHoldBehindAHiddenHud_AndShowsTheMenuBeforeHolding()
        {
            var src = Slice();
            int at = src.IndexOf("void SetFlightPaused(bool on)", System.StringComparison.Ordinal);
            Assert.That(at, Is.GreaterThan(0));
            int end = src.IndexOf("bool HudDisplayed()", at, System.StringComparison.Ordinal);
            Assert.That(end, Is.GreaterThan(at));
            var body = src.Substring(at, end - at);
            int gate = body.IndexOf("MayHoldForPause(HudDisplayed())", System.StringComparison.Ordinal);
            int show = body.IndexOf("chrome?.Show(on)", System.StringComparison.Ordinal);
            int hold = body.IndexOf("flight.Hold(hold)", System.StringComparison.Ordinal);
            Assert.That(gate, Is.GreaterThan(0), "a hold needs a visible HUD");
            Assert.That(show, Is.GreaterThan(gate));
            Assert.That(hold, Is.GreaterThan(show), "the menu (the way out) shows before the clock is held");
        }

        [Test]
        public void SliceApp_TicksTheWatchdogBeforeThePauseEarlyReturn()
        {
            var src = Slice();
            int late = src.IndexOf("void LateUpdate()", System.StringComparison.Ordinal);
            Assert.That(late, Is.GreaterThan(0));
            int tick = src.IndexOf("TickFlightUiWatchdog();", late, System.StringComparison.Ordinal);
            int paused = src.IndexOf("if (chrome != null && chrome.Paused)", late, System.StringComparison.Ordinal);
            Assert.That(tick, Is.GreaterThan(late));
            Assert.That(paused, Is.GreaterThan(tick), "a hold behind a hidden menu returns early; the watchdog must run first");
        }
    }
}
