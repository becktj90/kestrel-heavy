// Draws GreebleLayout's boxes: one shared mesh, two shared materials, two instanced draws. Medium and up.
using System.Collections.Generic;
using Kestrel.Kit;
using UnityEngine;

namespace Kestrel.Vehicle
{
    [ExecuteAlways]
    public sealed class GreebleCluster : MonoBehaviour
    {
        public const string MeshKey = "greeble/box";
        /// <summary>The feature's switch, for the rocket and the pad.</summary>
        public static bool Enabled = true;
        public Camera ViewCamera;
        public Renderer Gate;
        /// <summary>Rocket height (m) of the lowest part still attached: detail on a dropped stage goes with it.</summary>
        public float KeptBase;

        List<GreebleBox> _boxes = new List<GreebleBox>();
        InstanceBatch _dark, _metal;
        bool _held;

        public void Init(List<GreebleBox> boxes) { _boxes = boxes ?? new List<GreebleBox>(); }

        void LateUpdate()
        {
            int quality = Mathf.Clamp(QualitySettings.GetQualityLevel(), 0, 2);
            if (!Enabled || _boxes.Count == 0 || quality <= KitBudgets.Low || (Gate != null && !Gate.enabled)) return;
            var cam = ViewCamera != null ? ViewCamera : Camera.main;
            if (cam == null) return;
            var eye = cam.transform.position;
            int lod = LodPolicy.Select(quality, DetailSize.Medium, Vector3.Distance(eye, transform.position));
            if (lod < 0 || !Ready()) return;
            _dark.Clear(); _metal.Clear();
            var world = transform.localToWorldMatrix;
            for (int i = 0; i < _boxes.Count; i++)
            {
                var b = _boxes[i];
                if (b.Y < KeptBase || !GreebleLayout.Draws(b.Kind, lod)) continue;
                (b.Dark ? _dark : _metal).Add(world * Matrix4x4.TRS(new Vector3(b.X, b.Y, b.Z), Quaternion.Euler(0f, b.YawDeg, 0f), new Vector3(b.Width, b.Height, b.Depth)));
            }
            _dark.Draw(eye, quality); _metal.Draw(eye, quality);
        }

        bool Ready()
        {
            if (_held) return true;
            var mesh = SharedMeshes.Acquire(MeshKey, () => BayBuilder.FromData(LiveryMesh.Box(), "KH_Greeble"));
            _held = true;
            _dark = new InstanceBatch(mesh, VehicleLook.Ink(), DetailSize.Medium) { Shadows = UnityEngine.Rendering.ShadowCastingMode.Off };
            _metal = new InstanceBatch(mesh, VehicleLook.Metal(), DetailSize.Medium) { Shadows = UnityEngine.Rendering.ShadowCastingMode.Off };
            return true;
        }

        void OnDestroy() { if (_held) SharedMeshes.Release(MeshKey); _held = false; }
    }
}
