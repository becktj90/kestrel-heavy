// B8: draws SmearPlan. One child renderer per fast piece; its mesh holds every copy, so a smear is one small draw.
using Kestrel.Kit;
using UnityEngine;
using UnityEngine.Rendering;

namespace Kestrel.Game.Environment
{
    public sealed class MotionSmear
    {
        /// <summary>The feature's switch.</summary>
        public static bool Enabled = true;
        public const string ShaderPath = "Shaders/KH_Smear";
        /// <summary>Just inside the piece, so a copy sliding along its own side does not flicker against it.</summary>
        const float Inside = 0.97f;
        static readonly int BackId = Shader.PropertyToID("_Back"), TintId = Shader.PropertyToID("_Tint"), GlowId = Shader.PropertyToID("_Glow");
        static Material _material;

        readonly MeshRenderer _renderer;
        readonly MaterialPropertyBlock _block = new MaterialPropertyBlock();
        readonly Color _tint;

        MotionSmear(MeshRenderer r, Color tint) { _renderer = r; _tint = tint; }

        public bool Alive => _renderer != null;
        public bool Showing => _renderer != null && _renderer.enabled;

        /// <summary><paramref name="size"/> is the copy's local scale under <paramref name="piece"/>. Null when the shader cannot run.</summary>
        public static MotionSmear On(Transform piece, Mesh copies, Vector3 size, Color tint)
        {
            if (_material == null)
            {
                var shader = Resources.Load<Shader>(ShaderPath);
                if (!FxMaterials.Usable(shader)) return null;
                _material = new Material(shader) { name = "KH_Smear", hideFlags = HideFlags.HideAndDontSave };
            }
            var go = new GameObject("Smear") { hideFlags = HideFlags.HideAndDontSave, layer = piece.gameObject.layer };
            go.transform.SetParent(piece, false);
            go.transform.localScale = size * Inside;
            go.AddComponent<MeshFilter>().sharedMesh = copies;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = _material;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.enabled = false;
            return new MotionSmear(r, tint);
        }

        public void Hide() { if (_renderer != null && _renderer.enabled) _renderer.enabled = false; }

        public void Destroy()
        {
            if (_renderer == null) return;
            if (Application.isPlaying) Object.Destroy(_renderer.gameObject); else Object.DestroyImmediate(_renderer.gameObject);
        }

        /// <summary>Places the copies along the body's last moments. <paramref name="size"/> is the body's full size in metres.</summary>
        public void Pose(in DebrisBody b, Vector3 size, Color glow)
        {
            if (_renderer == null) return;
            var v = new Vector3(b.V.X, b.V.Y, b.V.Z);
            var w = new Vector3(b.W.X, b.W.Y, b.W.Z);
            float spin = w.magnitude, tip = SmearPlan.TipSpeed(v.magnitude, spin, size.y), weight = SmearPlan.Weight(tip);
            _renderer.enabled = weight > 0f;
            if (weight <= 0f) return;
            float back = SmearPlan.LookBack(tip, Mathf.Min(size.x, size.y));
            var r = new Quaternion(b.R.X, b.R.Y, b.R.Z, b.R.W);
            var p = new Vector3(b.P.X, b.P.Y, b.P.Z);
            var was = spin > 1e-4f ? Quaternion.AngleAxis(-spin * back * Mathf.Rad2Deg, w / spin) * r : r;
            // In the piece's own space, so it holds however the rocket it hangs from is placed later in the frame.
            _block.SetMatrix(BackId, Matrix4x4.TRS(p, r, size).inverse * Matrix4x4.TRS(p - v * back, was, size));
            _block.SetColor(TintId, new Color(_tint.r, _tint.g, _tint.b, weight));
            _block.SetColor(GlowId, glow);
            _renderer.SetPropertyBlock(_block);
        }

        /// <summary>SmearPlan.Copies of a mesh in one; uv.x is how far back along the path the copy sits, 0..1.</summary>
        public static Mesh Copies(Mesh one, string name)
        {
            const int n = SmearPlan.Copies;
            Vector3[] v = one.vertices, nn = one.normals; int[] t = one.triangles;
            var vs = new Vector3[v.Length * n]; var ns = new Vector3[v.Length * n]; var uv = new Vector2[v.Length * n]; var ts = new int[t.Length * n];
            for (int k = 0; k < n; k++)
            {
                for (int i = 0; i < v.Length; i++) { int o = k * v.Length + i; vs[o] = v[i]; ns[o] = nn[i]; uv[o] = new Vector2((k + 1f) / n, 0f); }
                for (int i = 0; i < t.Length; i++) ts[k * t.Length + i] = t[i] + k * v.Length;
            }
            var m = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave, vertices = vs, normals = ns, uv = uv, triangles = ts };
            m.bounds = new Bounds(Vector3.zero, Vector3.one * (2f + 2f * n));   // the shader moves the copies off the mesh
            return m;
        }
    }
}
