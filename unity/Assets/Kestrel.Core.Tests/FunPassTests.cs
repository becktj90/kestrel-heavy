// Flight fun pass (Dec 2026): a skill moment with a goal and feedback in every phase, and less dead time.
//   Liftoff   RELEASE at full thrust (ClampRelease): graded, the flight is the same whatever the tap.
//   Ascent    STAGE / max-Q grades on the banner (SkillToasts), and warp through the climb to max-Q.
//   Transfer  CUT OFF the departure burn on target (DepartureBurnShow): graded, Result and pass/fail unchanged.
//   Card      the two new skill checks (SkillStars); hands-off still earns exactly one star.
using System;
using System.Collections.Generic;
using Kestrel.Core.Flight;
using Kestrel.Core.Physics;
using Kestrel.Core.Vehicle;
using NUnit.Framework;

namespace Kestrel.Core.Tests
{
    public class FunPassTests
    {
        // ---------------- liftoff: RELEASE ----------------

        static ClampRelease Clamp(bool reduced = false)
        {
            var c = new ClampRelease();
            c.Reset(reduced);
            return c;
        }

        [Test]
        public void Release_OpensWhenTheEnginesLight_AndGoesGreenAtFullThrust()
        {
            var c = Clamp();
            Assert.IsFalse(c.Open(-5));
            Assert.AreEqual("", c.Line(-5));
            Assert.IsTrue(c.Open(ClampRelease.IgniteAt));
            Assert.IsFalse(ClampRelease.Green(-2));
            StringAssert.Contains("Release at full thrust", c.Line(-2));
            Assert.IsTrue(ClampRelease.Green(ClampRelease.FullThrustAt));
            StringAssert.Contains("RELEASE", c.Line(-0.5));
            Assert.IsFalse(c.Open(0), "the sequencer's own release at T-0 ends the window");
            Assert.AreEqual(0, ClampRelease.Spool01(ClampRelease.IgniteAt), 1e-12);
            Assert.AreEqual(1, ClampRelease.Spool01(ClampRelease.FullThrustAt), 1e-12);
        }

        [Test]
        public void Release_AtFullThrustIsPerfect_LaterIsGood_AndLetsGoAtOnce()
        {
            var c = Clamp();
            c.Observe(-2);
            Assert.AreEqual(LiftoffGrade.Perfect, c.Tap(ClampRelease.FullThrustAt + 0.2));
            Assert.IsTrue(c.ReleaseDue(ClampRelease.FullThrustAt + 0.2));
            Assert.AreEqual(0.2, c.AfterFullS, 1e-9);
            Assert.IsTrue(c.Touched);
            Assert.AreEqual(LiftoffGrade.None, c.Tap(-0.1), "one tap per count");

            var late = Clamp();
            Assert.AreEqual(LiftoffGrade.Good, late.Tap(-0.2));
            Assert.IsTrue(late.ReleaseDue(-0.2));
        }

        [Test]
        public void Release_Early_IsHeldUntilFullThrust_NoCredit()
        {
            var c = Clamp();
            Assert.AreEqual(LiftoffGrade.Early, c.Tap(-2.0));
            Assert.IsFalse(c.ReleaseDue(-1.5), "the pad holds a rocket that is not at full thrust");
            Assert.IsTrue(c.Holding(-1.5));
            StringAssert.Contains("Holding", c.Line(-1.5));
            double at = ClampRelease.FullThrustAt + ClampRelease.EarlyHoldS;
            Assert.IsTrue(at < 0, "the held release still comes before the sequencer's T-0");
            Assert.IsTrue(c.ReleaseDue(at));
        }

        [Test]
        public void Release_NoTapIsAuto_SkipBeforeIgnitionIsNotOffered()
        {
            var auto = Clamp();
            for (double t = -5; t < 0; t += 0.1) auto.Observe(t);
            auto.NoteLiftoff(false);
            Assert.AreEqual(LiftoffGrade.Auto, auto.Grade);
            Assert.IsTrue(auto.Offered);

            var skip = Clamp();
            skip.Observe(-8);
            skip.NoteLiftoff(true);
            Assert.AreEqual(LiftoffGrade.Skipped, skip.Grade);
            Assert.IsFalse(skip.Offered);
        }

