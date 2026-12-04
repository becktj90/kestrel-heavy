// Bullseye landing (fun review 2026-12): a live one-line coach for the landing burn panel. It reads
// the same sample the SINK / OFF / TILT instruments read and says the one thing to do next, in the
// words on the buttons. It never flies anything: the stick is still LandingBurnDirector's.
//
// Assisted (default): the autopilot already lands soft on the deck's charted centre, so the coach is
// about aim. It reads where the stage is heading relative to the moving deck (the offset plus
// a short look-ahead on the drift) and says TILT toward the deck, or HOLD when on target.
// Manual (Engineer): the burn is the player's, so a hard fall outranks aim: BURN when the stopping
// distance at full thrust is nearly used up, EASE OFF when hovering high.
using System;
using Kestrel.Core.Physics;

namespace Kestrel.Core.Flight
{
    public enum LandingCoachCue { None, Intro, TiltLeft, TiltRight, OnTarget, Burn, EaseOff }

    public readonly struct LandingCoachHint
    {
        public readonly LandingCoachCue Cue;
        public readonly string Text;
        /// <summary>True for a call the player must act on now (BURN). The panel can colour it.</summary>
        public readonly bool Urgent;
        /// <summary>Predicted touchdown offset from where the deck will be, metres (positive: east of the deck).</summary>
        public readonly double AimErrorM;

        public LandingCoachHint(LandingCoachCue cue, string text, bool urgent, double aimErrorM)
        {
            Cue = cue; Text = text ?? ""; Urgent = urgent; AimErrorM = aimErrorM;
        }
    }

    public static class LandingCoach
    {
        /// <summary>First seconds of the burn: a one-time tip so a new player knows the autopilot has it and what the buttons add.</summary>
        public const double IntroSec = 2.0;
        /// <summary>Inside this predicted error the coach says HOLD (a little inside the bullseye, so holding keeps it).</summary>
        public const double DeadbandM = 1.5;
        /// <summary>Below this height the coach stops steering advice: the legs are about to touch.</summary>
        public const double SteerFloorM = 1.5;
        /// <summary>Manual: call BURN when the sink is faster than full thrust could stop in this share of the height left.</summary>
        public const double BurnShare = 0.5;
        /// <summary>Manual: the sink the coach settles for near the deck, under the 0.8 m/s the autopilot flies to and far under any leg limit.</summary>
        public const double SettleSinkMps = 1.2;
        /// <summary>Manual: the height by which the coach wants the sink down to <see cref="SettleSinkMps"/>, so the last metres are a gentle settle, not a suicide burn to zero.</summary>
        public const double SettleAltM = 6;
        /// <summary>Manual: EASE OFF when sinking slower than this above <see cref="EaseOffAboveM"/> (hovering burns the reserve).</summary>
        public const double EaseOffSinkMps = 0.5, EaseOffAboveM = 10;

        public const string IntroAssisted = "AUTOPILOT HAS IT · TILT FOR A BULLSEYE";
        public const string IntroManual = "YOUR BURN · HOLD TO SLOW, TILT TO AIM";
        public const string Hold = "ON TARGET · HOLD STEADY";
        public const string BurnNow = "BURN NOW!";
        public const string EaseOff = "EASE OFF THE BURN";
        // No metres on purpose: the aim folds in the look-ahead, so a number here would disagree with the
        // TO DECK readout above it (the frame showed "DECK 9 m WEST" under "TO DECK 4 m").
        public const string TiltWest = "◀ TILT WEST · STEER FOR THE DECK";
        public const string TiltEast = "TILT EAST ▶ · STEER FOR THE DECK";

        /// <summary>How far ahead the coach looks: offset now plus drift, relative to the deck, over this
        /// many seconds. A short lead keeps the call steady while the autopilot and the swell both move.</summary>
        public const double LeadSec = 4.0;

        /// <summary>The deck's own sideways speed from the swell at body time <paramref name="t"/> (m/s).</summary>
        public static double DeckSpeed(double t, double swellAmpM)
        {
            if (double.IsNaN(t) || double.IsInfinity(t) || double.IsNaN(swellAmpM) || double.IsInfinity(swellAmpM)) return 0;
            return swellAmpM * MissionRamp.SwellOmega * Math.Cos(t * MissionRamp.SwellOmega);
        }

