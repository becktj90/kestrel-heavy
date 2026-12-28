// B1: ACES runs on the HDR tiers only, and the renderer carries URP's post resources (without them it silently does nothing).
using System.IO;
using Kestrel.Game.Quality;
using NUnit.Framework;
using UnityEngine;

namespace Kestrel.Game.Tests
{
    public class FilmicLookTests
    {
        [Test]
        public void OnlyHdrTiersUseAces_SoMediumPaysNothing()
        {
            var table = QualityTable.Load();
            foreach (var p in table.presets) Assert.AreEqual(p.hdr, p.Aces, p.id);
            Assert.IsFalse(table.presets[table.IndexOf("medium")].Aces);
            Assert.IsTrue(table.presets[table.IndexOf("high")].Aces);
        }

        [Test]
        public void BloomFollowsTheTierSwitch_AndOnlyRunsWithTheCurve()
        {
            var table = QualityTable.Load();
            foreach (var p in table.presets) Assert.AreEqual(p.hdr && p.bloom, p.Bloom, p.id);
            Assert.IsFalse(table.presets[table.IndexOf("medium")].Bloom);
            Assert.IsTrue(table.presets[table.IndexOf("high")].Bloom);
            foreach (var p in table.presets) { Assert.AreEqual(p.hdr, p.fog, "fog " + p.id); Assert.AreEqual(p.hdr, p.scatter, "scatter " + p.id); }
        }

        [Test]
        public void HotMaterialsGoAboveWhiteOnlyWhileBloomRuns()
        {
            bool tier = Kestrel.Kit.FilmicLook.Tier, flight = Kestrel.Kit.FilmicLook.InFlight, bloom = Kestrel.Kit.FilmicLook.BloomTier;
            var m = Kestrel.Kit.FxMaterials.Particle(null, "glow-test", true);
            try
            {
                Kestrel.Kit.FilmicLook.InFlight = false;
                Kestrel.Kit.FilmicLook.BloomTier = true;
                Kestrel.Kit.FilmicLook.Set(true);
                var normal = m.GetColor("_BaseColor");
                Kestrel.Kit.HdrGlow.Register(m, 3f);
                Assert.AreEqual(normal, m.GetColor("_BaseColor"), "hangar");
                Kestrel.Kit.FilmicLook.InFlight = true;
                Assert.AreEqual(normal.r * 3f, m.GetColor("_BaseColor").r, 1e-3f, "flight");
                Assert.AreEqual(normal.a, m.GetColor("_BaseColor").a, 1e-3f, "alpha is not touched");
                Kestrel.Kit.FilmicLook.BloomTier = false;
                Assert.AreEqual(normal, m.GetColor("_BaseColor"), "bloom switched off");
            }
            finally
            {
                Kestrel.Kit.FilmicLook.BloomTier = bloom; Kestrel.Kit.FilmicLook.Set(tier); Kestrel.Kit.FilmicLook.InFlight = flight;
                Object.DestroyImmediate(m);
            }
        }

        [Test]
        public void TheRendererCarriesUrpPostResources()
        {
            var text = File.ReadAllText(Path.Combine(Application.dataPath, "Settings/Quality/KH_Renderer.asset"));
            StringAssert.DoesNotContain("postProcessData: {fileID: 0}", text);
        }

        [Test]
        public void TheLookNeedsAnHdrTier_AndTheFlightOnScreen()
        {
            bool tier = Kestrel.Kit.FilmicLook.Tier, flight = Kestrel.Kit.FilmicLook.InFlight;
            try
            {
                Kestrel.Kit.FilmicLook.InFlight = true;
                Kestrel.Kit.FilmicLook.Set(true);
                Assert.IsTrue(Kestrel.Kit.FilmicLook.On);
                Kestrel.Kit.FilmicLook.InFlight = false;
                Assert.IsFalse(Kestrel.Kit.FilmicLook.On, "the hangar shares the camera and keeps its own colours");
                Kestrel.Kit.FilmicLook.InFlight = true;
                Kestrel.Kit.FilmicLook.Set(false);
                Assert.IsFalse(Kestrel.Kit.FilmicLook.On, "Medium and Low");
            }
            finally { Kestrel.Kit.FilmicLook.Set(tier); Kestrel.Kit.FilmicLook.InFlight = flight; }
        }
    }
}