        [Test]
        public void Release_ReduceMotionWidensPerfect()
        {
            var c = Clamp(true);
            Assert.AreEqual(LiftoffGrade.Perfect, c.Tap(ClampRelease.FullThrustAt + ClampRelease.PerfectS * 1.4));
        }

        [Test]
        public void Release_TheDirectorRecordsItForTheStars_AndChangesNoCommand()
        {
            var d = AscentDirector.Start(new AscentVehicle(), null, null, false, false, false);
            var before = d.Command;
            d.NoteLiftoff(LiftoffGrade.Perfect, true);
            d.NoteLiftoff(LiftoffGrade.Early, true);
            Assert.AreEqual(LiftoffGrade.Perfect, d.Liftoff, "once per flight");
            var skill = d.Skill();
            Assert.IsTrue(skill.LiftoffOffered);
            Assert.AreEqual(LiftoffGrade.Perfect, skill.Liftoff);
            Assert.AreEqual(before.ThrottleScale, d.Command.ThrottleScale);
            Assert.AreEqual(before.PitchOffsetRad, d.Command.PitchOffsetRad);

            var skipped = AscentDirector.Start(new AscentVehicle(), null, null, false, false, false);
            skipped.NoteLiftoff(LiftoffGrade.Skipped, false);
            Assert.IsFalse(skipped.Skill().LiftoffOffered);
        }

        // ---------------- the transfer / departure burn: CUT OFF ----------------

        static DepartureBurn Gto(double available) => DepartureBurn.Compute("ellipse", 35786, 0, 200e3, available, 1.0, null);

        static DepartureBurnShow Burning(DepartureBurn burn)
        {
            var show = new DepartureBurnShow();
            show.Arm(burn, false);
            show.Tick(0.05, false);
            Run(show, DepartureBurnShow.IgnitionSeconds);
            return show;
        }

        static void Run(DepartureBurnShow show, double seconds)
        {
            for (double t = 0; t < seconds - 1e-9; t += 0.05) show.Tick(0.05, false);
        }

        [Test]
        public void Burn_HandsOff_GuidanceCutsOffOnTarget_SameEndStateAsBefore()
        {
            var burn = Gto(3000);
            var show = Burning(burn);
            Assert.IsTrue(show.CutoffOpen);
            Assert.IsTrue(show.SkillOffered);
            Run(show, DepartureBurnShow.BurningSeconds + DepartureBurnShow.CutoffSeconds + 0.1);
            Assert.AreEqual(DepartureShowPhase.Done, show.Phase);
            Assert.AreEqual(StageTapGrade.Auto, show.CutGrade);
            Assert.IsFalse(show.PlayerCut);
            Assert.AreEqual(burn.SpentMps, show.Now.SpentMps, 1e-9);
            Assert.AreEqual(35786, show.Now.ApoKm, 1e-6);
            Assert.AreEqual("SECO-2 · GTO reached", show.Title);
        }

        [Test]
        public void Burn_ThePictureSlowsForTheFinalApproach()
        {
            Assert.AreEqual(DepartureBurnShow.FinalFrom, DepartureBurnShow.BurnFraction(DepartureBurnShow.IgnitionSeconds + DepartureBurnShow.FastSeconds), 1e-12);
            Assert.AreEqual(1, DepartureBurnShow.BurnFraction(DepartureBurnShow.IgnitionSeconds + DepartureBurnShow.BurningSeconds), 1e-12);
            double fastRate = DepartureBurnShow.FinalFrom / DepartureBurnShow.FastSeconds;
            double finalRate = (1 - DepartureBurnShow.FinalFrom) / DepartureBurnShow.FinalSeconds;
            Assert.That(finalRate, Is.LessThan(fastRate / 5), "the last stretch plays at least 5× slower");
            Assert.That(DepartureBurnShow.WallSeconds, Is.LessThanOrEqualTo(10.0 + 1e-9));
        }

