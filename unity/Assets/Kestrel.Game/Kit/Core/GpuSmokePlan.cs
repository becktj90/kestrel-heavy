// B3 (docs/graphics-keywords.md): the numbers behind GpuSmoke, engine-free. KH_GpuSmoke.shader's vertex stage runs the same
// maths: a particle is a pure function of time and its seeds, so nothing is simulated on the CPU and a whole effect is one draw.
using System;

namespace Kestrel.Kit
{
    public static class GpuSmokePlan
    {
        /// <summary>Hard caps by quality level (Low, Medium, High, Ultra). The launch smoke replaces the CPU ground cloud one for
        /// one, so its caps are that cloud's own share of the particle budget. Low keeps the CPU cloud and draws no puff.</summary>
        public static readonly int[] LaunchCaps = { 0, 160, 320, 600 };
        public static readonly int[] StagingCaps = { 0, 24, 48, 72 };

        public const float LaunchLife = 6f, StagingLife = 1.8f;

        public static int Cap(int[] caps, int level) => caps[level < 0 ? 0 : level >= caps.Length ? caps.Length - 1 : level];

        /// <summary>Age 0..1 of the particle with this seed at <paramref name="t"/> seconds, or -1 when it is not alive.
        /// Each particle is reborn every <paramref name="life"/> seconds while the source runs (until <paramref name="stop"/>).</summary>
        public static float Age(float t, float phase, float life, float stop)
        {
            float cycle = (float)Math.Floor(t / life - phase);
            float birth = (cycle + phase) * life;
            if (cycle < 0f || birth > stop) return -1f;
            return (t - birth) / life;
        }

        /// <summary>Share of the full reach covered at an age: a hard shove that drags to a stop.</summary>
        public static float Travel(float age) => (1f - (float)Math.Exp(-3f * age)) / (1f - (float)Math.Exp(-3f));

        /// <summary>Nothing is left after this long, so the renderer can switch off.</summary>
        public static bool Finished(float t, float life, float stop) => t > stop + life;
    }
}
