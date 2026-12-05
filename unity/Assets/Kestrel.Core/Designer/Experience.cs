// Designer layers. Simple is the default. Standard unlocks after the first orbit.
// Engineer is a Settings toggle and is available before that orbit.
using System.Collections.Generic;
using Kestrel.Core.Flight;

namespace Kestrel.Core.Designer
{
    public static class Experience
    {
        public const string KidSchema = "Some of these numbers are outside what the shop can build. Try Make it fly, or turn on Engineer in Settings to see the details.";
        public const string Ready = "This design is ready to fly.";

        public static string[] Available(int orbitsCompleted, bool engineerEnabled)
        {
            var layers = new List<string> { "simple" };
            if (orbitsCompleted >= 1) layers.Add("standard");
            if (engineerEnabled) layers.Add("engineer");
            return layers.ToArray();
        }

        public static (string layer, string locked) Resolve(int orbitsCompleted, bool engineerEnabled, string layer)
        {
            int orbits = orbitsCompleted > 0 ? orbitsCompleted : 0;
            string want = string.IsNullOrEmpty(layer) ? "simple" : layer;
            string locked = null;
            if (want == "engineer" && !engineerEnabled)
            {
                locked = "engineer-toggle";
                want = orbits >= 1 ? "standard" : "simple";
            }
            if (want == "standard" && orbits < 1)
            {
                locked = "first-orbit";
                want = "simple";
            }
            return (want, locked);
        }

        public static Presented Present(EngineeringReport report, string layer)
        {
            var blocks = Clone(report.blocks);
            var warnings = Clone(report.warnings);
            var shown = blocks;
            if (layer != "engineer")
            {
                var nonSchema = blocks.FindAll(b => b.code != "schema");
                if (nonSchema.Count == 0 && blocks.Count > 0)
                    shown = new List<Issue> { new Issue { code = "schema", tab = "stages", msg = KidSchema } };
                else shown = nonSchema;
            }
            LaunchGateResult stop = null;
            if (layer == "simple")
            {
                // B-10: Simple hides warnings, but must not say "ready to fly" over a flight that will fail. The launch gate
                // already knows (no fit, Δv short of the goal unless the hop reaches its apogee, a deterministic red
                // prediction minus a tumble the gimbal holds), so its soft block is Simple's one plain stop. It reads the
                // report's own readout, so a stale or missing ascent is "Checking", not a stop. Launch stays enabled.
                // Seeded random events are not certain, so the gate judges a copy of the readout without them.
                var gate = LaunchGate.Evaluate(report, WithoutSeeded(report.readout));
                if (gate.state == LaunchGateState.Blocked && !gate.hard) stop = gate;
                warnings = new List<Issue>();
                if (stop != null)
                    warnings.Add(new Issue { code = stop.code ?? "stop", tab = stop.tab ?? "stages", msg = stop.reason, kid = stop.reason });
            }
            if (layer != "engineer") warnings.RemoveAll(w => w.code == "engine-out");
            if (layer != "engineer") { ApplyKid(shown); ApplyKid(warnings); }
            string next = shown.Count > 0 ? shown[0].msg : warnings.Count > 0 ? warnings[0].msg : Ready;
            return new Presented
            {
                layer = layer, ok = report.ok, blocks = shown, warnings = warnings, next = next, stop = stop != null,
                showTune = layer == "engineer", showSchemaText = layer == "engineer", makeItFly = true,
            };
        }

        static QuickReadout WithoutSeeded(QuickReadout r)
        {
            if (r == null) return null;
            var o = r.ShallowCopy();
            // An overpressure row under the pressure cap (margin >= 0) is red only for the random hazard.
            o.risks = r.risks?.FindAll(x => x == null || !Seeded(x.kind, x.margin >= 0));
            var f = r.predictedFailure;
            // A separation collision is seeded only when the staging jitter scaled the push; a nominal one (or one with
            // random events off) is a certain failure. A leg collapse is seeded only when the recovery gust alone pushed
            // the sink over the leg limit; a nominal collapse is a certain failure.
            if (f != null && SeededFailure(f)) o.predictedFailure = null;
            return o;
        }

        static bool SeededFailure(FailureEvent f) =>
            f.kind == "separation-collision" ? f.jittered
            : f.kind == "leg-collapse" ? f.gusted
            : Seeded(f.kind, f.cause == "hazard");

        static bool Seeded(string kind, bool hazardOnly) =>
            kind == "engine-out" || kind == "bad-mixture"
            || (kind == "engine-overpressure" && hazardOnly);

        static List<Issue> Clone(List<Issue> src)
        {
            var o = new List<Issue>();
            if (src == null) return o;
            foreach (var x in src) o.Add(new Issue { code = x.code, tab = x.tab, msg = x.msg, kid = x.kid, index = x.index });
            return o;
        }

        static void ApplyKid(List<Issue> list)
        {
            if (list == null) return;
            for (int i = 0; i < list.Count; i++)
                if (!string.IsNullOrEmpty(list[i].kid)) list[i].msg = list[i].kid;
        }
    }

    public sealed class Presented
    {
        public string layer, next;
        public bool ok, showTune, showSchemaText, makeItFly;
        /// <summary>Simple only: <see cref="next"/> is a stop (the flight will fail), not Ready (B-10).</summary>
        public bool stop;
        public List<Issue> blocks, warnings;
    }
}
