// Designer layers. Simple is the default. Standard unlocks after the first orbit.
// Engineer is a Settings toggle and is available before that orbit.
using System.Collections.Generic;

namespace Kestrel.Core.Designer
{
    public static class Experience
    {
        public const string KidSchema = "Some of these numbers are outside what the shop can build. Try Make it fly, or turn on Engineer in Settings to see the details.";
        public const string Ready = "This design is ready to fly.";
        /// <summary>Simple's stop for Δv short of the goal (the stepper's dv-margin red line).</summary>
        public const string ShortStop = "Not enough speed for this trip. Add fuel, or lighten the cargo.";
        /// <summary>Fallback when a stop has no kid text.</summary>
        public const string PlainStop = "This rocket won't make it yet. Turn on Engineer in Settings to see why, or try Make it fly.";

        /// <summary>A warning that means the flight will fail for certain: a red predicted failure (<c>risk-*</c>), base
        /// heating with no heat shield, or Δv short of the goal. Audit B-10.</summary>
        public static bool StopsFlight(Issue w)
            => w != null && (w.stop || (w.code != null && (w.code.StartsWith("risk-") || w.code == "base-heat")));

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
            Issue stop = null;
            if (layer == "simple")
            {
                // B-10: Simple hides warnings, but never says "ready to fly" over a flight that will fail. It shows one
                // plain-language stop instead. Launch stays enabled (warnings never disable it).
                stop = warnings.Find(StopsFlight);
                warnings = new List<Issue>();
                if (stop != null)
                {
                    if (string.IsNullOrEmpty(stop.kid)) stop.kid = stop.code == "dv-margin" ? ShortStop : PlainStop;
                    warnings.Add(stop);
                }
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

        static List<Issue> Clone(List<Issue> src)
        {
            var o = new List<Issue>();
            if (src == null) return o;
            foreach (var x in src) o.Add(new Issue { code = x.code, tab = x.tab, msg = x.msg, kid = x.kid, field = x.field, index = x.index, stop = x.stop });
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
        /// <summary>Simple only: a warning says the flight will fail, so <see cref="next"/> is a stop, not Ready (B-10).</summary>
        public bool stop;
        public List<Issue> blocks, warnings;
    }
}
