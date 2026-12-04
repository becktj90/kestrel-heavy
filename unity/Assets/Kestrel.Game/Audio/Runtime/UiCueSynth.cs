using System;

namespace Kestrel.Game.Audio
{
    /// <summary>
    /// Small interface sounds made in code, so the build panel has feedback with no new audio files and no paid tools.
    /// Pure math (no UnityEngine): <see cref="Render"/> returns mono samples, and AudioDirector wraps them in AudioClips.
    /// Every cue is a few soft sine notes with a short attack and an exponential tail, peak-normalized well under full scale.
    /// </summary>
    public static class UiCueSynth
    {
        public const int SampleRate = 44100;
        /// <summary>Peak of every cue before the SfxSpec volume. Keeps a stack of cues from clipping.</summary>
        public const float Peak = 0.8f;

        public const string Tab = "tab", Fix = "fix", FixAll = "fixall", Clear = "clear", Ready = "ready", Denied = "denied";

        public static readonly string[] Names = { Tab, Fix, FixAll, Clear, Ready, Denied };

        /// <summary>One note: frequency, start (s), length (s), level, and a brighter second harmonic share.</summary>
        readonly struct Note
        {
            public readonly float Freq, Start, Len, Level, Harm;
            public Note(float freq, float start, float len, float level, float harm = 0.25f)
            { Freq = freq; Start = start; Len = len; Level = level; Harm = harm; }
        }

        static Note[] Score(string name)
        {
            switch (name)
            {
                // A soft tick, higher than the old click so it does not read as a second press.
                case Tab: return new[] { new Note(1320f, 0f, 0.05f, 1f, 0.15f) };
                // Two quick notes going up: something got better.
                case Fix: return new[] { new Note(660f, 0f, 0.09f, 0.9f), new Note(990f, 0.07f, 0.13f, 1f) };
                // Three notes up (C E G): several things got better at once.
                case FixAll: return new[] { new Note(523.25f, 0f, 0.10f, 0.85f), new Note(659.25f, 0.08f, 0.10f, 0.9f), new Note(783.99f, 0.16f, 0.22f, 1f) };
                // One light bell: a warning went away.
                case Clear: return new[] { new Note(880f, 0f, 0.16f, 0.9f, 0.4f) };
                // A calm two-note resolve with a long ring: ready to launch.
                case Ready: return new[] { new Note(784f, 0f, 0.14f, 0.8f), new Note(1046.5f, 0.11f, 0.30f, 1f, 0.3f) };
                // Low and short: that did nothing.
                case Denied: return new[] { new Note(196f, 0f, 0.11f, 1f, 0.5f), new Note(164.8f, 0.07f, 0.11f, 0.9f, 0.5f) };
                default: return null;
            }
        }

        public static bool Has(string name) => Score(name) != null;

        public static float DurationSec(string name)
        {
            var score = Score(name);
            if (score == null) return 0f;
            float end = 0f;
            foreach (var n in score) end = Math.Max(end, n.Start + n.Len);
            return end;
        }

        /// <summary>Mono samples in [-<see cref="Peak"/>, <see cref="Peak"/>], or null for an unknown cue. Same input, same output.</summary>
        public static float[] Render(string name)
        {
            var score = Score(name);
            if (score == null) return null;
            int count = (int)Math.Ceiling(DurationSec(name) * SampleRate) + 1;
            var data = new float[count];
            foreach (var note in score)
            {
                int first = (int)(note.Start * SampleRate);
                int len = (int)(note.Len * SampleRate);
                for (int i = 0; i < len && first + i < count; i++)
                {
                    float t = (float)i / SampleRate;
                    float attack = Math.Min(1f, t / 0.003f);                       // 3 ms in: no click
                    float tail = (float)Math.Exp(-5.0 * i / Math.Max(1, len));      // exponential decay
                    float fadeOut = Math.Min(1f, (len - i) / (0.004f * SampleRate)); // 4 ms out: ends at zero
                    float phase = 2f * (float)Math.PI * note.Freq * t;
                    float wave = (float)Math.Sin(phase) + note.Harm * (float)Math.Sin(2f * phase);
                    data[first + i] += wave * attack * tail * Math.Max(0f, fadeOut) * note.Level;
                }
            }
            float peak = 0f;
            for (int i = 0; i < count; i++) peak = Math.Max(peak, Math.Abs(data[i]));
            if (peak > 0f)
            {
                float gain = Peak / peak;
                for (int i = 0; i < count; i++) data[i] *= gain;
            }
            return data;
        }
    }
}
