// Player-facing booster recovery after stage separation. Pad-fixed state, fixed steps,
// no wall clock. An expendable first stage still flies it (BoosterLanding) and is never graded.
using System;

namespace Kestrel.Core.Flight
{
    public enum RecoveryPhase
    {
        Idle = 0,
        Boostback = 1,
        Coast = 2,
        Entry = 3,
        Descent = 4,
        Landing = 5,
        Down = 6,
    }

    /// <summary>First-stage numbers the recovery burn is allowed to use. Reserve is propellant, not dry mass.</summary>
    public struct RecoveryCraft
    {
        public double DryKg, ReserveKg, ThrustVacN, ThrustSlN, IspSec, DiameterM, Cd;
        public bool GridFins, Legs;
        public string LegsKind, Mode;

        public double VLeg => RecoveryModel.VLeg(Legs ? LegsKind : "light");
        public bool Recoverable => Mode == "barge" || Mode == "rtls";
    }

    /// <summary>Simple leaves Auto set. Engineer supplies throttle and an absolute pitch.</summary>
    public struct RecoveryStick
    {
        public bool Auto;
        public double Throttle, PitchRad;
        /// <summary>Set when the stick carries a player's own input this step (the landing-burn
        /// director sets it from the burn controls; the engineer stick from its buttons). The sim
        /// ignores it; BoosterLanding reads it to say whether the burn was player-flown.</summary>
        public bool PlayerInput;
        /// <summary>The player's TILT on the landing burn (-1..1, positive east) as a trim of the autopilot's aim
        /// point: while held it moves the point the stage is flown to by <see cref="RecoverySim.TrimMps"/>, and the
        /// point stays where it was left. Read only in the Landing phase.</summary>
        public double Steer;

        public static RecoveryStick Assisted => new RecoveryStick { Auto = true };
    }

    public struct RecoverySample
    {
        public double T, Alt, Speed, Mass, Prop, Pitch, Throttle, Q;
        public double Sink, TiltDeg, MissM, East, Radial, Arc;
        public RecoveryPhase Phase;
        public double Fins, Legs01;
        public bool FuelEmpty;
        /// <summary>True once the landing burn has an aim point (<see cref="RecoveryBody.AimSet"/>).</summary>
        public bool HasAim;
        /// <summary>Where the autopilot is flying to, metres from the moving deck's centre (+ east): the wind drift
        /// it has not corrected, plus the player's TILT trim.</summary>
        public double AimM;
        /// <summary>The player's grid-fin trim of the aim point (m, + east): 0 until Fins ◀ / ▶ is tapped.</summary>
        public double FinTrimM;
        /// <summary>The side the surface wind will carry the landing (−1 west, +1 east) in the grid-fin window
        /// (<see cref="RecoverySim.FinWindowTopM"/>): fixed by the first Fins tap, the live prediction before it; 0 above the window.</summary>
        public int WindSide;
    }

    public struct RecoveryCommand
    {
        public double Pitch, Throttle;
        public bool Fins, Legs;
        public RecoveryPhase Phase;
    }

    /// <summary>One flown recovery. Failure is null when the booster meets the deck limits.</summary>
    public sealed class RecoveryVerdict
    {
        public bool Attempted;
        /// <summary>
        /// The design picked no landing. The stage still flew its attempt with what it kept, but the
        /// result is not the flight's failure and not a landing grade. <see cref="LostWhy"/> says why it was lost.
        /// </summary>
        public bool Expendable;
        public string LostWhy;
        /// <summary>#79: the player gave throttle or tilt input during the landing burn (Assisted or
        /// Manual). False on Auto-assist and for a burn the player never touched. Only the score's
        /// landing bonus reads it; the grade never does.</summary>
        public bool PlayerFlown;
        /// <summary>Seconds of the landing burn the player was flying it: input on the step, or within
        /// <see cref="LandingSkill.EngagedWindowSec"/> of the last input (a pilot who lets go to hold steady
        /// is still flying). Zero on Auto-assist and for a burn the player never touched.</summary>
        public double HandFlownSec;
        /// <summary>Seconds the landing burn (the Landing phase) lasted.</summary>
        public double BurnSec;
        /// <summary>Fun review 2026-12 (Trevor 2026-12-03, "make the x2 bonus need real skill"): the burn earned
        /// the score's hand-flown landing bonus (<see cref="LandingSkill.EarnsFlownBonus"/>): a real share of
        /// it hand-flown and a decent touchdown. One tap is no longer enough. The grade never reads it.</summary>
        public bool FlownBonus;
        public string Cause, GradeName, Medal;
        public double Sink, TiltDeg, MissM, T, PropLeft;
        public FailureEvent Failure;
        public RecoverySample End;
        public RecoveryMark[] Marks = Array.Empty<RecoveryMark>();
    }

    public struct RecoveryMark
    {
        public RecoveryPhase Phase;
        public double T, Alt, Speed, Sink, TiltDeg, MissM, Prop;
    }
}