        [Test]
        public void Burn_WarpFactorIsTheRealBurnOverTheWall()
        {
            var stages = new List<DepartureStage> { new DepartureStage(20000, 14000, 340, 100000) };
            var burn = DepartureBurn.Compute("ellipse", 35786, 0, 200e3, 3000, 1.0, stages);
            Assert.IsFalse(double.IsNaN(burn.BurnSeconds));
            var show = Burning(burn);
            Assert.AreEqual(burn.BurnSeconds * DepartureBurnShow.FinalFrom / DepartureBurnShow.FastSeconds, show.WarpFactor, 1e-9);
            var p = show.Prompt();
            Assert.IsTrue(p.HasValue);
            StringAssert.Contains("⏩ ×", p.Value.Eyebrow);
        }

        [TestCase(0.2, StageTapGrade.Perfect)]
        [TestCase(0.6, StageTapGrade.Great)]
        [TestCase(1.2, StageTapGrade.Good)]
        [TestCase(2.5, StageTapGrade.Early)]
        public void Burn_CutOff_IsGradedByTheTimeBeforeGuidance_AndShowsTheHonestShortfall(double secondsBefore, StageTapGrade want)
        {
            var burn = Gto(3000);
            var show = Burning(burn);
            Run(show, DepartureBurnShow.BurningSeconds - secondsBefore);
            Assert.AreEqual(want, DepartureBurnShow.GradeAt(show.SecondsToGuidanceCut));
            double f = DepartureBurnShow.BurnFraction(DepartureBurnShow.IgnitionSeconds + DepartureBurnShow.BurningSeconds - show.SecondsToGuidanceCut);
            var at = burn.At(f);
            Assert.IsTrue(show.Cut());
            Assert.AreEqual(want, show.CutGrade);
            Assert.AreEqual(DepartureShowPhase.Cutoff, show.Phase);
            Assert.AreEqual(0, show.Throttle, 1e-12);
            // Honest: the picture holds where the burn was, and the shortfall is the profile's own Δv to go.
            Assert.AreEqual(at.SpentMps, show.Now.SpentMps, 1e-6);
            Assert.AreEqual(burn.SpentMps - at.SpentMps, show.CutShortMps, 1e-6);
            Assert.That(show.Now.ApoKm, Is.LessThan(35786));
            StringAssert.Contains("m/s short", show.Detail);
            // Pass/fail is the burn's, untouched by the tap.
            Assert.IsTrue(show.Burn.Covered);
            Assert.AreEqual(burn.NeedMps, show.Burn.SpentMps, 1e-9);
            Assert.IsFalse(show.Cut(), "once");
            Run(show, DepartureBurnShow.CutoffSeconds + 0.1);
            Assert.AreEqual(DepartureShowPhase.Done, show.Phase);
            Assert.AreEqual(want, show.CutGrade, "the grade survives the end of the show");
        }

        [Test]
        public void Burn_PromptRingMatchesTheGrades()
        {
            var show = Burning(Gto(3000));
            var p = show.Prompt().Value;
            Assert.AreEqual(AscentCall.Burn, p.Call);
            Assert.AreEqual(DepartureBurnShow.CutLabel, p.Primary);
            Assert.AreEqual(DepartureBurnShow.SkipLabel, p.SkipLabel);
            Assert.IsTrue(p.Zoned && p.Soft);
            Assert.IsFalse(p.InGreen);
            Assert.That(p.GoodStart, Is.LessThan(p.GreatStart));
            Assert.That(p.GreatStart, Is.LessThan(p.PerfectStart));
            Run(show, DepartureBurnShow.BurningSeconds - 0.5);
            p = show.Prompt().Value;
            Assert.IsTrue(p.InGreen);
            Assert.That(p.Marker, Is.GreaterThanOrEqualTo(p.GreatStart));
            StringAssert.StartsWith("CUT OFF NOW!", p.Quote);
        }

