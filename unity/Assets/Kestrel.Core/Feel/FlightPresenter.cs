// Per-frame flight presentation. The ascent integrator is not in this file: samples go in,
// camera lead, shake, FOV, airframe lag, HUD risk and a debris cloud come out.
using System;

namespace Kestrel.Core.Feel
{
    public struct FlightSample
    {
        public bool Running, Lost, HasAttitude;
        public double Altitude, Speed, Mach, DynPressure, ThrustFraction, Downrange;
        /// <summary>QLimitPa is the airframe's structural limit (AscentVehicle.QLimPa), not the predicted peak.</summary>
        public double AttitudeDeg, VehicleHeight, QLimitPa, Health01, Fuel01;
        /// <summary>Thrust over weight on the ground: the push a passenger feels. 0 while coasting.</summary>
        public double FeltG;
        public int Stage;
    }

    public sealed class FlightPresenter
    {
        /// <summary>Same arm and drop as EngineMix, so the camera punch lands with the max-q sting.</summary>
        public const double MaxQArmPa = 15000;
        public const double MaxQDrop = 0.98;
        public const double PitchRate = 4.2;
        public const double PitchRateReduced = 200;

        /// <summary>Same 1 m gate as AscentSim / Headless liftoff events and TimelineGenerator term.liftoff.</summary>
        public const double LiftoffAltM = 1.0;
        /// <summary>How long the LIFTOFF banner, FOV punch and pad rumble own the picture after pad clear.
        /// Long enough to read, short enough that Max-Q still owns the next beat.</summary>
        public const double LiftoffHoldSec = 1.75;
        /// <summary>If Present first sees pad clear above this altitude (CaptureClock catch-up, late join),
        /// skip the hold — the pad-clear beat already happened off-screen.</summary>
        public const double LiftoffHoldMaxAltM = 50;
        /// <summary>Initial spring kick for pad clear. Higher than stage/max-Q so $0.99 reviews feel the release.</summary>
        public const double LiftoffKick = 22;

        public ShakeState Shake;
        public DebrisField Debris;
        public double Punch, Flash, Pitch = double.NaN;
        public double LeadX, LeadY, ShakeX, ShakeY, FovScale = 1;
        public double QPeak;
        /// <summary>Smoothed camera push from acceleration, 0..1, and the live buffet amount, 0..1.</summary>
        public double Push, Buffet;
        double buffetClock;
        bool burning;
        public int Stage = -1;
        public int HapticMs;
        public bool HapticHard;
        /// <summary>True once the flight is running. Liftoff juice waits for <see cref="Lifted"/> (alt &gt; 1 m), matching the sim's term.liftoff.</summary>
        public bool Began, Lifted, Lost, QCue;
        public string Band = "nominal";
        public string Call = "NOMINAL";
        public string Line = "";
        /// <summary>Seconds since pad clear while the liftoff hold is live. NaN before liftoff.</summary>
        public double LiftoffAge = double.NaN;

        public FlightPresenter(int debrisCapacity)
        {
            Debris = new DebrisField(debrisCapacity > 0 ? debrisCapacity : 1, 2.5);
        }

        public void Reset()
        {
            Shake = default;
            Punch = Flash = LeadX = LeadY = ShakeX = ShakeY = QPeak = Push = Buffet = buffetClock = 0;
            burning = false;
            FovScale = 1;
            Pitch = double.NaN;
            Stage = -1;
            HapticMs = 0;
            HapticHard = false;
            Began = Lifted = Lost = QCue = false;
            LiftoffAge = double.NaN;
            Band = "nominal";
            Call = "NOMINAL";
            Line = "";
            Debris.Clear();
        }

