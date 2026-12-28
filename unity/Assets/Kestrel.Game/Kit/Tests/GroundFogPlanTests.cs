using NUnit.Framework;

namespace Kestrel.Kit.Tests
{
    public class GroundFogPlanTests
    {
        [Test]
        public void ItThinsAsTheRocketClimbs_AndIsGoneInSpace()
        {
            float last = float.MaxValue;
            for (int h = 0; h <= 12000; h += 500)
            {
                float s = GroundFogPlan.Strength(h, 40, 0.5);
                Assert.That(s, Is.LessThan(last), "at " + h + " m");
                last = s;
            }
            Assert.That(last, Is.EqualTo(0f));
            Assert.That(GroundFogPlan.Strength(100000, 40, 0.5), Is.EqualTo(0f));
            Assert.That(GroundFogPlan.Strength(double.NaN, 40, 0.5), Is.EqualTo(0f));
        }

        [Test]
        public void LowSunIsMistier() =>
            Assert.That(GroundFogPlan.Strength(0, 3, 0.5), Is.GreaterThan(1.5f * GroundFogPlan.Strength(0, 50, 0.5)));

        [Test]
        public void TheRocketStaysClear_AndTheFarGroundDoesNot()
        {
            float noon = GroundFogPlan.Strength(0, 50, 0.5);
            Assert.That(GroundFogPlan.Opacity(noon, 3f, 0.1f, 180f), Is.LessThan(0.2f), "rocket on the pad");
            Assert.That(GroundFogPlan.Opacity(noon, 3f, 0f, 2500f), Is.GreaterThan(0.6f), "ground far away");
            Assert.That(GroundFogPlan.Opacity(noon, 3f, 1f, 20000f), Is.LessThan(0.12f), "looking up, the sky stays blue");
            Assert.That(GroundFogPlan.Opacity(9f, 0f, 0f, 1e6f), Is.LessThanOrEqualTo(GroundFogPlan.MaxOpacity));
        }
    }
}