        [Test]
        public void Burn_TanksDry_NoPrompt_NoCheck()
        {
            var burn = Gto(Gto(0).NeedMps - 536);
            var show = Burning(burn);
            Assert.IsFalse(show.CutoffOpen);
            Assert.IsNull(show.Prompt());
            Assert.IsFalse(show.Cut());
            Assert.IsFalse(show.SkillOffered);
            Run(show, DepartureBurnShow.BurningSeconds + DepartureBurnShow.CutoffSeconds + 0.1);
            Assert.AreEqual(StageTapGrade.None, show.CutGrade);
            Assert.AreEqual("Tanks dry · 536 m/s short", show.Title);
        }

        [Test]
        public void Burn_SkipIsAuto_ReduceMotionIsNotOffered()
        {
            var show = Burning(Gto(3000));
            Assert.IsTrue(show.Skip());
            Assert.AreEqual(StageTapGrade.Auto, show.CutGrade);
            Assert.AreEqual(show.Burn.SpentMps, show.Now.SpentMps, 1e-9);

            var reduced = new DepartureBurnShow();
            reduced.Arm(Gto(3000), true);
            Assert.IsFalse(reduced.SkillOffered);
            Assert.AreEqual(StageTapGrade.None, reduced.CutGrade);
        }

        [Test]
        public void Burn_SkipDuringIgnition_NeverOffered_NoCheck()
        {
            // Review fix: the CUT OFF prompt only appears once the burn is Burning. A skip in the 1.2 s ignition never
            // showed it, so it must not count as a missed (Auto) skill check.
            var show = new DepartureBurnShow();
            show.Arm(Gto(3000), false);
            show.Tick(0.05, false);
            Assert.AreEqual(DepartureShowPhase.Ignition, show.Phase);
            Assert.IsFalse(show.SkillOffered);
            Run(show, DepartureBurnShow.IgnitionSeconds / 2);
            Assert.AreEqual(DepartureShowPhase.Ignition, show.Phase);
            Assert.IsFalse(show.SkillOffered);
            Assert.IsNull(show.Prompt());
            Assert.IsTrue(show.Skip());
            Assert.AreEqual(DepartureShowPhase.Done, show.Phase);
            Assert.IsFalse(show.SkillOffered);
            Assert.AreEqual(StageTapGrade.None, show.CutGrade);
        }

        [Test]
        public void Burn_OfferedTheFrameCutOffOpens()
        {
            var show = Burning(Gto(3000));
            Assert.AreEqual(DepartureShowPhase.Burning, show.Phase);
            Assert.IsTrue(show.CutoffOpen);
            Assert.IsTrue(show.SkillOffered);
            Assert.IsTrue(show.Skip());
            Assert.AreEqual(StageTapGrade.Auto, show.CutGrade, "skipped once the prompt was up: Auto, a missed check");
        }

        [Test]
        public void Burn_Spoken_OpensThenAnnouncesTheCutoffZone()
        {
            // VoiceOver (SkillCues speaks each change of Spoken once): the opening line, then "Cut off now." as the
            // Good zone arrives.
            var show = Burning(Gto(3000));
            var open = show.Prompt().Value.Spoken;
            StringAssert.StartsWith("Burning to apogee", open);
            Run(show, DepartureBurnShow.BurningSeconds - DepartureBurnShow.GoodS - 0.3);
            Assert.AreEqual(open, show.Prompt().Value.Spoken, "steady until the zone");
            Run(show, 0.5);
            Assert.AreEqual(DepartureBurnShow.SpokenCutNow, show.Prompt().Value.Spoken);
        }

        // ---------------- the stars and the recap ----------------

        static SkillStarResult Stars(SkillFlight skill, double fuel = 0.2)
            => SkillStars.Evaluate(new SkillStarInputs { Passed = true, Skill = skill, FuelSpare = fuel });

        [Test]
        public void Stars_HandsOffWithTheNewMomentsStillEarnsOne()
        {
            var r = Stars(new SkillFlight
            {
                Stages = new[] { StageTapGrade.Auto }, MaxQOffered = true, MaxQ = MaxQGrade.Ignored,
                LiftoffOffered = true, Liftoff = LiftoffGrade.Auto, BurnOffered = true, BurnCutoff = StageTapGrade.Auto,
            });
            Assert.AreEqual(1, r.Stars);
            Assert.AreEqual(4, r.Active);
            Assert.AreEqual(0, r.Hits);
            StringAssert.Contains("Missed · Liftoff: released by itself. Tap RELEASE at full thrust.", r.Line);
            StringAssert.Contains("Missed · Burn: guidance cut off. Tap CUT OFF just before the target.", r.Line);
            StringAssert.EndsWith("\nNext time: tap RELEASE the moment thrust goes green.", r.Line, "the first miss in flight order");
        }

