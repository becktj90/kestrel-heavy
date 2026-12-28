// Draws the flame trench, deflector and deck detail. Four shared kit materials, no child
// GameObjects, culled with the large-detail distance so a phone does not keep them forever.
using Kestrel.Kit;
using UnityEngine;
using UnityEngine.Rendering;

namespace Kestrel.Pad
{
    [DisallowMultipleComponent]
    public sealed class PadDetailRenderer : MonoBehaviour
    {
        /// <summary>B7's switch for the railings, cabinets and trays (PadGreebleLayout).</summary>
        public static bool Greebles = true;
        Mesh _concrete, _refractory, _galvanized, _markings, _box;
        readonly System.Collections.Generic.List<(InstanceBatch batch, Matrix4x4[] local)> _greebles = new System.Collections.Generic.List<(InstanceBatch, Matrix4x4[])>();

        public Mesh MeshFor(MaterialRole role)
        {
            switch (role)
            {
                case MaterialRole.Concrete: return _concrete;
                case MaterialRole.Refractory: return _refractory;
                case MaterialRole.Galvanized: return _galvanized;
                case MaterialRole.WarningStripes: return _markings;
                default: return null;
            }
        }

        /// <summary>The shared kit material. Callers must not instantiate a copy.</summary>
        public Material MaterialFor(MaterialRole role) => MaterialLibrary.Get(role);

        public void Build(PadLayout layout)
        {
            ClearMeshes();
            if (layout == null || layout.Trench == null) return;
            var built = TrenchMeshBuilder.Build(layout.Trench, TrenchGrammar.SurfaceRadius(layout));
            _concrete = PadMeshUpload.Upload(built.Concrete, "KH_PadConcrete");
            _refractory = PadMeshUpload.Upload(built.Refractory, "KH_PadRefractory");
            _galvanized = PadMeshUpload.Upload(built.Galvanized, "KH_PadGrating");
            _markings = PadMeshUpload.Upload(built.Markings, "KH_PadMarks");
            BuildGreebles(layout);
        }

        void BuildGreebles(PadLayout layout)
        {
            _box = KitMesh.Beam(1f, 1f);   // one metre along +Y from its base
            var all = PadGreebleLayout.Build(layout);
            foreach (PadGreebleKind kind in System.Enum.GetValues(typeof(PadGreebleKind)))
            {
                var local = new System.Collections.Generic.List<Matrix4x4>();
                foreach (var g in all)
                    if (g.Kind == kind) local.Add(Matrix4x4.TRS(new Vector3(g.X, g.Y, g.Z), Quaternion.Euler(0f, g.YawDeg, 0f), new Vector3(g.Width, g.Height, g.Depth)));
                if (local.Count == 0) continue;
                var role = kind == PadGreebleKind.Rail ? MaterialRole.SafetyYellowSteel : kind == PadGreebleKind.Cabinet ? MaterialRole.PaintedSteel : MaterialRole.Galvanized;
                _greebles.Add((new InstanceBatch(_box, MaterialLibrary.Get(role), DetailSize.Medium) { Shadows = kind == PadGreebleKind.Cabinet ? ShadowCastingMode.On : ShadowCastingMode.Off }, local.ToArray()));
            }
        }

        void LateUpdate()
        {
            if (_concrete == null && _refractory == null) return;
            var cam = Camera.main;
            if (cam == null) return;
            int q = Mathf.Clamp(QualitySettings.GetQualityLevel(), 0, 2);
            float cull = LodPolicy.CullDistance(q, DetailSize.Large);
            if ((cam.transform.position - transform.position).sqrMagnitude > cull * cull) return;
            var matrix = transform.localToWorldMatrix;
            var shadows = q <= KitBudgets.Low ? ShadowCastingMode.Off : ShadowCastingMode.On;
            Draw(_concrete, MaterialRole.Concrete, matrix, shadows);
            Draw(_refractory, MaterialRole.Refractory, matrix, shadows);
            Draw(_galvanized, MaterialRole.Galvanized, matrix, shadows);
            Draw(_markings, MaterialRole.WarningStripes, matrix, shadows);
            if (!Greebles || q <= KitBudgets.Low) return;
            foreach (var (batch, local) in _greebles)
            {
                batch.Clear();
                foreach (var m in local) batch.Add(matrix * m);
                batch.Draw(cam.transform.position, q);
            }
        }

        void Draw(Mesh mesh, MaterialRole role, Matrix4x4 matrix, ShadowCastingMode shadows)
        {
            if (mesh == null) return;
            var mat = MaterialLibrary.Get(role);
            if (mat == null) return;
            var rp = new RenderParams(mat)
            {
                shadowCastingMode = shadows,
                layer = gameObject.layer,
                receiveShadows = true,
                lightProbeUsage = LightProbeUsage.Off,
            };
            Graphics.RenderMesh(rp, mesh, 0, matrix);
        }

        public void ClearMeshes()
        {
            Kill(_concrete); Kill(_refractory); Kill(_galvanized); Kill(_markings); Kill(_box);
            _concrete = _refractory = _galvanized = _markings = _box = null;
            _greebles.Clear();
        }

        static void Kill(Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) Destroy(o);
            else DestroyImmediate(o);
        }

        void OnDestroy() => ClearMeshes();
    }
}
