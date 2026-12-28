// B10 (docs/graphics-keywords.md): Voronoi fracture of a tank wall, engine-free. The wall is unrolled flat, cut into the cells
// nearest to scattered points, and rolled back up. The cells fit together exactly, so the hull looks whole until they move.
using System;
using System.Collections.Generic;

namespace Kestrel.Vehicle
{
    /// <summary>One piece of wall. Corners are (distance round the tank, height) in metres from the band's middle.</summary>
    public sealed class HullPlate
    {
        public float[] X, Y;
        public float CentreX, CentreY, Area;
    }

    public struct PlatePose { public float X, Y, Z, AxisX, AxisY, AxisZ, SpinDeg; }

    public static class HullFracture
    {
        /// <summary>Wall thickness as a share of the tank radius: thicker than life, so an edge shows on a phone.</summary>
        public const float Wall = 0.05f;

        public static int Count(int quality) => quality <= 0 ? 0 : quality == 1 ? 14 : 24;

        /// <summary>Half the height of the wall that shatters round a joint; 0 when there is no room for it.</summary>
        public static float HalfBand(float jointY, float radius, float aftY, float topY)
        {
            float h = Math.Min(1.6f * radius, 0.6f * Math.Min(jointY - aftY, topY - jointY));
            return h > 0.3f * radius ? h : 0f;
        }

        public static List<HullPlate> Cells(float radius, float half, int count, int seed)
        {
            var plates = new List<HullPlate>();
            if (!(radius > 0f) || !(half > 0f) || count < 8) return plates;
            float round = (float)(2 * Math.PI) * radius;
            float[] sx = new float[count], sy = new float[count];
            for (int i = 0; i < count; i++)
            {
                float best = -1f;
                for (int k = 0; k < 8; k++)   // the emptiest of a few tries: uneven pieces, but no slivers
                {
                    float x = Rnd(seed, i * 16 + k * 2) * round, y = (Rnd(seed, i * 16 + k * 2 + 1) * 2f - 1f) * half, near = float.MaxValue;
                    for (int j = 0; j < i; j++)
                    {
                        float dx = Wrap(x - sx[j], round), dy = y - sy[j];
                        near = Math.Min(near, dx * dx + dy * dy);
                    }
                    if (near > best) { best = near; sx[i] = x; sy[i] = y; }
                }
            }
            for (int i = 0; i < count; i++)
            {
                var px = new List<float> { sx[i] - round / 2, sx[i] + round / 2, sx[i] + round / 2, sx[i] - round / 2 };
                var py = new List<float> { -half, -half, half, half };
                for (int j = 0; j < count && px.Count > 2; j++)
                    if (j != i)
                        for (int w = -1; w <= 1; w++) Clip(ref px, ref py, sx[i], sy[i], sx[j] + w * round, sy[j]);
                if (px.Count < 3) continue;
                var p = new HullPlate { X = px.ToArray(), Y = py.ToArray() };
                Measure(p);
                if (p.Area > 1e-4f) plates.Add(p);
            }
            return plates;
        }

        /// <summary>Keeps the part of a cell that is nearer to a than to b.</summary>
        static void Clip(ref List<float> px, ref List<float> py, float ax, float ay, float bx, float by)
        {
            float nx = bx - ax, ny = by - ay, mid = (nx * (ax + bx) + ny * (ay + by)) * 0.5f;
            List<float> ox = new List<float>(), oy = new List<float>();
            for (int i = 0, last = px.Count - 1; i < px.Count; last = i++)
            {
                float d0 = nx * px[last] + ny * py[last] - mid, d1 = nx * px[i] + ny * py[i] - mid;
                if (d0 * d1 < 0f)
                {
                    float t = d0 / (d0 - d1);
                    ox.Add(px[last] + (px[i] - px[last]) * t); oy.Add(py[last] + (py[i] - py[last]) * t);
                }
                if (d1 <= 0f) { ox.Add(px[i]); oy.Add(py[i]); }
            }
            px = ox; py = oy;
        }

        static void Measure(HullPlate p)
        {
            double a = 0, cx = 0, cy = 0;
            for (int i = 0, k = p.X.Length - 1; i < p.X.Length; k = i++)
            {
                double c = (double)p.X[k] * p.Y[i] - (double)p.X[i] * p.Y[k];
                a += c; cx += (p.X[k] + p.X[i]) * c; cy += (p.Y[k] + p.Y[i]) * c;
            }
            p.Area = (float)(a / 2);
            if (Math.Abs(a) < 1e-9) return;
            p.CentreX = (float)(cx / (3 * a)); p.CentreY = (float)(cy / (3 * a));
        }

