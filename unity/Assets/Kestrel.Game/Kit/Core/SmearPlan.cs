// B8 (docs/graphics-keywords.md): per-object motion blur for flying debris, engine-free. A fast piece gets a few soft copies
// along the path it really took, so nothing else in the frame blurs and there is no full-screen pass.
using System;

namespace Kestrel.Kit
{
    public static class SmearPlan
    {
        /// <summary>Seconds of travel in the smear: longer than a film shutter, because the chase camera is far away.</summary>
        public const float Shutter = 0.12f;
        public const int Copies = 8;
        /// <summary>Only this many explosion fragments smear, so a blast adds a bounded number of draws.</summary>
        public const int FragmentCap = 24;
        public const float SlowMps = 5f, FastMps = 12f;
        /// <summary>Gap between copies, as a share of the piece's thickness. Under 1, so they always overlap.</summary>
        public const float MaxGap = 0.7f;

        public static bool Runs(bool enabled, int quality, bool reduceMotion) => enabled && quality >= 2 && !reduceMotion;

        /// <summary>0 for a slow piece, 1 for a fast one, with no step between.</summary>
        public static float Weight(float speed)
        {
            if (!(speed > SlowMps)) return 0f;
            float t = Math.Min(1f, (speed - SlowMps) / (FastMps - SlowMps));
            return t * t * (3f - 2f * t);
        }

        /// <summary>Speed of the fastest point: the piece's own motion plus its tumbling end.</summary>
        public static float TipSpeed(float speed, float spin, float length) => speed + Math.Abs(spin) * length * 0.5f;

        /// <summary>Seconds to look back, shortened when the copies would otherwise come apart.</summary>
        public static float LookBack(float tipSpeed, float thickness) =>
            tipSpeed <= 0.01f ? 0f : Math.Min(Shutter, Copies * MaxGap * Math.Max(0f, thickness) / tipSpeed);
    }
}
