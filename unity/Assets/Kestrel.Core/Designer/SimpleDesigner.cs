// Simple designer v2 (Trevor 12-05, /workspace/kh-redesign mockups 01-03): one live "WILL IT MAKE ORBIT?" meter, a
// big rocket, and four fixed rows (stages, main engine, fuel tank, payload). Pure: the meter, the option notes, the
// one-tap fix and the delta chips all read StarterRocket, which builds the real design with HangarEditor ops and
// judges it with the launch predictor (StarterVerdict: ReferenceAscent.Flight, the live pad's director and checks,
// and the result card's gates). So a YES is the same flight the pad flies, and LAUNCH is off while it reads NO.
// Stars come from SkillStars (#595), the one star rule: the meter marks the design ceiling (SkillStars.DesignCeiling),
// the most a design can earn before any skill; the flight's skill checks decide how many of them the player gets.
using System;
using System.Collections.Generic;
using System.Globalization;
using Kestrel.Core.Data;
using Kestrel.Core.Flight;
using Kestrel.Core.Json;
using Kestrel.Core.Vehicle;

namespace Kestrel.Core.Designer
{
    /// <summary>The four fuel tank sizes. Each is a StarterRocket fuel notch (S -20%, M -10%, L base, XL +20%).</summary>
    public enum SimpleTank { S = 0, M = 1, L = 2, XL = 3 }

    public enum SimpleMeterState { Checking, Yes, No }

    /// <summary>Which control changed last (for the "just changed" row label and the rocket callout).</summary>
    public enum SimpleRow { None, Stages, Engine, Tank }

    /// <summary>What a passing flight has least room on.</summary>
    public enum SimpleLimit { None, Fuel, LiftoffPush, AirLoad, GForce }

    /// <summary>What the meter says about the current setting.</summary>
    public sealed class SimpleMeterReading
    {
        public SimpleMeterState State;
        /// <summary>"WILL IT MAKE ORBIT?", "WILL IT HOP?" or "WILL IT ESCAPE?".</summary>
        public string Question = "";
        /// <summary>"YES · 9% spare", "NO · can't lift off", "NO · 600 m/s short", "Checking…".</summary>
        public string Verdict = "";
        /// <summary>One plain line under the bar: why it is NO, or "Reaches 9.9 km/s · needs 9.1".</summary>
        public string Legend = "";
        /// <summary>Right side of the legend: the next star target ("★★ at 2-10% spare") or the stars this design earns.</summary>
        public string StarLine = "";
        /// <summary>The label under the target line ("orbit 200 km").</summary>
        public string TargetLabel = "";
        /// <summary>Bar positions, 0..1 of the track: the reach fill, the need line, and the two-star band.</summary>
        public double Fill, Target, StarLo, StarHi;
        /// <summary>Reach and need, m/s (NaN when the readout cannot compute).</summary>
        public double Reach = double.NaN, Need = double.NaN, Spare = double.NaN, LiftoffPush = double.NaN;
        /// <summary>Stars this design would earn on a clean flight (0 when NO), the design ceiling from SkillStars.DesignCeiling.</summary>
        public int Stars;
        /// <summary>LAUNCH is on only on a YES.</summary>
        public bool LaunchOn => State == SimpleMeterState.Yes;
        /// <summary>Why it is NO, as a StarterVerdict cause or miss, or a Validate block code; null on YES.</summary>
        public string Cause;
        /// <summary>"Too heavy for one Kestrel engine": the one-line problem over the fix button (empty on YES).</summary>
        public string Problem = "";
        /// <summary>On a YES, the one limit this flight comes closest to (<see cref="SimpleDesigner.Tightest"/>), or None.</summary>
        public SimpleLimit Limit;
        /// <summary>True when the push is under the weight: the reason reads "can't lift off".</summary>
        public bool CantLiftOff;
    }

    /// <summary>One small chip under the meter after a change: "Reach +1.4 km/s", "Liftoff push 0.9× weight", "+5k Kc".</summary>
    public sealed class SimpleChip
    {
        public string Text;
        /// <summary>+1 good (green), -1 bad (red), 0 neutral.</summary>
        public int Tone;
        public SimpleChip(string text, int tone) { Text = text; Tone = tone; }
    }

