// B2: the glow must read as heat, not fog: the sky and a sunlit hull stay out of it, hot things get in.
using NUnit.Framework;

namespace Kestrel.Kit.Tests
{
    public class BloomTuningTests
    {
        [Test]
        public void TheBrightestSkyDoesNotGlow()
        {
            float worst = 0f;
            for (int i = 0; i <= 10; i++) for (int j = 0; j <= 10; j++) for (int k = 0; k <= 10; k++)
            {
                float r = i / 10f, g = j / 10f, b = k / 10f;
                // Sky colours run from grey to blue. A saturated red or green sky does not exist.
                if (r > g + 0.15f || g > b + 0.15f) continue;
                FilmicCurve.Before(ref r, ref g, ref b);
                worst = System.Math.Max(worst, System.Math.Max(r, System.Math.Max(g, b)));
            }
            Assert.That(worst, Is.GreaterThan(1.1f), "the sky really is stored above 1");
            Assert.That(BloomTuning.Glow(worst), Is.LessThan(0.02f), "sky at " + worst);
        }

        [Test]
        public void AWhiteHullInFullSunStaysCrisp() => Assert.That(BloomTuning.Glow(1.25f), Is.LessThan(0.02f));

        [Test]
        public void HotThingsGlow()
        {
            Assert.That(BloomTuning.Glow(1.5f * BloomTuning.PlumeCoreGain), Is.GreaterThan(1f), "plume core");
            Assert.That(BloomTuning.Glow(BloomTuning.StagingGain * 1.5f), Is.GreaterThan(0.8f), "two overlapping staging sprites");
            Assert.That(BloomTuning.Glow(BloomTuning.SunBoost), Is.GreaterThan(2f), "sun disc");
            Assert.That(BloomTuning.Glow(8f), Is.GreaterThan(4f), "aviation beacon at night");
        }

        [Test]
        public void AStackedFlashIsCapped() =>
            Assert.That(BloomTuning.Glow(1000f), Is.EqualTo(BloomTuning.Glow(BloomTuning.Clamp)));
    }
}
