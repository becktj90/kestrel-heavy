// Flight moments (fun review 2026-12): Mach 1, max-Q against the real structural limit (CLOSE CALL at 85%+) and
// the Kármán line each take the webcast banner once per flight, one at a time, never over a breakup.
using System.Collections.Generic;
using Kestrel.Core.Feel;
using Kestrel.Core.Flight;
using NUnit.Framework;

namespace Kestrel.Core.Tests
{
    public class FlightMomentsTests
    {
        const double Dt = 1.0 / 60.0;

        static FlightSample Climb(double alt, double mach, double q)
            => new FlightSample { Running = true, HasAttitude = true, Altitude = alt, Mach = mach, DynPressure = q, Health01 = 1, Fuel01 = 1, ThrustFraction = 1 };

        // A plain climb: q rises to a peak near Mach 1.3 and falls away, then the rocket passes 100 km.
        static List<FlightSample> Profile(double qPeak)
        {
            var list = new List<FlightSample>();
            for (int i = 0; i <= 6000; i++)
            {
                double t = i * 0.05;                      // 300 s of flight, a sample per 0.05 s
                double alt = 0.5 * 12 * t * t;            // a gentle constant-acceleration climb
                double mach = t / 40.0;                   // Mach 1 at t = 40 s
                double bump = (t - 55) / 18.0;            // q peaks at t = 55 s
                double q = qPeak * System.Math.Exp(-bump * bump);
                list.Add(Climb(alt, mach, q));
            }
            return list;
        }

        static List<FlightMomentKind> Fly(FlightMoments m, List<FlightSample> samples, double qLimitPa)
        {
            var seen = new List<FlightMomentKind>();
            var last = FlightMomentKind.None;
            foreach (var s in samples)
            {
                m.Step(s, qLimitPa, Dt);
                var k = m.Current.Kind;
                if (k != FlightMomentKind.None && k != last) seen.Add(k);
                last = k;
            }
            return seen;
        }

        [Test]
        public void PlainClimb_ShowsMach1_ThenMaxQ_ThenSpace_EachOnce()
        {
            var seen = Fly(new FlightMoments(), Profile(30000), 60000);
            CollectionAssert.AreEqual(new[] { FlightMomentKind.Mach1, FlightMomentKind.MaxQ, FlightMomentKind.Karman }, seen);
        }

        [Test]
        public void MaxQ_ReadsTheRealMargin_AndCallsACloseCallNearTheLimit()
        {
            var roomy = FlightMoments.MaxQ(30000, 60000);
            Assert.AreEqual(FlightMomentKind.MaxQ, roomy.Kind);
            Assert.AreEqual("Peak air load 50% of the airframe limit", roomy.Detail);
            var close = FlightMoments.MaxQ(54000, 60000);
            Assert.AreEqual(FlightMomentKind.CloseCall, close.Kind);
            Assert.AreEqual(FlightMoments.CloseCallTitle, close.Title);
            Assert.AreEqual("Max-Q hit 90% of the airframe limit", close.Detail);
            Assert.AreEqual(FlightMomentKind.CloseCall, FlightMoments.MaxQ(0.85 * 60000, 60000).Kind, "85% is the line");
            var unknown = FlightMoments.MaxQ(34000, 0);
            Assert.AreEqual(FlightMomentKind.MaxQ, unknown.Kind, "no limit known: no share claimed");
            Assert.AreEqual("Peak air load 34 kPa · the airframe held", unknown.Detail);

            var flown = Fly(new FlightMoments(), Profile(52000), 60000);
            CollectionAssert.Contains(flown, FlightMomentKind.CloseCall);
        }