    /// <summary>The one-tap fix: the setting it moves to and its button text ("Use Condor").</summary>
    public sealed class SimpleFix
    {
        public StarterChoice Choice;
        public SimpleRow Row;
        public string Button = "";
    }

    public static class SimpleDesigner
    {
        // ---- copy (one word per concept, the same on the buttons, the help and the rocket labels) ----
        public const string StagesLabel = "STAGES", EngineLabel = "MAIN ENGINE", TankLabel = "FUEL TANK", PayloadLabel = "PAYLOAD";
        public const string JustChanged = " · just changed";
        public const string LaunchText = "LAUNCH", TestFlightText = "Test flight", UndoText = "Undo";
        public const string AdvancedLink = "Advanced: per-stage tuning, strength, flight path ▸";
        public const string CheckingVerdict = "Checking…";
        public const string FooterHint = "Every change shows what it did, in one line, before you fly";
        public const string TooWeak = "✕ too weak", TooWeakNow = "✕ too weak now", FixesIt = "✓ fixes it";
        public const string CustomTank = "Custom tank (set in Advanced)";

        public static readonly IReadOnlyList<int> StageOrder = new[] { 1, 2, 3 };
        public static readonly IReadOnlyList<SimpleTank> TankOrder = new[] { SimpleTank.S, SimpleTank.M, SimpleTank.L, SimpleTank.XL };

        public static string StageTrait(int stages) => stages == 1 ? "Simple, short reach" : stages == 2 ? "Drops empty tanks" : "Long reach, pricey";
        public static string EngineName(MainEngine m) => m == MainEngine.Wren ? "Wren" : m == MainEngine.Condor ? "Condor" : "Kestrel";
        public static string EngineTrait(MainEngine m) => m == MainEngine.Wren ? "Light · gentle push" : m == MainEngine.Condor ? "Big push · thirsty" : "Balanced";
        public static string TankName(SimpleTank t) => t == SimpleTank.S ? "S" : t == SimpleTank.M ? "M" : t == SimpleTank.L ? "L" : "XL";

        /// <summary>Help popovers (an overlay; never a row inserted into the sheet).</summary>
        public static string Help(SimpleRow row)
        {
            switch (row)
            {
                case SimpleRow.Stages: return "Stages drop their empty tanks on the way up, so the rest flies lighter. More stages reach farther but cost more.";
                case SimpleRow.Engine: return "The main engine lifts the whole rocket off the pad. Push must beat weight (over 1×) to leave the pad, and a lot more push can shake or squash it.";
                case SimpleRow.Tank: return "A bigger tank carries more fuel, so more reach, but the rocket is heavier on the pad and costs more.";
            }
            return "";
        }

        /// <summary>The StarterRocket fuel notch for a tank (S 0, M 1, L 2, XL 4).</summary>
        public static int NotchOf(SimpleTank t) => t == SimpleTank.S ? 0 : t == SimpleTank.M ? 1 : t == SimpleTank.L ? 2 : 4;

        /// <summary>The tank a fuel notch shows; false for the +10% notch an older save may hold (shown as a custom tank).</summary>
        public static bool TryTank(int notch, out SimpleTank t)
        {
            switch (notch)
            {
                case 0: t = SimpleTank.S; return true;
                case 1: t = SimpleTank.M; return true;
                case 2: t = SimpleTank.L; return true;
                case 4: t = SimpleTank.XL; return true;
            }
            t = SimpleTank.L;
            return false;
        }

        public static StarterChoice With(StarterChoice c, SimpleTank t) => c.WithFuelNotch(NotchOf(t));

        /// <summary>Every setting one tap away in the Simple rows (the predictor warms these first).</summary>
        public static IEnumerable<StarterChoice> Neighbours(StarterChoice c)
        {
            foreach (var m in StarterRocket.MainOrder) if (m != c.Main) yield return c.WithMain(m);
            foreach (var t in TankOrder) if (NotchOf(t) != c.FuelNotch) yield return With(c, t);
            foreach (var s in StageOrder) if (s != c.Stages) yield return c.WithStages(s);
        }

