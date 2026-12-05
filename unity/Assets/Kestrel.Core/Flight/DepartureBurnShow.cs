// The departure burn as the flight scene plays it: a few seconds of wall clock over the precomputed DepartureBurn
// profile, between the end of the flight and the result card. No Unity types and no physics: FlightDriver ticks it,
// the HUD reads Title / Counter / Reach, FailureHost waits while HoldsReport, and the skip button calls Skip.
using System;

namespace Kestrel.Core.Flight
{
    public enum DepartureShowPhase
    {
        /// <summary>No burn on this flight.</summary>
        Idle,
        /// <summary>Armed; the booster is still on its way down.</summary>
        Waiting,
        Ignition,
        Burning,
        /// <summary>Engine off, the end state held on screen.</summary>
        Cutoff,
        Done,
    }

    public sealed class DepartureBurnShow
    {
        public const double IgnitionSeconds = 1.2;
        public const double BurningSeconds = 6.0;
        public const double CutoffSeconds = 1.8;
        public const double WallSeconds = IgnitionSeconds + BurningSeconds + CutoffSeconds;
        public const string SkipLabel = "Skip burn";

        public DepartureBurn Burn { get; private set; }
        public DepartureShowPhase Phase { get; private set; }
        /// <summary>"played", "skipped", "reduced" (Reduce Motion) or "watchdog" once Done; null before.</summary>
        public string End { get; private set; }
        double wall, watched, watchMark = double.NaN;

        public bool Playing => Phase == DepartureShowPhase.Ignition || Phase == DepartureShowPhase.Burning || Phase == DepartureShowPhase.Cutoff;
        /// <summary>True from arming until the show is over: the result card waits for it.</summary>
        public bool HoldsReport => Phase == DepartureShowPhase.Waiting || Playing;

        public void Reset()
        {
            Burn = null;
            Phase = DepartureShowPhase.Idle;
            End = null;
            wall = watched = 0;
            watchMark = double.NaN;
        }

        public void Arm(DepartureBurn burn, bool reduceMotion)
        {
            Reset();
            if (burn == null) return;
            Burn = burn;
            Phase = DepartureShowPhase.Waiting;
            if (reduceMotion) Finish("reduced");
        }

        /// <summary>One frame. <paramref name="blocked"/> (the booster still flying) holds the start, never a running burn.</summary>
        public void Tick(double wallDt, bool blocked)
        {
            if (Phase == DepartureShowPhase.Waiting)
            {
                if (!blocked) Phase = DepartureShowPhase.Ignition;
                return;
            }
            if (!Playing) return;
            wall = OrbitCoast.Advance(wall, wallDt, wallDt);
            if (wall >= WallSeconds - 1e-9) Finish("played");
            else if (wall >= IgnitionSeconds + BurningSeconds - 1e-9) Phase = DepartureShowPhase.Cutoff;
            else if (wall >= IgnitionSeconds - 1e-9) Phase = DepartureShowPhase.Burning;
        }

        /// <summary>Jump to the end state. False when no burn is on screen.</summary>
        public bool Skip()
        {
            if (!Playing) return false;
            Finish("skipped");
            return true;
        }

        /// <summary>
        /// Failsafe for a show nobody ticks (a disabled driver): counts real time while it plays, or while it waits with
        /// nothing blocking it (<paramref name="blocked"/>: the booster still flying), a hitch as one capped step, and ends
        /// it well after it should have finished, so the report can never be held forever.
        /// </summary>
        public void Watch(double unscaledTime, bool blocked = false)
        {
            bool stalled = Playing || (Phase == DepartureShowPhase.Waiting && !blocked);
            if (!stalled) { watchMark = double.NaN; watched = 0; return; }
            watched += OrbitCoast.WatchdogCredit(watchMark, unscaledTime, out watchMark);
            if (watched >= WallSeconds + 2) Finish("watchdog");
        }

        void Finish(string how)
        {
            Phase = DepartureShowPhase.Done;
            End = how;
            wall = WallSeconds;
        }

        /// <summary>0 at ignition, 1 from cutoff on.</summary>
        public double Progress => Phase == DepartureShowPhase.Done || Phase == DepartureShowPhase.Cutoff ? 1
            : Phase == DepartureShowPhase.Burning ? Math.Min(1, Math.Max(0, (wall - IgnitionSeconds) / BurningSeconds)) : 0;

        public DepartureSample Now => Burn != null ? Burn.At(Progress) : default;

        /// <summary>Plume throttle 0..1.</summary>
        public double Throttle => Phase == DepartureShowPhase.Burning ? 1
            : Phase == DepartureShowPhase.Ignition ? Math.Min(1, Math.Max(0, wall / IgnitionSeconds)) : 0;

        public string Title
        {
            get
            {
                if (Burn == null) return "";
                if (Phase == DepartureShowPhase.Cutoff || Phase == DepartureShowPhase.Done)
                {
                    if (!Burn.Covered) return "Tanks dry · " + DepartureBurnText.Short(Burn) + " m/s short";
                    if (Burn.Kind != "c3") return "SECO-2 · GTO reached";
                    return Burn.LunarTarget ? "SECO-2 · Moon-bound" : "SECO-2 · departure set";
                }
                if (Burn.Kind != "c3") return "TRANSFER BURN";
                return Burn.LunarTarget ? "TRANS-LUNAR INJECTION" : "DEPARTURE BURN";
            }
        }

        /// <summary>The live counter: Δv spent against needed.</summary>
        public string Counter => Burn == null ? ""
            : "Δv " + DepartureBurnText.Whole(Now.SpentMps) + " / " + DepartureBurnText.Whole(Burn.NeedMps) + " m/s";

        /// <summary>The orbit climbing: apogee on a transfer, C3 on a departure.</summary>
        public string Reach => Burn == null ? ""
            : Burn.Kind == "c3" ? "C3 " + Now.C3Km2PerS2.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " km²/s²"
            : "apogee " + DepartureBurnText.Whole(Now.ApoKm) + " km";

        public string Detail => Burn == null ? "" : Counter + " · " + Reach;
    }
}
