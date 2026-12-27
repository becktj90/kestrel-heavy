// B10: draws HullFracture. Built when a break-up starts, thrown away with it.
using System.Collections.Generic;
using Kestrel.Kit;
using Kestrel.Vehicle;
using UnityEngine;
using UnityEngine.Rendering;

namespace Kestrel.Game.Failure
{
    public sealed class HullPlates
    {
        /// <summary>The feature's switch.</summary>
        public static bool Enabled = true;

        readonly List<HullPlate> _plates;
        readonly List<Mesh> _meshes = new List<Mesh>();
        readonly Transform[] _nodes;
        readonly Transform _root;
        readonly Material _paint, _bare;
        readonly float _radius, _half;
        readonly int _seed;

        public int Count => _plates.Count;

        /// <summary>Null when the tier, the switch or a missing material says no.</summary>
        public static HullPlates Build(Transform rocket, float jointY, float radius, float half, int quality, Color paint)
        {
            int count = Enabled ? HullFracture.Count(quality) : 0;
            if (count == 0 || !(half > 0f)) return null;
            var skin = FxMaterials.Solid(paint, "HullPlate");
            var bare = FxMaterials.Solid(new Color(0.24f, 0.22f, 0.21f), "HullPlateInside");
            if (skin == null || bare == null) { if (skin != null) Object.Destroy(skin); if (bare != null) Object.Destroy(bare); return null; }
            return new HullPlates(rocket, jointY, radius, half, count, skin, bare);
        }

        HullPlates(Transform rocket, float jointY, float radius, float half, int count, Material paint, Material bare)
        {
            _radius = radius; _half = half; _paint = paint; _bare = bare;
            _seed = Mathf.RoundToInt(jointY * 100f);
            _plates = HullFracture.Cells(radius, half, count, _seed);
            _root = new GameObject("HullPlates") { layer = rocket.gameObject.layer }.transform;
            _root.SetParent(rocket, false);
            _root.localPosition = new Vector3(0f, jointY, 0f);
            _nodes = new Transform[_plates.Count];
            for (int i = 0; i < _plates.Count; i++)
            {
                var node = new GameObject("Plate" + i) { layer = rocket.gameObject.layer }.transform;
                node.SetParent(_root, false);
                Side(node, HullFracture.Mesh(_plates[i], radius, true), paint);
                Side(node, HullFracture.Mesh(_plates[i], radius, false), bare);
                _nodes[i] = node;
            }
        }

        void Side(Transform node, MeshData data, Material mat)
        {
            var mesh = BayBuilder.FromData(data, "KH_HullPlate");
            _meshes.Add(mesh);
            var go = new GameObject("Side") { layer = node.gameObject.layer };
            go.transform.SetParent(node, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
        }

        public void Pose(float age, bool reduceMotion)
        {
            for (int i = 0; i < _nodes.Length; i++)
            {
                if (_nodes[i] == null) continue;
                var p = HullFracture.Pose(_plates[i], i, _seed, _radius, _half, age, reduceMotion);
                _nodes[i].localPosition = new Vector3(p.X, p.Y, p.Z);
                _nodes[i].localRotation = Quaternion.AngleAxis(p.SpinDeg, new Vector3(p.AxisX, p.AxisY, p.AxisZ));
            }
        }

        public void Destroy()
        {
            if (_root != null) Object.Destroy(_root.gameObject);
            foreach (var m in _meshes) if (m != null) Object.Destroy(m);
            _meshes.Clear();
            Object.Destroy(_paint); Object.Destroy(_bare);
        }
    }
}
