using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Kestrel.Vehicle.Tests
{
    public class GreebleLayoutTests
    {
        static List<GreebleBox> Big => GreebleLayout.Tank(0f, 0f, 0f, 1.85f, 4f, 20f, true);

        [Test]
        public void EveryKindIsThere_OnTheSkin_AndInsideTheBarrel()
        {
            var kinds = new HashSet<GreebleKind>();
            foreach (var b in Big)
            {
                kinds.Add(b.Kind);
                float back = (float)Math.Sqrt(b.X * b.X + b.Z * b.Z) - b.Depth * 0.5f;
                Assert.That(back, Is.InRange(1.849f, 1.93f), b.Kind + " sits on the skin");
                Assert.That(b.Y - b.Height * 0.5f, Is.GreaterThan(3.99f), b.Kind.ToString());
                Assert.That(b.Y + b.Height * 0.5f, Is.LessThan(24.01f), b.Kind.ToString());
            }
            Assert.That(kinds.Count, Is.EqualTo(Enum.GetValues(typeof(GreebleKind)).Length));
        }

        [Test]
        public void TheDecalsAndTheRacewayStayClear()
        {
            foreach (var b in Big) Assert.That(GreebleLayout.Apart(b.YawDeg, 0f), Is.GreaterThanOrEqualTo(GreebleLayout.DecalClearDeg), b.Kind.ToString());
            foreach (var b in GreebleLayout.Tank(0f, 0f, 0f, 1.85f, 4f, 20f, false))
                Assert.That(GreebleLayout.Apart(b.YawDeg, 0f), Is.GreaterThanOrEqualTo(GreebleLayout.RacewayClearDeg), b.Kind.ToString());
        }

        [Test]
        public void ItStaysInsideASmallBudget_AndThinsWithDistance()
        {
            var all = Big; all.AddRange(GreebleLayout.Tank(0f, 0f, 0f, 1.6f, 28f, 14f, false));
            TestContext.WriteLine("triangles near " + GreebleLayout.Triangles(all, 0) + ", chase " + GreebleLayout.Triangles(all, 1) + ", far " + GreebleLayout.Triangles(all, 2));
            Assert.That(GreebleLayout.Triangles(all, 0), Is.LessThan(6500));
            Assert.That(GreebleLayout.Triangles(all, 1), Is.LessThan(3500));
            Assert.That(GreebleLayout.Triangles(all, 2), Is.LessThan(GreebleLayout.Triangles(all, 1)));
        }

        [Test]
        public void SmallAndOddTanksAreSafe()
        {
            Assert.That(GreebleLayout.Tank(0, 0, 0, 0f, 0, 10f, false), Is.Empty);
            Assert.That(GreebleLayout.Tank(0, 0, 0, float.NaN, 0, 10f, false), Is.Empty);
            Assert.That(GreebleLayout.Tank(0, 0, 0, 0.5f, 0, 1.5f, true), Is.Not.Empty);
        }
    }
}
