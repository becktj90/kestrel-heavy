// B6 (docs/graphics-keywords.md): short cinematic swings of the ascent's Auto chase camera, engine-free. A swing only moves where
// the chase stands: SliceApp aims it, keeps the nose under the HUD and keeps it off the ground afterwards, as on any frame.
// It always comes back to zero by itself, and lets go early when the player takes the camera.
using System;

namespace Kestrel.Kit
{
    public struct SwingPose
    {
        /// <summary>Degrees round the rocket; share of the chase distance to add (negative = closer); rocket heights to drop.</summary>
        public float YawDeg, Dolly, Drop;
        public bool IsZero => YawDeg == 0f && Dolly == 0f && Drop == 0f;
    }

    public enum SwingBeat { None = 0, Liftoff = 1, MaxQ = 2, Staging = 3, Space = 4 }

    public sealed class CameraSwing
    {
        /// <summary>The whole feature's switch.</summary>
        public static bool Enabled = true;

        public const float MaxYawDeg = 50f, MaxCloser = 0.35f, MaxSeconds = 7f, LetGoSeconds = 0.35f;
        public const double KarmanM = 100000;
        const float RampIn = 0.3f, RampOut = 0.45f;

        SwingBeat _beat; float _age, _weight = 1f; SwingPose _from; double _lastAltitude = double.NaN;

        public SwingBeat Beat => _beat;
        public SwingPose Pose { get; private set; }

        /// <summary>Where a beat swings to, and for how long.</summary>
        public static (SwingPose pose, float seconds) Shot(SwingBeat b)
        {
            switch (b)
            {
                case SwingBeat.Liftoff: return (new SwingPose { YawDeg = 28f, Dolly = -0.32f, Drop = 0.45f }, 6f);   // low by the pad, looking up
                case SwingBeat.MaxQ: return (new SwingPose { YawDeg = -34f, Dolly = -0.28f, Drop = 0.25f }, 5f);
                case SwingBeat.Staging: return (new SwingPose { YawDeg = 40f, Dolly = -0.2f, Drop = 0.35f }, 5f);
                case SwingBeat.Space: return (new SwingPose { YawDeg = -48f, Dolly = 0.3f, Drop = -0.5f }, 7f);   // wide and high: black sky over the limb
                default: return (default, 0f);
            }
        }

        public void Reset() { _beat = SwingBeat.None; _age = 0f; _weight = 1f; _from = default; Pose = default; _lastAltitude = double.NaN; }

        /// <summary>Starts a swing. A later beat takes over from wherever the last one is, with no jump.</summary>
        public void Trigger(SwingBeat b)
        {
            if (!Enabled || b == SwingBeat.None) return;
            _from = Pose; _beat = b; _age = 0f; _weight = 1f;
        }

        /// <summary>
        /// One frame. <paramref name="dt"/> is 0 while the flight is held or paused, so a swing waits with it.
        /// <paramref name="blocked"/>: the player is looking around, picked another view, or the shot is framed by something else.
        /// </summary>
        public SwingPose Step(float dt, double altitudeM, bool blocked, bool reduceMotion)
        {
            if (!Enabled || reduceMotion) { double keep = altitudeM; Reset(); _lastAltitude = keep; return Pose; }
            if (_lastAltitude < KarmanM && altitudeM >= KarmanM) Trigger(SwingBeat.Space);
            _lastAltitude = altitudeM;
            if (_beat == SwingBeat.None) return Pose = default;
            if (float.IsNaN(dt) || dt < 0f) dt = 0f;
            if (dt > 0.1f) dt = 0.1f;
            _age += dt;
            if (blocked) _weight = Math.Max(0f, _weight - Math.Max(dt, 1f / 120f) / LetGoSeconds);
            var (shot, seconds) = Shot(_beat);
            if (_age >= seconds || _weight <= 0f) { _beat = SwingBeat.None; _from = default; return Pose = default; }
            float x = _age / seconds, handover = 1f - Ease(x / RampIn);
            float w = Ease(x / RampIn) * Ease((1f - x) / RampOut);
            return Pose = new SwingPose
            {
                YawDeg = (shot.YawDeg * w + _from.YawDeg * handover) * _weight,
                Dolly = (shot.Dolly * w + _from.Dolly * handover) * _weight,
                Drop = (shot.Drop * w + _from.Drop * handover) * _weight,
            };
        }

        static float Ease(float t) { t = Math.Max(0f, Math.Min(1f, t)); return t * t * (3f - 2f * t); }
    }
}
