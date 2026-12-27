// Simple designer v2 (kh-redesign PROPOSAL.md): the "WILL IT MAKE ORBIT?" meter is the launch predictor, so its YES
// must agree with an independent run of the same flight (ReferenceAscent.Flight) judged by the result card's gates
// (LivePadLoop.Passes) on every mission and across the Simple grid (main engine x stages x tank). Plus: every mission's
// default passes, stars are SkillStars.DesignCeiling, old saves map, Wren < Kestrel < Condor in push, and the layout
// keeps its big buttons fixed and apart on the smallest and largest portrait iPhones.
using System;
using System.Collections.Generic;
using System.Text;
using Kestrel.Core.Designer;
using Kestrel.Core.Hangar;
using Kestrel.Core.Flight;
using Kestrel.Core.Json;
using Kestrel.Core.Physics;
using Kestrel.Core.Vehicle;
using NUnit.Framework;

namespace Kestrel.Core.Tests
{
    public class SimpleDesignerTests
    {
        static readonly HashSet<string> RandomKinds = new HashSet<string> { "bad-mixture", "engine-out" };

        /// <summary>Independent of StarterVerdict and SimpleDesigner: does the predictor's flight of the built rocket pass
        /// the result card (or end on a seeded random failure, which the meter reads as a chance, not a NO)?</summary>
        static bool TruthYes(StarterRocket r, out string why)
        {
            why = null;
            var chk = r.Check();
            if (chk.Blocked) { why = "blocked " + chk.BlockCode; return false; }
            var dj = r.BuildDesign();
            if (Readout.Quick(StarterFixture.Catalog, dj).fairingFits == false) { why = "fit"; return false; }
            var d = Design.FromJson(dj);
            var sim = ReferenceAscent.Flight(StarterFixture.Catalog, d).Run();
            var f = sim.failure;
            if (f != null)
            {
                bool random = RandomKinds.Contains(f.kind) || (f.kind == "engine-overpressure" && f.cause == "hazard");
                why = f.kind + "/" + f.cause;
                return random;
            }
            var m = r.Mission;
            if (m.LandingRequired)
            {
                if (FlightBatch.PredictLandingGrade(StarterFixture.Catalog, d, sim, m.LandingMode, false) == "short") { why = "landing"; return false; }
                if (m.LandBoosters && FlightBatch.PredictLandingGrade(StarterFixture.Catalog, d, sim, m.LandingMode, true) == "short") { why = "booster-landing"; return false; }
            }
            bool pass = LivePadLoop.Passes(StarterFixture.Catalog, m, d, sim) || LivePadLoop.IsM13HardButWins(StarterFixture.Catalog, m, d, sim);
            if (!pass) why = "result-card";
            return pass;
        }

        static IEnumerable<StarterChoice> Grid(StarterRocket r)
        {
            foreach (var main in StarterRocket.MainOrder)
                foreach (var s in SimpleDesigner.StageOrder)
                    foreach (var t in SimpleDesigner.TankOrder)
                        if (r.IsStagesAllowed(s))
                            yield return SimpleDesigner.With(r.Default.WithStages(s), t).WithMain(main);
        }

        static void AssertMeterHonest(StarterRocket r, StarterChoice c, List<string> bad)
        {
            r.SetChoice(c);
            var o = SimpleDesigner.Read(r, true);
            bool truth = TruthYes(r, out var why);
            if (o.LaunchOn != truth) bad.Add(r.Mission.Id + " " + c.Key + ": meter " + o.Verdict + " vs flight " + (why ?? "pass"));
            if (o.LaunchOn) Assert.IsTrue(o.Verdict.StartsWith("YES"), o.Verdict);
            else
            {
                Assert.IsTrue(o.Verdict.StartsWith("NO"), r.Mission.Id + " " + c.Key + ": " + o.Verdict);
                Assert.IsNotEmpty(o.Legend + o.Problem, r.Mission.Id + " " + c.Key + ": a NO always says why");
            }
        }

