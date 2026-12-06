// Trevor 2026-12-05 (TestFlight 2.1.0 (65), "It's stuck here"): the upper stage sat in space with its plume still
// animating and NO UI at all: no HUD, no Pause, no result card, so no tap could do anything. Every earlier freeze
// (KH-3 coast, the report never opening, Next mission, a held burn) had its own guard; this is the one that
// watches the outcome instead of a cause: in the flight scene, something the player can tap must be on screen.
// SliceApp feeds it each frame; this class only decides, so the rules are pinned by EditMode tests.
using System;

namespace Kestrel.Core.Flight
{
    /// <summary>What the flight scene shows this frame (SliceApp reads it from the live UI tree).</summary>
    public struct FlightUiState
    {
        /// <summary>A flight owns the screen: counting down, flying, or finished and not yet sent back to the pad.</summary>
        public bool FlightOwnsScreen;
        /// <summary>The ascent is still flying (driver Running, no result yet).</summary>
        public bool AscentRunning;
        /// <summary>A result card was on screen at some point for this flight.</summary>
        public bool ReportWasShown;
        /// <summary>The flight HUD is displayed, itself and every parent. Its Pause button and the pause menu live
        /// inside it, so with the HUD hidden neither can be seen.</summary>
        public bool HudShown;
        /// <summary>A result or test card is in the tree and displayed.</summary>
        public bool ReportShown;
        /// <summary>The designer sheet or the starter screen is displayed.</summary>
        public bool DesignerShown;
        /// <summary>Another screen owns input: a scene switch is running or a shell overlay is up.</summary>
        public bool OtherScreenShown;

        public bool HasInputSurface => HudShown || ReportShown || DesignerShown || OtherScreenShown;
    }

    /// <summary>The way out the watchdog asks for.</summary>
    public enum FlightUiRescue
    {
        None,
        /// <summary>The ascent is still flying: bring the HUD (and its Pause button) back.</summary>
        RestoreHud,
        /// <summary>The flight is over and its card never opened: open it.</summary>
        OpenReport,
        /// <summary>The flight is over and its card was already used (or a rescue did not take): land in the designer.</summary>
        ToDesigner,
    }

    /// <summary>
    /// Fires when the flight owns the screen but nothing the player can tap has been displayed for
    /// <see cref="StuckAfterSeconds"/> of unscaled time. The first rescue follows the flight state; if the screen is
    /// still empty <see cref="StuckAfterSeconds"/> later the next one escalates to <see cref="FlightUiRescue.ToDesigner"/>,
    /// the route that always lands (DesignerLanding / ForceDesigner). Never fires while any input surface is up.
    /// </summary>
    public sealed class FlightUiWatchdog
    {
        /// <summary>Unscaled seconds with no input surface before a rescue.</summary>
        public const double StuckAfterSeconds = 3.0;

        double emptySince = double.NaN;
        int rescuesThisEpisode;

        /// <summary>Rescues fired since construction (PlayMode asserts the normal flow never needs one).</summary>
        public int Fired { get; private set; }
        /// <summary>The last rescue fired, for the log line and the tests.</summary>
        public FlightUiRescue Last { get; private set; }

        public void Reset()
        {
            emptySince = double.NaN;
            rescuesThisEpisode = 0;
        }

        /// <summary>One frame. Returns the rescue to perform now, or None.</summary>
        public FlightUiRescue Tick(in FlightUiState s, double unscaledTime)
        {
            if (!s.FlightOwnsScreen || s.HasInputSurface || double.IsNaN(unscaledTime))
            {
                Reset();
                return FlightUiRescue.None;
            }
            if (double.IsNaN(emptySince) || unscaledTime < emptySince)
            {
                emptySince = unscaledTime;
                return FlightUiRescue.None;
            }
            if (unscaledTime - emptySince < StuckAfterSeconds) return FlightUiRescue.None;
            var rescue = rescuesThisEpisode == 0 ? Choose(s) : FlightUiRescue.ToDesigner;
            rescuesThisEpisode++;
            emptySince = unscaledTime;   // give the rescue a fresh window before escalating
            Fired++;
            Last = rescue;
            return rescue;
        }

        /// <summary>The first rescue for a stuck screen.</summary>
        public static FlightUiRescue Choose(in FlightUiState s)
        {
            if (s.AscentRunning) return FlightUiRescue.RestoreHud;
            if (!s.ReportWasShown) return FlightUiRescue.OpenReport;
            return FlightUiRescue.ToDesigner;
        }

        /// <summary>
        /// Auto-pause on focus loss (#586) and the Pause button hold the flight clock and show the pause menu,
        /// which lives inside the flight HUD. With the HUD hidden that menu is invisible, so a hold would freeze
        /// the flight behind an empty screen. Hold only when the menu can actually be seen.
        /// </summary>
        public static bool MayHoldForPause(bool hudShown) => hudShown;
    }
}
