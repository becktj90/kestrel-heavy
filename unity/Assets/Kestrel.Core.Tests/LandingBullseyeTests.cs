// Bullseye landing (fun review 2026-12): LandingSkill scores a touchdown RecoveryScore already judged,
// and LandingCoach says which way to steer during the burn. Neither flies anything: the stick is still
// LandingBurnDirector's, the grade is still RecoveryScore's. These tests fly the six landing missions'
// campaign winners through BoosterLanding at 60 fps, the way RecoveryShow steps it (LandingBurnTests).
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
    public class LandingBullseyeTests
    {
        static readonly string[] LandingMissions = { "m6", "m7", "m10", "m13", "m15", "m19" };
        static Dictionary<string, Handover> handovers;
        internal static Catalog catalog;

        [SetUp]
        public void Load()
        {
            RecoveryLog.Clear();
            if (handovers == null) handovers = LoadHandovers();
        }

        [TearDown]
        public void Drop() => RecoveryLog.Clear();

        // ---- flown: the autopilot lands safe but off the moving deck; following the coach hits the bullseye ----

        [Test, Timeout(180000)]
        public void HandsOff_LandsSoft_ButTheWindLeavesItOffTheBullseye()
        {
            // Playtest 2026-12-05: hands-off scored 89 GREAT LANDING, the same as following the coach. Now the autopilot
            // leaves the surface wind (RecoverySim.WindDriftM) in: soft and upright, but a GOOD LANDING, never a bullseye.
            double swell = LandingBurnDirector.DefaultSwellAmpM;
            foreach (string id in LandingMissions)
            {
                var h = handovers[id];
                var run = Drive(h, (l, age) => RecoveryStick.Assisted, swell);
                var skill = LandingSkill.Score(run.Verdict, h.Craft);
                Assert.IsTrue(skill.Landed, id + " the autopilot still lands: " + Dump(run.Verdict));
                Assert.IsTrue(MissionScore.IsGood(run.Verdict.GradeName), id + " and the mission still passes: " + Dump(run.Verdict));
                Assert.IsTrue(skill.Feather, id + " hands-off is a feather touch");
                Assert.AreEqual(LandingSkill.SoftnessMax, skill.Softness, id + " full softness");
                Assert.That(skill.Points, Is.InRange(55, 75), id + " safe, but clearly not great: " + skill.Line);
                Assert.IsFalse(skill.Bullseye, id + " hands-off never bullseyes");
                Assert.IsFalse(skill.ByHand, id + " no input is not by hand");
            }
        }

        [Test, Timeout(180000)]
        public void FollowingTheCoach_WithAHumanDelay_HitsTheBullseye_AndNeverCostsTheGrade()
        {
            double swell = LandingBurnDirector.DefaultSwellAmpM;
            int bullseyes = 0, handsOffTotal = 0, coachedTotal = 0;
            foreach (string id in LandingMissions)
            {
                var h = handovers[id];
                var auto = Drive(h, (l, age) => RecoveryStick.Assisted, swell);
                // 18 frames = 0.3 s: the player reads the hint and presses a beat late.
                var coached = Drive(h, Delayed(h.Craft, swell, LandingBurnAssist.Assisted, 18), swell);
                var a = LandingSkill.Score(auto.Verdict, h.Craft);
                var c = LandingSkill.Score(coached.Verdict, h.Craft);
                Assert.IsNull(coached.Verdict.Cause, id + " following the coach still lands: " + Dump(coached.Verdict));
                Assert.AreEqual(auto.Verdict.GradeName, coached.Verdict.GradeName, id + " the grade (RecoveryScore) is unchanged");
                Assert.AreEqual(auto.Verdict.Medal, coached.Verdict.Medal, id + " the medal is unchanged");
                Assert.That(coached.Verdict.Sink, Is.EqualTo(auto.Verdict.Sink).Within(0.05), id + " steering does not hurry the sink");
                TestContext.Progress.WriteLine(id + " hands-off " + a.Line + " miss " + auto.Verdict.MissM.ToString("0.0") + " aim " + auto.Body.AimOffsetM.ToString("0.0") + " | coached " + c.Line + " aim " + coached.Body.AimOffsetM.ToString("0.0") + " | " + Dump(coached.Verdict));
                Assert.GreaterOrEqual(c.Points, 90, id + " following the coach is a GREAT landing: " + c.Line);
                Assert.GreaterOrEqual(c.Points, a.Points + 20, id + " and clearly beats hands-off (" + a.Line + ")");
                if (c.Bullseye) bullseyes++;
                handsOffTotal += a.Points;
                coachedTotal += c.Points;
            }
            // The swell still moves the deck in the last metres, where the stage is held upright, so a bullseye is
            // not guaranteed; every coached landing is still GREAT (90+).
            Assert.GreaterOrEqual(bullseyes, 4, "the coach's TILT calls put the stage on the moving deck's centre");
            Assert.Greater(coachedTotal, handsOffTotal, "following the coach scores better than hands-off");
        }

        [Test, Timeout(120000)]
        public void Manual_HardFall_CoachCallsBurn_FromTheFirstFrame()
        {
            // Engineer: the burn is the player's, so the first call is BURN, even inside the intro tip.
            var h = handovers["m7"];
            var landing = BoosterLanding.Arm(catalog, h.Design, LandingBurnDirector.DefaultSwellAmpM);
            Begin(landing, h);
            int guard = 0;
            while (landing.Body.Phase != RecoveryPhase.Landing && !landing.Touched && guard++ < 300000)
                landing.Step(1.0 / 60.0, RecoveryStick.Assisted);
            Assert.AreEqual(RecoveryPhase.Landing, landing.Body.Phase, "the burn opens");
            var hint = LandingCoach.Hint(landing.Sample(), h.Craft, LandingBurnDirector.DefaultSwellAmpM, LandingBurnAssist.Manual, 0);
            Assert.AreEqual(LandingCoachCue.Burn, hint.Cue, "a booster falling at burn start needs the burn now");
            Assert.IsTrue(hint.Urgent);
            var assisted = LandingCoach.Hint(landing.Sample(), h.Craft, LandingBurnDirector.DefaultSwellAmpM, LandingBurnAssist.Assisted, 0);
            Assert.AreEqual(LandingCoachCue.Intro, assisted.Cue, "Assisted never tells the player to burn: the autopilot has it");
        }

        // ---- LandingSkill on synthetic verdicts ----

        static RecoveryCraft Craft() => new RecoveryCraft { Legs = true, LegsKind = "light", DryKg = 20000, ThrustSlN = 900000 };

        static RecoveryVerdict Verdict(double sink, double miss, double tilt, string grade = "Perfect", string cause = null, bool flown = false, double propLeft = 5000, double burnProp = 15000)
            => new RecoveryVerdict
            {
                Attempted = true, Sink = sink, MissM = miss, TiltDeg = tilt, GradeName = grade, Cause = cause,
                PlayerFlown = flown, FlownBonus = flown, PropLeft = propLeft,
                Marks = new[] { new RecoveryMark { Phase = RecoveryPhase.Landing, Prop = burnProp } },
            };

        [Test]
        public void Skill_PerfectTouchdown_Is100_AndABullseye()
        {
            var r = LandingSkill.Score(Verdict(0.8, 0.5, 0.2, flown: true), Craft());
            Assert.IsTrue(r.Landed);
            Assert.AreEqual(100, r.Points);
            Assert.AreEqual("BULLSEYE!", r.Headline);
            Assert.AreEqual("BULLSEYE! 100/100", r.Line);
            Assert.AreEqual("FEATHER TOUCH · BY HAND", r.Moments);
        }

        [Test]
        public void Skill_100NeedsEveryComponent_FloorNeverRoundsUp()
        {
            var r = LandingSkill.Score(Verdict(0.8, LandingSkill.BullseyeM + 0.05, 0.2), Craft());
            Assert.IsFalse(r.Bullseye);
            Assert.Less(r.Points, 100, "just outside the bullseye is not 100");
            Assert.AreEqual(0, LandingSkill.Points(LandingSkill.AccuracyZeroM, LandingSkill.BullseyeM, LandingSkill.AccuracyZeroM, 50));
            Assert.AreEqual(25, LandingSkill.Points(10, 2, 18, 50), "linear between full and zero");
        }

        [Test]
        public void Skill_AnyFailedLanding_ScoresNothing()
        {
            foreach (string cause in new[] { RecoveryScore.Fast, RecoveryScore.Miss, RecoveryScore.Tilt, RecoveryScore.Fuel })
            {
                var r = LandingSkill.Score(Verdict(9, 40, 12, "Salvage", cause), Craft());
                Assert.IsFalse(r.Landed, cause);
                Assert.AreEqual(0, r.Points, cause);
                Assert.AreEqual("", r.Line, cause);
            }
            Assert.IsFalse(LandingSkill.Score(null, Craft()).Landed);
            Assert.IsFalse(LandingSkill.Score(new RecoveryVerdict { Attempted = true, Expendable = true, GradeName = "Perfect" }, Craft()).Landed);
        }

        [Test]
        public void Skill_Clutch_IsALandingOnTheLastTenthOfTheBurnFuel()
        {
            Assert.IsTrue(LandingSkill.Score(Verdict(0.9, 1, 0.5, propLeft: 900, burnProp: 15000), Craft()).Clutch);
            Assert.IsFalse(LandingSkill.Score(Verdict(0.9, 1, 0.5, propLeft: 4000, burnProp: 15000), Craft()).Clutch);
            var noMarks = Verdict(0.9, 1, 0.5, propLeft: 10);
            noMarks.Marks = Array.Empty<RecoveryMark>();
            Assert.IsFalse(LandingSkill.Score(noMarks, Craft()).Clutch, "unknown burn fuel is never a clutch");
            StringAssert.Contains("CLUTCH", LandingSkill.Score(Verdict(0.9, 1, 0.5, propLeft: 900, burnProp: 15000), Craft()).Moments);
        }

        [Test]
        public void Skill_Headlines_FollowThePoints()
        {
            Assert.AreEqual("GREAT LANDING", LandingSkill.Score(Verdict(0.8, 4, 0.5), Craft()).Headline);
            Assert.AreEqual("GOOD LANDING", LandingSkill.Score(Verdict(1.2, 8, 2), Craft()).Headline);
            Assert.AreEqual("ON THE DECK", LandingSkill.Score(Verdict(1.9, 17, 7, "Good"), Craft()).Headline);
        }

        // ---- LandingCoach on synthetic samples ----

        static RecoverySample Burning(double alt, double sink, double miss, double east, double t = 0)
            => new RecoverySample { Phase = RecoveryPhase.Landing, Alt = alt, Sink = sink, MissM = miss, East = east, T = t, Mass = 25000 };

        [Test]
        public void Coach_SaysNothing_OutsideTheBurn_OrOnFullAuto()
        {
            var s = Burning(30, 2, 10, 0);
            s.Phase = RecoveryPhase.Descent;
            Assert.AreEqual(LandingCoachCue.None, LandingCoach.Hint(s, Craft(), 0, LandingBurnAssist.Assisted, 5).Cue);
            Assert.AreEqual(LandingCoachCue.None, LandingCoach.Hint(Burning(30, 2, 10, 0), Craft(), 0, LandingBurnAssist.Auto, 5).Cue);
        }

        [Test]
        public void Coach_FirstSeconds_AreTheTip()
        {
            var h = LandingCoach.Hint(Burning(30, 2, 10, 0), Craft(), 0, LandingBurnAssist.Assisted, 0.5);
            Assert.AreEqual(LandingCoachCue.Intro, h.Cue);
            Assert.AreEqual(LandingCoach.IntroAssisted, h.Text);
        }

        [Test]
        public void Coach_TiltsTowardTheDeck_AndHoldsOnTarget()
        {
            // Calm sea: the deck sits on its charted centre. 10 m east and still: steer west.
            var west = LandingCoach.Hint(Burning(30, 2, 10, 0), Craft(), 0, LandingBurnAssist.Assisted, 5);
            Assert.AreEqual(LandingCoachCue.TiltLeft, west.Cue);
            Assert.AreEqual(LandingCoach.TiltWest, west.Text);
            var east = LandingCoach.Hint(Burning(30, 2, -10, 0), Craft(), 0, LandingBurnAssist.Assisted, 5);
            Assert.AreEqual(LandingCoachCue.TiltRight, east.Cue);
            Assert.AreEqual(LandingCoach.TiltEast, east.Text);
            Assert.AreEqual(LandingCoachCue.OnTarget, LandingCoach.Hint(Burning(30, 2, 1, 0), Craft(), 0, LandingBurnAssist.Assisted, 5).Cue);
            // 4 m east but drifting back west at 1 m/s: on target within the look-ahead.
            Assert.AreEqual(LandingCoachCue.OnTarget, LandingCoach.Hint(Burning(30, 2, 4, -1), Craft(), 0, LandingBurnAssist.Assisted, 5).Cue);
        }

        [Test]
        public void Coach_ReadsTheSwell_NotTheChartedCentre()
        {
            // At t = pi / (2 omega) the 6 m swell has carried the deck 6 m east: a stage over the charted centre is west of it.
            double t = Math.PI / (2 * MissionRamp.SwellOmega);
            var h = LandingCoach.Hint(Burning(30, 2, 0, 0, t), Craft(), 6, LandingBurnAssist.Assisted, 5);
            Assert.AreEqual(LandingCoachCue.TiltRight, h.Cue);
            Assert.AreEqual(-6, h.AimErrorM, 0.01);
        }

        [Test]
        public void Coach_EveryLineFitsTheBurnPanel_OnTheSmallestPhone()
        {
            var lines = new List<string> { LandingCoach.IntroAssisted, LandingCoach.IntroManual, LandingCoach.Hold, LandingCoach.BurnNow, LandingCoach.EaseOff };
            lines.Add(LandingCoach.Hint(Burning(30, 2, 36, 0), Craft(), 0, LandingBurnAssist.Assisted, 5).Text);
            lines.Add(LandingCoach.Hint(Burning(30, 2, -36, 0), Craft(), 0, LandingBurnAssist.Assisted, 5).Text);
            lines.Add(LandingSkill.Score(Verdict(0.8, 4, 0.5), Craft()).Line);
            lines.Add(LandingSkill.Score(Verdict(0.8, 0.5, 0.2, flown: true, propLeft: 900), Craft()).Moments);
            // 320 pt is the narrowest portrait HUD (iPhone SE 1st gen class); MinFontPt is the floor FontFor shrinks to.
            foreach (string line in lines)
                Assert.IsTrue(LandingBurnHud.LineFits(line, 320f, LandingBurnHud.MinFontPt), "fits: " + line);
        }

        // A player who does what the coach said <paramref name="lagFrames"/> frames ago (18 frames = 0.3 s at 60 fps).
        static Func<BoosterLanding, double, RecoveryStick> Delayed(RecoveryCraft craft, double swell, LandingBurnAssist assist, int lagFrames)
        {
            var seen = new Queue<LandingCoachCue>();
            var shown = LandingCoachCue.None;
            return (l, age) =>
            {
                var body = l.Body;
                if (body.Phase != RecoveryPhase.Landing) return RecoveryStick.Assisted;
                // The cue shown last frame feeds the coach's HOLD hysteresis, as RecoveryShow does.
                shown = LandingCoach.Hint(l.Sample(), craft, swell, assist, age, shown).Cue;
                seen.Enqueue(shown);
                var cue = seen.Count > lagFrames ? seen.Dequeue() : LandingCoachCue.None;
                double tilt = cue == LandingCoachCue.TiltRight ? 1 : cue == LandingCoachCue.TiltLeft ? -1 : 0;
                double thr = cue == LandingCoachCue.Burn ? 1 : 0;
                return LandingBurnDirector.Stick(body, craft, LandingBurnInput.Held(thr, tilt), assist);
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

        internal static void Begin(BoosterLanding landing, Handover h)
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

        internal sealed class Handover
        {
            public Design Design;
            public RecoveryCraft Craft;
            public double Down, Alt, East, Up;
        }

        internal static Dictionary<string, Handover> LoadHandovers()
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
