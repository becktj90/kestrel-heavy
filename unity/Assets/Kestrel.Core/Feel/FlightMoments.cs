// Flight moments (fun review 2026-12): the climb's milestones get their own beat on the webcast banner,
// the way pad clear already owns it for FlightPresenter.LiftoffHoldSec (LIFTOFF / "Clear of the tower").
// Mach 1, max-Q and the Kármán line each fire once per flight from the same sample the presenter reads, and
// max-Q reads the real margin: the measured peak dynamic pressure against the airframe's structural limit,
// so a rocket that came close hears CLOSE CALL and one with room to spare hears how much.
//
// Presentation only: nothing here feeds the sim, the verdict, a grade or a medal. Facts in the lines are
// true history (DECISIONS #77 lets commentary name real people and programs); the missions stay fictional.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Kestrel.Core.Feel
{
    public enum FlightMomentKind { None, Mach1, MaxQ, CloseCall, Karman }

    public readonly struct FlightMoment
    {
        public readonly FlightMomentKind Kind;
        public readonly string Title, Detail;

        public FlightMoment(FlightMomentKind kind, string title, string detail)
        {
            Kind = kind; Title = title ?? ""; Detail = detail ?? "";
        }
    }

    public sealed class FlightMoments
    {
        /// <summary>How long one moment owns the banner (wall seconds). Longer than the LIFTOFF hold so the
        /// fact line can be read; short enough that the next phase's board verdict returns quickly.</summary>
        public const double HoldSec = 2.6;
        /// <summary>At or above this share of the structural q limit, max-Q is a CLOSE CALL.</summary>
        public const double CloseCallShare = 0.85;
        /// <summary>Kármán line, the conventional edge of space (FAI), metres.</summary>
        public const double KarmanM = 100000;
        /// <summary>At most this many moments wait behind the one showing (a skip can cross several at once).</summary>
        public const int MaxQueued = 2;

        public const string Mach1Title = "MACH 1";
        public const string Mach1Detail = "Faster than sound · Yeager, Bell X-1, 1947";
        public const string KarmanTitle = "SPACE!";
        public const string KarmanDetail = "100 km · the Kármán line, edge of space";
        public const string MaxQTitle = "MAX-Q";
        public const string CloseCallTitle = "CLOSE CALL!";

        readonly Queue<FlightMoment> queue = new Queue<FlightMoment>();
        double qPeak;
        bool machDone, maxQDone, karmanDone;

        /// <summary>The moment on the banner now; Kind None when nothing is showing.</summary>
        public FlightMoment Current { get; private set; }
        /// <summary>Wall seconds the current moment has shown.</summary>
        public double Age { get; private set; }
        public bool Active => Current.Kind != FlightMomentKind.None;
        /// <summary>Peak dynamic pressure seen this flight (Pa).</summary>
        public double QPeak => qPeak;

        public void Reset()
        {
            queue.Clear();
            qPeak = 0;
            machDone = maxQDone = karmanDone = false;
            Current = default;
            Age = 0;
        }

        /// <summary>One frame. <paramref name="qLimitPa"/> is the airframe's structural dynamic-pressure limit
        /// (AscentVehicle.QLimPa); 0 or less when unknown, and then max-Q says no share.</summary>
        public void Step(in FlightSample s, double qLimitPa, double dt)
        {
            if (double.IsNaN(dt) || dt < 0) dt = 0;
            if (s.Running && !s.Lost)
            {
                if (s.DynPressure > qPeak) qPeak = s.DynPressure;
                if (!machDone && s.Mach >= 1)
                {
                    machDone = true;
                    Push(new FlightMoment(FlightMomentKind.Mach1, Mach1Title, Mach1Detail));
                }
                // Same arm and 2% drop as FlightPresenter's max-Q cue, so the banner lands with the camera punch.
                if (!maxQDone && qPeak >= FlightPresenter.MaxQArmPa && s.DynPressure < qPeak * FlightPresenter.MaxQDrop)
                {
                    maxQDone = true;
                    Push(MaxQ(qPeak, qLimitPa));
                }
                if (!karmanDone && s.Altitude >= KarmanM)
                {
                    karmanDone = true;
                    Push(new FlightMoment(FlightMomentKind.Karman, KarmanTitle, KarmanDetail));
                }
            }
            if (s.Lost)
            {
                // A breakup owns the screen: no milestone over it.
                queue.Clear();
                Current = default;
                Age = 0;
                return;
            }
            if (Active)
            {
                Age += dt;
                if (Age >= HoldSec)
                {
                    Current = default;
                    Age = 0;
                }
            }
            if (!Active && queue.Count > 0)
            {
                Current = queue.Dequeue();
                Age = 0;
            }
        }

        /// <summary>The max-Q moment for a measured peak against the structural limit.</summary>
        public static FlightMoment MaxQ(double qPeakPa, double qLimitPa)
        {
            var inv = CultureInfo.InvariantCulture;
            string kpa = (qPeakPa / 1000.0).ToString("0", inv) + " kPa";
            if (!(qLimitPa > 1000) || double.IsNaN(qPeakPa))
                return new FlightMoment(FlightMomentKind.MaxQ, MaxQTitle, "Peak air load " + kpa + " · the airframe held");
            double share = qPeakPa / qLimitPa;
            string pct = Math.Round(share * 100).ToString("0", inv) + "%";
            if (share >= CloseCallShare)
                return new FlightMoment(FlightMomentKind.CloseCall, CloseCallTitle, "Max-Q hit " + pct + " of the airframe limit");
            return new FlightMoment(FlightMomentKind.MaxQ, MaxQTitle, "Peak air load " + pct + " of the airframe limit");
        }

        void Push(FlightMoment m)
        {
            if (!Active && queue.Count == 0)
            {
                Current = m;
                Age = 0;
                return;
            }
            while (queue.Count >= MaxQueued) queue.Dequeue();
            queue.Enqueue(m);
        }
    }
}
