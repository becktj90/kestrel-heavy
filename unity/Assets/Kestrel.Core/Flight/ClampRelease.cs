// Liftoff fun pass (Dec 2026): "release the clamps". In the last seconds of the count the engines light on the pad and
// spool up; once they reach full thrust the Skip count button becomes RELEASE and the player taps to let the rocket go.
// Pure state machine on the count clock (game seconds, T-0 = 0). Ideas borrowed from draft #558 (ClampRelease), rebuilt
// small: no tuning file, no gauge view, no haptics plugin.
//
// Honest, and the flight never changes:
//  - The ascent sim starts at its own t = 0 at full thrust, exactly as before. A tap only picks WHEN on the wall clock
//    that start happens (the same path as Skip count), so every trajectory is bit-identical whatever the tap.
//  - A tap at full thrust releases at once. Perfect is a release within PerfectS of full thrust: real pads release as
//    soon as thrust is confirmed good, because every second held down burns propellant on the pad.
//  - A tap before full thrust is Early: the sequencer will not release a rocket that is not at full thrust. It holds the
//    command and releases EarlyHoldS after full thrust. No damage, no timing credit.
//  - No tap: the sequencer releases on its own at T-0, today's timing (Auto, no credit). Skip count before the engines
//    light skips the moment (Skipped: the check does not apply).
using System;
using System.Globalization;

namespace Kestrel.Core.Flight
{
    public enum LiftoffGrade
    {
        None = 0,
        /// <summary>Released within <see cref="ClampRelease.PerfectS"/> of full thrust.</summary>
        Perfect = 1,
        /// <summary>Released later at full thrust, before the sequencer's own release at T-0.</summary>
        Good = 2,
        /// <summary>Tapped before full thrust: held until thrust was up.</summary>
        Early = 3,
        /// <summary>No tap: the sequencer released at T-0.</summary>
        Auto = 4,
        /// <summary>Skip count before the engines lit: no clamp moment on this flight.</summary>
        Skipped = 5,
    }

    public sealed class ClampRelease
    {
        /// <summary>Count time the engines light on the pad (s).</summary>
        public const double IgniteAt = -3.0;
        /// <summary>Count time the engines reach full thrust: RELEASE goes green (s).</summary>
        public const double FullThrustAt = -0.9;
        /// <summary>A release this soon after full thrust is Perfect (s).</summary>
        public const double PerfectS = 0.35;
        /// <summary>An early tap is held until full thrust plus this (s).</summary>
        public const double EarlyHoldS = 0.3;
        /// <summary>Reduce Motion: the Perfect zone is this much longer.</summary>
        public const double ReducedScale = 1.5;
        public const string ReleaseLabel = "RELEASE";

        double perfect = PerfectS;

        public LiftoffGrade Grade { get; private set; }
        /// <summary>The release window was on screen this count (the count passed <see cref="IgniteAt"/> before liftoff).</summary>
        public bool Offered { get; private set; }
        /// <summary>Count time of the player's tap; NaN without one.</summary>
        public double TapT { get; private set; } = double.NaN;
        /// <summary>Count time the clamps let go after a tap (at once in the green, later after an early tap); NaN until tapped.</summary>
        public double ReleaseAt { get; private set; } = double.NaN;
        /// <summary>Seconds after full thrust the clamps let go (NaN without a tap).</summary>
        public double AfterFullS => double.IsNaN(ReleaseAt) ? double.NaN : ReleaseAt - FullThrustAt;
        /// <summary>The player's own tap decided the release (Perfect, Good or Early).</summary>
        public bool Touched => Grade == LiftoffGrade.Perfect || Grade == LiftoffGrade.Good || Grade == LiftoffGrade.Early;

        public double PerfectWindow => perfect;

        public void Reset(bool reduceMotion)
        {
            perfect = reduceMotion ? PerfectS * ReducedScale : PerfectS;
            Grade = LiftoffGrade.None;
            Offered = false;
            TapT = double.NaN;
            ReleaseAt = double.NaN;
        }

        /// <summary>One frame of the count at count time <paramref name="t"/>.</summary>
        public void Observe(double t)
        {
            if (!double.IsNaN(t) && t >= IgniteAt && t < 0 && Grade == LiftoffGrade.None) Offered = true;
        }

        /// <summary>RELEASE is on the button: the engines are lit, nobody has tapped yet, the count is short of T-0.</summary>
        public bool Open(double t) => Grade == LiftoffGrade.None && !double.IsNaN(t) && t >= IgniteAt && t < 0;

        /// <summary>Full thrust: a tap now releases at once.</summary>
        public static bool Green(double t) => !double.IsNaN(t) && t >= FullThrustAt && t < 0;

        /// <summary>The spool picture (0..1): a smooth climb from ignition to full thrust. Presentation only.</summary>
        public static double Spool01(double t)
        {
            if (double.IsNaN(t) || t <= IgniteAt) return 0;
            if (t >= FullThrustAt) return 1;
            double u = (t - IgniteAt) / (FullThrustAt - IgniteAt);
            return u * u * (3 - 2 * u);
        }

        /// <summary>The RELEASE tap at count time <paramref name="t"/>. Returns the grade, or None when RELEASE is not open.</summary>
        public LiftoffGrade Tap(double t)
        {
            if (!Open(t)) return LiftoffGrade.None;
            Offered = true;
            TapT = t;
            if (t < FullThrustAt)
            {
                Grade = LiftoffGrade.Early;
                ReleaseAt = FullThrustAt + EarlyHoldS;
            }
            else
            {
                Grade = t - FullThrustAt <= perfect + 1e-9 ? LiftoffGrade.Perfect : LiftoffGrade.Good;
                ReleaseAt = t;
            }
            return Grade;
        }

        /// <summary>An early tap is waiting for full thrust: RELEASE stays on the button, and further taps do nothing.</summary>
        public bool Holding(double t) => Grade == LiftoffGrade.Early && !ReleaseDue(t);

        /// <summary>A tapped release is due: start the ascent now (the caller's Skip count path).</summary>
        public bool ReleaseDue(double t) => !double.IsNaN(ReleaseAt) && !double.IsNaN(t) && t >= ReleaseAt - 1e-9;

        /// <summary>The ascent started. No tap: Auto (the sequencer released at T-0), or Skipped when the count was skipped
        /// before the engines lit.</summary>
        public void NoteLiftoff(bool skipped)
        {
            if (Grade != LiftoffGrade.None) return;
            Grade = Offered ? LiftoffGrade.Auto : skipped ? LiftoffGrade.Skipped : LiftoffGrade.None;
        }

        /// <summary>The count card's line while the engines spool and RELEASE is up; empty otherwise.</summary>
        public string Line(double t)
        {
            if (Holding(t)) return "Not at full thrust yet. Holding the clamps…";
            if (!Open(t)) return "";
            return Green(t) ? "FULL THRUST · tap RELEASE!" : "Engines lighting. Release at full thrust.";
        }

        /// <summary>Spoken once when RELEASE opens.</summary>
        public const string Spoken = "Engines lighting. Tap release at full thrust.";
    }
}
