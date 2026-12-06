// Bullseye landing (fun review 2026-12): a live one-line coach for the landing burn panel. It reads
// the same sample the SINK / OFF / TILT instruments read and says the one thing to do next, in the
// words on the buttons. It never flies anything: the stick is still LandingBurnDirector's.
//
// Assisted (default): the autopilot already lands soft, but leaves a wind drift off the deck's centre, so
// the coach is about aim. It reads the point the burn is flying to (RecoverySample.AimM, which only the
// player's TILT moves) and says TILT toward the deck, or HOLD when on target, with hysteresis between.
// Manual (Engineer): the burn is the player's, so a hard fall outranks aim: BURN when the stopping
// distance at full thrust is nearly used up, EASE OFF when hovering high.
using System;
using Kestrel.Core.Physics;

namespace Kestrel.Core.Flight
{
    /// <summary>Braking (Manual): the autopilot is still slowing the fall; the burn is handed over once the
    /// throttle-limited engine can stop it (ManualLandingBurn).</summary>
    public enum LandingCoachCue { None, Intro, TiltLeft, TiltRight, OnTarget, Burn, EaseOff, Braking }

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
        /// <summary>The coach starts saying HOLD once the predicted error is inside this (a little inside the bullseye,
        /// and about what a held TILT moves in a thumb's reaction time)...</summary>
        public const double DeadbandM = 1.0;
        /// <summary>...and keeps saying it until the error is back outside this, so a call never flickers.</summary>
        public const double LeaveHoldM = 1.8;
        /// <summary>Assisted: the tip's seconds. Shorter than the Manual one: the whole burn is about ten seconds.</summary>
        public const double AssistedIntroSec = 0.6;
        /// <summary>Below this height the coach stops steering advice: the legs are about to touch.</summary>
        public const double SteerFloorM = 1.5;
        /// <summary>Manual: call BURN when the sink is faster than full thrust could stop in this share of the height left.</summary>
        public const double BurnShare = 0.5;
        /// <summary>Manual: the sink the coach settles for near the deck, a touch over the 1.0 m/s the autopilot flies to and under any leg limit.</summary>
        public const double SettleSinkMps = 1.2;
        /// <summary>Manual: the height by which the coach wants the sink down to <see cref="SettleSinkMps"/>, so the last metres are a gentle settle, not a suicide burn to zero.</summary>
        public const double SettleAltM = 6;
        /// <summary>Manual: EASE OFF when sinking slower than this above <see cref="EaseOffAboveM"/> (hovering burns the reserve).</summary>
        public const double EaseOffSinkMps = 0.5, EaseOffAboveM = 10;

        /// <summary>Manual: EASE OFF once the sink is this far under the BURN line (m/s): a band, so the calls do not
        /// flicker, a little wider high up where the line is faster.</summary>
        public static double EaseOffBand(double target) => 0.5 + 0.4 * (target > 0 ? target : 0);

        public const string IntroAssisted = "AUTOPILOT HAS IT · TILT FOR A BULLSEYE";
        public const string IntroManual = "YOUR BURN · HOLD TO SLOW, TILT TO AIM";
        public const string Hold = "ON TARGET · HOLD STEADY";
        public const string BurnNow = "BURN NOW!";
        public const string EaseOff = "EASE OFF THE BURN";
        public const string Braking = "AUTOPILOT BRAKING · YOUR BURN IS NEXT";
        // No metres on purpose: the aim folds in the look-ahead, so a number here would disagree with the
        // TO DECK readout above it (the frame showed "DECK 9 m WEST" under "TO DECK 4 m").
        public const string TiltWest = "◀ TILT WEST · STEER FOR THE DECK";
        public const string TiltEast = "TILT EAST ▶ · STEER FOR THE DECK";

        /// <summary>For a sample with no aim point yet: how far ahead the coach looks (offset now plus drift,
        /// relative to the deck, over this many seconds).</summary>
        public const double LeadSec = 4.0;

        /// <summary>The deck's own sideways speed from the swell at body time <paramref name="t"/> (m/s).</summary>
        public static double DeckSpeed(double t, double swellAmpM)
        {
            if (double.IsNaN(t) || double.IsInfinity(t) || double.IsNaN(swellAmpM) || double.IsInfinity(swellAmpM)) return 0;
            return swellAmpM * MissionRamp.SwellOmega * Math.Cos(t * MissionRamp.SwellOmega);
        }

        /// <summary>The predicted touchdown error against the moving deck (m, + east): the point the burn is flying
        /// to once it has one (<see cref="RecoverySample.HasAim"/>). Without one, where the stage is heading: the offset
        /// the SINK / OFF / TILT line shows, plus the drift relative to the deck over <see cref="LeadSec"/>.</summary>
        public static double AimError(in RecoverySample s, double swellAmpM)
        {
            if (s.HasAim) return double.IsNaN(s.AimM) || double.IsInfinity(s.AimM) ? 0 : s.AimM;
            double off = s.MissM - LandingBurnDirector.DeckOffsetM(s.T, swellAmpM);
            double rel = s.East - DeckSpeed(s.T, swellAmpM);
            double e = off + LeadSec * rel;
            return double.IsNaN(e) || double.IsInfinity(e) ? 0 : e;
        }