        [Test]
        public void EveryMissionDefault_ReadsYes_AndTheMeterMatchesTheFlight()
        {
            var bad = new List<string>();
            foreach (var m in StarterFixture.Campaign.Missions)
            {
                var r = StarterFixture.Rocket(m.Id);
                AssertMeterHonest(r, r.Default, bad);
                r.SetChoice(r.Default);
                var o = SimpleDesigner.Read(r, true);
                Assert.IsTrue(o.LaunchOn, m.Id + ": the default design passes (" + o.Verdict + " " + o.Legend + ")");
                Assert.GreaterOrEqual(o.Stars, 1, m.Id);
                Assert.AreEqual(SimpleDesigner.PredictStars(r, r.Verdict()), o.Stars, m.Id + ": stars come from SkillStars.DesignCeiling");
            }
            Assert.IsEmpty(bad, string.Join("\n", bad));
        }

        /// <summary>A4: a YES names the one limit it comes closest to. KH-4 read "44% spare" and nothing else while its cargo took 91% of
        /// the g it is rated for.</summary>
        [Test]
        public void AYes_NamesItsTightestLimit()
        {
            foreach (var m in StarterFixture.Campaign.Missions)
            {
                var r = StarterFixture.Rocket(m.Id);
                r.SetChoice(r.Default);
                var o = SimpleDesigner.Read(r, true);
                var v = r.Verdict();
                Assert.AreNotEqual(SimpleLimit.None, o.Limit, m.Id);
                Assert.That(o.Legend, Does.StartWith("Tightest: "), m.Id);
                Assert.That(o.Legend.Length, Is.LessThanOrEqualTo(31), m.Id + ": fits beside the stars: " + o.Legend);
                Assert.That(v.AirLoadShare, Is.InRange(0.01, 1.0), m.Id);
                Assert.That(v.GShare, Is.InRange(0.01, 1.0), m.Id);
                if (m.TargetKind == "apogee") Assert.AreNotEqual(SimpleLimit.Fuel, o.Limit, m.Id + ": a hop's spare is its aim, not a limit");
            }
            var kh4 = StarterFixture.Rocket("m4");
            kh4.SetChoice(kh4.Default);
            Assert.AreEqual(SimpleLimit.GForce, SimpleDesigner.Read(kh4, true).Limit);
        }

        [Test]
        public void Tightest_PicksTheLeastRoom()
        {
            var orbit = StarterFixture.Campaign.Mission(4);
            SimpleLimit Of(double spare, double push, double air, double g) => SimpleDesigner.Tightest(
                new SimpleMeterReading { Spare = spare, LiftoffPush = push }, new StarterVerdict { AirLoadShare = air, GShare = g }, orbit);
            Assert.AreEqual(SimpleLimit.Fuel, Of(0.03, 1.8, 0.7, 0.8));
            Assert.AreEqual(SimpleLimit.LiftoffPush, Of(0.3, 1.05, 0.7, 0.8));
            Assert.AreEqual(SimpleLimit.AirLoad, Of(0.3, 1.8, 0.97, 0.8));
            Assert.AreEqual(SimpleLimit.GForce, Of(0.3, 1.8, 0.7, 0.96));
            Assert.AreEqual(SimpleLimit.None, Of(double.NaN, double.NaN, double.NaN, double.NaN));
        }

        /// <summary>The odds chip against the live pad: small fuel trims re-roll the pad's engine draw (the seed is the design's hash).</summary>
        [Test]
        public void EngineFaultOdds_MatchWhatThePadRolls()
        {
            var mission = StarterFixture.Campaign.Mission(10);
            var r = StarterFixture.Rocket("m10");
            r.SetChoice(r.Default);
            var chip = SimpleDesigner.OddsChip(r, SimpleDesigner.Read(r, true));
            Assert.That(chip, Is.Not.Null);
            Assert.That(chip.Text, Does.Match("^Fatal engine fault: 1 in [0-9]+$"));
            var home = r.BuildDesign();
            double odds = FailureMonitor.EngineLossOdds(r.Catalog, Design.FromJson(home));
            int lost = 0, n = 60;
            for (int i = 0; i < n; i++)
            {
                var json = JsonMut.CloneObject(home);
                var s0 = (JsonObject)json.Arr("stages")[0];
                JsonMut.Set(s0, "propMass", s0.Num("propMass") * (1 - 0.0002 * i));
                var f = LivePadLoop.Fly(r.Catalog, mission, Design.FromJson(json), true).failure;
                if (f != null && f.kind == "engine-out") lost++;
            }
            double sigma = Math.Sqrt(odds * (1 - odds) / n);
            Assert.That((double)lost / n, Is.EqualTo(odds).Within(3 * sigma), lost + " of " + n + " against " + odds);
            Assert.IsNull(SimpleDesigner.OddsChip(r, new SimpleMeterReading { State = SimpleMeterState.No }), "only a YES carries odds");
        }

