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
        static bool _tier, _inFlight;

        /// <summary>True while the curve runs: an HDR tier, and the flight on screen.</summary>
        public static bool On => FilmicCurve.On;

        /// <summary>The quality tier asks for the curve (QualityService).</summary>
        public static bool Tier => _tier;

        /// <summary>The hangar and the Simple designer share the flight's camera and their colours were chosen without the
        /// curve, so SliceApp turns this off while either is up. The volume is global: off here means off for every camera.</summary>
        public static bool InFlight
        {
            get => _inFlight;
            set { _inFlight = value; Apply(); }
        }

        public static void Set(bool tier)
        {
            _tier = tier;
            Apply();
        }

        static void Apply()
        {
            bool on = _tier && _inFlight;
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
