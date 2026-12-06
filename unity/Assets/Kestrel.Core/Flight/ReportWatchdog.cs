// Failsafe so the post-flight report card always opens after the ascent ends.
// #482 budgeted Conclude and kept the climax moving while paused, but the card
// could still never appear: RecoveryShow.Present (the only Conclude caller) is
// skipped when LateUpdate returns early (HUD hidden, some pause paths), and
// Conclude itself refuses a lost ascent and an open player landing burn, so
// RecoveryLog.Active can hold FailureHost forever. A loss also folds the dock
// (FlightHudLayout.DockShown), which matches Trevor's TestFlight 218/219
// screenshot (2026-11-09): lone stage, sky, no HUD, no card or buttons.
//
// #488 armed the watchdog, but FailureHost still had two holes that left the
// same sky / lone-stage softlock: (1) the failure-playback branch returned
// before TryRelease, and (2) reportedAlready counted latch.Reported / reported
// while cardPending still waited on RecoveryLog.Active, so the host's own
// watchdog never Released. Only an on-screen card counts as reported.
namespace Kestrel.Core.Flight
{
    public sealed class ReportWatchdog
    {
        /// <summary>
        /// Unscaled seconds recovery may still hold the card after the ascent is over.
        /// Long enough for a budgeted Conclude to finish; short enough that a stuck
        /// booster, a lost ascent, or a Present that never runs cannot freeze the flight.
        /// </summary>
        public const float ReleaseAfterSeconds = 8f;

        /// <summary>
        /// PlayMode only: skip RecoveryShow.Present so a stuck <see cref="RecoveryLog.Active"/>
        /// can be reproduced without Conclude clearing it. Nothing in play sets this.
        /// </summary>
        public static bool BlockRecoveryPresent;

        /// <summary>
        /// The player's open landing burn, or a landing still owed to them, is held (pause menu or a backgrounded app). No watchdog counts that
        /// time, or it would open the report over the Resume button before the touchdown. Resuming starts a
        /// fresh window. RecoveryShow owns it.
        /// </summary>
        public static bool PlayerBurnHeld;

        /// <summary>
        /// Booster clock of a planned landing being shown after the ascent ended, else NaN. While it keeps
        /// advancing (and stays inside RecoverySim.MaxTime) the show is alive and the window restarts; a show
        /// that stops advancing is released like any stuck recovery. RecoveryShow owns it.
        /// </summary>
        public static double ShownLandingT = double.NaN;

        /// <summary>Unscaled seconds a shown touchdown (and its score) stays up before the report card may open.</summary>
        public const float TouchdownHoldSeconds = 4f;

        /// <summary>Unscaled time before which a passed flight's card waits. A deadline, so it can never hold the
        /// card for good. RecoveryShow owns it.</summary>
        public static double CardNotBefore = double.NegativeInfinity;

        double armedAt = double.NaN;
        double seenLandingT = double.NaN;

        public void Reset()
        {
            armedAt = double.NaN;
            seenLandingT = double.NaN;
        }

        /// <summary>
        /// True when recovery has held the report long enough after the ascent ended.
        /// <paramref name="cardUp"/> must mean the results card is actually on screen —
        /// not that a latch fired or a failure show began — or a cardPending wait on
        /// RecoveryLog.Active never Releases.
        /// </summary>
        public bool ShouldRelease(bool ascentOver, bool recovering, bool cardUp, double unscaledTime)
        {
            if (cardUp || !ascentOver || !recovering || PlayerBurnHeld)
            {
                Reset();
                return false;
            }
            double shown = ShownLandingT;
            if (shown < RecoverySim.MaxTime && !(shown <= seenLandingT))
            {
                seenLandingT = shown;
                armedAt = double.NaN;
            }
            if (double.IsNaN(armedAt)) armedAt = unscaledTime;
            return unscaledTime - armedAt >= ReleaseAfterSeconds;
        }

        /// <summary>Release a stuck log and reset the timer. True when it fired this call.</summary>
        public bool TryRelease(bool ascentOver, bool recovering, bool cardUp, double unscaledTime)
        {
            if (!ShouldRelease(ascentOver, recovering, cardUp, unscaledTime)) return false;
            if (RecoveryLog.Active) RecoveryLog.Release();
            Reset();
            return true;
        }
    }
}
