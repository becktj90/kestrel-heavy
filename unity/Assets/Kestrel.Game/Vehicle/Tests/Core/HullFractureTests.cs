using System;
using NUnit.Framework;

namespace Kestrel.Vehicle.Tests
{
    public class HullFractureTests
    {
        const float R = 1.85f, Half = 2.9f;

        [Test]
        public void ThePiecesCoverTheWallExactly([Values(14, 24)] int count, [Values(1, 7, 99)] int seed)
        {
            var plates = HullFracture.Cells(R, Half, count, seed);
            Assert.That(plates.Count, Is.EqualTo(count));
            double area = 0;
            foreach (var p in plates)
            {
                area += p.Area;
                Assert.That(Math.Abs(p.CentreY), Is.LessThan(Half));
                foreach (float y in p.Y) Assert.That(Math.Abs(y), Is.LessThanOrEqualTo(Half + 1e-3f));
            }
            Assert.That(area, Is.EqualTo(2 * Math.PI * R * 2 * Half).Within(0.05), "no gaps and no overlaps");
        }

        [Test]
        public void SameSeedSamePieces_OtherSeedOtherPieces()
        {
            var a = HullFracture.Cells(R, Half, 24, 5); var b = HullFracture.Cells(R, Half, 24, 5); var c = HullFracture.Cells(R, Half, 24, 6);
            Assert.That(b[3].Area, Is.EqualTo(a[3].Area));
            Assert.That(c[3].Area, Is.Not.EqualTo(a[3].Area));
        }

        [Test]
        public void EveryFacePointsOutOfThePlate_AndTheWholeBreakIsSmall()
        {
            int tris = 0;
            foreach (var p in HullFracture.Cells(R, Half, HullFracture.Count(2), 3))
                foreach (bool outside in new[] { true, false })
                {
                    var m = HullFracture.Mesh(p, R, outside);
                    tris += m.TriangleCount;
                    foreach (float v in m.Positions) Assert.That(float.IsNaN(v) || float.IsInfinity(v), Is.False);
                    for (int t = 0; t < m.Triangles.Count; t += 3)
                    {
                        float D(int i, int k) => m.Positions[m.Triangles[t + i] * 3 + k] - m.Positions[m.Triangles[t] * 3 + k];
                        int n = m.Triangles[t] * 3;
                        double dot = (D(1, 1) * D(2, 2) - D(1, 2) * D(2, 1)) * m.Normals[n] + (D(1, 2) * D(2, 0) - D(1, 0) * D(2, 2)) * m.Normals[n + 1] + (D(1, 0) * D(2, 1) - D(1, 1) * D(2, 0)) * m.Normals[n + 2];
                        Assert.That(dot, Is.GreaterThan(-1e-5));
                    }
                }
            TestContext.WriteLine("triangles " + tris);
            Assert.That(tris, Is.LessThan(2500));
        }

        [Test]
        public void TheyStartInPlace_FlyOutward_AndHoldStillUnderReduceMotion()
        {
            var plates = HullFracture.Cells(R, Half, 24, 2);
            for (int i = 0; i < plates.Count; i++)
            {
                HullFracture.Middle(plates[i], R, out float x, out float y, out float z);
                var at0 = HullFracture.Pose(plates[i], i, 2, R, Half, 0f, false);
                Assert.That(Math.Abs(at0.X - x) + Math.Abs(at0.Y - y) + Math.Abs(at0.Z - z) + at0.SpinDeg, Is.LessThan(1e-4));
                float last = R;
                for (float t = 0.1f; t < 4f; t += 0.1f)
                {
                    var p = HullFracture.Pose(plates[i], i, 2, R, Half, t, false);
                    float r = (float)Math.Sqrt(p.X * p.X + p.Z * p.Z);
                    Assert.That(r, Is.GreaterThan(last)); last = r;
                }
                var still = HullFracture.Pose(plates[i], i, 2, R, Half, 0.2f, true); var later = HullFracture.Pose(plates[i], i, 2, R, Half, 3f, true);
                Assert.That(later.X, Is.EqualTo(still.X)); Assert.That(later.SpinDeg, Is.EqualTo(still.SpinDeg));
            }
        }

        [Test]
        public void NoRoomOrNoSense_MeansNoPlates()
        {
            Assert.That(HullFracture.HalfBand(20f, R, 2f, 40f), Is.EqualTo(1.6f * R).Within(1e-4f));
            Assert.That(HullFracture.HalfBand(2.1f, R, 2f, 40f), Is.EqualTo(0f));
            Assert.That(HullFracture.Cells(0f, 1f, 24, 1), Is.Empty);
            Assert.That(HullFracture.Cells(R, Half, HullFracture.Count(0), 1), Is.Empty);
        }
    }
}
