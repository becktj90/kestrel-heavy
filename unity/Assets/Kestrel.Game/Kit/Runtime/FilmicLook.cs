// B1 (docs/graphics-keywords.md): ACES tone mapping with URP's built-in Tonemapping. One global volume, no package.
// QualityService turns it on for the tiers that render in HDR; SkyRig lets the flight camera use it.
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Kestrel.Kit
{
    public static class FilmicLook
    {
        static Volume _volume;

        public static bool On => FilmicCurve.On;

        public static void Set(bool on)
        {
            FilmicCurve.On = on;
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
            profile.Add<ColorAdjustments>(false).postExposure.Override(FilmicCurve.ExposureStops);
            profile.Add<LiftGammaGain>(false).gain.Override(new Vector4(1f, 1f, 1f, FilmicCurve.Gain - 1f));
            _volume.sharedProfile = profile;
        }
    }
}
