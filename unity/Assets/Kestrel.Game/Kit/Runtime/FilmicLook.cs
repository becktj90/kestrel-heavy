// B1 (docs/graphics-keywords.md): ACES tone mapping with URP's built-in Tonemapping. One global volume, no package.
// QualityService turns it on for the tiers that render in HDR; SkyRig lets the flight camera use it.
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Kestrel.Kit
{
    public static class FilmicLook
    {
        /// <summary>Stops added before the curve. ACES darkens mid greys; +0.5 puts a 50% screen grey back at 50%.</summary>
        public const float ExposureStops = 0.5f;

        static Volume _volume;

        public static bool On { get; private set; }

        public static void Set(bool on)
        {
            On = on;
            if (on && _volume == null) Build();
            if (_volume != null) _volume.enabled = on;
        }

        static void Build()
        {
            var go = new GameObject("KH_FilmicLook") { hideFlags = HideFlags.HideAndDontSave };
            _volume = go.AddComponent<Volume>();
            _volume.isGlobal = true;
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.hideFlags = HideFlags.HideAndDontSave;
            profile.Add<Tonemapping>(false).mode.Override(TonemappingMode.ACES);
            profile.Add<ColorAdjustments>(false).postExposure.Override(ExposureStops);
            _volume.sharedProfile = profile;
        }
    }
}