        [Test]
        public void Recap_NoTipWhenEverySkillCheckHit_FuelIsNotAThumbTip()
        {
            var r = Stars(new SkillFlight { Stages = new[] { StageTapGrade.Great } }, fuel: 0.01);
            Assert.AreEqual(2, r.Stars);
            Assert.IsFalse(r.Line.Contains("Next time"), r.Line);
            var miss = Stars(new SkillFlight { Stages = new[] { StageTapGrade.Auto }, MaxQOffered = true, MaxQ = MaxQGrade.Perfect });
            StringAssert.EndsWith("Next time: tap STAGE in the last second of the burn.", miss.Line);
        }

        [Test]
        public void Stars_EveryMomentHitEarnsThree_InFlightOrder()
        {
            var r = Stars(new SkillFlight
            {
                Stages = new[] { StageTapGrade.Perfect }, MaxQOffered = true, MaxQ = MaxQGrade.Good,
                LiftoffOffered = true, Liftoff = LiftoffGrade.Perfect, BurnOffered = true, BurnCutoff = StageTapGrade.Great, BurnShortMps = 21,
            });
            Assert.AreEqual(3, r.Stars);
            Assert.AreEqual(SkillCheckKind.Liftoff, r.Checks[0].Kind, "the recap reads in flight order: liftoff first");
            Assert.AreEqual(SkillCheckKind.Burn, r.Checks[r.Checks.Length - 2].Kind, "the burn last, before fuel");
            StringAssert.Contains("Burn: cut off right on target (21 m/s short).", r.Line);
        }

        [Test]
        public void Stars_ABadCutoffOrEarlyReleaseMissesItsCheck()
        {
            var r = Stars(new SkillFlight { LiftoffOffered = true, Liftoff = LiftoffGrade.Early, BurnOffered = true, BurnCutoff = StageTapGrade.Good });
            Assert.AreEqual(2, r.Active);
            Assert.AreEqual(0, r.Hits);
            Assert.AreEqual(1, r.Stars);
            var half = Stars(new SkillFlight { LiftoffOffered = true, Liftoff = LiftoffGrade.Good, BurnOffered = true, BurnCutoff = StageTapGrade.Early });
            Assert.AreEqual(2, half.Stars, "one of two checks is half");
        }

        [Test]
        public void Stars_NotOfferedMeansNotCounted()
        {
            var r = Stars(new SkillFlight { Stages = new[] { StageTapGrade.Perfect }, Liftoff = LiftoffGrade.Skipped });
            Assert.AreEqual(1, r.Active);
            Assert.AreEqual(3, r.Stars);
        }

        // ---------------- grade banners ----------------

        static IEnumerable<SkillToastLine> AllToasts()
        {
            foreach (StageTapGrade g in Enum.GetValues(typeof(StageTapGrade)))
            {
                yield return SkillToastText.Stage(g, 3.4, false);
                yield return SkillToastText.Cutoff(g, 2468);
            }
            foreach (MaxQGrade g in Enum.GetValues(typeof(MaxQGrade))) yield return SkillToastText.MaxQ(g, 2.9);
            foreach (LiftoffGrade g in Enum.GetValues(typeof(LiftoffGrade))) yield return SkillToastText.Liftoff(g, 0.7);
        }

