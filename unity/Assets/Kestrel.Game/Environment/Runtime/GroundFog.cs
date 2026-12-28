// B4: ground haze over the flight view. One camera-filling quad after the opaque scene; the shader reads the depth texture and
// adds up the haze between the eye and whatever is there. Off (no draw at all) on tiers without it, above 12 km, and in the hangar.
using Kestrel.Kit;
using UnityEngine;
using UnityEngine.Rendering;

namespace Kestrel.Game.Environment
{
    [RequireComponent(typeof(SkyRig))]
    public sealed class GroundFog : MonoBehaviour
    {
        public const string ShaderResource = "Shaders/KH_GroundFog";
        /// <summary>World height of the ground plane. SliceApp sets it: the flight moves the world under the camera.</summary>
        public static float GroundY { get; set; }

        static readonly int ColorId = Shader.PropertyToID("_FogColor"), SunId = Shader.PropertyToID("_FogSun"), SunDirId = Shader.PropertyToID("_FogSunDir"),
            LayerId = Shader.PropertyToID("_Layer"), LimitId = Shader.PropertyToID("_Limit"), NoiseId = Shader.PropertyToID("_Noise");
        SkyRig _rig; Material _mat; MeshRenderer _quad; Mesh _mesh; bool _wanted, _broken;

        public bool Drawing => _wanted;

        void OnEnable() { _rig = GetComponent<SkyRig>(); RenderPipelineManager.beginCameraRendering += ShowOnlyToView; }
        void OnDisable() { RenderPipelineManager.beginCameraRendering -= ShowOnlyToView; _wanted = false; if (_quad != null) _quad.forceRenderingOff = true; }

        void LateUpdate()
        {
            float strength = FilmicLook.FogTier && FilmicLook.InFlight && !_broken && _rig != null && _rig.View != null
                ? GroundFogPlan.Strength(_rig.AltitudeM, _rig.Grade.SunElevationDeg, _rig.Grade.Haze) : 0f;
            _wanted = strength > 0.002f && Build();
            if (!_wanted) return;
            var horizon = _rig.HorizonDrawn;
            var toSun = _rig.SunLight != null ? -_rig.SunLight.transform.forward : Vector3.up;
            float day = Mathf.Clamp01(RenderSettings.ambientIntensity);
            _mat.SetVector(ColorId, new Vector4(horizon.r, horizon.g, horizon.b, 1f));
            var sun = _rig.SunLight != null ? _rig.SunLight.color : Color.white;
            _mat.SetVector(SunId, new Vector4(sun.r, sun.g, sun.b, 0.35f * day));
            _mat.SetVector(SunDirId, toSun);
            _mat.SetVector(LayerId, new Vector4(GroundY, GroundFogPlan.LayerM, strength / GroundFogPlan.SightM, GroundFogPlan.ClearM));
            _mat.SetVector(LimitId, new Vector4(GroundFogPlan.MaxOpacity, Time.time, 0f, 0f));
        }

        bool Build()
        {
            if (_quad != null) return true;
            var shader = Resources.Load<Shader>(ShaderResource);
            if (!FxMaterials.Usable(shader)) { _broken = true; return false; }
            // Under every other see-through thing: smoke, plume and halos draw over it.
            _mat = new Material(shader) { name = "KH_GroundFog", renderQueue = (int)RenderQueue.Transparent - 50 };
            _mat.SetTexture(NoiseId, GpuSmoke.Noise());
            _mesh = new Mesh { name = "KH_GroundFog", hideFlags = HideFlags.HideAndDontSave };
            _mesh.vertices = new[] { new Vector3(-1f, -1f), new Vector3(1f, -1f), new Vector3(1f, 1f), new Vector3(-1f, 1f) };
            _mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            _mesh.bounds = new Bounds(new Vector3(0f, 0f, 2f), Vector3.one * 2f);   // the shader places it; this only keeps it from being culled
            var go = new GameObject("KH_GroundFog") { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(_rig.View.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = _mesh;
            _quad = go.AddComponent<MeshRenderer>();
            _quad.sharedMaterial = _mat;
            _quad.shadowCastingMode = ShadowCastingMode.Off; _quad.receiveShadows = false;
            _quad.lightProbeUsage = LightProbeUsage.Off; _quad.reflectionProbeUsage = ReflectionProbeUsage.Off;
            _quad.forceRenderingOff = true;
            return true;
        }

        void ShowOnlyToView(ScriptableRenderContext ctx, Camera cam)
        {
            if (_quad != null) _quad.forceRenderingOff = !_wanted || _rig == null || cam != _rig.View;
        }

        void OnDestroy()
        {
            if (_quad != null) Destroy(_quad.gameObject);
            if (_mat != null) Destroy(_mat);
            if (_mesh != null) Destroy(_mesh);
        }
    }
}
