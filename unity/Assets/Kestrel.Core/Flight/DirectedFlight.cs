// One directed ascent (#313): the AscentSim stepped together with the AscentDirector, the way the
// live pad flies it. FlightDriver, FlightBatch, the designer practice flight (ReferenceAscent) and
// LaunchPredictor all step through this class, so prediction and play fly one throttle model. The max-Q
// throttle is always the design's own guidance law (GuidanceProfile), never a second director bucket, and
// (DECISIONS #89) there is no max-Q call that could engage one.
// Deterministic: no clock, no randomness beyond the seeded schedule the caller passes in.
using System;
using Kestrel.Core.Physics;

namespace Kestrel.Core.Flight
{
    public sealed class DirectedFlight
    {
        readonly SimOptions opts;
        readonly double dt;
        readonly double omegaAir;
        bool ascentLost;
        int stageNowSeen, stageBonusSeen;

        public AscentSim Sim { get; }
        /// <summary>Null flies the bare sim (no calls, no throttle commands).</summary>
        public AscentDirector Director { get; }

        public DirectedFlight(AscentSim sim, AscentDirector director, SimOptions opts)
        {
            Sim = sim ?? throw new ArgumentNullException(nameof(sim));
            Director = director;
            this.opts = opts;
            dt = opts != null && opts.dt > 0 ? opts.dt : MissionFlightSetup.BatchDt;
            omegaAir = opts != null && opts.rotate ? Earth.SiteRotationSpeed(opts.latitude) / Gravity.R_EARTH : 0;
        }

        /// <summary>
        /// One physics step: apply the director's command, tick the sim, then let the director read the new
        /// state and re-apply. Returns false once the sim is done.
        /// </summary>
        public bool Step()
        {
            if (Sim.Done) return false;
            Apply();
            bool was = Sim.Thrusting;
            int events = Sim.Events.Count;
            Sim.Tick();
            if (was && !Sim.Thrusting && double.IsNaN(CutoffGammaDeg))
            {
                for (int i = events; i < Sim.Events.Count; i++)
                    if (Sim.Events[i].type == "cutoff") { CutoffGammaDeg = Gamma(Sim.Y); break; }
            }
            if (Director != null && !Sim.Done)
            {
                Director.Advance(Sample(), dt);
                Apply();
            }
            // The flight ended on this step (energy cutoff): the director is not advanced, but the skill stars' fuel check
            // reads the propellant at the actual cutoff state (AscentDirector.NoteFinal).
            else if (Director != null) Director.NoteFinal(Sample());
            // #314: the played checks, in the pad's order (tick, director, checks). The batch leaves them off.
            if (Checks != null)
            {
                Checks.NoteEvents(Sim, events);
                if (Checks.StopForBreakup(Sim)) return false;
            }
            return !Sim.Done;
        }

        /// <summary>#314: the checks that end a played flight (PlayedChecks). The designer and predictor set them; null flies without.</summary>
        public PlayedChecks Checks { get; set; }

        /// <summary>Fly to the end and return the result.</summary>
        public SimResult Run()
        {
            while (Step()) { }
            return Finish();
        }

        /// <summary>The sim's result plus what only the stepper sees (<see cref="SimResult.cutoffGammaDeg"/>).</summary>
        public SimResult Finish()
        {
            var r = Sim.Finish();
            if (r != null) r.cutoffGammaDeg = CutoffGammaDeg;
            return r;
        }

        /// <summary>#313: flight-path angle at the clean cutoff, degrees (NaN until one happens). See <see cref="SimResult.cutoffGammaDeg"/>.</summary>
        public double CutoffGammaDeg { get; private set; } = double.NaN;

        static double Gamma(double[] y)
        {
            double r = Math.Sqrt(y[0] * y[0] + y[1] * y[1]);
            if (!(r > 0)) return double.NaN;
            double vr = (y[0] * y[2] + y[1] * y[3]) / r, vt = (y[0] * y[3] - y[1] * y[2]) / r;
            return Math.Atan2(vr, Math.Abs(vt)) * 180 / Math.PI;
        }

        /// <summary>Hands the director's throttle, pitch and loss command to the sim.</summary>
        public void Apply()
        {
            if (Director == null) return;
            var cmd = Director.Command;
            double scale = cmd.ThrottleScale;
            if (double.IsNaN(scale) || scale <= 0) scale = 1;
            else if (scale > 1) scale = 1;
            Sim.LiveThrottleScale = scale;
            Sim.LivePitchOffsetRad = cmd.PitchOffsetRad;
            // A pressed jettison leaves now (no-op once the fairing is gone or for a design without one).
            if (cmd.JettisonFairing) Sim.JettisonFairingNow();
            // Tap-to-stage: an early STAGE separates now; a timed one adds its hot-staging gain once. Both change only on a
            // player tap, so a hands-off flight never reaches either.
            if (cmd.StageNowSerial != stageNowSeen)
            {
                stageNowSeen = cmd.StageNowSerial;
                Sim.StageNow();
            }
            if (cmd.StageBonusSerial != stageBonusSeen)
            {
                stageBonusSeen = cmd.StageBonusSerial;
                Sim.AddProgradeDv(cmd.StageBonusMps);
            }
            if (cmd.Lost && !ascentLost)
            {
                ascentLost = true;
                Sim.BreakUp(new FailureEvent
                {
                    t = Sim.T,
                    kind = cmd.LossKind,
                    kid = cmd.LossKid,
                    engineer = cmd.LossEngineer,
                });
            }
        }

        /// <summary>The director's view of the sim, in the pad frame.</summary>
        public AscentSample Sample()
        {
            double x = Sim.Y[0], y = Sim.Y[1];
            double r = Math.Sqrt(x * x + y * y);
            double padAngle = Math.PI / 2 + omegaAir * Sim.T;
            double down = Gravity.R_EARTH * (Math.Atan2(y, x) - padAngle);
            double alt = r - Gravity.R_EARTH;
            double vx = Sim.Y[2] + omegaAir * y, vy = Sim.Y[3] - omegaAir * x;
            double speed = Math.Sqrt(vx * vx + vy * vy);
            double mass = Sim.Y[4];
            double prop = Sim.PropellantFraction;
            if (double.IsNaN(prop)) prop = 1;
            double g = mass > 1 && Sim.LastThrust > 0 ? Sim.LastThrust / mass / Atmosphere.G0 : 0;
            double vrIn = r > 0 ? (Sim.Y[2] * x + Sim.Y[3] * y) / r : 0;
            double vtIn = r > 0 ? (x * Sim.Y[3] - y * Sim.Y[2]) / r : 0;
            return new AscentSample
            {
                T = Sim.T,
                AltM = alt,
                DownrangeM = down,
                SpeedMps = speed,
                QPa = Sim.LastQ,
                G = g,
                MassKg = mass,
                ThrustN = Sim.LastThrust,
                PropFraction = prop,
                LossGravity = Sim.LossGravity,
                LossDrag = Sim.LossDrag,
                LossSteering = Sim.LossSteering,
                StageIndex = Sim.StageIdx,
                Thrusting = Sim.Thrusting,
                MaxQThrottling = Sim.MaxQThrottling,
                BurnLeftS = Sim.StageBurnLeftS,
                BurnLeftKnown = true,
                GammaRad = Math.Atan2(vrIn, Math.Abs(vtIn)),
            };
        }
    }
}
