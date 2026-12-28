// B1 and B2 (docs/graphics-keywords.md): ACES tone mapping and bloom with URP's built-in effects. One global volume, no package.
// QualityService turns it on for the tiers that render in HDR; SkyRig lets the flight camera use it.
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Kestrel.Kit
{
    public static class FilmicLook
    {
        static Volume _volume;
        static Bloom _bloom;
        static bool _tier, _inFlight, _bloomTier;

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

        /// <summary>The quality tier asks for bloom. It only runs together with the curve, which rolls its bright values off.</summary>
        public static bool BloomTier
        {
            get => _bloomTier;
            set { _bloomTier = value; Apply(); }
        }

        /// <summary>True while hot things are drawn above white and glow.</summary>
        public static bool BloomOn => On && _bloomTier;

        /// <summary>The quality tier asks for ground haze ("fog" in data/quality.json). GroundFog draws it.</summary>
        public static bool FogTier { get; set; }

        /// <summary>The quality tier asks for the scattered-light sky ("scatter" in data/quality.json). SkyRig applies it in flight.</summary>
        public static bool ScatterTier { get; set; }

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
            if (_bloom != null) _bloom.active = _bloomTier;
            HdrGlow.Refresh();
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
            _bloom = profile.Add<Bloom>(false);
            _bloom.threshold.Override(BloomTuning.ThresholdSetting);
            _bloom.intensity.Override(BloomTuning.Intensity);
            _bloom.scatter.Override(BloomTuning.Scatter);
            _bloom.clamp.Override(BloomTuning.Clamp);
            _bloom.maxIterations.Override(BloomTuning.Iterations);
            // Quarter size: a quarter of the pixels of URP's default, on a pass that runs over the whole screen.
            _bloom.downscale.Override(BloomDownscaleMode.Quarter);
            _volume.sharedProfile = profile;
        }
    }
}
