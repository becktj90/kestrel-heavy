namespace Kestrel.Game.Audio
{
    /// <summary>S1 bus levels (web mixer.js). effective = master * bus * duck, or 0 when muted.</summary>
    public static class MixerLevels
    {
        public const float Master = 0.72f;
        public const float Music = 0.85f;
        public const float Sfx = 1f;
        public const float Engine = 1f;
        public const float Voice = 1f;
        /// <summary>sfx and engine while a narration line is playing (DUCK.sfxDuck).</summary>
        public const float VoiceDuck = 0.8f;

        /// <summary>Interface cues sit under a narration line: they play at this share of their level while a voice is speaking.</summary>
        public const float UiCueUnderVoice = 0.6f;

        /// <summary>Gain for an interface cue. <paramref name="duck"/> is 1 normally and below 1 while narration plays.</summary>
        public static float UiCue(float specVolume, float duck)
        {
            float g = specVolume * Bus(false, Sfx, duck);
            return duck < 1f ? g * UiCueUnderVoice : g;
        }

        public static float Bus(bool muted, float bus, float duck)
        {
            if (muted) return 0f;
            if (duck < 0f) duck = 0f;
            if (duck > 1f) duck = 1f;
            return Master * bus * duck;
        }
    }
}
