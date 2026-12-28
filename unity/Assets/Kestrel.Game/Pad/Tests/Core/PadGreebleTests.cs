using System;
using System.Linq;
using NUnit.Framework;

namespace Kestrel.Pad.Tests
{
    public class PadGreebleTests
    {
        [Test]
        public void DeckDetailStandsOnTheSlab_ClearOfTheTrenchAndTheRocket(
            [Values(PadArchetype.Rail, PadArchetype.Tower, PadArchetype.TowerStrongback)] PadArchetype type, [Values(12f, 40f, 70f)] float height)
        {
            var L = PadGenerator.Generate(1, type, new PadFit(height, Math.Max(0.6f, height * 0.03f)));
            float deck = TrenchGrammar.SurfaceRadius(L);
            var hole = TrenchGrammar.DeckOpening(L.Trench, deck);
            var all = PadGreebleLayout.Build(L);
            Assert.That(all.Count(g => g.Kind == PadGreebleKind.Rail), Is.GreaterThan(20));
            Assert.That(all.Count(g => g.Kind == PadGreebleKind.Cabinet), Is.GreaterThan(1));
            foreach (var g in all)
            {
                float r = (float)Math.Sqrt(g.X * g.X + g.Z * g.Z);
                Assert.That(r, Is.InRange(deck * 0.6f, deck * 0.9937f), g.Kind + " on the slab");
                Assert.That(PolyCut.Contains(hole, g.X, g.Z), Is.False, g.Kind + " over the trench");
            }
            Assert.That(all.Count * 12, Is.LessThan(1500), "triangles");
        }
    }
}
