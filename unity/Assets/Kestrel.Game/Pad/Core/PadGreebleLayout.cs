// B7 (docs/graphics-keywords.md): deck railings, electrical cabinets and cable trays on the launch pad. Boxes only, engine-free.
// Everything keeps out of the flame trench, the exhaust sector and the tower's own steel.
using System;
using System.Collections.Generic;

namespace Kestrel.Pad
{
    public enum PadGreebleKind { Rail, Cabinet, Tray }

    /// <summary>A box standing on (X, Y, Z), its base centre. Width runs along the deck edge at yaw 0 = +Z outward.</summary>
    public readonly struct PadGreeble
    {
        public readonly PadGreebleKind Kind;
        public readonly float X, Y, Z, Width, Height, Depth, YawDeg;
        public PadGreeble(PadGreebleKind k, float x, float y, float z, float w, float h, float d, float yaw)
        { Kind = k; X = x; Y = y; Z = z; Width = w; Height = h; Depth = d; YawDeg = yaw; }
    }

    public static class PadGreebleLayout
    {
        /// <summary>The slab is a 28-sided plate (TrenchMeshBuilder.Slab): posts stand just inside its corners.</summary>
        public const int Posts = 28, Cabinets = 9;
        public const float RailHeight = 1.15f, Inset = 0.97f, SteelClearM = 1.6f;

        public static List<PadGreeble> Build(PadLayout L)
        {
            var list = new List<PadGreeble>();
            if (L == null || L.Trench == null) return list;
            float deck = TrenchGrammar.SurfaceRadius(L), rail = deck * Inset;
            var hole = TrenchGrammar.DeckOpening(L.Trench, deck);

            bool Free(float x, float z)
            {
                for (int i = 0; i < 9; i++)   // the point and a ring 0.8 m round it, so nothing hangs over the trench lip
                {
                    double a = i * Math.PI / 4; float r = i == 8 ? 0f : 0.8f;
                    if (PolyCut.Contains(hole, x + r * (float)Math.Cos(a), z + r * (float)Math.Sin(a))) return false;
                }
                if (TrenchGrammar.InPlumeSector(L.Trench, x, z, L.Fit.VehicleHeight)) return false;
                foreach (var m in L.Members)
                    if (Math.Min(m.A.Y, m.B.Y) < 2.5f && Off(m.A.X, m.A.Z, m.B.X, m.B.Z, x, z) < SteelClearM) return false;
                return true;
            }

            for (int i = 0; i < Posts; i++)
            {
                double a = 2 * Math.PI * i / Posts, b = 2 * Math.PI * (i + 1) / Posts, mid = (a + b) / 2;
                float x = rail * (float)Math.Cos(a), z = rail * (float)Math.Sin(a);
                if (!Free(x, z)) continue;
                list.Add(new PadGreeble(PadGreebleKind.Rail, x, 0f, z, 0.1f, RailHeight, 0.1f, Yaw(x, z)));
                float nx = rail * (float)Math.Cos(b), nz = rail * (float)Math.Sin(b), mx = (x + nx) / 2, mz = (z + nz) / 2;
                if (!Free(nx, nz) || !Free(mx, mz)) continue;
                float len = (float)Math.Sqrt((nx - x) * (nx - x) + (nz - z) * (nz - z));
                foreach (float y in new[] { RailHeight * 0.52f, RailHeight - 0.04f })
                    list.Add(new PadGreeble(PadGreebleKind.Rail, mx, y, mz, len, 0.08f, 0.08f, Yaw(mx, mz)));
            }
            for (int i = 0; i < Cabinets; i++)
            {
                double a = 2 * Math.PI * (i + 0.37) / Cabinets; float r = deck * 0.89f;
                float x = r * (float)Math.Cos(a), z = r * (float)Math.Sin(a), yaw = Yaw(x, z);
                float side = 1.3f, sx = (float)Math.Cos(yaw * Math.PI / 180) * side, sz = -(float)Math.Sin(yaw * Math.PI / 180) * side;
                if (!Free(x, z) || !Free(x + sx, z + sz) || !Free(x - sx, z - sz)) continue;
                list.Add(new PadGreeble(PadGreebleKind.Cabinet, x, 0f, z, 1.5f, 1.9f, 0.8f, yaw));
                if (i % 2 == 0) list.Add(new PadGreeble(PadGreebleKind.Cabinet, x + sx, 0f, z + sz, 0.8f, 1.3f, 0.7f, yaw));
                float inner = deck * 0.72f, tx = inner * (float)Math.Cos(a), tz = inner * (float)Math.Sin(a);
                if (Free(tx, tz) && Free((x + tx) / 2, (z + tz) / 2))
                    list.Add(new PadGreeble(PadGreebleKind.Tray, (x + tx) / 2, 0f, (z + tz) / 2, 0.45f, 0.14f, r - inner, yaw));
            }
            return list;
        }

        static float Yaw(float x, float z) => (float)(Math.Atan2(x, z) * 180 / Math.PI);

        static float Off(float ax, float az, float bx, float bz, float x, float z)
        {
            float dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
            float t = l2 < 1e-6f ? 0f : Math.Max(0f, Math.Min(1f, ((x - ax) * dx + (z - az) * dz) / l2));
            float ex = x - ax - t * dx, ez = z - az - t * dz;
            return (float)Math.Sqrt(ex * ex + ez * ez);
        }
    }
}
