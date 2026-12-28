// B3 (docs/graphics-keywords.md): smoke that moves on the GPU. One mesh of quads holds each particle's start, heading and seeds;
// KH_GpuSmoke places, turns, lights and fades them from a clock. No compute shader, no package, one draw call per effect.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Kestrel.Kit
{
    public sealed class GpuSmoke : MonoBehaviour
    {
        public const string ShaderResource = "Shaders/KH_GpuSmoke";
        static readonly int TimeId = Shader.PropertyToID("_Clock"), MoveId = Shader.PropertyToID("_Move"), SizeId = Shader.PropertyToID("_Size"),
            LitId = Shader.PropertyToID("_Lit"), ShadeId = Shader.PropertyToID("_Shade"), FireId = Shader.PropertyToID("_Fire"), NoiseId = Shader.PropertyToID("_Noise");
        static Texture2D _noise;

        Material _mat; Mesh _mesh; MeshRenderer _renderer;
        float _start = -1f, _stop, _life, _reach, _fire;
        bool _running;
        System.Func<float> _clock;

        /// <summary>Quads in the mesh: the effect's hard cap.</summary>
        public int Count { get; private set; }
        public bool Drawing => _renderer != null && _renderer.enabled;

        /// <summary>Null when the tier draws none or the shader is missing; the caller then keeps its old effect.</summary>
        public static GpuSmoke Create(Transform parent, string name, int count, float life, System.Func<float> clock)
        {
            if (count <= 0) return null;
            var shader = Resources.Load<Shader>(ShaderResource);
            if (!FxMaterials.Usable(shader)) return null;
            var go = new GameObject(name) { layer = parent != null ? parent.gameObject.layer : 0 };
            go.transform.SetParent(parent, false);
            var s = go.AddComponent<GpuSmoke>();
            s.Count = count; s._life = life; s._clock = clock;
            s._mat = new Material(shader) { name = name, renderQueue = (int)RenderQueue.Transparent + 1 };
            s._mat.SetTexture(NoiseId, Noise());
            s._mesh = new Mesh { name = name };
            go.AddComponent<MeshFilter>().sharedMesh = s._mesh;
            s._renderer = go.AddComponent<MeshRenderer>();
            s._renderer.sharedMaterial = s._mat;
            s._renderer.shadowCastingMode = ShadowCastingMode.Off; s._renderer.receiveShadows = false;
            s._renderer.lightProbeUsage = LightProbeUsage.Off; s._renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            s._renderer.enabled = false;
            return s;
        }

        /// <summary>Along the ground: from each source quad (or a ring when there are none), outward, resting on local y = 0.</summary>
        public void AimAlongGround(Vector3[] centers, Vector3[] outward, float[] width, float ringRadius, float reach, float sizeStart, float sizeEnd)
        {
            var at = new Vector3[Count]; var dir = new Vector3[Count];
            for (int i = 0; i < Count; i++)
            {
                float a = Hash(i, 1), b = Hash(i, 2);
                if (centers != null && centers.Length > 0)
                {
                    int m = i % centers.Length;
                    var d = outward[m]; d.y = 0f; d = d.sqrMagnitude < 1e-6f ? Vector3.forward : d.normalized;
                    var side = Vector3.Cross(Vector3.up, d);
                    at[i] = new Vector3(centers[m].x, 0f, centers[m].z) + side * ((a - 0.5f) * width[m]);
                    dir[i] = Quaternion.AngleAxis((a - 0.5f) * 80f + (b - 0.5f) * 30f, Vector3.up) * d;
                }
                else
                {
                    float ang = a * Mathf.PI * 2f;
                    dir[i] = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                    at[i] = dir[i] * ringRadius;
                }
                dir[i] *= 0.45f + 0.55f * Hash(i, 3);
            }
            Fill(at, dir, 1f, reach, sizeStart, sizeEnd);
            _mat.SetVector(MoveId, new Vector4(reach, sizeEnd * 0.45f, 1f, 0f));   // reach, rise, rests on the ground
        }

        /// <summary>One puff in vacuum: every particle born in the first tenth of a second, thrown out in a flattened ball.</summary>
        public void AimBurst(float reach, float sizeStart, float sizeEnd)
        {
            var at = new Vector3[Count]; var dir = new Vector3[Count];
            for (int i = 0; i < Count; i++)
            {
                float ang = Hash(i, 1) * Mathf.PI * 2f, y = (Hash(i, 2) - 0.5f) * 0.9f, r = Mathf.Sqrt(1f - y * y);
                dir[i] = new Vector3(Mathf.Cos(ang) * r, y, Mathf.Sin(ang) * r) * (0.4f + 0.6f * Hash(i, 3));
            }
            Fill(at, dir, 0.1f / _life, reach, sizeStart, sizeEnd);
            _mat.SetVector(MoveId, new Vector4(reach, 0f, 0f, 0f));
        }

        void Fill(Vector3[] at, Vector3[] dir, float phaseSpan, float reach, float sizeStart, float sizeEnd)
        {
            _reach = reach;
            var v = new List<Vector3>(Count * 4); var n = new List<Vector3>(Count * 4);
            var uv = new List<Vector4>(Count * 4); var tri = new List<int>(Count * 6);
            var box = new Bounds(at[0], Vector3.zero);
            for (int i = 0; i < Count; i++)
            {
                float phase = (i + Hash(i, 4)) / Count * phaseSpan, seed = Hash(i, 5);
                for (int k = 0; k < 4; k++)
                {
                    v.Add(at[i]); n.Add(dir[i]);
                    uv.Add(new Vector4(k == 1 || k == 2 ? 1f : -1f, k >= 2 ? 1f : -1f, phase, seed));
                }
                int q = i * 4; tri.Add(q); tri.Add(q + 2); tri.Add(q + 1); tri.Add(q); tri.Add(q + 3); tri.Add(q + 2);
                box.Encapsulate(at[i] + dir[i] * reach);
                box.Encapsulate(at[i]);
            }
            _mesh.Clear();
            _mesh.SetVertices(v); _mesh.SetNormals(n); _mesh.SetUVs(0, uv); _mesh.SetTriangles(tri, 0);
            box.Expand(sizeEnd * 3f);
            _mesh.bounds = box;   // the vertices only hold start points
            _mat.SetVector(SizeId, new Vector4(sizeStart, sizeEnd, _life, 0f));
        }

        /// <summary>Drive a running source. <paramref name="fire01"/> lights the smoke orange from the middle.</summary>
        public void Run(bool on, float fire01)
        {
            float now = _clock();
            if (on && !_running) { _start = now; }
            if (!on && _running) _stop = now - _start;
            _running = on;
            _fire = fire01;
            Push(now);
        }

        /// <summary>Set off one puff at a point in the parent's space.</summary>
        public void Pop(Vector3 localPosition)
        {
            transform.localPosition = localPosition;
            _start = _clock(); _stop = _life * 0.5f; _running = false;   // half a life: long enough for every first birth, too short for a second
            Push(_start);
        }

        void LateUpdate() { if (_start >= 0f) Push(_clock()); }

        void Push(float now)
        {
            if (_renderer == null) return;
            float t = _start < 0f ? -1f : now - _start, stop = _running ? float.MaxValue : _stop;
            bool draw = t >= 0f && !GpuSmokePlan.Finished(t, _life, stop);
            if (_renderer.enabled != draw) _renderer.enabled = draw;
            if (!draw) { if (!_running) _start = -1f; return; }
            _mat.SetVector(TimeId, new Vector4(t, _running ? 1e6f : _stop, 0f, 0f));
            float day = Mathf.Clamp(RenderSettings.ambientIntensity, 0.15f, 1f);
            _mat.SetColor(LitId, new Color(0.98f * day, 0.96f * day, 0.92f * day, 0.92f));
            _mat.SetColor(ShadeId, new Color(0.46f * day, 0.49f * day, 0.55f * day, 1f));
            _mat.SetVector(FireId, new Vector4(1f, 0.52f, 0.18f, 0f) * _fire + new Vector4(0f, 0f, 0f, Mathf.Max(1f, _reach * 0.35f)));
        }

        void OnDestroy()
        {
            if (Application.isPlaying) { Destroy(_mat); Destroy(_mesh); }
            else { DestroyImmediate(_mat); DestroyImmediate(_mesh); }
        }

        static float Hash(int i, int salt)
        {
            uint h = (uint)i * 374761393u + (uint)salt * 668265263u;
            h = (h ^ (h >> 13)) * 1274126177u;
            return ((h ^ (h >> 16)) & 0xFFFFFF) / 16777216f;
        }

        /// <summary>Tiling cloud noise: slope in red and green, height in blue. Made once, 128 x 128.</summary>
        public static Texture2D Noise()
        {
            if (_noise != null) return _noise;
            const int n = 128;
            var h = new float[n * n];
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
            {
                float sum = 0f, amp = 0.5f;
                for (int cells = 4; cells <= 32; cells *= 2, amp *= 0.5f) sum += amp * Value(x * cells / (float)n, y * cells / (float)n, cells);
                h[y * n + x] = sum / 0.9375f;
            }
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
            {
                float dx = h[y * n + (x + 1) % n] - h[y * n + (x + n - 1) % n], dy = h[((y + 1) % n) * n + x] - h[((y + n - 1) % n) * n + x];
                px[y * n + x] = new Color(Mathf.Clamp01(0.5f + dx * 4f), Mathf.Clamp01(0.5f + dy * 4f), h[y * n + x], 1f);
            }
            _noise = new Texture2D(n, n, TextureFormat.RGBA32, true, true) { name = "KH_SmokeNoise", wrapMode = TextureWrapMode.Repeat, hideFlags = HideFlags.HideAndDontSave };
            _noise.SetPixels32(px); _noise.Apply(true, true);
            return _noise;
        }

        static float Value(float x, float y, int cells)
        {
            int x0 = (int)x, y0 = (int)y; float fx = x - x0, fy = y - y0;
            fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy);
            float C(int a, int b) => Hash((b % cells) * 57 + a % cells, cells);
            return Mathf.Lerp(Mathf.Lerp(C(x0, y0), C(x0 + 1, y0), fx), Mathf.Lerp(C(x0, y0 + 1), C(x0 + 1, y0 + 1), fx), fy);
        }
    }
}