        /// <summary>The first stage as nine engines at reliability r, on redundant avionics, loaded so that one engine out leaves <paramref name="twrOut"/>.</summary>
        static Design Cluster(double twrOut, bool redundant = true)
        {
            var c = StarterFixture.Catalog;
            var json = JsonMut.CloneObject(StarterFixture.Rocket("m10").BuildDesign());
            json.Remove("strapOns"); json.Remove("tier"); json.Remove("manufacturing");
            var s0 = (JsonObject)json.Arr("stages")[0];
            JsonMut.Set(s0, "engineCount", 9.0);
            JsonMut.Set(s0, "count", 1.0);
            double thrust = EnginePoint.Of(c, Design.FromJson(json).stages[0]).thrustVac * 9;
            double want = thrust * 8 / 9 / (twrOut * FailureModel.G0);
            for (int i = 0; i < 30; i++)
                JsonMut.Set(s0, "propMass", s0.Num("propMass") + (want - FailureMonitor.IgnitionMassesKg(c, Design.FromJson(json))[0]) * 0.9);
            var d = Design.FromJson(json);
            d.avionicsTier = redundant ? "redundant" : "standard";
            Assert.AreEqual(want, FailureMonitor.IgnitionMassesKg(c, d)[0], want * 1e-3, "loaded to the wanted push");
            return d;
        }

        /// <summary>The share of mission seeds whose engine roll ends the flight: the pad's own monitor at every ignition.</summary>
        static double Rolled(Design d, int seeds)
        {
            var c = StarterFixture.Catalog;
            var mass = FailureMonitor.IgnitionMassesKg(c, d);
            int lost = 0;
            for (int n = 1; n <= seeds; n++)
            {
                var pad = FailureMonitor.Create(c, d, 0, 0x1234567UL, (ulong)n);
                for (int i = 0; i < mass.Count && pad.Event == null; i++)
                    pad.Consider(new FailureMonitor.Step { t = 1, dt = 1e-9, stageIndex = i, propFraction = 1, mass = mass[i], thrusting = true, targetAlt = 1 });
                if (pad.Event == null) continue;
                Assert.AreEqual("engine-out", pad.Event.kind);
                lost++;
            }
            return (double)lost / seeds;
        }

        /// <summary>Nine engines on redundant avionics ride through one engine out only when the other eight still push
        /// more than 1.05x the weight. A heavier cluster loses the flight to any single engine.</summary>
        [Test]
        public void FatalEngineOdds_CreditAnEngineOut_OnlyWithThePushToFlyOn()
        {
            var c = StarterFixture.Catalog;
            Design light = Cluster(1.20), heavy = Cluster(1.00), plain = Cluster(1.20, redundant: false);
            double Rel(StagePart s) => c.EngineById[s.engine].reliability;
            double upper = 1;
            for (int i = 1; i < heavy.stages.Count; i++) upper *= Math.Pow(Rel(heavy.stages[i]), FailureMonitor.StageEngines(heavy.stages[i]));
            double r = Rel(heavy.stages[0]), all = Math.Pow(r, 9), one = 9 * Math.Pow(r, 8) * (1 - r);
            Assert.AreEqual(1 - all * upper, FailureMonitor.EngineLossOdds(c, heavy), 1e-12, "too heavy to ride through");
            Assert.AreEqual(1 - all * upper, FailureMonitor.EngineLossOdds(c, plain), 1e-12, "no redundant avionics");
            Assert.AreEqual(1 - (all + one) * upper, FailureMonitor.EngineLossOdds(c, light), 1e-12, "rides through one");
            Assert.AreEqual(1 - all * upper, FailureMonitor.Create(c, light, 0).EngineLossOdds(null), 1e-12, "no masses, no credit");

            const int seeds = 8000;
            foreach (var d in new[] { light, heavy })
            {
                double odds = FailureMonitor.EngineLossOdds(c, d);
                Assert.That(Rolled(d, seeds), Is.EqualTo(odds).Within(3 * Math.Sqrt(odds * (1 - odds) / seeds)));
            }
        }

