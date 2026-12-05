// Fun review 2026-12, idea #4 (Trevor 2026-12-03: "Yes, add a throttle limit for manual landing").
// Engineer (Manual) used to get the whole hoverslam on a binary hold-to-burn button: the burn opens 50 to
// 270 m up with the stage falling at 150 to 280 m/s, and a near-empty booster on all its engines has a
// thrust-to-weight of 14 to 26, so one held second changes the sink by 130 to 250 m/s. Nobody can fly that.
//
// Now the burn has two parts, the way real boosters fly theirs (the high-thrust braking first, then a
// gentle final descent on reduced thrust):
//   1. Braking: the autopilot flies the burn (the same RecoveryGuidance law Auto uses, bit for bit) until
//      the stage is slow enough for the throttle-limited engine to stop it with room to spare.
//   2. Your landing: the throttle is the player's, between the engine's floor (IdleTw, −0.2 g, released) and a
//      limit (MaxTw +1 g high up, easing to DeckTw +0.2 g at the deck, held). The attitude stays the
//      autopilot's with the player's tilt trimming its aim, as in Assisted. Hand-over is one way: once it is the
//      player's, letting it fall too fast is a real crash.
// Nothing here touches the sim's formulas: thrust is still throttle × sea-level thrust in RecoverySim, the
// cap only scales the commanded throttle, and RecoveryScore grades the touchdown exactly as before.
using System;
using Kestrel.Core.Physics;

namespace Kestrel.Core.Flight
{
    public sealed class ManualLandingBurn
    {
        /// <summary>Thrust-to-weight at a full hold once the player has the burn, high up: +1 g net up.</summary>
        public const double MaxTw = 2.0;
        /// <summary>Thrust-to-weight at a full hold at the deck (+0.2 g). The hold limit eases from <see cref="MaxTw"/>
        /// at <see cref="EaseTopM"/> to this at the surface, the way a real landing burn throttles down for touchdown.</summary>
        public const double DeckTw = 1.2;
        public const double EaseTopM = 15;
        /// <summary>Thrust-to-weight with the button released once the player has the burn (−0.2 g): the engine stays
        /// lit at its minimum throttle, as a landing engine does, so letting go is a gentle drop, not a free fall.
        /// Real engines cannot throttle to zero and relight on demand; holding adds thrust above this floor.</summary>
        public const double IdleTw = 0.8;
        /// <summary>Below this height the autopilot keeps a burn it has not handed over yet (m13's short burn
        /// would otherwise hand over a metre up, too late for anyone).</summary>
        public const double HandoverFloorM = 8;
        /// <summary>Hand over once a full hold could stop the fall in this share of the height left above
        /// <see cref="LandingCoach.SettleAltM"/>. The coach's BURN call uses <see cref="LandingCoach.BurnShare"/> (0.5).</summary>
        public const double HandoverShare = 0.6;

        public bool HandedOver { get; private set; }
        /// <summary>Body time of the hand-over, NaN before it.</summary>
        public double HandoverT { get; private set; } = double.NaN;

        public void Reset()
        {
            HandedOver = false;
            HandoverT = double.NaN;
        }

        /// <summary>The Manual stick for this step of the landing burn: the autopilot while it brakes, then the
        /// player's stick with the throttle capped. Outside the Landing phase it is the autopilot (as the
        /// static director is: the caller only asks during the burn).</summary>
        public RecoveryStick Stick(in RecoveryBody body, in RecoveryCraft craft, in LandingBurnInput input)
        {
            if (body.Phase != RecoveryPhase.Landing) return RecoveryStick.Assisted;
            if (!HandedOver)
            {
                if (!CanHandOver(RecoverySim.Sample(body, craft), craft)) return RecoveryStick.Assisted;
                HandedOver = true;
                HandoverT = body.T;
            }
            var s = RecoverySim.Sample(body, craft);
            double held = input.Throttle01 > 0 ? (input.Throttle01 > 1 ? 1 : input.Throttle01) : 0;
            // Released is the engine's floor, held is the limit: throttle = (idle + hold·(limit − idle))·W / thrust.
            double tw = IdleTw + held * (TwLimit(s.Alt) - IdleTw);
            return new RecoveryStick
            {
                Auto = false,
                // The attitude stays the autopilot's, with the player's TILT trimming its aim as in Assisted: at a
                // T/W near 1 a raw 0.2 rad tilt cannot catch the drift the braking leaves.
                PitchRad = RecoveryGuidance.Command(body, craft, RecoveryStick.Assisted).Pitch,
                Steer = Math.Max(-1, Math.Min(1, double.IsNaN(input.Tilt01) ? 0 : input.Tilt01)),
                Throttle = ThrottleFor(tw, body.Mass, craft),
                PlayerInput = input.HasInput,
            };
        }

