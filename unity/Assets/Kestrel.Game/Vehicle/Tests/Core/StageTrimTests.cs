using NUnit.Framework;

namespace Kestrel.Vehicle.Tests
{
    public class StageTrimTests
    {
        [Test]
        public void AssembledRocketKeepsEverything()
        {
            Assert.That(StageTrim.Kept(0f, 0f), Is.True);
            Assert.That(StageTrim.Kept(-1f, 0f), Is.True, "legs reach below the engines");
            Assert.That(StageTrim.Kept(5f, float.NaN), Is.True);
        }

        [Test]
        public void ADroppedStageTakesItsStrutsRingsAndDecals()
        {
            const float joint = 24f;
            foreach (var p in AirframeLayout.Interstage(20f, joint, 1.8f, 1.8f)) Assert.That(StageTrim.Kept(p.Y, joint), Is.False, p.Kind);
            foreach (var m in LiveryLayout.Tank(0f, 0f, 0f, 1.8f, 2f, 17f, true)) Assert.That(StageTrim.Kept(m.Y, joint), Is.False, m.Kind);
            int kept = 0;
            foreach (var m in LiveryLayout.Tank(0f, 25f, 0f, 1.8f, 1f, 10f, false)) { Assert.That(StageTrim.Kept(m.Y, joint), Is.True, m.Kind); kept++; }
            Assert.That(kept, Is.GreaterThan(0));
        }
    }
}
