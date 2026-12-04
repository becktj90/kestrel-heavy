// Fun review 2026-12 (Trevor 2026-12-03): the throttle-limited Manual landing burn (ManualLandingBurn) and the
// hand-flown bonus that needs real skill (LandingSkill.EarnsFlownBonus). Flown through BoosterLanding at
// 60 fps on the six landing missions' campaign winners, the way RecoveryShow steps it.
using System;
using System.Collections.Generic;
using System.IO;
using Kestrel.Core.Data;
using Kestrel.Core.Flight;
using Kestrel.Core.Json;
using Kestrel.Core.Physics;
using Kestrel.Core.Vehicle;
using NUnit.Framework;

namespace Kestrel.Core.Tests
{
    public class ManualLandingThrottleTests
    {
        static readonly string[] LandingMissions = { "m6", "m7", "m10", "m13", "m15", "m19" };
        static Dictionary<string, Handover> handovers;
        static Catalog catalog;
        const double Swell = LandingBurnDirector.DefaultSwellAmpM;

        [SetUp]
        public void Load()
        {
            RecoveryLog.Clear();
            if (handovers == null) handovers = LoadHandovers();
        }

        [TearDown]
        public void Drop() => RecoveryLog.Clear();

        [Test, Timeout(600000)]
        public void ZzLag()
        {
            foreach (int lag in new[] { 12, 18, 24 })
            foreach (string id in LandingMissions)
            {
                var h = handovers[id];
                var m = new ManualLandingBurn();
                var run = Drive(h, ManualPilot(h.Craft, lag, m), Swell);
                TestContext.Progress.WriteLine("LAG " + lag + " " + id + " " + Dump(run.Verdict) + " burn " + run.Verdict.BurnSec.ToString("0.0") + " bonus " + run.Verdict.FlownBonus);
            }
        }

        [Test, Timeout(600000)]
        public void ZzTrace()
        {
            var h = handovers["m7"];
            var m = new ManualLandingBurn();
            var pilot = ManualPilot(h.Craft, 18, m);
            int f = 0;
            Drive(h, (l, age) => { var st = pilot(l, age); if (m.HandedOver && f++ % 30 == 0) { var sm = l.Sample(); TestContext.Progress.WriteLine("TRACE alt " + sm.Alt.ToString("0.0") + " sink " + sm.Sink.ToString("0.0") + " thr " + st.Throttle.ToString("0.000") + " body " + l.Body.Throttle.ToString("0.000") + " tgt " + LandingCoach.SinkTarget(sm, h.Craft).ToString("0.0") + " cue " + LandingCoach.Hint(sm, h.Craft, Swell, LandingBurnAssist.Manual, age, m).Cue + " east " + sm.East.ToString("0.0") + " off " + (sm.MissM - LandingBurnDirector.DeckOffsetM(sm.T, Swell)).ToString("0.0") + " aim " + LandingCoach.AimError(sm, Swell).ToString("0.0") + " tilt " + sm.TiltDeg.ToString("0.0")); } return st; }, Swell);
        }

        [Test, Timeout(600000)]
        public void ZzProbe()
        {
            foreach (string id in LandingMissions)
            {
                var h = handovers[id];
                var m = new ManualLandingBurn();
                double hAlt = double.NaN, hSink = double.NaN;
                var pilot = ManualPilot(h.Craft, 18, m);
                var run = Drive(h, (l, age) => { var st = pilot(l, age); if (m.HandedOver && double.IsNaN(hAlt)) { var sm = l.Sample(); hAlt = sm.Alt; hSink = sm.Sink; } return st; }, Swell);
                var sk = LandingSkill.Score(run.Verdict, h.Craft);
                TestContext.Progress.WriteLine("PROBE " + id + " MANUAL " + Dump(run.Verdict) + " hand@" + hAlt.ToString("0") + "m/" + hSink.ToString("0.0") + " burn " + run.Verdict.BurnSec.ToString("0.0") + " flown " + run.Verdict.HandFlownSec.ToString("0.0") + " bonus " + run.Verdict.FlownBonus + " pts " + sk.Points + " cap " + ManualLandingBurn.ThrottleCap(h.Craft.DryKg, h.Craft).ToString("0.000"));
                var a = Drive(h, AssistedPilot(h.Craft, 18), Swell);
                TestContext.Progress.WriteLine("PROBE " + id + " ASSIST burn " + a.Verdict.BurnSec.ToString("0.0") + " flown " + a.Verdict.HandFlownSec.ToString("0.0") + " bonus " + a.Verdict.FlownBonus + " pts " + LandingSkill.Score(a.Verdict, h.Craft).Points);
                var t = Drive(h, OneTap(h.Craft, 1.0, 6), Swell);
                TestContext.Progress.WriteLine("PROBE " + id + " TAP burn " + t.Verdict.BurnSec.ToString("0.0") + " flown " + t.Verdict.HandFlownSec.ToString("0.0") + " bonus " + t.Verdict.FlownBonus + " pflown " + t.Verdict.PlayerFlown);
                var m2 = new ManualLandingBurn();
                var idle = Drive(h, (l, age) => l.Body.Phase == RecoveryPhase.Landing ? m2.Stick(l.Body, h.Craft, LandingBurnInput.None) : RecoveryStick.Assisted, Swell);
                TestContext.Progress.WriteLine("PROBE " + id + " IDLE " + Dump(idle.Verdict));
            }
        }