        public void Step(in FlightSample s, double dt, bool reduced)
        {
            HapticMs = 0;
            HapticHard = false;
            if (double.IsNaN(dt) || dt < 0) dt = 0;
            if (dt > 0.1) dt = 0.1;

            if (s.Running && !Began)
            {
                Began = true;
                Stage = s.Stage;
            }
            // Arcade juice on pad clear, not on Launch()/Running. Firing at countdown start left the
            // shake dead by T+0 (KH-3 playtest: "Rocket just quietly lifts off.").
            if (s.Running && !Lifted && s.Altitude > LiftoffAltM)
            {
                Lifted = true;
                // Late Present (e.g. CaptureClock pumps skip juice until coast) must not replay the
                // pad-clear hold over Apogee!/Orbit! — expire the hold and skip the kick.
                if (s.Altitude > LiftoffHoldMaxAltM)
                {
                    LiftoffAge = LiftoffHoldSec;
                }
                else
                {
                    LiftoffAge = 0;
                    Cue("liftoff", reduced);
                }
            }
            else if (s.Running && Began && s.Stage != Stage)
            {
                Stage = s.Stage;
                Cue("stage", reduced);
            }
            // Engines out is felt too: a light knock, then the view settles as the push goes (below).
            else if (Lifted && !s.Lost && burning && s.ThrustFraction <= 0.02)
                Cue("meco", reduced);
            burning = s.Running && s.ThrustFraction > 0.02;

            if (s.DynPressure > QPeak) QPeak = s.DynPressure;
            if (!QCue && QPeak >= MaxQArmPa && s.DynPressure < QPeak * MaxQDrop)
            {
                QCue = true;
                Cue("maxq", reduced);
            }

            if (s.Lost && !Lost)
            {
                Lost = true;
                Cue("breakup", reduced);
                double rad = s.AttitudeDeg * Math.PI / 180.0;
                double vx = s.Speed * Math.Cos(rad);
                double vy = s.Speed * Math.Sin(rad);
                Debris.Burst(s.Downrange, s.Altitude, vx, vy, reduced ? 8 : 28, 180, 0.04, 0x5EED);
            }

            if (Debris.Live > 0) Debris.Step(dt, 9.81, 0.35);

            if (s.HasAttitude)
            {
                double rate = reduced ? PitchRateReduced : PitchRate;
                Pitch = CameraRig.StepPitch(Pitch, s.AttitudeDeg, rate, dt);
            }

            double aim = double.IsNaN(Pitch) ? s.AttitudeDeg : Pitch;
            double ar = aim * Math.PI / 180.0;
            if (reduced || s.Speed < 1)
            {
                LeadX = 0;
                LeadY = 0;
            }
            else
            {
                CameraRig.Lead(s.Speed * Math.Cos(ar), s.Speed * Math.Sin(ar), s.VehicleHeight, out LeadX, out LeadY);
            }

            // Pad clear owns a short hold: keep a readable LIFTOFF line, a FOV punch and a decaying rumble
            // so the release feels like a product beat, not a one-frame kick.
            bool liftoffHold = Lifted && !Lost && !double.IsNaN(LiftoffAge) && LiftoffAge < LiftoffHoldSec;
            if (liftoffHold)
            {
                LiftoffAge += dt;
                double remain = 1.0 - LiftoffAge / LiftoffHoldSec;
                if (remain < 0) remain = 0;
                if (!reduced)
                {
                    // Continuous low rumble while the hold is live; amplitude falls with the hold.
                    double phase = LiftoffAge * 38.0;
                    CameraRig.Kick(ref Shake, 3.4 * remain, CueAngle("liftoff") + 0.55 * Math.Sin(phase));
                    if (Punch < 0.55 * remain) Punch = 0.55 * remain;
                    if (Flash < 0.35 * remain) Flash = 0.35 * remain;
                }
            }

            Punch = CameraRig.DecayPunch(Math.Max(0, Punch), dt);
            if (!reduced) CameraRig.StepShake(ref Shake, dt);
            else Shake = default;
            double h = s.VehicleHeight > 1 ? s.VehicleHeight : 1;
            ShakeX = Shake.X * h * CameraRig.ShakeScale;
            ShakeY = Shake.Y * h * CameraRig.ShakeScale;

            double qNorm = s.QLimitPa > 1 ? s.DynPressure / s.QLimitPa : 0;
            if (qNorm < 0) qNorm = 0;
            // Danger you can feel: the frame trembles as the air load nears what the walls hold. A flight with room to
            // spare never shakes here.
            Buffet = reduced || !s.Running || s.Lost ? 0 : CameraRig.Buffet01(qNorm);
            if (Buffet > 0)
            {
                buffetClock += dt;
                CameraRig.Buffet(buffetClock, Buffet, out double bx, out double by);
                ShakeX += bx * h * CameraRig.BuffetScale;
                ShakeY += by * h * CameraRig.BuffetScale;
            }
            double push = reduced || !s.Running || !Lifted || s.Lost ? 0 : CameraRig.Push01(s.FeltG);
            Push += (push - Push) * (1 - Math.Exp(-CameraRig.AccelRate * dt));
            FovScale = reduced ? 1 : CameraRig.FovScale(s.Mach, qNorm, Punch) * (1 + CameraRig.FovAccel * Push);

            if (reduced) Flash = 0;
            else
            {
                Flash *= Math.Exp(-4 * dt);
                if (Flash < 1e-3) Flash = 0;
            }

            double health = s.Lost ? 0 : s.Health01;
            var risk = HudRisk.Evaluate(health, s.ThrustFraction, s.Fuel01, s.DynPressure, s.QLimitPa);
            Band = risk.Band;
            Call = risk.Call;
            Line = risk.Line;
            // Airframe alarms still win; otherwise the hold paints the big LIFTOFF callout on the webcast card.
            if (liftoffHold && risk.Band != "critical" && risk.Band != "lost")
            {
                Call = "LIFTOFF";
                Line = "LIFTOFF — clear of the tower";
            }
        }

        void Cue(string name, bool reduced)
        {
            var c = FlightCues.For(name, reduced);
            double kick = name == "liftoff" ? LiftoffKick : 16;
            if (!reduced) CameraRig.Kick(ref Shake, c.Shake * kick, CueAngle(name));
            if (c.Punch > Punch) Punch = c.Punch;
            if (c.Flash > Flash) Flash = c.Flash;
            HapticMs = (int)c.HapticMs;
            HapticHard = c.Hard;
        }

        static double CueAngle(string name)
        {
            switch (name)
            {
                case "liftoff": return 1.15;
                case "maxq": return 0.35;
                case "stage": return 2.2;
                case "breakup": return 0.8;
                default: return 0.6;
            }
        }
    }
}
