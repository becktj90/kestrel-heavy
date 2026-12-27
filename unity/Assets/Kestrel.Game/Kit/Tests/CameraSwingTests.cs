using System;
using NUnit.Framework;

namespace Kestrel.Kit.Tests
{
    public class CameraSwingTests
    {
        const float Dt = 1f / 60f;
        static readonly SwingBeat[] All = { SwingBeat.Liftoff, SwingBeat.MaxQ, SwingBeat.Staging, SwingBeat.Space };

        static SwingPose Run(CameraSwing s, float seconds, bool blocked = false, Action<SwingPose> each = null)
        {
            var p = s.Pose;
            for (float t = 0; t < seconds; t += Dt) { p = s.Step(Dt, 5000, blocked, false); each?.Invoke(p); }
            return p;
        }

        [Test]
        public void EverySwingShows_StaysInBounds_AndSettlesBack()
        {
            foreach (var b in All)
            {
                var s = new CameraSwing(); s.Trigger(b);
                float widest = 0f;
                var end = Run(s, CameraSwing.MaxSeconds + 0.1f, false, p =>
                {
                    widest = Math.Max(widest, Math.Abs(p.YawDeg));
                    Assert.That(Math.Abs(p.YawDeg), Is.LessThanOrEqualTo(CameraSwing.MaxYawDeg));
                    Assert.That(p.Dolly, Is.GreaterThanOrEqualTo(-CameraSwing.MaxCloser));
                });
                Assert.That(widest, Is.GreaterThan(20f), b + " is visible");
                Assert.That(end.IsZero, Is.True, b + " settles back");
            }
        }

        [Test]
        public void ItNeverJumps_EvenWhenOneBeatFollowsAnother()
        {
            var s = new CameraSwing(); s.Trigger(SwingBeat.MaxQ);
            float last = 0f;
            void Smooth(SwingPose p) { Assert.That(Math.Abs(p.YawDeg - last), Is.LessThan(1.6f)); last = p.YawDeg; }
            Run(s, 2f, false, Smooth);
            s.Trigger(SwingBeat.Staging);
            Run(s, 6f, false, Smooth);
        }

        [Test]
        public void ThePlayerTakesTheCameraBackAtOnce()
        {
            var s = new CameraSwing(); s.Trigger(SwingBeat.Liftoff); Run(s, 2f);
            Assert.That(Run(s, 0.4f, blocked: true).IsZero, Is.True);
            Assert.That(Run(s, 1f).IsZero, Is.True, "and it does not come back");
        }

        [Test]
        public void ReduceMotionAndTheSwitchPlayNothing()
        {
            var s = new CameraSwing(); s.Trigger(SwingBeat.Liftoff);
            for (int i = 0; i < 120; i++) Assert.That(s.Step(Dt, 5000, false, true).IsZero, Is.True);
            try { CameraSwing.Enabled = false; s.Trigger(SwingBeat.Liftoff); Assert.That(Run(s, 1f).IsZero, Is.True); }
            finally { CameraSwing.Enabled = true; }
        }

        [Test]
        public void ItWaitsWithAHeldFlight()
        {
            var s = new CameraSwing(); s.Trigger(SwingBeat.Liftoff);
            float yaw = Run(s, 2f).YawDeg;
            for (int i = 0; i < 600; i++) s.Step(0f, 5000, false, false);
            Assert.That(s.Pose.YawDeg, Is.EqualTo(yaw).Within(1e-4f));
        }

        [Test]
        public void SpaceSwingsOnceOnTheWayUp()
        {
            var s = new CameraSwing();
            s.Step(Dt, 99999, false, false); s.Step(Dt, 100001, false, false);
            Assert.That(s.Beat, Is.EqualTo(SwingBeat.Space));
            for (int i = 0; i < 600; i++) s.Step(Dt, 120000, false, false);
            Assert.That(s.Beat, Is.EqualTo(SwingBeat.None));
            s.Step(Dt, 99000, false, false);
            Assert.That(s.Beat, Is.EqualTo(SwingBeat.None), "not on the way down");
        }
    }
}