        // ---- pilots ----

        /// <summary>An Engineer who does what the coach said <paramref name="lagFrames"/> frames ago: BURN holds the
        /// burn, TILT tilts, anything else lets go.</summary>
        static Func<BoosterLanding, double, RecoveryStick> ManualPilot(RecoveryCraft craft, int lagFrames, ManualLandingBurn manual)
        {
            var seen = new Queue<LandingCoachCue>();
            bool holding = false;
            return (l, age) =>
            {
                var body = l.Body;
                if (body.Phase != RecoveryPhase.Landing) return RecoveryStick.Assisted;
                seen.Enqueue(LandingCoach.Hint(l.Sample(), craft, Swell, LandingBurnAssist.Manual, age, manual).Cue);
                var cue = seen.Count > lagFrames ? seen.Dequeue() : LandingCoachCue.None;
                double tilt = cue == LandingCoachCue.TiltRight ? 1 : cue == LandingCoachCue.TiltLeft ? -1 : 0;
                // Hold on BURN, let go on EASE OFF, otherwise keep doing what you were doing.
                if (cue == LandingCoachCue.Burn) holding = true;
                else if (cue == LandingCoachCue.EaseOff || cue == LandingCoachCue.Braking) holding = false;
                return manual.Stick(body, craft, LandingBurnInput.Held(holding ? 1 : 0, tilt));
            };
        }

        /// <summary>An Assisted player who follows the coach's TILT calls <paramref name="lagFrames"/> frames late.</summary>
        static Func<BoosterLanding, double, RecoveryStick> AssistedPilot(RecoveryCraft craft, int lagFrames)
        {
            var seen = new Queue<LandingCoachCue>();
            return (l, age) =>
            {
                var body = l.Body;
                if (body.Phase != RecoveryPhase.Landing) return RecoveryStick.Assisted;
                seen.Enqueue(LandingCoach.Hint(l.Sample(), craft, Swell, LandingBurnAssist.Assisted, age).Cue);
                var cue = seen.Count > lagFrames ? seen.Dequeue() : LandingCoachCue.None;
                double tilt = cue == LandingCoachCue.TiltRight ? 1 : cue == LandingCoachCue.TiltLeft ? -1 : 0;
                return LandingBurnDirector.Stick(body, craft, LandingBurnInput.Held(0, tilt), LandingBurnAssist.Assisted);
            };
        }

        /// <summary>One tap of TILT for <paramref name="frames"/> frames at <paramref name="atAge"/> seconds into the burn, then hands off.</summary>
        static Func<BoosterLanding, double, RecoveryStick> OneTap(RecoveryCraft craft, double atAge, int frames)
        {
            int left = frames;
            return (l, age) =>
            {
                var body = l.Body;
                if (body.Phase != RecoveryPhase.Landing) return RecoveryStick.Assisted;
                bool tap = age >= atAge && left > 0;
                if (tap) left--;
                return LandingBurnDirector.Stick(body, craft, tap ? LandingBurnInput.Held(0, 1) : LandingBurnInput.None, LandingBurnAssist.Assisted);
            };
        }