        // ---- the mission header ----

        public static string Question(CampaignMission m)
        {
            switch (m?.TargetKind)
            {
                case "apogee": return "WILL IT HOP?";
                case "c3": return "WILL IT ESCAPE?";
                default: return "WILL IT MAKE ORBIT?";
            }
        }

        public static string TargetLabel(CampaignMission m)
        {
            if (m == null) return "";
            switch (m.TargetKind)
            {
                case "apogee": return "hop " + Km(m.ApoKm);
                case "circular": return "orbit " + Km(m.ApoKm);
                case "ellipse": return "transfer orbit";
                case "c3": return "escape";
            }
            return "";
        }

        static string Km(double km) => (double.IsNaN(km) ? 0 : Math.Round(km)).ToString("#,0", CultureInfo.InvariantCulture) + " km";

        // ---- the meter ----

        /// <summary>The track's right end, as a multiple of the need: the need line sits at 1 / <see cref="BarSpan"/>.</summary>
        public const double BarSpan = 1.3;

        /// <summary>Read the meter for the current setting. <paramref name="fly"/> false never runs the predictor: an
        /// unchecked setting reads Checking (the panel steps the predictor each frame).</summary>
        public static SimpleMeterReading Read(StarterRocket r, bool fly = false)
        {
            var o = new SimpleMeterReading();
            if (r == null) return o;
            var m = r.Mission;
            o.Question = Question(m);
            o.TargetLabel = TargetLabel(m);
            var chk = r.Check();
            Bar(o, chk);
            if (chk.Blocked)
            {
                o.State = SimpleMeterState.No;
                o.Cause = chk.BlockCode ?? "blocked";
                o.CantLiftOff = chk.BlockCode == "twr-low";
                o.Verdict = o.CantLiftOff ? "NO · can't lift off" : chk.BlockCode == "over-budget" ? "NO · over budget" : chk.BlockCode == "payload-doesnt-fit" ? "NO · cargo doesn't fit" : "NO · can't be built";
                o.Legend = o.CantLiftOff ? ReachText(o) + "…but the push is less than the weight" : (chk.BlockReason ?? "");
                o.Problem = o.CantLiftOff ? "Too heavy for " + EngineCount(r) + " " + EngineName(r.Main) + " engine" + (EngineCountN(r) == 1 ? "" : "s") : (chk.BlockReason ?? "");
                return o;
            }
            StarterVerdict v;
            if (fly) v = r.Verdict();
            else if (!r.TryVerdict(out v)) { o.State = SimpleMeterState.Checking; o.Verdict = CheckingVerdict; o.Legend = ReachLegend(o); o.StarLine = StarTarget(); return o; }
            if (v == null) { o.State = SimpleMeterState.No; o.Verdict = "NO · can't be built"; return o; }
            if (v.Passes || v.Chance)
            {
                o.State = SimpleMeterState.Yes;
                double spare = !double.IsNaN(o.Spare) ? o.Spare : 0;
                int pct = (int)Math.Round(spare * 100);
                o.Verdict = pct >= 1 ? "YES · " + pct.ToString(CultureInfo.InvariantCulture) + "% spare" : "YES · just makes it";
                o.Stars = PredictStars(r, v);
                o.Limit = Tightest(o, v, m);
                o.Legend = o.Limit == SimpleLimit.None ? ReachLegend(o) : TightLine(o, v);
                o.StarLine = "Up to " + Stars(o.Stars) + (o.Stars < 3 ? "  ·  " + StarTarget() : "");
                return o;
            }
            o.State = SimpleMeterState.No;
            o.Cause = v.Cause ?? v.Miss ?? "goal";
            o.Verdict = "NO · " + NoWords(o);
            o.Legend = o.Problem = Reason(o.Cause);
            // On a Daily the campaign's winning rocket can fail, so say which weather the test flight met.
            string wind = r.DailyWindLine;
            if (wind.Length > 0) o.Legend = "Test-flown in today's wind: " + wind + " at the pad";
            o.StarLine = StarTarget();
            return o;
        }