        /// <summary>A Unity-sized slice of the grid (every mission, the corner settings); the dotnet sweep below runs it all.</summary>
        [Test]
        public void MeterMatchesTheFlight_OnTheCornerSettings()
        {
            var bad = new List<string>();
            foreach (var m in StarterFixture.Campaign.Missions)
            {
                var r = StarterFixture.Rocket(m.Id);
                foreach (var c in new[] { r.Default.WithMain(MainEngine.Wren), r.Default.WithMain(MainEngine.Condor), SimpleDesigner.With(r.Default, SimpleTank.XL), SimpleDesigner.With(r.Default, SimpleTank.S) })
                    AssertMeterHonest(r, c, bad);
            }
            Assert.IsEmpty(bad, string.Join("\n", bad));
        }

#if KH_DOTNET_TESTS
        [Test]
        public void MeterMatchesTheFlight_AcrossTheWholeSimpleGrid_OnEveryMission()
        {
            var bad = new List<string>();
            var report = new StringBuilder();
            int n = 0, yes = 0, richer = 0;
            foreach (var m in StarterFixture.Campaign.Missions)
            {
                var r = StarterFixture.Rocket(m.Id);
                r.SetChoice(r.Default);
                int defStars = SimpleDesigner.Read(r, true).Stars, best = defStars, passes = 0;
                string bestKey = r.Default.Key;
                foreach (var c in Grid(r))
                {
                    n++;
                    AssertMeterHonest(r, c, bad);
                    var o = SimpleDesigner.Read(r, false);
                    if (!o.LaunchOn) continue;
                    yes++; passes++;
                    if (o.Stars > best) { best = o.Stars; bestKey = c.Key; }
                }
                if (best > defStars) richer++;
                report.AppendLine(m.Id + ": default " + defStars + "★, " + passes + " grid passes, best " + best + "★ (" + bestKey + ")");
            }
            TestContext.Out.WriteLine(n + " settings, " + yes + " YES, " + richer + " missions where a Simple setting beats the default's stars\n" + report);
            Assert.IsEmpty(bad, bad.Count + " of " + n + " disagree:\n" + string.Join("\n", bad));
        }
#endif

        [Test]
        public void MainEngine_PushOrders_WrenKestrelCondor()
        {
            foreach (var m in StarterFixture.Campaign.Missions)
            {
                var r = StarterFixture.Rocket(m.Id);
                var push = new List<double>();
                foreach (var main in StarterRocket.MainOrder)
                {
                    r.SetChoice(r.Default.WithMain(main));
                    var chk = r.Check();
                    push.Add(chk.HasNumbers || chk.Blocked ? chk.LiftoffTwr : double.NaN);
                }
                // A full engine pack (KH-10's sixteen) has no room for more push: Condor then keeps Kestrel's engines
                // (the flight computer's avionics weigh a little), never fewer.
                Assert.LessOrEqual(push[0], push[1] * 1.005, m.Id + ": Wren pushes no more than Kestrel");
                Assert.LessOrEqual(push[1], push[2] * 1.005, m.Id + ": Condor pushes at least Kestrel");
                Assert.Less(push[0], push[2], m.Id + ": the three engines are not all the same");
            }
        }

        [Test]
        public void DefaultChoice_BuildsTheBaseDesign_Unchanged()
        {
            foreach (var m in StarterFixture.Campaign.Missions)
            {
                var r = StarterFixture.Rocket(m.Id);
                Assert.AreEqual(MainEngine.Kestrel, r.Default.Main, m.Id);
                Assert.IsFalse(r.Default.Key.Contains("-m"), "the default key keeps its old form");
            }
        }

