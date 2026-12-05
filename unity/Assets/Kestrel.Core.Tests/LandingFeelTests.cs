// Landing feel (playtest 2026-12-05, cloud iPhone, KH-6): hands-off scored 89 "GREAT LANDING" and following the
// coach scored the identical 89, the coach flipped between TILT WEST and TILT EAST every few seconds, and the
// last 36 m were a 0.8 m/s hover of half a minute. These fly KH-6's live separation hand-over (and the other
// landing missions') through BoosterLanding at 60 fps, the way RecoveryShow steps it.
using System;
using System.Collections.Generic;
using Kestrel.Core.Data;
using Kestrel.Core.Flight;
using Kestrel.Core.Vehicle;
using NUnit.Framework;

namespace Kestrel.Core.Tests
{
    public class LandingFeelTests
    {
        const double Swell = LandingBurnDirector.DefaultSwellAmpM;
        const double Frame = 1.0 / 60.0;
        /// <summary>A human thumb: the call is acted on 0.3 s after it shows.</summary>
        const int Lag = 18;
        static Catalog catalog;
        static readonly Dictionary<string, (Design design, double down, double alt, double speed, double pitch)> shots
            = new Dictionary<string, (Design, double, double, double, double)>();

        [SetUp]
        public void Load()
        {
            RecoveryLog.Clear();
            if (catalog == null) catalog = Catalog.LoadFromRepo(Golden.Root);
        }

        [TearDown]
        public void Drop() => RecoveryLog.Clear();

        [TestCase(6, 1UL)] [TestCase(6, 2UL)] [TestCase(6, 5UL)]
        [TestCase(7, 1UL)] [TestCase(10, 1UL)] [TestCase(13, 1UL)] [TestCase(15, 1UL)] [TestCase(19, 1UL)]
        public void HandsOff_LandsSafely_ButIsNeverGreat(int mission, ulong seed)
        {
            var run = Fly(mission, seed, Pilot.HandsOff);
            TestContext.WriteLine(run.Log);
            Assert.IsNull(run.Verdict.Cause, run.Log);
            Assert.IsTrue(MissionScore.IsGood(run.Verdict.GradeName), "the grade and the mission still pass: " + run.Log);
            Assert.That(run.Skill.Points, Is.InRange(60, 75), run.Log);
            Assert.IsFalse(run.Skill.Bullseye, run.Log);
            Assert.IsFalse(run.Verdict.FlownBonus, run.Log);
        }

        [TestCase(6, 1UL)] [TestCase(6, 2UL)] [TestCase(6, 5UL)]
        [TestCase(7, 1UL)] [TestCase(10, 1UL)] [TestCase(13, 1UL)] [TestCase(15, 1UL)] [TestCase(19, 1UL)]
        public void FollowingTheCoach_ScoresABullseye_AndEarnsTheBonus(int mission, ulong seed)
        {
            var run = Fly(mission, seed, Pilot.Coach);
            TestContext.WriteLine(run.Log);
            Assert.IsNull(run.Verdict.Cause, run.Log);
            Assert.GreaterOrEqual(run.Skill.Points, 90, run.Log);
            Assert.IsTrue(run.Skill.Bullseye, run.Log);
            Assert.IsTrue(run.Verdict.FlownBonus, run.Log);
        }

        [TestCase(6)] [TestCase(7)] [TestCase(10)] [TestCase(13)] [TestCase(15)] [TestCase(19)]
        public void SteeringTheWrongWay_CostsTheLanding_Readably(int mission)
        {
            var off = Fly(mission, 1, Pilot.HandsOff);
            var bad = Fly(mission, 1, Pilot.WrongWay);
            TestContext.WriteLine(bad.Log);
            Assert.Less(bad.Skill.Points, off.Skill.Points, bad.Log);
            Assert.IsFalse(bad.Verdict.FlownBonus, bad.Log);
            // Fair: however badly it is steered, the stage still comes down soft and upright. It can only miss.
            Assert.That(bad.Verdict.Cause, Is.Null.Or.EqualTo(RecoveryScore.Miss), bad.Log);
            Assert.LessOrEqual(bad.Verdict.Sink, 2.0, bad.Log);
            Assert.LessOrEqual(bad.Verdict.TiltDeg, RecoverySim.TiltLimitDeg, bad.Log);
        }

