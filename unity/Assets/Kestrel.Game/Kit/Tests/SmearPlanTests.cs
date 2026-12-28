using NUnit.Framework;

namespace Kestrel.Kit.Tests
{
    public class SmearPlanTests
    {
        [Test]
        public void OnlyFastPiecesSmear_AndItFadesIn()
        {
            Assert.That(SmearPlan.Weight(0f), Is.EqualTo(0f));
            Assert.That(SmearPlan.Weight(SmearPlan.SlowMps), Is.EqualTo(0f));
            Assert.That(SmearPlan.Weight(float.NaN), Is.EqualTo(0f));
            float last = 0f;
            for (float v = 0f; v < 40f; v += 0.25f)
            {
                float w = SmearPlan.Weight(v);
                Assert.That(w, Is.InRange(last, last + 0.06f), v + " m/s");
                last = w;
            }
            Assert.That(last, Is.EqualTo(1f));
        }

        [Test]
        public void CopiesAlwaysOverlap([Values(5f, 20f, 80f, 400f)] float speed, [Values(0.2f, 1f, 3.7f)] float thickness)
        {
            float back = SmearPlan.LookBack(speed, thickness);
            Assert.That(back, Is.InRange(0f, SmearPlan.Shutter));
            Assert.That(speed * back / SmearPlan.Copies, Is.LessThanOrEqualTo(thickness * SmearPlan.MaxGap + 1e-4f));
        }

        [Test]
        public void HighOnly_AndNeverUnderReduceMotion()
        {
            Assert.That(SmearPlan.Runs(true, 2, false), Is.True);
            Assert.That(SmearPlan.Runs(true, 1, false), Is.False);
            Assert.That(SmearPlan.Runs(true, 2, true), Is.False);
            Assert.That(SmearPlan.Runs(false, 2, false), Is.False);
        }

        [Test]
        public void ATumblingPieceCountsItsFastEnd() => Assert.That(SmearPlan.TipSpeed(2f, -1f, 20f), Is.EqualTo(12f));
    }
}