        [Test]
        public void OldSaves_MapToTheSimpleChoices_OrReadAsCustom()
        {
            var r = StarterFixture.Rocket("m19");
            var v3 = MiniJson.ParseObject("{\"v\":3,\"mission\":\"m19\",\"build\":\"standard\",\"engine\":\"kerosene\",\"stages\":2,\"fuelNotch\":4,\"boosters\":0,\"landing\":\"out\"}");
            if (r.ApplySave(v3))
            {
                Assert.AreEqual(MainEngine.Kestrel, r.Choice.Main, "saves before v4 fly the balanced main");
                Assert.IsTrue(SimpleDesigner.TryTank(r.Choice.FuelNotch, out var t));
                Assert.AreEqual(SimpleTank.XL, t);
            }
            var v1 = MiniJson.ParseObject("{\"v\":1,\"mission\":\"m19\",\"engine\":\"kerosene\",\"stages\":3,\"fuelNotch\":3,\"boosters\":2}");
            Assert.IsTrue(r.ApplySave(v1));
            Assert.AreEqual(3, r.Choice.FuelNotch);
            Assert.IsFalse(SimpleDesigner.TryTank(3, out _), "notch 3 has no S/M/L/XL button: it reads as a custom tank (Advanced)");
            r.SetChoice(r.Choice.WithMain(MainEngine.Condor));
            var saved = MiniJson.ParseObject(HangarSession.Snapshot(r.ToSave()));
            Assert.AreEqual("condor", saved.Str("main"));
            var back = StarterFixture.Rocket("m19");
            Assert.IsTrue(back.ApplySave(saved));
            Assert.AreEqual(r.Choice, back.Choice);
        }

        [Test]
        public void TankButtons_MapToFuelNotches()
        {
            foreach (var t in SimpleDesigner.TankOrder)
            {
                Assert.IsTrue(SimpleDesigner.TryTank(SimpleDesigner.NotchOf(t), out var back));
                Assert.AreEqual(t, back);
            }
            Assert.Less(SimpleDesigner.NotchOf(SimpleTank.XL), StarterRocket.FuelNotches);
        }

        [Test]
        public void ANo_OffersAOneTapFix_ThatPasses_WhenOneExists()
        {
            int fixes = 0;
            foreach (var m in StarterFixture.Campaign.Missions)
            {
                var r = StarterFixture.Rocket(m.Id);
                r.SetChoice(SimpleDesigner.With(r.Default, SimpleTank.S).WithMain(MainEngine.Wren));
                var o = SimpleDesigner.Read(r, true);
                if (o.LaunchOn) continue;
                foreach (var c in SimpleDesigner.Neighbours(r.Choice)) r.Verdict(c);
                var fix = SimpleDesigner.Fix(r, o);
                if (fix == null) continue;
                fixes++;
                Assert.IsNotEmpty(fix.Button, m.Id);
                r.SetChoice(fix.Choice);
                Assert.IsTrue(SimpleDesigner.Read(r, true).LaunchOn, m.Id + ": '" + fix.Button + "' really fixes it");
            }
            Assert.Greater(fixes, 0, "at least one mission's light rocket gets a one-tap fix");
        }

        [Test]
        public void Stars_FollowSkillStars()
        {
            StringAssert.Contains("5%", SimpleDesigner.StarTarget());
            Assert.AreEqual("★★☆", SimpleDesigner.Stars(2));
            Assert.AreEqual("", SimpleDesigner.Stars(0));
            Assert.AreEqual(0, SkillStars.DesignCeiling(false, 0.5));
            Assert.AreEqual(3, SkillStars.DesignCeiling(true, SkillStars.FuelSpareTarget));
            Assert.AreEqual(2, SkillStars.DesignCeiling(true, SkillStars.FuelSpareTarget - 0.01));
            Assert.AreEqual(3, SkillStars.DesignCeiling(true, 0.0, true), "a hop has no fuel check");
            // The meter's number on every default is the ceiling of the predictor flight's own fuel left.
            foreach (var m in StarterFixture.Campaign.Missions)
            {
                var r = StarterFixture.Rocket(m.Id);
                var v = r.Verdict();
                Assert.IsTrue(v.Passes || v.Chance, m.Id);
                Assert.AreEqual(SkillStars.DesignCeiling(true, v.FuelSpare, m.TargetKind == "apogee"), SimpleDesigner.Read(r, true).Stars, m.Id);
                Assert.IsTrue(v.FuelSpare >= 0 || double.IsNaN(v.FuelSpare), m.Id + " fuel left " + v.FuelSpare);
            }
        }