        [TestCase(6)] [TestCase(7)] [TestCase(10)] [TestCase(13)] [TestCase(15)] [TestCase(19)]
        public void HoldingTheWrongWayAllBurn_LosesTheGoodLanding(int mission)
        {
            var bad = Fly(mission, 1, Pilot.WrongWay);
            // A full-length burn steered the wrong way all the way down misses the deck. KH-7's burn is under six
            // seconds, so there it only drifts to the deck's edge: still scored, but half the hands-off points or less.
            if (MissionScore.IsGood(bad.Verdict.GradeName))
                Assert.LessOrEqual(bad.Skill.Points, 50, bad.Log);
            else
                Assert.AreEqual(0, bad.Skill.Points, bad.Log);
        }

        [TestCase(6, 1UL)] [TestCase(6, 2UL)] [TestCase(6, 5UL)]
        [TestCase(7, 1UL)] [TestCase(10, 1UL)] [TestCase(13, 1UL)] [TestCase(15, 1UL)] [TestCase(19, 1UL)]
        public void TheLast30Metres_AreAHoverslam_NotAHover(int mission, ulong seed)
        {
            foreach (var pilot in new[] { Pilot.HandsOff, Pilot.Coach })
            {
                var run = Fly(mission, seed, pilot);
                TestContext.WriteLine(run.Log);
                Assert.That(run.Last30Sec, Is.InRange(2.5, 6.0), run.Log);
                Assert.That(run.Verdict.Sink, Is.InRange(0.5, 2.0), run.Log);
            }
        }

        [Test]
        public void Coach_Hysteresis_HoldIsEnteredTightAndLeftWide()
        {
            LandingCoachCue Cue(double aim, LandingCoachCue previous)
            {
                var s = new RecoverySample { Phase = RecoveryPhase.Landing, Alt = 30, Sink = 5, Mass = 25000, HasAim = true, AimM = aim };
                var craft = new RecoveryCraft { Legs = true, LegsKind = "light", DryKg = 20000, ThrustSlN = 900000 };
                return LandingCoach.Hint(s, craft, Swell, LandingBurnAssist.Assisted, 5, previous).Cue;
            }
            Assert.AreEqual(LandingCoachCue.TiltLeft, Cue(2, LandingCoachCue.None));
            Assert.AreEqual(LandingCoachCue.TiltLeft, Cue(2, LandingCoachCue.TiltLeft), "still steering until inside the deadband");
            Assert.AreEqual(LandingCoachCue.OnTarget, Cue(LandingCoach.DeadbandM - 0.1, LandingCoachCue.TiltLeft));
            Assert.AreEqual(LandingCoachCue.OnTarget, Cue(-(LandingCoach.LeaveHoldM - 0.2), LandingCoachCue.OnTarget), "a small wander keeps HOLD");
            Assert.AreEqual(LandingCoachCue.TiltRight, Cue(-(LandingCoach.LeaveHoldM + 0.2), LandingCoachCue.OnTarget));
            // One reaction time of held TILT past the deadband must not call the opposite side.
            Assert.AreEqual(LandingCoachCue.OnTarget, Cue(LandingCoach.DeadbandM - RecoverySim.TrimMps * Lag * Frame, LandingCoachCue.OnTarget));
            // HOLD is never kept outside the bullseye: holding when told to keeps it.
            Assert.LessOrEqual(LandingCoach.LeaveHoldM, LandingSkill.BullseyeM);
        }

        [TestCase(6, 1UL)] [TestCase(6, 2UL)] [TestCase(6, 5UL)]
        [TestCase(7, 1UL)] [TestCase(10, 1UL)] [TestCase(13, 1UL)] [TestCase(15, 1UL)] [TestCase(19, 1UL)]
        public void TheCoach_NeverFlipFlops(int mission, ulong seed)
        {
            var off = Fly(mission, seed, Pilot.HandsOff);
            Assert.LessOrEqual(off.CueChanges, 1, "hands-off: one call, held: " + off.Log);
            Assert.AreEqual(0, off.SideReversals, off.Log);
            var on = Fly(mission, seed, Pilot.Coach);
            Assert.LessOrEqual(on.CueChanges, 3, "followed: TILT, then HOLD: " + on.Log);
            Assert.AreEqual(0, on.SideReversals, on.Log);
            Assert.GreaterOrEqual(on.ShortestCallSec, 0.5, "no call a thumb cannot follow: " + on.Log);
        }

        // ---- pilots ----