        /// <summary>The coach line for the throttle-limited Manual burn (<see cref="ManualLandingBurn"/>): BRAKING while
        /// the autopilot slows the fall, then the Manual calls, with the tip timed from the hand-over. Assisted and
        /// Auto ignore <paramref name="manual"/>.</summary>
        public static LandingCoachHint Hint(in RecoverySample s, in RecoveryCraft craft, double swellAmpM, LandingBurnAssist assist, double burnAge, ManualLandingBurn manual,
            LandingCoachCue previous = LandingCoachCue.None)
        {
            if (manual == null || assist != LandingBurnAssist.Manual) return Hint(s, craft, swellAmpM, assist, burnAge, previous);
            if (s.Phase != RecoveryPhase.Landing) return new LandingCoachHint(LandingCoachCue.None, "", false, 0);
            if (!manual.HandedOver) return new LandingCoachHint(LandingCoachCue.Braking, Braking, false, AimError(s, swellAmpM));
            return Hint(s, craft, swellAmpM, assist, s.T - manual.HandoverT, previous);
        }

        /// <summary>The coach line for this frame of the burn. <paramref name="burnAge"/> is seconds since the
        /// Landing phase began. None outside the Landing phase. <paramref name="previous"/> is the cue shown last frame: HOLD is entered inside
        /// <see cref="DeadbandM"/> and left only past <see cref="LeaveHoldM"/>.</summary>
        public static LandingCoachHint Hint(in RecoverySample s, in RecoveryCraft craft, double swellAmpM, LandingBurnAssist assist, double burnAge,
            LandingCoachCue previous = LandingCoachCue.None)
        {
            if (s.Phase != RecoveryPhase.Landing || assist == LandingBurnAssist.Auto)
                return new LandingCoachHint(LandingCoachCue.None, "", false, 0);
            double aim = AimError(s, swellAmpM);
            // A hard fall outranks everything, the tip included: in Manual nothing else will slow it.
            if (assist == LandingBurnAssist.Manual)
            {
                double target = SinkTarget(s, craft);
                if (s.Sink > target)
                    return new LandingCoachHint(LandingCoachCue.Burn, BurnNow, true, aim);
                // Two-sided: well under the target is EASE OFF, so a pilot can hold until told to let go.
                // In the settle zone the only EASE OFF is a climb: the last metres are a held, gentle settle.
                bool ease = s.Alt > SettleAltM ? s.Sink < target - EaseOffBand(target) : s.Radial > 0.2;
                if (ease || (s.Sink < EaseOffSinkMps && s.Alt > EaseOffAboveM))
                    return new LandingCoachHint(LandingCoachCue.EaseOff, EaseOff, false, aim);
            }
            if (burnAge >= 0 && burnAge < (assist == LandingBurnAssist.Manual ? IntroSec : AssistedIntroSec))
                return new LandingCoachHint(LandingCoachCue.Intro, assist == LandingBurnAssist.Manual ? IntroManual : IntroAssisted, false, aim);
            double band = previous == LandingCoachCue.OnTarget ? LeaveHoldM : DeadbandM;
            if (Math.Abs(aim) <= band)
                return new LandingCoachHint(LandingCoachCue.OnTarget, Hold, false, aim);
            // The legs are about to touch: too late to steer, and not on target either.
            if (s.Alt < SteerFloorM) return new LandingCoachHint(LandingCoachCue.None, "", false, aim);
            // Positive aim error: touching down east of the deck, so steer west (TILT ◀), and vice versa.
            return aim > 0
                ? new LandingCoachHint(LandingCoachCue.TiltLeft, TiltWest, false, aim)
                : new LandingCoachHint(LandingCoachCue.TiltRight, TiltEast, false, aim);
        }

        /// <summary>Manual: the fastest sink the coach accepts at this height: the settle sink plus what
        /// <see cref="BurnShare"/> of the throttle-limited engine (<see cref="ManualLandingBurn.StoppableSink"/>: a full
        /// hold at <see cref="ManualLandingBurn.TwLimit"/> for each height) can take off over the height left above <see cref="SettleAltM"/>.</summary>
        public static double SinkTarget(in RecoverySample s, in RecoveryCraft craft)
            => ManualLandingBurn.StoppableSink(s.Alt, s.Mass, craft, BurnShare);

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

namespace Kestrel.Core.Flight
{
    /// <summary>Fun review 2026-12 (Trevor 2026-12-03, "brighten the coach text's contrast"): the burn panel's two
    /// lines sat bare on the sky, so pale gold on the pale day sky read at about 1.3:1. Now each line rides an ink
    /// plate (the Following chip's dusk Ink, CountdownStack.FollowingPlate, a little lighter) and every colour
    /// clears 4.5:1 (WCAG AA) over every backdrop CountdownStack.WorstContrast checks.</summary>
    public static class LandingCoachPalette
    {
        public static readonly CountdownStack.Rgba Plate = CountdownStack.Rgba.Bytes(13, 20, 40, 0.84f);
        /// <summary>A plain call: the tip, TILT, BRAKING.</summary>
        public static readonly CountdownStack.Rgba Call = CountdownStack.Rgba.Bytes(255, 214, 110);
        /// <summary>ON TARGET, and a landed score.</summary>
        public static readonly CountdownStack.Rgba Good = CountdownStack.Rgba.Bytes(130, 240, 150);
        /// <summary>BURN NOW!</summary>
        public static readonly CountdownStack.Rgba Urgent = CountdownStack.Rgba.Bytes(255, 130, 110);
        /// <summary>BULLSEYE!</summary>
        public static readonly CountdownStack.Rgba Bullseye = CountdownStack.Rgba.Bytes(255, 200, 60);
        /// <summary>The SINK / OFF / TILT instruments and the moments row.</summary>
        public static readonly CountdownStack.Rgba Numbers = CountdownStack.Rgba.Bytes(232, 240, 246);
        public const float PlateRadiusPt = 4f, PlatePadXPt = 6f;

        /// <summary>The colour for a coach hint.</summary>
        public static CountdownStack.Rgba For(in LandingCoachHint hint)
            => hint.Urgent ? Urgent : hint.Cue == LandingCoachCue.OnTarget ? Good : Call;
    }
}