        // ---- layout ----

        static readonly (float w, float h, float top, float bottom, string name)[] Phones =
        {
            (375, 667, 20, 0, "iPhone SE"),
            (390, 844, 47, 34, "iPhone 14"),
            (430, 932, 59, 34, "iPhone 15 Pro Max"),
            (1024, 1366, 24, 20, "iPad Pro 12.9 portrait"),
        };

        static IEnumerable<(string, HudBox)> Targets(SimpleDesignerFrame f)
        {
            yield return ("back", f.Back);
            for (int k = 0; k < 3; k++) yield return ("stage" + k, f.Stages[k]);
            for (int k = 0; k < 3; k++) yield return ("engine" + k, f.Engines[k]);
            for (int k = 0; k < 4; k++) yield return ("tank" + k, f.Tanks[k]);
            yield return ("payload", f.Payload);
            yield return ("undo", f.Undo);
            yield return ("test", f.Test);
            yield return ("launch", f.Launch);
        }

        [Test]
        public void Layout_KeepsTheButtonsFixed_BigAndApart_InEveryState()
        {
            foreach (var p in Phones)
            {
                SimpleDesignerFrame first = null;
                foreach (var chips in new[] { false, true })
                    foreach (var problem in new[] { false, true })
                    {
                        var f = SimpleDesignerLayout.Place(new SimpleDesignerInput { Width = p.w, Height = p.h, SafeTop = p.top, SafeBottom = p.bottom, Chips = chips, Problem = problem });
                        string where = p.name + (chips ? " +chips" : "") + (problem ? " +problem" : "");
                        var t = new List<(string, HudBox)>(Targets(f));
                        foreach (var (n, b) in t)
                        {
                            Assert.GreaterOrEqual(b.H, SimpleDesignerLayout.MinTarget - 0.01f, where + " " + n + " is a 44 pt target");
                            Assert.GreaterOrEqual(b.W, SimpleDesignerLayout.MinTarget - 0.01f, where + " " + n);
                            Assert.GreaterOrEqual(b.X, 0f, where + " " + n);
                            Assert.LessOrEqual(b.Right, p.w + 0.01f, where + " " + n);
                            Assert.LessOrEqual(b.Bottom, p.h - p.bottom + 0.01f, where + " " + n + " above the home indicator");
                        }
                        for (int a = 0; a < t.Count; a++)
                            for (int b = a + 1; b < t.Count; b++)
                                Assert.IsFalse(t[a].Item2.Overlaps(t[b].Item2), where + ": " + t[a].Item1 + " overlaps " + t[b].Item1);
                        Assert.IsFalse(f.Meter.Overlaps(f.Sheet), where + ": the meter card stays above the sheet");
                        Assert.IsFalse(f.Rocket.Overlaps(f.Sheet), where + ": the rocket stays above the sheet");
                        Assert.Greater(f.Rocket.H, 80f, where + ": the rocket keeps room");
                        Assert.GreaterOrEqual(f.Meter.Y, p.top, where + ": under the status bar");
                        if (first == null) { first = f; continue; }
                        // Help, chips and the problem row never move the controls (PROPOSAL: fixed-position buttons).
                        var a0 = new List<(string, HudBox)>(Targets(first));
                        for (int k = 0; k < t.Count; k++)
                            Assert.AreEqual(a0[k].Item2, t[k].Item2, where + ": " + t[k].Item1 + " moved");
                    }
            }
        }
    }
}