        enum Pilot { HandsOff, Coach, WrongWay }

        sealed class Result
        {
            public RecoveryVerdict Verdict;
            public LandingSkillResult Skill;
            public double Last30Sec, ShortestCallSec = double.PositiveInfinity;
            public int CueChanges, SideReversals;
            public string Log;
        }

        static Result Fly(int mission, ulong seed, Pilot pilot)
        {
            string key = mission + "/" + seed;
            if (!shots.TryGetValue(key, out var h)) shots[key] = h = BoosterLandingMissionTests.LiveHandOver(mission, seed);
            RecoveryLog.Clear();
            var landing = BoosterLanding.Arm(catalog, h.design, Swell);
            landing.Watch(0, landing.CoreSerial, h.down, h.alt, h.speed, h.pitch, true, false);
            landing.Watch(0.1, landing.CoreSerial + 1, h.down, h.alt, h.speed, h.pitch, true, false);
            Assert.IsTrue(landing.Started, "the landing starts");

            var r = new Result();
            var seen = new Queue<LandingCoachCue>();
            var shown = LandingCoachCue.None;
            var side = LandingCoachCue.None;
            double burnStart = double.NaN, at30 = double.NaN, shownAt = 0, wrong = 0;
            int guard = 0;
            while (!landing.Touched && guard++ < 300000)
            {
                var s = landing.Sample();
                var stick = RecoveryStick.Assisted;
                if (s.Phase == RecoveryPhase.Landing)
                {
                    if (double.IsNaN(burnStart)) burnStart = s.T;
                    if (double.IsNaN(at30) && s.Alt <= 30) at30 = s.T;
                    var cue = LandingCoach.Hint(s, landing.Craft, Swell, LandingBurnAssist.Assisted, s.T - burnStart, shown).Cue;
                    bool steering = cue == LandingCoachCue.TiltLeft || cue == LandingCoachCue.TiltRight || cue == LandingCoachCue.OnTarget;
                    if (steering && cue != shown)
                    {
                        if (shown != LandingCoachCue.None)
                        {
                            r.CueChanges++;
                            r.ShortestCallSec = Math.Min(r.ShortestCallSec, s.T - shownAt);
                        }
                        if (cue != LandingCoachCue.OnTarget)
                        {
                            if (side != LandingCoachCue.None && side != cue) r.SideReversals++;
                            side = cue;
                        }
                        shown = cue;
                        shownAt = s.T;
                    }
                    seen.Enqueue(cue);
                    var act = seen.Count > Lag ? seen.Dequeue() : LandingCoachCue.None;
                    double tilt = act == LandingCoachCue.TiltRight ? 1 : act == LandingCoachCue.TiltLeft ? -1 : 0;
                    if (pilot == Pilot.WrongWay)
                    {
                        // The first call, backwards, held to the ground.
                        if (wrong == 0) wrong = -tilt;
                        tilt = wrong;
                    }
                    if (pilot != Pilot.HandsOff)
                        stick = LandingBurnDirector.Stick(landing.Body, landing.Craft, LandingBurnInput.Held(0, tilt), LandingBurnAssist.Assisted);
                }
                landing.Step(Frame, stick);
            }
            Assert.IsTrue(landing.Touched, "touchdown");
            r.Verdict = landing.Verdict;
            r.Skill = LandingSkill.Score(r.Verdict, landing.Craft);
            r.Last30Sec = r.Verdict.T - at30;
            var v = r.Verdict;
            r.Log = "KH-" + mission + " s" + seed + " " + pilot + ": " + r.Skill.Points + " " + r.Skill.Headline + (r.Skill.Bullseye ? " bullseye" : "")
                + " | " + v.GradeName + " " + (v.Cause ?? "clean") + " sink " + v.Sink.ToString("0.00") + " miss " + v.MissM.ToString("0.0")
                + " tilt " + v.TiltDeg.ToString("0.0") + " | burn " + v.BurnSec.ToString("0.0") + " s, last 30 m " + r.Last30Sec.ToString("0.0")
                + " s, cue changes " + r.CueChanges + ", reversals " + r.SideReversals + ", shortest call " + r.ShortestCallSec.ToString("0.00")
                + " s, flown " + v.HandFlownSec.ToString("0.0") + " s bonus " + v.FlownBonus + " prop " + v.PropLeft.ToString("0");
            TestContext.Progress.WriteLine(r.Log);
            return r;
        }
    }
}