        static BoosterLanding Drive(Handover h, Func<BoosterLanding, double, RecoveryStick> stickFor, double swellAmpM)
        {
            var landing = BoosterLanding.Arm(catalog, h.Design, swellAmpM);
            Assert.IsTrue(landing.Armed, "the landing arms");
            Begin(landing, h);
            int guard = 0;
            double burnStart = double.NaN;
            while (!landing.Touched && guard++ < 300000)
            {
                var ph = landing.Body.Phase;
                if (ph == RecoveryPhase.Landing && double.IsNaN(burnStart)) burnStart = landing.Body.T;
                double age = double.IsNaN(burnStart) ? -1 : landing.Body.T - burnStart;
                landing.Step(1.0 / 60.0, stickFor(landing, age));
            }
            Assert.IsTrue(landing.Touched, "the booster reaches the surface");
            Assert.IsNotNull(landing.Verdict, "a verdict is published");
            return landing;
        }

        static void Begin(BoosterLanding landing, Handover h)
        {
            double speed = Math.Sqrt(h.East * h.East + h.Up * h.Up);
            double pitch = Math.Atan2(h.Up, h.East) * 180.0 / Math.PI;
            landing.Watch(0, landing.CoreSerial, h.Down, h.Alt, speed, pitch, true, false);
            landing.Watch(0.1, landing.CoreSerial + 1, h.Down, h.Alt, speed, pitch, true, false);
            Assert.IsTrue(landing.Started, "the landing starts after separation");
        }

        static string Dump(RecoveryVerdict v)
            => "sink " + v.Sink.ToString("0.00") + " miss " + v.MissM.ToString("0.0") + " tilt " + v.TiltDeg.ToString("0.00") + " T " + v.T.ToString("0.0")
            + " grade " + v.GradeName + " cause " + (v.Cause ?? "none") + " flown " + v.PlayerFlown;

        // ---- hand-overs (the HavenLandingGoldenTests capture) ----

        sealed class Handover
        {
            public Design Design;
            public RecoveryCraft Craft;
            public double Down, Alt, East, Up;
        }

        static Dictionary<string, Handover> LoadHandovers()
        {
            catalog = Catalog.LoadFromRepo(Golden.Root);
            var campaign = Campaign.Load(Golden.Root);
            var map = new Dictionary<string, Handover>();
            foreach (string id in LandingMissions) map[id] = Capture(catalog, campaign, id);
            return map;
        }

        static JsonObject WinnerDoc(string id)
        {
            var file = MiniJson.ParseObject(File.ReadAllText(Path.Combine(Golden.Root, "data", "golden", "campaign-winners.json")));
            foreach (JsonObject row in file.Arr("missions"))
                if (row.Str("id") == id) return (JsonObject)row.Arr("designs")[0];
            Assert.Fail(id + " has no winner");
            return null;
        }

        static Handover Capture(Catalog catalog, Campaign campaign, string id)
        {
            var doc = WinnerDoc(id);
            int index = int.Parse(id.Substring(1));
            var mission = campaign.Mission(index);
            var design = Design.FromJson(doc);
            Assert.IsTrue(RecoveryCrafts.TryFrom(catalog, design, out var craft), id);
            var input = Stack.SimInputs(catalog, design, 0.05, 0);
            input.opts.targetAlt = mission.GuidanceAltM;
            if (input.opts.guidance != null) input.opts.guidance.targetAlt = mission.GuidanceAltM;
            int core = design.StrapOnCount > 0 ? 2 : 1;
            var sim = new AscentSim(input.stages, input.opts);
            bool caught = false;
            double down = 0, alt = 0, east = 0, up = 0;
            int guard = 0;
            while (!sim.Done && guard++ < 200000)
            {
                sim.Tick();
                for (int i = 0; i < sim.Events.Count; i++)
                {
                    var e = sim.Events[i];
                    if (e.type == "burnout" && e.stage == core && !caught)
                    {
                        caught = true;
                        Mecco(sim.Y, out down, out alt, out east, out up);
                    }
                }
                if (caught) break;
            }
            Assert.IsTrue(caught, id + " core burnout");
            return new Handover { Design = design, Craft = craft, Down = down, Alt = alt, East = east, Up = up };
        }

        static void Mecco(double[] y, out double down, out double alt, out double east, out double up)
        {
            double x = y[0], yy = y[1];
            double r = Math.Sqrt(x * x + yy * yy);
            double padAngle = Math.PI / 2;
            down = Gravity.R_EARTH * (Math.Atan2(yy, x) - padAngle);
            alt = r - Gravity.R_EARTH;
            double vx = y[2], vy = y[3];
            double upx = x / r, upy = yy / r;
            double ex = -upy, ey = upx;
            east = vx * ex + vy * ey;
            up = vx * upx + vy * upy;
        }
    }
}
