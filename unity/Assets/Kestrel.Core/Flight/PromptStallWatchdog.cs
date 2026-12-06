// Playtest (Revyl cloud iPhone, KH-17..KH-20, Dec 5 2026): an ascent decision prompt ("Jettison the fairing near
// 110 km?", "Stage 1 is almost empty. Separate in the window?", "Engine 1 pressure drop. Shut it down?") sat open
// with the mission clock stopped (T+ and the readouts did not change for 75 s to 2+ min), even with Auto-assist on.
// A call's window and Auto-assist both run on SIM time, so once the sim stops advancing nothing can ever resolve it.
// This guard watches the outcome: a flying ascent with a call open and no sim progress for StallAfterSeconds of
// unscaled time takes the autopilot action for every open call (the same thing a lapsed window does), so the clock
// can never stay stopped behind a prompt. FlightDriver feeds it each frame; this class only decides.
using System;

namespace Kestrel.Core.Flight
{
    public sealed class PromptStallWatchdog
    {
        /// <summary>Unscaled seconds with a call open and the sim clock not moving before the calls are resolved.</summary>
        public const double StallAfterSeconds = 2.5;

        double lastSimT = double.NaN;
        double stalledSince = double.NaN;

        /// <summary>Times it resolved a stall since construction (PlayMode asserts a normal flight never needs one).</summary>
        public int Fired { get; private set; }

        public void Reset()
        {
            lastSimT = double.NaN;
            stalledSince = double.NaN;
        }

        /// <summary>
        /// One frame. <paramref name="live"/> is true while the ascent is really flying (running, not held for a
        /// pause, not coasting, not skipping), so a deliberate pause never counts as a stall.
        /// Returns true when the open calls should be resolved with the autopilot action now.
        /// </summary>
        public bool Tick(bool live, int openCalls, double simT, double unscaledNow)
        {
            if (!live || openCalls <= 0 || double.IsNaN(simT) || double.IsNaN(unscaledNow))
            {
                Reset();
                return false;
            }
            if (double.IsNaN(lastSimT) || simT > lastSimT + 1e-9 || unscaledNow < stalledSince)
            {
                lastSimT = simT;
                stalledSince = unscaledNow;
                return false;
            }
            if (unscaledNow - stalledSince < StallAfterSeconds) return false;
            Fired++;
            stalledSince = unscaledNow; // the next stall gets its own window
            return true;
        }
    }
}