        /// <summary>Where the stage is heading relative to the moving deck (m, + east of the deck): the offset
        /// the SINK / OFF / TILT line shows, plus the drift relative to the deck over <see cref="LeadSec"/>.</summary>
        public static double AimError(in RecoverySample s, double swellAmpM)
        {
            double off = s.MissM - LandingBurnDirector.DeckOffsetM(s.T, swellAmpM);
            double rel = s.East - DeckSpeed(s.T, swellAmpM);
            double e = off + LeadSec * rel;
            return double.IsNaN(e) || double.IsInfinity(e) ? 0 : e;
        }

        /// <summary>The coach line for this frame of the burn. <paramref name="burnAge"/> is seconds since the
        /// Landing phase began. None outside the Landing phase.</summary>
        public static LandingCoachHint Hint(in RecoverySample s, in RecoveryCraft craft, double swellAmpM, LandingBurnAssist assist, double burnAge)
        {
            if (s.Phase != RecoveryPhase.Landing || assist == LandingBurnAssist.Auto)
                return new LandingCoachHint(LandingCoachCue.None, "", false, 0);
            double aim = AimError(s, swellAmpM);
            // A hard fall outranks everything, the tip included: in Manual nothing else will slow it.
            if (assist == LandingBurnAssist.Manual)
            {
                if (s.Sink > SinkTarget(s, craft))
                    return new LandingCoachHint(LandingCoachCue.Burn, BurnNow, true, aim);
                if (s.Sink < EaseOffSinkMps && s.Alt > EaseOffAboveM)
                    return new LandingCoachHint(LandingCoachCue.EaseOff, EaseOff, false, aim);
            }
            if (burnAge >= 0 && burnAge < IntroSec)
                return new LandingCoachHint(LandingCoachCue.Intro, assist == LandingBurnAssist.Manual ? IntroManual : IntroAssisted, false, aim);
            if (s.Alt < SteerFloorM || Math.Abs(aim) <= DeadbandM)
                return new LandingCoachHint(LandingCoachCue.OnTarget, Hold, false, aim);
            // Positive aim error: touching down east of the deck, so steer west (TILT ◀), and vice versa.
            return aim > 0
                ? new LandingCoachHint(LandingCoachCue.TiltLeft, TiltWest, false, aim)
                : new LandingCoachHint(LandingCoachCue.TiltRight, TiltEast, false, aim);
        }

        /// <summary>Manual: the fastest sink the coach accepts at this height: the settle sink plus what
        /// <see cref="BurnShare"/> of full thrust can take off over the height left above <see cref="SettleAltM"/>.</summary>
        public static double SinkTarget(in RecoverySample s, in RecoveryCraft craft)
        {
            double mass = s.Mass > 1 ? s.Mass : (craft.DryKg > 1 ? craft.DryKg : 1);
            double thrust = craft.ThrustSlN > 0 ? craft.ThrustSlN : craft.ThrustVacN;
            double aNet = thrust / mass - Atmosphere.G0;
            if (!(aNet > 0.1)) return SettleSinkMps;
            double alt = s.Alt - SettleAltM;
            if (alt < 0) alt = 0;
            return Math.Sqrt(SettleSinkMps * SettleSinkMps + 2 * aNet * BurnShare * alt);
        }

        /// <summary>Height needed to stop the current sink at full sea-level thrust, straight up (m). Infinite when thrust cannot beat gravity.</summary>
        public static double StoppingDistance(in RecoverySample s, in RecoveryCraft craft)
        {
            double mass = s.Mass > 1 ? s.Mass : (craft.DryKg > 1 ? craft.DryKg : 1);
            double thrust = craft.ThrustSlN > 0 ? craft.ThrustSlN : craft.ThrustVacN;
            double aNet = thrust / mass - Atmosphere.G0;
            if (!(aNet > 0.1)) return double.PositiveInfinity;
            double sink = s.Sink > 0 ? s.Sink : 0;
            return sink * sink / (2 * aNet);
        }
    }
}
