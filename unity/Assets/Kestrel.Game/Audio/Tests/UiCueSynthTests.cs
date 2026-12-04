using System;
using NUnit.Framework;

namespace Kestrel.Game.Audio.Tests
{
    public class UiCueSynthTests
    {
        [Test]
        public void EveryNamedCueRendersSoftBoundedAudio()
        {
            foreach (var name in UiCueSynth.Names)
            {
                var data = UiCueSynth.Render(name);
                Assert.IsNotNull(data, name);
                float seconds = (float)data.Length / UiCueSynth.SampleRate;
                Assert.Greater(seconds, 0.04f, name + " is long enough to hear");
                Assert.Less(seconds, 0.6f, name + " stays a cue, not a jingle");
                float peak = 0f, energy = 0f;
                foreach (var s in data)
                {
                    Assert.IsFalse(float.IsNaN(s) || float.IsInfinity(s), name);
                    peak = Math.Max(peak, Math.Abs(s));
                    energy += s * s;
                }
                Assert.AreEqual(UiCueSynth.Peak, peak, 1e-4f, name + " peak is normalized");
                Assert.Less(UiCueSynth.Peak, 0.9f, "headroom for stacked cues");
                Assert.Greater(energy, 1f, name + " is not silent");
                Assert.AreEqual(0f, data[0], 1e-3f, name + " starts at zero (no click)");
                Assert.AreEqual(0f, data[data.Length - 1], 1e-3f, name + " ends at zero (no click)");
            }
        }

        [Test]
        public void RenderIsDeterministicAndUnknownIsNull()
        {
            CollectionAssert.AreEqual(UiCueSynth.Render(UiCueSynth.FixAll), UiCueSynth.Render(UiCueSynth.FixAll));
            Assert.IsNull(UiCueSynth.Render("nope"));
            Assert.IsFalse(UiCueSynth.Has("nope"));
            Assert.AreEqual(0f, UiCueSynth.DurationSec("nope"));
        }

        [Test]
        public void CuesDifferFromEachOther()
        {
            for (int a = 0; a < UiCueSynth.Names.Length; a++)
                for (int b = a + 1; b < UiCueSynth.Names.Length; b++)
                    Assert.IsFalse(System.Linq.Enumerable.SequenceEqual(UiCueSynth.Render(UiCueSynth.Names[a]), UiCueSynth.Render(UiCueSynth.Names[b])), UiCueSynth.Names[a] + " vs " + UiCueSynth.Names[b]);
            Assert.Greater(UiCueSynth.DurationSec(UiCueSynth.FixAll), UiCueSynth.DurationSec(UiCueSynth.Fix), "fix all rings longer than one fix");
        }

        [Test]
        public void PanelCuesResolveToSynthFilesAndAreInterfaceSounds()
        {
            Assert.AreEqual(UiCueSynth.Names.Length, SfxCatalog.PanelCues.Length);
            for (int i = 0; i < SfxCatalog.PanelCues.Length; i++)
            {
                Assert.IsTrue(SfxCatalog.TryResolve(SfxCatalog.PanelCues[i], out var spec), SfxCatalog.PanelCues[i]);
                Assert.AreEqual(SfxCatalog.SynthFile(UiCueSynth.Names[i]), spec.File);
                Assert.IsTrue(spec.Interface, "the Button sounds setting must silence it");
                Assert.IsFalse(spec.Critical);
                Assert.IsFalse(spec.Air);
                Assert.Less(spec.Volume, 0.34f + 1e-4f, "never louder than the generic click");
                Assert.IsTrue(UiCueSynth.Has(spec.File.Substring(SfxCatalog.SynthPrefix.Length)));
            }
            Assert.IsTrue(SfxCatalog.TryResolve("ui", out var click));
            Assert.IsTrue(click.Interface);
            Assert.IsTrue(SfxCatalog.TryResolve("liftoff", out var liftoff));
            Assert.IsFalse(liftoff.Interface, "flight sounds are not interface sounds");
        }

        [Test]
        public void CuesGetQuieterUnderANarrationLine()
        {
            float quiet = MixerLevels.UiCue(0.3f, 1f);
            float underVoice = MixerLevels.UiCue(0.3f, MixerLevels.VoiceDuck);
            Assert.Greater(quiet, 0f);
            Assert.Less(underVoice, quiet * MixerLevels.VoiceDuck + 1e-6f);
            Assert.AreEqual(quiet * MixerLevels.VoiceDuck * MixerLevels.UiCueUnderVoice, underVoice, 1e-6f);
        }
    }
}
