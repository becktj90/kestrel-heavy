// Materials that are drawn brighter than white while the flight's bloom runs, and in their normal colour otherwise
// (Medium, Low, the hangar), where a value above 1 would only clip.
using System.Collections.Generic;
using UnityEngine;

namespace Kestrel.Kit
{
    public static class HdrGlow
    {
        struct Entry { public Material Mat; public Color Base; public float Gain; }
        static readonly int ColorId = Shader.PropertyToID("_BaseColor");
        static readonly List<Entry> _all = new List<Entry>();

        /// <summary>Call once the material has its normal colour. Nothing else may set _BaseColor on it afterwards.</summary>
        public static void Register(Material m, float gain)
        {
            if (m == null || !m.HasProperty(ColorId)) return;
            var e = new Entry { Mat = m, Base = m.GetColor(ColorId), Gain = gain };
            _all.RemoveAll(x => x.Mat == null || x.Mat == m);
            _all.Add(e);
            Paint(e);
        }

        internal static void Refresh()
        {
            _all.RemoveAll(x => x.Mat == null);
            foreach (var e in _all) Paint(e);
        }

        static void Paint(Entry e)
        {
            float k = FilmicLook.BloomOn ? e.Gain : 1f;
            e.Mat.SetColor(ColorId, new Color(e.Base.r * k, e.Base.g * k, e.Base.b * k, e.Base.a));
        }
    }
}