        /// <summary>The thrust-to-weight a full hold gives at <paramref name="altM"/>: <see cref="MaxTw"/> high up,
        /// easing linearly to <see cref="DeckTw"/> at the surface below <see cref="EaseTopM"/>.</summary>
        public static double TwLimit(double altM)
        {
            if (double.IsNaN(altM) || altM >= EaseTopM) return MaxTw;
            if (altM <= 0) return DeckTw;
            return DeckTw + (MaxTw - DeckTw) * altM / EaseTopM;
        }

        /// <summary>The share of full throttle that gives <see cref="TwLimit"/> at this mass and height (0..1). A
        /// stage too weak to reach it keeps its full throttle.</summary>
        public static double ThrottleCap(double mass, in RecoveryCraft craft, double altM = double.PositiveInfinity)
            => ThrottleFor(TwLimit(altM), mass, craft);

        /// <summary>Net upward acceleration of a full, vertical hold under the cap (m/s²): (min(T/W, limit) − 1)·g.</summary>
        public static double CappedNetAccel(double mass, in RecoveryCraft craft, double altM = double.PositiveInfinity)
        {
            double m = Mass(mass, craft);
            double a = Thrust(craft) * ThrottleCap(mass, craft, altM) / m;
            return a - Atmosphere.G0;
        }

        /// <summary>The fastest sink at which the stage is handed over at this height (m/s).</summary>
        public static double HandoverSink(in RecoverySample s, in RecoveryCraft craft)
            => StoppableSink(s.Alt, s.Mass, craft, HandoverShare);

        /// <summary>The fastest sink a full hold under the cap can bring down to <see cref="LandingCoach.SettleSinkMps"/> by
        /// <see cref="LandingCoach.SettleAltM"/>, using only <paramref name="share"/> of the height between (m/s):
        /// v² = settle² + 2·share·∫ aNet(z) dz from the settle height up to <paramref name="altM"/>, with aNet(z) the
        /// capped net acceleration at each height (it eases near the deck, so the integral is summed in half metres).</summary>
        public static double StoppableSink(double altM, double mass, in RecoveryCraft craft, double share)
        {
            double settle = LandingCoach.SettleSinkMps;
            double bottom = LandingCoach.SettleAltM;
            if (double.IsNaN(altM) || altM <= bottom || !(share > 0)) return settle;
            const double dz = 0.5;
            double work = 0, top = altM;
            if (top > bottom + 4000) top = bottom + 4000;
            for (double z = bottom; z < top; z += dz)
            {
                double step = Math.Min(dz, top - z);
                double a = CappedNetAccel(mass, craft, z + step / 2);
                if (a > 0) work += a * step;
            }
            return Math.Sqrt(settle * settle + 2 * share * work);
        }

        public static bool CanHandOver(in RecoverySample s, in RecoveryCraft craft)
            => s.Phase == RecoveryPhase.Landing && s.Alt >= HandoverFloorM && s.Sink <= HandoverSink(s, craft);

        /// <summary>The throttle (0..1) that gives thrust-to-weight <paramref name="tw"/> at this mass; 1 when the stage cannot reach it.</summary>
        public static double ThrottleFor(double tw, double mass, in RecoveryCraft craft)
        {
            double thrust = Thrust(craft);
            if (!(thrust > 0) || double.IsNaN(tw)) return 0;
            double thr = tw * Atmosphere.G0 * Mass(mass, craft) / thrust;
            if (thr > 1) return 1;
            return thr < 0 ? 0 : thr;
        }

        internal static double Thrust(in RecoveryCraft craft) => craft.ThrustSlN > 0 ? craft.ThrustSlN : craft.ThrustVacN;

        static double Mass(double mass, in RecoveryCraft craft) => mass > 1 ? mass : (craft.DryKg > 1 ? craft.DryKg : 1);
    }
}
