using NUnit.Framework;

namespace Kestrel.Kit.Tests
{
    public class GpuSmokePlanTests
    {
        [Test]
        public void SmokeBuildsUp_KeepsGoingWhileTheSourceRuns_AndClears()
        {
            const int n = 320; const float life = GpuSmokePlan.LaunchLife, stop = 7f;
            int Live(float t) { int k = 0; for (int i = 0; i < n; i++) if (GpuSmokePlan.Age(t, i / (float)n, life, stop) >= 0f) k++; return k; }
            Assert.That(Live(0.5f), Is.InRange(n / 20, n / 6));
            Assert.That(Live(life), Is.GreaterThan(n * 0.98f));
            Assert.That(Live(stop + life * 0.5f), Is.InRange(n * 0.3f, n * 0.7f));
            Assert.That(Live(stop + life + 0.01f), Is.EqualTo(0));
            Assert.IsTrue(GpuSmokePlan.Finished(stop + life + 0.01f, life, stop));
        }

        [Test]
        public void AgeStaysInsideItsLife()
        {
            for (int i = 0; i < 50; i++) for (float t = 0f; t < 20f; t += 0.37f)
                Assert.That(GpuSmokePlan.Age(t, i / 50f, 6f, 9f), Is.EqualTo(-1f).Or.InRange(0f, 1.0001f));
        }

        [Test]
        public void SmokeOnlyMovesOutward()
        {
            Assert.That(GpuSmokePlan.Travel(0f), Is.EqualTo(0f));
            Assert.That(GpuSmokePlan.Travel(1f), Is.EqualTo(1f).Within(1e-4f));
            for (float a = 0f; a < 1f; a += 0.05f) Assert.That(GpuSmokePlan.Travel(a + 0.05f), Is.GreaterThan(GpuSmokePlan.Travel(a)));
        }

        [Test]
        public void CapsNeverExceedTheTierBudget()
        {
            int[] budgets = { 150, 400, 800, 1500 };   // data/quality.json particleBudget
            for (int q = 0; q < 4; q++)
            {
                Assert.That(GpuSmokePlan.Cap(GpuSmokePlan.LaunchCaps, q), Is.LessThanOrEqualTo(budgets[q] * 0.4f + 0.5f), "launch " + q);
                Assert.That(GpuSmokePlan.Cap(GpuSmokePlan.StagingCaps, q), Is.LessThanOrEqualTo(budgets[q] / 10), "staging " + q);
            }
            Assert.That(GpuSmokePlan.Cap(GpuSmokePlan.LaunchCaps, 9), Is.EqualTo(600));
        }
    }
}