        [Test]
        public void Toasts_FitTheNarrowestPhoneBanner()
        {
            const float width = 320f;
            float content = width - 2f * FlightHudLayout.SideMarginPt;
            int n = 0;
            foreach (var t in AllToasts())
            {
                if (t.Empty) continue;
                n++;
                var fit = FlightHudLayout.BannerFit(t.Title, content);
                Assert.LessOrEqual(FlightHudLayout.BannerLinesAt(fit, content), FlightHudLayout.BannerCardLines, t.Title);
                Assert.That(t.Detail.Length, Is.LessThanOrEqualTo(60), "one short line: " + t.Detail);
            }
            Assert.That(n, Is.GreaterThanOrEqualTo(18));
            // The liftoff grade rides on the LIFTOFF banner's line ("CLEAN RELEASE! Clear of the tower.").
            Assert.That((SkillToastText.Liftoff(LiftoffGrade.Perfect, 0.1).Title + " Clear of the tower.").Length, Is.LessThanOrEqualTo(40));
        }

        [Test]
        public void Toasts_SayHowCloseItWas()
        {
            var perfect = SkillToastText.Stage(StageTapGrade.Perfect, 0.3, false);
            Assert.AreEqual("PERFECT STAGE!", perfect.Title);
            Assert.AreEqual("0.3 s before burnout. Hot-staged.", perfect.Detail);
            Assert.IsTrue(perfect.Hit);
            Assert.AreEqual("3.4 s of burn thrown away. Wait for the green.", SkillToastText.Stage(StageTapGrade.Early, 3.4, false).Detail);
            Assert.AreEqual("Back to full power 0.8 s after the peak.", SkillToastText.MaxQ(MaxQGrade.Perfect, 0.8).Detail);
            Assert.AreEqual("21 m/s short. A trim burn adds it.", SkillToastText.Cutoff(StageTapGrade.Great, 21.2).Detail);
        }

        [Test]
        public void Toasts_HoldForAMoment_NewestWins()
        {
            var t = new SkillToasts();
            t.Push(SkillToastText.Stage(StageTapGrade.Good, 2, false), 10);
            Assert.IsTrue(t.TryCurrent(11, out var a));
            Assert.AreEqual("GOOD STAGE", a.Title);
            t.Push(SkillToastText.MaxQ(MaxQGrade.Perfect, 1), 11.5);
            Assert.IsTrue(t.TryCurrent(12, out var b));
            Assert.AreEqual("PERFECT MAX-Q!", b.Title);
            Assert.IsFalse(t.TryCurrent(11.5 + SkillToasts.HoldS + 0.01, out _));
        }

        [Test]
        public void Toasts_PickUpAStageTapFromTheDirector()
        {
            var v = new AscentVehicle { Stages = 2, CanStage = true };
            var d = AscentDirector.Start(v, null, null, false, false, false);
            var toasts = new SkillToasts();
            toasts.Watch(d, 0);
            // A hand-built sample without the sim's burn time: the STAGE window opens at 12 % propellant.
            var s = new AscentSample { T = 100, AltM = 60000, SpeedMps = 2000, Thrusting = true, StageIndex = 0, PropFraction = 0.1, MassKg = 1e5, ThrustN = 2e6 };
            d.Advance(s, 0.1);
            Assert.IsTrue(d.StagingOpen);
            for (int i = 0; i < 12; i++) { s.T += 0.4; d.Advance(s, 0.4); }
            Assert.IsTrue(d.Choose(AscentCall.Staging, true));
            toasts.Watch(d, 1);
            Assert.IsTrue(toasts.TryCurrent(1.5, out var line));
            Assert.AreEqual(StagingWindow.Word(d.LastStageGrade).Length > 0, true);
            StringAssert.Contains("STAGE", line.Title);
            StringAssert.Contains("before burnout", line.Detail);
        }

        // ---------------- dead time: warp through the climb to max-Q ----------------