        [Test]
        public void MaxQ_FiresOnTheSamePeakDropAsThePresenterCue()
        {
            var m = new FlightMoments();
            var p = new FlightPresenter(4);
            bool presenterCued = false, momentCued = false;
            foreach (var s in Profile(30000))
            {
                p.Step(s, Dt, true);
                m.Step(s, 60000, Dt);
                if (p.QCue && !presenterCued)
                {
                    presenterCued = true;
                    Assert.IsTrue(m.Current.Kind == FlightMomentKind.MaxQ || momentCued, "the banner lands with the max-Q camera punch");
                }
                if (m.Current.Kind == FlightMomentKind.MaxQ) momentCued = true;
            }
            Assert.IsTrue(presenterCued && momentCued);
            Assert.AreEqual(30000, m.QPeak, 1, "the share is from the measured peak");
        }

        [Test]
        public void LowFlight_NoMoments_ItNeverGotThere()
        {
            // A hop that stays subsonic, under the max-Q arm and below 100 km says nothing extra.
            var m = new FlightMoments();
            for (int i = 0; i < 2000; i++) m.Step(Climb(i * 5, 0.6, 9000), 0, Dt);
            Assert.AreEqual(FlightMomentKind.None, m.Current.Kind);
        }

        [Test]
        public void EachMoment_HoldsForItsTime_ThenTheNextOneQueuedBehindIt()
        {
            // A skip can cross Mach 1 and 100 km in one frame: they play one after the other.
            var m = new FlightMoments();
            m.Step(Climb(120000, 3, 0), 0, Dt);
            Assert.AreEqual(FlightMomentKind.Mach1, m.Current.Kind);
            int frames = 0;
            while (m.Current.Kind == FlightMomentKind.Mach1 && frames++ < 1000) m.Step(Climb(120000, 3, 0), 0, Dt);
            Assert.AreEqual(FlightMomentKind.Karman, m.Current.Kind, "the Kármán line was waiting");
            Assert.AreEqual(FlightMoments.HoldSec, frames * Dt, 2 * Dt);
            while (m.Current.Kind != FlightMomentKind.None && frames++ < 3000) m.Step(Climb(120000, 3, 0), 0, Dt);
            Assert.AreEqual(FlightMomentKind.None, m.Current.Kind, "and then the board verdict has the banner back");
        }

        [Test]
        public void Breakup_ClearsTheBanner_AndResetStartsOver()
        {
            var m = new FlightMoments();
            m.Step(Climb(5000, 1.1, 0), 0, Dt);
            Assert.AreEqual(FlightMomentKind.Mach1, m.Current.Kind);
            var lost = Climb(5000, 1.1, 0);
            lost.Lost = true;
            m.Step(lost, 0, Dt);
            Assert.AreEqual(FlightMomentKind.None, m.Current.Kind, "no milestone over a breakup");
            m.Reset();
            m.Step(Climb(5000, 1.1, 0), 0, Dt);
            Assert.AreEqual(FlightMomentKind.Mach1, m.Current.Kind, "a new flight hears it again");
        }

        [Test]
        public void EveryLine_FitsTwoWebcastRows_OnTheSmallestPhone()
        {
            var lines = new[]
            {
                FlightMoments.Mach1Detail, FlightMoments.KarmanDetail,
                FlightMoments.MaxQ(99000, 100000).Detail, FlightMoments.MaxQ(30000, 100000).Detail, FlightMoments.MaxQ(123000, 0).Detail,
            };
            // 320 pt portrait, both side margins off, at the 13 pt webcast sentence face (FlightDusk.Sentence, which wraps).
            float row = 320f - 2f * FlightHudLayout.SideMarginPt;
            foreach (string line in lines)
                Assert.LessOrEqual(FlightHudLayout.BudgetWidth(line, 13f), 2f * row, line);
            foreach (string title in new[] { FlightMoments.Mach1Title, FlightMoments.MaxQTitle, FlightMoments.CloseCallTitle, FlightMoments.KarmanTitle })
                Assert.LessOrEqual(title.Length, "LIFTOFF".Length + 4, "banner titles stay as short as LIFTOFF: " + title);
        }
    }
}