        /// <summary>The plate's mesh about its own middle: painted outside, and the bare inside and edges.</summary>
        public static MeshData Mesh(HullPlate p, float radius, bool outside)
        {
            float inner = radius * (1f - Wall), step = radius * 0.3f;
            List<float> x = new List<float>(), y = new List<float>();
            for (int i = 0; i < p.X.Length; i++)
            {
                int n = (i + 1) % p.X.Length;
                int cuts = Math.Max(1, (int)Math.Ceiling(Math.Abs(p.X[n] - p.X[i]) / step));
                for (int c = 0; c < cuts; c++) { x.Add(p.X[i] + (p.X[n] - p.X[i]) * c / cuts); y.Add(p.Y[i] + (p.Y[n] - p.Y[i]) * c / cuts); }
            }
            Middle(p, radius, out float mx, out float my, out float mz);
            var mesh = new MeshData();
            List<float> pos = mesh.Positions, nor = mesh.Normals; var tri = mesh.Triangles;
            int V(float ux, float uy, float r, float nx, float ny, float nz)
            {
                double a = ux / radius;
                mesh.Vertex((float)Math.Sin(a) * r - mx, uy - my, (float)Math.Cos(a) * r - mz, nx, ny, nz, (float)Math.Cos(a), -(float)Math.Sin(a), ux, uy);
                return mesh.VertexCount - 1;
            }
            int Skin(float ux, float uy, float r, float sign)
            {
                double a = ux / radius;
                return V(ux, uy, r, (float)Math.Sin(a) * sign, 0f, (float)Math.Cos(a) * sign);
            }
            void Tri(int a, int b, int c)
            {
                // Wound to face along the first corner's normal.
                float e1x = pos[b * 3] - pos[a * 3], e1y = pos[b * 3 + 1] - pos[a * 3 + 1], e1z = pos[b * 3 + 2] - pos[a * 3 + 2];
                float e2x = pos[c * 3] - pos[a * 3], e2y = pos[c * 3 + 1] - pos[a * 3 + 1], e2z = pos[c * 3 + 2] - pos[a * 3 + 2];
                float d = (e1y * e2z - e1z * e2y) * nor[a * 3] + (e1z * e2x - e1x * e2z) * nor[a * 3 + 1] + (e1x * e2y - e1y * e2x) * nor[a * 3 + 2];
                tri.Add(a); tri.Add(d >= 0f ? b : c); tri.Add(d >= 0f ? c : b);
            }
            void Face(float r, float sign)
            {
                int mid = Skin(p.CentreX, p.CentreY, r, sign), first = mid + 1;
                for (int i = 0; i < x.Count; i++) Skin(x[i], y[i], r, sign);
                for (int i = 0; i < x.Count; i++) Tri(mid, first + i, first + (i + 1) % x.Count);
            }
            if (outside) Face(radius, 1f);
            else
            {
                Face(inner, -1f);
                for (int i = 0; i < x.Count; i++)
                {
                    int n = (i + 1) % x.Count;
                    float ex = x[n] - x[i], ey = y[n] - y[i], len = (float)Math.Sqrt(ex * ex + ey * ey);
                    if (len < 1e-5f) continue;
                    float ox = ey / len, oy = -ex / len;   // out of the cell, on the unrolled wall
                    double a = (x[i] + x[n]) * 0.5 / radius;
                    float nx = (float)Math.Cos(a) * ox, nz = -(float)Math.Sin(a) * ox;
                    int v0 = V(x[i], y[i], radius, nx, oy, nz), v1 = V(x[n], y[n], radius, nx, oy, nz), v2 = V(x[n], y[n], inner, nx, oy, nz), v3 = V(x[i], y[i], inner, nx, oy, nz);
                    Tri(v0, v1, v2); Tri(v0, v2, v3);
                }
            }
            return mesh;
        }

        public static void Middle(HullPlate p, float radius, out float x, out float y, out float z)
        {
            double a = p.CentreX / radius;
            x = (float)Math.Sin(a) * radius; y = p.CentreY; z = (float)Math.Cos(a) * radius;
        }

        /// <summary>Where a plate is, <paramref name="age"/> seconds after the break: out fast, then drifting. Reduce motion holds one still, open pose.</summary>
        public static PlatePose Pose(HullPlate p, int index, int seed, float radius, float half, float age, bool reduceMotion)
        {
            Middle(p, radius, out float x, out float y, out float z);
            float r0 = Rnd(seed, 9000 + index * 4), r1 = Rnd(seed, 9001 + index * 4), r2 = Rnd(seed, 9002 + index * 4), r3 = Rnd(seed, 9003 + index * 4);
            float far = radius * (4f + 7f * r0), t = Math.Max(0f, age);
            float go = reduceMotion ? radius * 1.2f : far * (1f - (float)Math.Exp(-1.8f * t)) + radius * 0.4f * t;
            float up = (half > 0f ? p.CentreY / half : 0f) * 0.8f + (r1 - 0.5f) * 0.5f;
            float ax = r1 * 2f - 1f, ay = r2 * 2f - 1f, az = r3 * 2f - 1f, len = (float)Math.Sqrt(ax * ax + ay * ay + az * az);
            if (len < 0.1f) { ax = 1f; ay = az = 0f; len = 1f; }
            return new PlatePose
            {
                X = x + x / radius * go, Y = y + up * go, Z = z + z / radius * go,
                AxisX = ax / len, AxisY = ay / len, AxisZ = az / len,
                SpinDeg = reduceMotion ? 25f * r0 : t * (90f + 220f * r3),
            };
        }

        static float Wrap(float d, float round) { d = Math.Abs(d) % round; return Math.Min(d, round - d); }

        static float Rnd(int seed, int n)
        {
            unchecked
            {
                uint h = (uint)seed * 374761393u + (uint)n * 668265263u;
                h = (h ^ (h >> 13)) * 1274126177u; h ^= h >> 16;
                return (h & 0xFFFFFF) / 16777216f;
            }
        }
    }
}