        static void Bar(SimpleMeterReading o, StarterCheck chk)
        {
            if (chk == null || !chk.HasNumbers && !chk.Blocked) { o.Target = 1 / BarSpan; return; }
            o.Reach = chk.DeltaV; o.Need = chk.Required; o.LiftoffPush = chk.LiftoffTwr;
            o.Spare = chk.Required > 1 ? chk.DeltaV / chk.Required - 1 : double.NaN;
            o.Target = 1 / BarSpan;
            o.Fill = chk.Required > 1 && !double.IsNaN(chk.DeltaV) ? Clamp01(chk.DeltaV / (chk.Required * BarSpan)) : 0;
            // Stars no longer depend on delta-v margin (SkillStars), so the bar carries no star band; the star line says it.
            o.StarLo = o.StarHi = 0;
        }

        /// <summary>Room left, as a share, for a fully comfortable push off the pad: 1.4x weight or more.</summary>
        const double EasyPush = 0.4;

        /// <summary>
        /// The limit a passing flight comes closest to. Room is 1 minus the share used for air load and g (from the predictor's
        /// own flight), the spare speed, and how far the liftoff push is over the weight. A hop's spare is left out: a hop
        /// aims at a height, so "0% spare" there is on target, not close to failing.
        /// </summary>
        public static SimpleLimit Tightest(SimpleMeterReading o, StarterVerdict v, CampaignMission m)
        {
            var best = SimpleLimit.None;
            double least = double.PositiveInfinity;
            void Consider(SimpleLimit limit, double room)
            {
                if (double.IsNaN(room) || room >= least) return;
                least = room;
                best = limit;
            }
            if (v == null || o == null) return best;
            Consider(SimpleLimit.AirLoad, 1 - v.AirLoadShare);
            Consider(SimpleLimit.GForce, 1 - v.GShare);
            if (m == null || m.TargetKind != "apogee") Consider(SimpleLimit.Fuel, o.Spare);
            if (o.LiftoffPush < 1 + EasyPush) Consider(SimpleLimit.LiftoffPush, o.LiftoffPush - 1);
            return best;
        }

        static string TightLine(SimpleMeterReading o, StarterVerdict v)
        {
            var inv = CultureInfo.InvariantCulture;
            // Shares round down: a passing flight never reads 100% of a limit.
            string Share(double x) => Math.Floor(x * 100).ToString("0", inv) + "% of max";
            switch (o.Limit)
            {
                case SimpleLimit.AirLoad: return "Tightest: air load, " + Share(v.AirLoadShare);
                case SimpleLimit.GForce: return "Tightest: g-force, " + Share(v.GShare);
                case SimpleLimit.LiftoffPush: return "Tightest: push, " + (Math.Floor(o.LiftoffPush * 100) / 100).ToString("0.00", inv) + "× weight";
                case SimpleLimit.Fuel: return "Tightest: fuel, " + Math.Round(o.Spare * 100).ToString("0", inv) + "% spare";
            }
            return "";
        }

        static double Clamp01(double v) => double.IsNaN(v) ? 0 : Math.Max(0, Math.Min(1, v));

        static string ReachText(SimpleMeterReading o) => double.IsNaN(o.Reach) ? "" : "Fuel would reach " + KmS(o.Reach) + "…";
        static string ReachLegend(SimpleMeterReading o) => double.IsNaN(o.Reach) || double.IsNaN(o.Need) ? "" : "Reaches " + KmS(o.Reach) + " · needs " + KmS(o.Need, false);

