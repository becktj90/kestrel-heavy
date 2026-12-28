// B7 (docs/graphics-keywords.md): surface detail on the tanks. Conduit covers, panel seams, access hatches, vents and fasteners, all of
// them one unit box, so a rocket is two instanced draws. Sizes are a little larger than life on purpose: the chase camera
// gives a tall rocket about 14 pixels a metre, and anything thinner than a pixel only shimmers.
using System;
using System.Collections.Generic;

namespace Kestrel.Vehicle
{
    public enum GreebleKind { Conduit, Clamp, Seam, HatchFrame, HatchPlate, VentPlate, VentSlat, Fastener }

    /// <summary>One box on the skin. Width runs round the tank, Height up it, Depth out of it. YawDeg 0 faces +Z.</summary>
    public readonly struct GreebleBox
    {
        public readonly GreebleKind Kind;
        public readonly float X, Y, Z, Width, Height, Depth, YawDeg;
        public GreebleBox(GreebleKind kind, float x, float y, float z, float w, float h, float d, float yaw)
        { Kind = kind; X = x; Y = y; Z = z; Width = w; Height = h; Depth = d; YawDeg = yaw; }
        public bool Dark => Kind == GreebleKind.Clamp || Kind == GreebleKind.Seam || Kind == GreebleKind.HatchFrame || Kind == GreebleKind.VentSlat;
    }

    public static class GreebleLayout
    {
        public const int Columns = 8, Fasteners = 20, Slats = 5;
        /// <summary>Degrees kept clear round +Z: the raceway runs there, and the accent tank's decals sit there.</summary>
        public const float RacewayClearDeg = 12f, DecalClearDeg = 34f;
        static readonly float[] ConduitDeg = { 104f, 256f };

        /// <summary>The far level keeps what is big enough to see: conduits, seams and hatches.</summary>
        public static bool Draws(GreebleKind k, int lod) =>
            lod <= 0 || (lod == 1 ? k != GreebleKind.Fastener : k == GreebleKind.Conduit || k == GreebleKind.Clamp || k == GreebleKind.HatchFrame || k == GreebleKind.HatchPlate);

        public static List<GreebleBox> Tank(float ox, float oy, float oz, float radius, float barrelBottom, float barrelLength, bool decals)
        {
            var list = new List<GreebleBox>();
            if (!(radius > 0.05f) || !(barrelLength > 0.5f)) return list;
            float s = Math.Max(0.3f, Math.Min(1.4f, radius / 1.85f)), y0 = oy + barrelBottom, pitch = LiveryLayout.PanelPitch;
            float clear = decals ? DecalClearDeg : RacewayClearDeg;

            void Box(GreebleKind k, float deg, float y, float w, float h, float d, float lift = 0f)
            {
                double a = deg * Math.PI / 180; float r = radius + d * 0.5f + lift;
                list.Add(new GreebleBox(k, ox + r * (float)Math.Sin(a), y, oz + r * (float)Math.Cos(a), w, h, d, deg));
            }
            bool Free(float deg, float margin)
            {
                if (Apart(deg, 0f) < clear + margin) return false;
                foreach (float c in ConduitDeg) if (Apart(deg, c) < 10f + margin) return false;
                return true;
            }

            foreach (float deg in ConduitDeg)
            {
                Box(GreebleKind.Conduit, deg, y0 + barrelLength * 0.5f, 0.36f * s, barrelLength * 0.97f, 0.13f * s);
                for (float along = pitch * 0.5f; along < barrelLength - 0.2f; along += pitch)
                    Box(GreebleKind.Clamp, deg, y0 + along, 0.46f * s, 0.12f * s, 0.17f * s);
            }

            int rows = Math.Max(1, (int)Math.Round(barrelLength / pitch));
            float row = barrelLength / rows;
            for (int i = 0; i < rows; i++)
            {
                float mid = y0 + (i + 0.5f) * row, shift = i % 2 == 0 ? 0f : 180f / Columns;   // rows step like brickwork
                for (int c = 0; c < Columns; c++)
                {
                    float deg = 360f * c / Columns + shift;
                    if (Free(deg, 2f)) Box(GreebleKind.Seam, deg, mid, 0.05f * s + 0.02f, row - 0.12f, 0.05f);
                }
                for (int f = 0; f < Fasteners && i > 0; f++)
                {
                    float deg = 360f * (f + 0.5f) / Fasteners;
                    if (Free(deg, 0f)) Box(GreebleKind.Fastener, deg, y0 + i * row + 0.16f * s, 0.07f * s, 0.07f * s, 0.07f);
                }
                // One hatch or vent a row, walking round the tank so each side has some.
                float at = 360f * ((i * 0.382f + 0.13f) % 1f);
                for (int tries = 0; tries < 12 && !Free(at, 16f); tries++) at = (at + 30f) % 360f;
                if (!Free(at, 16f)) continue;
                if (i % 3 == 1)
                {
                    Box(GreebleKind.VentPlate, at, mid, 0.95f * s, 0.85f * s, 0.07f);
                    for (int v = 0; v < Slats; v++) Box(GreebleKind.VentSlat, at, mid + (v - (Slats - 1) * 0.5f) * 0.15f * s, 0.8f * s, 0.07f * s, 0.05f, 0.05f);
                }
                else
                {
                    Box(GreebleKind.HatchFrame, at, mid, 0.9f * s, 1.15f * s, 0.07f);
                    Box(GreebleKind.HatchPlate, at, mid, 0.72f * s, 0.97f * s, 0.05f, 0.05f);
                }
            }
            return list;
        }

        /// <summary>Degrees between two bearings, 0..180.</summary>
        public static float Apart(float a, float b) { float d = Math.Abs(a - b) % 360f; return d > 180f ? 360f - d : d; }

        public static int Triangles(IReadOnlyList<GreebleBox> boxes, int lod)
        {
            int n = 0;
            for (int i = 0; i < boxes.Count; i++) if (Draws(boxes[i].Kind, lod)) n += LiveryMesh.BoxTriangles();
            return n;
        }
    }
}
