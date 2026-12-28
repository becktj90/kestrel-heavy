// B3: the smoke shader compiles, and exactly one ground cloud draws per tier.
using Kestrel.Kit;
using Kestrel.Slice;
using NUnit.Framework;
using UnityEngine;

namespace Kestrel.Game.Tests
{
    public class GpuSmokeTests
    {
        [Test]
        public void TheSmokeAndSkyShadersCompile()
        {
            foreach (var path in new[] { GpuSmoke.ShaderResource, "Shaders/KH_Sky", "Shaders/KH_GroundFog" })
            {
                var sh = Resources.Load<Shader>(path);
                Assert.IsNotNull(sh, path);
                Assert.IsFalse(UnityEditor.ShaderUtil.ShaderHasError(sh), path);
            }
        }

        [Test]
        public void ASmokeEffectIsOneMeshWithinItsCap()
        {
            var pad = new GameObject("pad");
            try
            {
                float now = 0f;
                var s = GpuSmoke.Create(pad.transform, "test", 48, 6f, () => now);
                s.AimAlongGround(null, null, null, 20f, 60f, 5f, 20f);
                var mesh = s.GetComponent<MeshFilter>().sharedMesh;
                Assert.AreEqual(48 * 4, mesh.vertexCount);
                Assert.AreEqual(1, s.GetComponent<MeshRenderer>().sharedMaterials.Length);
                Assert.IsFalse(s.Drawing, "nothing before ignition");
                s.Run(true, 1f); now = 3f; s.Run(true, 1f);
                Assert.IsTrue(s.Drawing);
                s.Run(false, 0f); now = 9.1f; s.Run(false, 0f);
                Assert.IsFalse(s.Drawing, "switched off once the last particle is gone");
            }
            finally { Object.DestroyImmediate(pad); }
        }

        [Test]
        public void LowDrawsNoGpuSmoke_SoTheCpuCloudStays()
        {
            var pad = new GameObject("pad");
            try { Assert.IsNull(GpuSmoke.Create(pad.transform, "low", GpuSmokePlan.Cap(GpuSmokePlan.LaunchCaps, 0), 6f, () => 0f)); }
            finally { Object.DestroyImmediate(pad); }
        }
    }
}