        public static string KmS(double mps, bool unit = true)
            => (mps / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + (unit ? " km/s" : "");

        static string NoWords(SimpleMeterReading o)
        {
            switch (o.Cause)
            {
                case StarterVerdict.Short:
                case StarterVerdict.Low:
                    if (!double.IsNaN(o.Reach) && !double.IsNaN(o.Need) && o.Reach < o.Need)
                        return Math.Round((o.Need - o.Reach) / 100.0) * 100 + " m/s short";
                    return "falls short";
                case StarterVerdict.High: return "flies too high";
                case StarterVerdict.Orbit:
                case StarterVerdict.Shape: return "misses the orbit";
                case StarterVerdict.Pad: return "can't lift off";
                case StarterVerdict.OverG: return "squashes the cargo";
                case StarterVerdict.Landing:
                case StarterVerdict.BoosterLanding: return "can't land";
                case StarterVerdict.Fit: return "cargo doesn't fit";
                case StarterVerdict.Goal: return "misses a mission rule";
                case StarterVerdict.Separation: return "stages collide";
            }
            return "breaks up";
        }

        /// <summary>The cause's plain kid sentence (data/starter-readiness.json), without the "Try …" tail.</summary>
        public static string Reason(string cause)
        {
            switch (cause)
            {
                case StarterVerdict.High: return "It flies past the target. A smaller tank or a lighter engine lands it in the band.";
                case StarterVerdict.Low: return "It doesn't get high enough. It needs more reach.";
                case StarterVerdict.Shape: return "Right height, wrong shape of orbit.";
                case StarterVerdict.Goal: return "It gets there but misses one of the mission's rules.";
            }
            var copy = StarterReadinessCopy.Current;
            if (copy.Causes.TryGetValue(cause ?? "", out var c) && !string.IsNullOrEmpty(c.Kid)) return c.Kid;
            return "The test flight doesn't make it.";
        }

        static int EngineCountN(StarterRocket r)
        {
            var st = r.BuildDesign().Arr("stages");
            return st != null && st.Count > 0 && st[0] is JsonObject s ? Math.Max(1, (int)s.Num("engineCount")) : 1;
        }

        static string EngineCount(StarterRocket r)
        {
            int n = EngineCountN(r);
            return n == 1 ? "one" : n.ToString(CultureInfo.InvariantCulture);
        }

        // ---- stars (one source: SkillStars) ----

        /// <summary>The most stars this design can earn (SkillStars.DesignCeiling): 3 with the fuel target to spare (or on a
        /// hop), else 2. The flight's skill checks (stage taps, max-Q throttle, calls, landing) decide the rest.</summary>
        public static int PredictStars(StarterRocket r, StarterVerdict v)
        {
            if (r == null || v == null) return 0;
            var m = r.Mission;
            bool hop = m != null && m.TargetKind == "apogee";
            return SkillStars.DesignCeiling(v.Passes || v.Chance, v.FuelSpare, hop);
        }

        public static string Stars(int n) => n <= 0 ? "" : new string('★', Math.Min(3, n)) + new string('☆', Math.Max(0, 3 - n));

        /// <summary>The fuel target for the third star, from the constant the result card reads (SkillStars.FuelSpareTarget).</summary>
        public static string StarTarget()
            => "★★★ with " + Pct(SkillStars.FuelSpareTarget) + " fuel to spare";

        static string Pct(double f) => Math.Round(f * 100).ToString(CultureInfo.InvariantCulture) + "%";

        // ---- the change chips ----

        /// <summary>Chips for a change from <paramref name="before"/> to the current setting: reach, liftoff push vs
        /// weight, and cost. Empty when nothing changed or the readout cannot compute.</summary>
        public static List<SimpleChip> Chips(StarterRocket r, StarterChoice before)
        {
            var list = new List<SimpleChip>(3);
            if (r == null || before.Equals(r.Choice)) return list;
            var now = r.Check();
            var was = StarterRocket.CheckDesign(r.Catalog, r.BuildDesign(before), r.Mission);
            double dv = now.DeltaV - was.DeltaV;
            if (!double.IsNaN(dv) && Math.Abs(dv) >= 50)
                list.Add(new SimpleChip("Reach " + (dv > 0 ? "+" : "−") + KmS(Math.Abs(dv)), dv > 0 ? 1 : -1));
            double twr = now.LiftoffTwr;
            if (!double.IsNaN(twr) && twr > 0 && Math.Abs(twr - was.LiftoffTwr) >= 0.02)
            {
                bool weak = twr < MinPush;
                list.Add(new SimpleChip("Liftoff push " + twr.ToString("0.0", CultureInfo.InvariantCulture) + "× weight" + (weak ? " (needs " + MinPush.ToString("0.0", CultureInfo.InvariantCulture) + "×)" : ""), weak ? -1 : 0));
            }
            double dc = Cost(r, r.Choice) - Cost(r, before);
            if (Math.Abs(dc) >= 50) list.Add(new SimpleChip((dc > 0 ? "+" : "−") + KcShort(Math.Abs(dc)), 0));
            return list;
        }

        /// <summary>
        /// A YES is about the design. An engine can still quit by chance, and the predictor does not roll that, so the
        /// designer says how likely one is to end the flight: "Fatal engine fault: 1 in 11". Null when not a YES, or rarer than 1 in 100.
        /// </summary>
        public static SimpleChip OddsChip(StarterRocket r, SimpleMeterReading o)
        {
            if (r == null || o == null || o.State != SimpleMeterState.Yes) return null;
            var d = Design.FromJson(r.BuildDesign());
            double odds = FailureMonitor.EngineLossOdds(r.Catalog, d);
            if (!(odds >= 0.01)) return null;
            return new SimpleChip("Fatal engine fault: 1 in " + Math.Round(1 / odds).ToString("0", CultureInfo.InvariantCulture), 0);
        }

        /// <summary>The liftoff push the chips and the help ask for: over 1.2× clears the tower briskly.</summary>
        public const double MinPush = 1.2;

        public static double Cost(StarterRocket r, StarterChoice c)
        {
            try { return StarterManufacturing.CostKc(r.Catalog, r.BuildDesign(c)); }
            catch (Exception) { return double.NaN; }
        }

        /// <summary>"9k Kc", "31k Kc", "1.2M Kc": the one currency (HomeRecord.Kc), in whole thousands on a card.</summary>
        public static string KcShort(double kc)
        {
            if (double.IsNaN(kc)) return "? Kc";
            var ci = CultureInfo.InvariantCulture;
            double a = Math.Abs(kc);
            if (a >= 1e6) return (kc / 1e6).ToString("0.#", ci) + "M Kc";
            if (a >= 1e3) return Math.Round(kc / 1e3).ToString("0", ci) + "k Kc";
            return Math.Round(kc).ToString("0", ci) + " Kc";
        }

        // ---- option notes and the one-tap fix ----

        /// <summary>The note under an option while the current setting is NO: "✓ fixes it · +6k" when the predictor
        /// passes that setting, "✕ too weak" when its push cannot lift the rocket, else null (the trait shows).</summary>
        public static string Note(StarterRocket r, StarterChoice option, SimpleMeterReading now)
        {
            if (r == null || now == null || now.State != SimpleMeterState.No) return null;
            bool current = option.Equals(r.Choice);
            var chk = StarterRocket.CheckDesign(r.Catalog, r.BuildDesign(option), r.Mission);
            bool weak = chk.Blocked && chk.BlockCode == "twr-low" || chk.HasNumbers && chk.LiftoffTwr <= 1.0;
            if (weak) return current ? TooWeakNow : TooWeak;
            if (current) return null;
            if (Passes(r, option))
            {
                double dc = Cost(r, option) - Cost(r, r.Choice);
                string cost = Math.Abs(dc) >= 500 ? " · " + (dc > 0 ? "+" : "−") + KcShort(Math.Abs(dc)).Replace(" Kc", "") : "";
                return FixesIt + cost;
            }
            return null;
        }

        /// <summary>True when the predictor's cached verdict for <paramref name="c"/> passes (never flies).</summary>
        public static bool Passes(StarterRocket r, StarterChoice c) => r.TryVerdictFor(c, out var v) && v != null && (v.Passes || v.Chance);

        /// <summary>The one-tap fix for a NO: a passing setting one tap away, from the predictor's cache, in the row that
        /// names the problem first (engine for can't lift off, tank and stages for short, the lighter choice for a
        /// break-up), cheapest first. Null when none is known yet.</summary>
        public static SimpleFix Fix(StarterRocket r, SimpleMeterReading now)
        {
            if (r == null || now == null || now.State != SimpleMeterState.No) return null;
            var c = r.Choice;
            SimpleFix best = null; double bestRank = double.MaxValue;
            foreach (var row in RowOrder(now))
            {
                int rowRank = Array.IndexOf(RowOrder(now), row);
                foreach (var opt in Options(c, row))
                {
                    if (opt.Equals(c) || !Passes(r, opt)) continue;
                    double rank = rowRank * 1e9 + Cost(r, opt);
                    if (rank < bestRank) { bestRank = rank; best = new SimpleFix { Choice = opt, Row = row, Button = FixButton(opt, row) }; }
                }
            }
            return best;
        }

        static SimpleRow[] RowOrder(SimpleMeterReading now)
        {
            if (now.CantLiftOff || now.Cause == StarterVerdict.Pad) return new[] { SimpleRow.Engine, SimpleRow.Tank, SimpleRow.Stages };
            if (now.Cause == StarterVerdict.Short || now.Cause == StarterVerdict.Low || now.Cause == StarterVerdict.Landing || now.Cause == StarterVerdict.BoosterLanding)
                return new[] { SimpleRow.Tank, SimpleRow.Stages, SimpleRow.Engine };
            return new[] { SimpleRow.Engine, SimpleRow.Tank, SimpleRow.Stages };
        }

        public static IEnumerable<StarterChoice> Options(StarterChoice c, SimpleRow row)
        {
            switch (row)
            {
                case SimpleRow.Engine: foreach (var m in StarterRocket.MainOrder) yield return c.WithMain(m); break;
                case SimpleRow.Tank: foreach (var t in TankOrder) yield return With(c, t); break;
                case SimpleRow.Stages: foreach (var s in StageOrder) yield return c.WithStages(s); break;
            }
        }

        public static string FixButton(StarterChoice to, SimpleRow row)
        {
            switch (row)
            {
                case SimpleRow.Engine: return "Use " + EngineName(to.Main);
                case SimpleRow.Tank: return TryTank(to.FuelNotch, out var t) ? "Use " + TankName(t) + " tank" : "Change tank";
                case SimpleRow.Stages: return "Use " + to.Stages + (to.Stages == 1 ? " stage" : " stages");
            }
            return "Fix it";
        }

        // ---- the rocket picture ----

        /// <summary>One drawn stage of the big rocket, bottom first: its relative height and its label.</summary>
        public struct RocketPart
        {
            public string Label;
            public double Height;
            public bool Payload;
        }

        /// <summary>The big rocket, bottom (stage 1) first, then the payload: tank heights in proportion to their propellant
        /// (square root, so a small upper stage still reads), labels "Stage 1 · Kestrel · L tank" and "Weather sat · 300 kg".</summary>
        public static List<RocketPart> Picture(StarterRocket r)
        {
            var list = new List<RocketPart>();
            if (r == null) return list;
            var d = r.BuildDesign();
            var st = d.Arr("stages");
            string tank = TryTank(r.FuelNotch, out var t) ? TankName(t) + " tank" : "custom tank";
            double maxProp = 1;
            if (st != null) foreach (var o in st) if (o is JsonObject s) maxProp = Math.Max(maxProp, s.Num("propMass"));
            if (st != null)
                for (int i = 0; i < st.Count; i++)
                {
                    if (!(st[i] is JsonObject s)) continue;
                    string eng = i == 0 ? EngineName(r.Main) : (s.Str("propellant") == "hydrolox" ? "hydrogen engine" : "upper engine");
                    list.Add(new RocketPart { Label = "Stage " + (i + 1) + " · " + eng + " · " + tank, Height = 0.35 + 0.65 * Math.Sqrt(Math.Max(0, s.Num("propMass")) / maxProp) });
                }
            var m = r.Mission;
            string pay = m != null ? (string.IsNullOrEmpty(m.PayloadName) ? "Payload" : m.PayloadName) + " · " + Mass(m.MassKg) : "Payload";
            list.Add(new RocketPart { Label = pay, Height = 0.3, Payload = true });
            return list;
        }

        /// <summary>The callout beside the changed part: "XL tank · +38 t of fuel", "Condor · 1.6× push".</summary>
        public static string Callout(StarterRocket r, StarterChoice before, SimpleRow row)
        {
            if (r == null || row == SimpleRow.None || before.Equals(r.Choice)) return "";
            switch (row)
            {
                case SimpleRow.Tank:
                {
                    double was = Prop(r.BuildDesign(before)), now = Prop(r.BuildDesign());
                    string name = TryTank(r.FuelNotch, out var t) ? TankName(t) + " tank" : "Tank";
                    double dt = (now - was) / 1000.0;
                    return name + " · " + (dt >= 0 ? "+" : "−") + Math.Abs(Math.Round(dt)).ToString("0", CultureInfo.InvariantCulture) + " t of fuel";
                }
                case SimpleRow.Engine:
                {
                    var c = r.Check();
                    return EngineName(r.Main) + (c.HasNumbers ? " · push " + c.LiftoffTwr.ToString("0.0", CultureInfo.InvariantCulture) + "× weight" : "");
                }
                case SimpleRow.Stages: return r.Stages + (r.Stages == 1 ? " stage" : " stages") + " · " + StageTrait(r.Stages).ToLowerInvariant();
            }
            return "";
        }

        static double Prop(JsonObject d)
        {
            double sum = 0;
            var st = d?.Arr("stages");
            if (st != null) foreach (var o in st) if (o is JsonObject s) sum += s.Num("propMass");
            return sum;
        }

        static string Mass(double kg)
        {
            var ci = CultureInfo.InvariantCulture;
            if (kg >= 1000) return (kg / 1000.0).ToString(kg >= 10000 ? "0" : "0.#", ci) + " t";
            return Math.Round(kg).ToString("0", ci) + " kg";
        }

        // ---- Advanced ----

        /// <summary>Per-stage reach (vacuum delta-v, m/s), bottom first, from the existing readout.</summary>
        public static List<double> StageReach(StarterRocket r)
        {
            var list = new List<double>();
            if (r == null) return list;
            try
            {
                var q = Readout.Quick(r.Catalog, r.BuildDesign());
                foreach (var s in q.stages) list.Add(s.deltaV);
            }
            catch (Exception) { }
            return list;
        }

        public static string StrengthName(StarterBuild b) => b == StarterBuild.Shop ? "Light" : b == StarterBuild.Flight ? "Thick" : "Standard";
        public static string StrengthWhy(StarterBuild b) => b == StarterBuild.Shop ? "Thinner walls: lighter and cheaper, but they give way sooner at max-Q."
            : b == StarterBuild.Flight ? "Thicker walls survive max-Q and heavy loads but weigh more and cost more."
            : "Standard walls: the mission's own rocket.";

        /// <summary>The flight path line (read-only: DECISIONS #97, no pitch-kick lever for the player).</summary>
        public static string FlightPath(StarterRocket r)
        {
            var d = r?.BuildDesign();
            var g = d?.Obj("guidance");
            bool computer = d?.Obj("avionics")?.Bool("guidanceComputer") ?? false;
            string turn = g != null && g.ContainsKey("pitchKickAlt") ? "Turn starts at " + (g.Num("pitchKickAlt") / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " km"
                : g != null && g.ContainsKey("pitchKickDeg") ? "Tips " + g.Num("pitchKickDeg").ToString("0.#", CultureInfo.InvariantCulture) + "° once it's moving" : "Tips over once it's moving";
            return turn + (computer ? " · flight computer on" : "");
        }

        public static readonly IReadOnlyList<KeyValuePair<string, string>> Glossary = new[]
        {
            new KeyValuePair<string, string>("delta-v", "\"Reach\" is delta-v: how much speed the fuel can add. Orbit needs about 9 km/s once air and gravity take their share."),
            new KeyValuePair<string, string>("TWR / push", "Liftoff push is thrust divided by weight. Over 1× it leaves the pad; over 1.2× it clears the tower briskly."),
            new KeyValuePair<string, string>("max-Q", "Max-Q is the moment the air pushes hardest on the rocket. The flight computer throttles down through it."),
            new KeyValuePair<string, string>("staging", "Staging drops an empty stage so the rest of the rocket flies lighter."),
        };
    }
}