        static (DirectedFlight flight, PlayedChecks checks, double fairingAlt) Build(string missionId)
        {
            var c = StarterFixture.Catalog;
            var m = StarterFixture.Campaign.Missions.Find(x => x.Id == missionId);
            var d = Design.FromJson(StarterFixture.Rocket(m.Id).BuildDesign());
            ulong hash = FlightBatch.DesignHash(d);
            double target = Stack.RequiredDeltaV(c, d.payloadOrbit).targetAlt;
            if (MissionAim.IsApogeeHop(m)) target = m.GuidanceAltM;
            var monitor = FailureMonitor.Engages(d) ? FailureMonitor.Create(c, d, target, hash, 1) : null;
            var director = MissionFlightSetup.Director(c, d, monitor?.Events, null, FailureMonitor.StructuralQLimPa(c, d),
                FailureMonitor.GentleTier(d), target, hash, 1, true, false, false, null);
            var setup = MissionFlightSetup.Build(c, m, d, MissionFlightSetup.LiveDt, null);
            var opts = setup.Options;
            if (monitor != null) opts.monitor = monitor;
            var sim = new AscentSim(setup.Stages, opts);
            return (new DirectedFlight(sim, director, opts), new PlayedChecks(c, d, setup.Stages, opts, sim), opts.fairingJettisonAltM);
        }

        [Test]
        public void MaxQ_TheClimbToTheThrottlePromptIsWarped_AndThePromptOpensAtRealTime()
        {
            int measured = 0;
            foreach (var id in new[] { "m3", "m6", "m10", "m19" })
            {
                var (flight, checks, fairingAlt) = Build(id);
                var sim = flight.Sim;
                var clock = new WarpedFlightClock(flight, checks, fairingAlt);
                double wall = 0, openSimT = double.NaN, openWall = double.NaN, maxWarp = 1;
                int frames = 0;
                while (!sim.Done && frames++ < 400000)
                {
                    clock.Advance(1.0 / 60, 1, false);
                    wall += 1.0 / 60;
                    var q = flight.Director.MaxQ;
                    if (double.IsNaN(openSimT) && q.Offered) { openSimT = sim.T; openWall = wall; }
                    if (double.IsNaN(openSimT) && clock.Factor > maxWarp) maxWarp = clock.Factor;
                    if (!double.IsNaN(openSimT))
                    {
                        // The frame after the prompt opened runs at ×1, so the tap is always possible.
                        clock.Advance(1.0 / 60, 1, false);
                        Assert.AreEqual(CoastWarp.Off, clock.Factor, id + ": the max-Q prompt holds real time");
                        break;
                    }
                }
                if (double.IsNaN(openSimT)) continue;
                measured++;
                TestContext.Progress.WriteLine(id + ": max-Q prompt at sim T+" + openSimT.ToString("0.0") + " s after " + openWall.ToString("0.0") + " s of wall (was " + openSimT.ToString("0.0") + " at ×1), peak warp ×" + maxWarp);
                Assert.That(maxWarp, Is.GreaterThan(CoastWarp.Off), id + ": the climb to max-Q warps");
                Assert.That(openWall, Is.LessThan(openSimT - 6), id + ": at least 6 s of dead climb cut");
            }
            Assert.That(measured, Is.GreaterThan(0), "at least one starter flies the max-Q prompt");
        }

        [Test]
        public void MaxQ_SecondsToArmIsZeroUntilTheLoadIsClimbing_AndInfiniteOnceDone()
        {
            var q = new MaxQCall(30000, false, 0.4, false);
            Assert.AreEqual(0, q.SecondsToArm(), "no rate yet: no estimate, no warp");
            q.Step(new AscentSample { T = 10, QPa = 2000, Thrusting = true, AltM = 3000, MassKg = 1e5, ThrustN = 2e6 });
            q.Step(new AscentSample { T = 11, QPa = 2400, Thrusting = true, AltM = 3500, MassKg = 1e5, ThrustN = 2e6 });
            double t = q.SecondsToArm();
            Assert.That(t, Is.GreaterThan(0));
            // Linear estimate with a margin: share × (ArmPa - q) / (dq/dt), dq/dt = 400 Pa/s.
            Assert.AreEqual(MaxQCall.ArmLeadShare * (q.ArmPa - 2400) / 400, t, 1e-6);
            q.Step(new AscentSample { T = 12, QPa = 2400, Thrusting = true, AltM = 40000, StageIndex = 1 });
            Assert.AreEqual(MaxQPhase.Done, q.Phase);
            Assert.IsTrue(double.IsPositiveInfinity(q.SecondsToArm()));
        }
    }
}
