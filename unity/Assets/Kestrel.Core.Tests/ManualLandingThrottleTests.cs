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

        // ---- the throttle-limited Manual burn, flown ----

        [Test, Timeout(300000)]
        public void Manual_FollowingTheCoach_WithAHumanDelay_Lands()
        {
            // Before: the same coach-follower on the raw Manual stick (binary full thrust, T/W 14 to 26) hit the
            // deck at 3 to 15 m/s on every mission. Now the autopilot brakes, then the player flies a throttle
            // range of T/W 0.8 to 2.0 and lands.
            int good = 0, handed = 0;
            foreach (string id in LandingMissions)
            {
                var h = handovers[id];
                var manual = new ManualLandingBurn();
                var run = Drive(h, ManualPilot(h.Craft, 18, manual), Swell);
                Assert.IsNull(run.Verdict.Cause, id + " a coach-follower 0.3 s late still lands on the deck: " + Dump(run.Verdict));
                if (!manual.HandedOver) continue;
                handed++;
                Assert.IsTrue(run.Verdict.PlayerFlown, id + " the landing was the player's");
                if (MissionScore.IsGood(run.Verdict.GradeName)) good++;
            }
            Assert.GreaterOrEqual(handed, 5, "every mission but m13's three-second burn hands over");
            Assert.GreaterOrEqual(good, 4, "most hand-flown landings are Good or Perfect");
        }

        [Test, Timeout(300000)]
        public void Manual_AQuickerHand_LandsEveryOne_GoodOrBetter()
        {
            foreach (string id in LandingMissions)
            {
                var h = handovers[id];
                var run = Drive(h, ManualPilot(h.Craft, 12, new ManualLandingBurn()), Swell);
                Assert.IsTrue(MissionScore.IsGood(run.Verdict.GradeName), id + " 0.2 s reactions land Good or Perfect: " + Dump(run.Verdict));
            }
        }

        [Test, Timeout(300000)]
        public void Manual_IdleAfterTheHandover_StillCrashes()
        {
            // The hand-over is real: a player who never presses BURN is not rescued by the autopilot.
            foreach (string id in LandingMissions)
            {
                var h = handovers[id];
                var manual = new ManualLandingBurn();
                var run = Drive(h, (l, age) => manual.Stick(l.Body, h.Craft, LandingBurnInput.None), Swell);
                if (!manual.HandedOver) continue;
                Assert.IsNotNull(run.Verdict.Cause, id + " an idle Manual burn does not land: " + Dump(run.Verdict));
                Assert.IsFalse(run.Verdict.FlownBonus, id + " and earns nothing");
            }
        }

        [Test, Timeout(120000)]
        public void Manual_BrakingIsTheAutopilot_ThenTheHandoverIsOneWay()
        {
            var h = handovers["m7"];
            var landing = BoosterLanding.Arm(catalog, h.Design, Swell);
            Begin(landing, h);
            var manual = new ManualLandingBurn();
            int guard = 0;
            while (landing.Body.Phase != RecoveryPhase.Landing && guard++ < 300000) landing.Step(1.0 / 60.0, RecoveryStick.Assisted);
            var first = landing.Sample();
            Assert.Greater(first.Sink, ManualLandingBurn.HandoverSink(first, h.Craft), "m7 opens its burn far too fast for the capped engine");
            var braking = manual.Stick(landing.Body, h.Craft, LandingBurnInput.Held(1, 1));
            Assert.IsTrue(braking.Auto, "while braking the stick is the autopilot's, input or not");
            Assert.IsFalse(braking.PlayerInput, "and braking is not player input");
            Assert.AreEqual(LandingCoachCue.Braking, LandingCoach.Hint(first, h.Craft, Swell, LandingBurnAssist.Manual, 0, manual).Cue);
            while (!manual.HandedOver && !landing.Touched && guard++ < 300000)
                landing.Step(1.0 / 60.0, manual.Stick(landing.Body, h.Craft, LandingBurnInput.None));
            Assert.IsTrue(manual.HandedOver, "the autopilot hands the burn over");
            var at = landing.Sample();
            Assert.GreaterOrEqual(at.Alt, ManualLandingBurn.HandoverFloorM);
            // Sampled one 60 fps step after the hand-over check: the firmer final descent (2026-12-05) can still be
            // shedding sink while the height drops, so allow one frame of g.
            Assert.LessOrEqual(at.Sink, ManualLandingBurn.HandoverSink(at, h.Craft) + Kestrel.Core.Physics.Atmosphere.G0 / 60.0);
            var firstCall = LandingCoach.Hint(at, h.Craft, Swell, LandingBurnAssist.Manual, 99, manual);
            Assert.AreEqual(LandingCoachCue.Burn, firstCall.Cue, "handed over just past the BURN line: the first call is BURN");
            Assert.IsTrue(firstCall.Urgent);
            // Hold until the call changes: inside the first seconds after the hand-over that is the tip, even though
            // the burn itself opened long before (the tip is timed from the hand-over, not the burn's start).
            LandingCoachHint next = firstCall;
            for (int i = 0; i < 600 && next.Cue == LandingCoachCue.Burn && !landing.Touched; i++)
            {
                landing.Step(1.0 / 60.0, manual.Stick(landing.Body, h.Craft, LandingBurnInput.Held(1, 0)));
                next = LandingCoach.Hint(landing.Sample(), h.Craft, Swell, LandingBurnAssist.Manual, 99, manual);
            }
            Assert.Less(landing.Body.T - manual.HandoverT, LandingCoach.IntroSec, "holding catches the fall within the tip's seconds");
            Assert.AreEqual(LandingCoachCue.Intro, next.Cue, "then the tip");
            // Let it fall: the autopilot never takes it back.
            for (int i = 0; i < 120 && !landing.Touched; i++)
            {
                var st = manual.Stick(landing.Body, h.Craft, LandingBurnInput.None);
                Assert.IsFalse(st.Auto, "after the hand-over the stick stays the player's");
                landing.Step(1.0 / 60.0, st);
            }
        }

        // ---- physics sanity (Kestrel Physics review style): units, bounds, and the sim agreeing with the cap ----

        [Test]
        public void Physics_ThrustToWeightRange_IsSensible()
        {
            // A real landing engine cannot throttle to zero and back on demand, and a landing stage should be
            // able to stop (T/W > 1 held) and to descend (T/W < 1 released).
            Assert.Less(ManualLandingBurn.IdleTw, 1.0, "released: the stage descends");
            Assert.Greater(ManualLandingBurn.IdleTw, 0.5, "released is a gentle drop, not a free fall");
            Assert.Greater(ManualLandingBurn.DeckTw, 1.0, "held at the deck: the stage still slows");
            Assert.LessOrEqual(ManualLandingBurn.MaxTw, 3.0, "held high up: a landing-engine thrust-to-weight, not the 14-26 of every engine");
            Assert.Greater(ManualLandingBurn.MaxTw, ManualLandingBurn.DeckTw);
            double last = double.MaxValue;
            for (double alt = 40; alt >= -1; alt -= 0.25)
            {
                double tw = ManualLandingBurn.TwLimit(alt);
                Assert.That(tw, Is.InRange(ManualLandingBurn.DeckTw, ManualLandingBurn.MaxTw), "limit in range at " + alt);
                Assert.LessOrEqual(tw, last + 1e-12, "the limit only eases going down");
                last = tw;
            }
            Assert.AreEqual(ManualLandingBurn.MaxTw, ManualLandingBurn.TwLimit(double.NaN));
        }

        [Test]
        public void Physics_ThrottleFor_GivesTheAskedThrustToWeight_ForEveryLandingCraft()
        {
            foreach (string id in LandingMissions)
            {
                var c = handovers[id].Craft;
                double thrust = c.ThrustSlN > 0 ? c.ThrustSlN : c.ThrustVacN;
                foreach (double mass in new[] { c.DryKg, c.DryKg * 1.5, c.DryKg * 2 })
                foreach (double tw in new[] { ManualLandingBurn.IdleTw, ManualLandingBurn.DeckTw, ManualLandingBurn.MaxTw })
                {
                    double thr = ManualLandingBurn.ThrottleFor(tw, mass, c);
                    Assert.That(thr, Is.InRange(0.0, 1.0), id);
                    Assert.Less(thr, 1.0, id + " every landing craft can reach T/W " + tw + " (it has 14-26 on all engines)");
                    // T/W = thrust·throttle / (m·g0): the same g0 RecoveryGuidance uses for its own landing law.
                    Assert.AreEqual(tw, thrust * thr / (mass * Atmosphere.G0), 1e-9, id + " T/W");
                }
                Assert.AreEqual((ManualLandingBurn.MaxTw - 1) * Atmosphere.G0, ManualLandingBurn.CappedNetAccel(c.DryKg, c), 1e-9, id + " net accel high up");
                Assert.AreEqual((ManualLandingBurn.DeckTw - 1) * Atmosphere.G0, ManualLandingBurn.CappedNetAccel(c.DryKg, c, 0), 1e-9, id + " net accel at the deck");
            }
            // A stage too weak for the limit keeps full throttle rather than asking for more than 100%.
            var weak = new RecoveryCraft { DryKg = 20000, ThrustSlN = 300000 };
            Assert.AreEqual(1.0, ManualLandingBurn.ThrottleFor(ManualLandingBurn.MaxTw, 20000, weak));
        }

        [Test]
        public void Physics_StoppableSink_MatchesTheClosedForm()
        {
            // v² = settle² + 2·share·∫ aNet dz from SettleAltM up. aNet is linear in z below EaseTopM and constant above,
            // so the integral has a closed form; the half-metre midpoint sum must match it.
            var c = handovers["m7"].Craft;
            double g = Atmosphere.G0, z0 = LandingCoach.SettleAltM, top = ManualLandingBurn.EaseTopM;
            double lo = ManualLandingBurn.DeckTw, hi = ManualLandingBurn.MaxTw;
            Func<double, double> aNetIntegral = z => g * ((lo - 1) * z + (hi - lo) * z * z / (2 * top)); // ∫0..z of (TW(z)-1)g, z <= top
            foreach (double alt in new[] { 10.0, 15.0, 40.0, 120.0 })
            {
                double work = alt <= top ? aNetIntegral(alt) - aNetIntegral(z0)
                    : aNetIntegral(top) - aNetIntegral(z0) + (hi - 1) * g * (alt - top);
                double settle = LandingCoach.SettleSinkMps;
                double want = Math.Sqrt(settle * settle + 2 * 0.5 * work);
                Assert.AreEqual(want, ManualLandingBurn.StoppableSink(alt, c.DryKg, c, 0.5), 1e-6, "at " + alt + " m");
            }
            Assert.AreEqual(LandingCoach.SettleSinkMps, ManualLandingBurn.StoppableSink(3, c.DryKg, c, 0.5), "in the settle zone it is the settle sink");
        }

        [Test, Timeout(120000)]
        public void Physics_TheSimFliesTheCap_HoldSlowsAtTheLimit_ReleaseDropsGently()
        {
            // No formula error between the cap and RecoverySim: a held second high up changes the sink by about
            // (MaxTw − 1)·g, a released second by about (1 − IdleTw)·g, give or take drag and the mass burned.
            var h = handovers["m19"];
            var landing = BoosterLanding.Arm(catalog, h.Design, Swell);
            Begin(landing, h);
            var manual = new ManualLandingBurn();
            int guard = 0;
            while (!manual.HandedOver && !landing.Touched && guard++ < 300000)
                landing.Step(1.0 / 60.0, landing.Body.Phase == RecoveryPhase.Landing ? manual.Stick(landing.Body, h.Craft, LandingBurnInput.None) : RecoveryStick.Assisted);
            Assert.IsTrue(manual.HandedOver);
            var a = landing.Sample();
            Assert.Greater(a.Alt, ManualLandingBurn.EaseTopM + 20, "m19 hands over high enough to test the full limit");
            for (int i = 0; i < 30; i++) landing.Step(1.0 / 60.0, manual.Stick(landing.Body, h.Craft, LandingBurnInput.Held(1, 0)));
            var b = landing.Sample();
            double heldAccel = (a.Radial - b.Radial) / (a.T - b.T); // up is positive radial
            Assert.AreEqual((ManualLandingBurn.MaxTw - 1) * Atmosphere.G0, heldAccel, 1.2, "held: about +1 g net");
            for (int i = 0; i < 30; i++) landing.Step(1.0 / 60.0, manual.Stick(landing.Body, h.Craft, LandingBurnInput.None));
            var c = landing.Sample();
            double releasedAccel = (b.Radial - c.Radial) / (b.T - c.T);
            Assert.AreEqual((ManualLandingBurn.IdleTw - 1) * Atmosphere.G0, releasedAccel, 1.2, "released: about −0.2 g net");
            Assert.Less(c.Prop, a.Prop, "the engine burns propellant either way: it stays lit");
        }

        // ---- the hand-flown bonus needs real skill ----

        [Test, Timeout(300000)]
        public void Bonus_OneTap_IsPlayerInput_ButEarnsNothing()
        {
            foreach (string id in LandingMissions)
            {
                var h = handovers[id];
                var run = Drive(h, OneTap(h.Craft, 1.0, 6), Swell);
                Assert.IsTrue(run.Verdict.PlayerFlown, id + " a tap is still input (the flag #79 set)");
                Assert.IsFalse(run.Verdict.FlownBonus, id + " but one tap no longer earns the bonus: flown " + run.Verdict.HandFlownSec.ToString("0.0") + " of " + run.Verdict.BurnSec.ToString("0.0") + " s");
                Assert.IsFalse(LandingSkill.Score(run.Verdict, h.Craft).ByHand, id + " and is not BY HAND");
            }
        }

        [Test, Timeout(300000)]
        public void Bonus_HandsOff_EarnsNothing_FlyingTheCoach_EarnsIt()
        {
            int earned = 0;
            foreach (string id in LandingMissions)
            {
                var h = handovers[id];
                var off = Drive(h, (l, age) => RecoveryStick.Assisted, Swell);
                Assert.IsFalse(off.Verdict.FlownBonus, id + " hands-off");
                Assert.AreEqual(0, off.Verdict.HandFlownSec, id + " hands-off flies nothing");
                Assert.Greater(off.Verdict.BurnSec, 0, id + " the burn is timed");
                var flown = Drive(h, AssistedPilot(h.Craft, 18), Swell);
                if (flown.Verdict.FlownBonus)
                {
                    earned++;
                    Assert.GreaterOrEqual(LandingSkill.FlownShare(flown.Verdict), LandingSkill.MinFlownShare, id);
                    Assert.IsTrue(LandingSkill.Score(flown.Verdict, h.Craft).ByHand, id + " BY HAND shows with the bonus");
                }
            }
            Assert.GreaterOrEqual(earned, 5, "steering the whole burn with the coach earns it (m13's burn is three seconds)");
        }

        [Test, Timeout(300000)]
        public void Bonus_HandFlownManualLandings_EarnIt()
        {
            int earned = 0;
            foreach (string id in LandingMissions)
            {
                var h = handovers[id];
                var manual = new ManualLandingBurn();
                var run = Drive(h, ManualPilot(h.Craft, 12, manual), Swell);
                if (run.Verdict.FlownBonus) earned++;
            }
            Assert.GreaterOrEqual(earned, 5, "a quick hand on the throttle-limited burn earns the bonus");
        }

        [Test]
        public void Bonus_Rule_NeedsShareSecondsAndADecentTouchdown()
        {
            var craft = new RecoveryCraft { Legs = true, LegsKind = "light", DryKg = 20000, ThrustSlN = 900000 };
            RecoveryVerdict V(double flownSec, double burnSec, double sink = 0.8, double miss = 1, string grade = "Perfect", bool input = true)
                => new RecoveryVerdict
                {
                    Attempted = true, PlayerFlown = input, HandFlownSec = flownSec, BurnSec = burnSec,
                    Sink = sink, MissM = miss, TiltDeg = 0.5, GradeName = grade, PropLeft = 5000,
                    Marks = new[] { new RecoveryMark { Phase = RecoveryPhase.Landing, Prop = 15000 } },
                };
            Assert.IsTrue(LandingSkill.EarnsFlownBonus(V(12, 30), craft), "40% flown, a bullseye");
            Assert.IsTrue(LandingSkill.EarnsFlownBonus(V(9, 30), craft), "exactly the 30% share");
            Assert.IsFalse(LandingSkill.EarnsFlownBonus(V(8.9, 30), craft), "just under the share");
            Assert.IsFalse(LandingSkill.EarnsFlownBonus(V(1.9, 3), craft), "a short burn still needs two seconds flown");
            Assert.IsTrue(LandingSkill.EarnsFlownBonus(V(2, 3), craft));
            Assert.IsFalse(LandingSkill.EarnsFlownBonus(V(30, 30, input: false), craft), "no input, no bonus");
            Assert.IsFalse(LandingSkill.EarnsFlownBonus(V(30, 30, sink: 1.9, miss: 15, grade: "Good"), craft), "flown all the way but a sloppy touchdown");
            Assert.IsFalse(LandingSkill.EarnsFlownBonus(V(30, 30, grade: "Salvage"), craft), "a failed landing");
            Assert.IsFalse(LandingSkill.EarnsFlownBonus(null, craft));
            Assert.Less(LandingSkill.Score(V(30, 30, sink: 1.9, miss: 15, grade: "Good"), craft).Points, LandingSkill.MinBonusPoints);
            Assert.AreEqual(1.0, LandingSkill.FlownShare(V(40, 30)), "the share never passes 1");
        }

        [Test]
        public void Bonus_StillOnlyMultipliesTheLandingBonus()
        {
            // The multiplier itself is unchanged (MissionScore, #79): only what earns it changed.
            Assert.AreEqual(MissionScore.LandingPerfect * MissionScore.PlayerFlownPerfectMult, MissionScore.LandingBonus("Perfect", true));
            Assert.AreEqual(MissionScore.LandingPerfect, MissionScore.LandingBonus("Perfect", false));
        }

        // ---- the coach on the Manual burn, and the contrast pass ----

        [Test]
        public void Coach_EveryManualLine_FitsThePlatedPanel()
        {
            float width = 320f - 2f * LandingCoachPalette.PlatePadXPt;
            foreach (string line in new[] { LandingCoach.Braking, LandingCoach.IntroManual, LandingCoach.BurnNow, LandingCoach.EaseOff, LandingCoach.Hold,
                LandingCoach.TiltWest, LandingCoach.TiltEast, LandingCoach.IntroAssisted })
                Assert.IsTrue(LandingBurnHud.LineFits(line, width, LandingBurnHud.MinFontPt), "fits: " + line);
        }

        [Test]
        public void Contrast_EveryCoachColour_ReadsOnEverySky()
        {
            foreach (var c in new[] { LandingCoachPalette.Call, LandingCoachPalette.Good, LandingCoachPalette.Urgent, LandingCoachPalette.Bullseye, LandingCoachPalette.Numbers })
                Assert.GreaterOrEqual(CountdownStack.WorstContrast(LandingCoachPalette.Plate, c), 4.5, "WCAG AA on the ink plate over every backdrop");
            // The old bare gold on the pale day sky, for the record: why this pass was needed.
            var oldGold = new CountdownStack.Rgba(0.95f, 0.85f, 0.55f);
            Assert.Less(CountdownStack.Contrast(oldGold, CountdownStack.Backdrops[0]), 2.0);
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
