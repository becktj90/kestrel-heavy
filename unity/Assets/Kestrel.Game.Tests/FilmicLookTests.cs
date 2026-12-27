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
        public void TheRendererCarriesUrpPostResources()
        {
            var text = File.ReadAllText(Path.Combine(Application.dataPath, "Settings/Quality/KH_Renderer.asset"));
            StringAssert.DoesNotContain("postProcessData: {fileID: 0}", text);
        }

        [Test]
        public void SwitchingTiers_TurnsTheLookOnAndOff()
        {
            bool was = Kestrel.Kit.FilmicLook.On;
            try
            {
                Kestrel.Kit.FilmicLook.Set(true);
                Assert.IsTrue(Kestrel.Kit.FilmicLook.On);
                Kestrel.Kit.FilmicLook.Set(false);
                Assert.IsFalse(Kestrel.Kit.FilmicLook.On);
            }
            finally { Kestrel.Kit.FilmicLook.Set(was); }
        }
    }
}
