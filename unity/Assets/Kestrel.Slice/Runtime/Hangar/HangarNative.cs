// iOS bridge for the Hangar: Taptic feedback, VoiceOver announcements and the system Reduce Motion setting.
// The native side is Assets/Plugins/iOS/KHHangarNative.mm (UIKit only; no third-party code). Everywhere else
// (Editor, tests, other platforms) these calls do nothing and Reduce Motion reads false.
using System.Runtime.InteropServices;
using Kestrel.Game.Environment;
using Kestrel.Game.Shell;
using UnityEngine;

namespace Kestrel.Slice
{
    public static class HangarNative
    {
#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void KHHangarHaptic(int kind, int[] pattern, int count);
        [DllImport("__Internal")] static extern void KHHangarAnnounce(string text);
        [DllImport("__Internal")] static extern int KHHangarReduceMotion();
#endif

        /// <summary>Last thing announced, for tests and the Editor (where there is no VoiceOver).</summary>
        public static string LastAnnouncement { get; private set; } = "";
        public static Haptic LastHaptic { get; private set; }
        public static int[] LastPattern { get; private set; } = System.Array.Empty<int>();

        public static bool HapticsOn => PlayerPrefs.GetInt(HangarFeel.HapticsPref, 1) != 0;

        /// <summary>Wire OS Reduce Motion into Shell / Environment readers that cannot reference this assembly.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void SeedOsReduceMotion()
        {
            MainMenuLayout.OsReduceMotion = () => SystemReduceMotion;
            CameraFx.ReduceMotion = () => Comfort.ReduceMotion;
        }

        /// <summary>Play a haptic with its designer-feel.json pattern: pulse, gap, pulse … in milliseconds (the web
        /// vibrate convention). On iOS each pulse is one Taptic tap, stronger for a longer pulse; gaps space them.</summary>
        public static void Play(Haptic h, int[] pattern)
        {
            if (h == Haptic.None || !HapticsOn || pattern == null || pattern.Length == 0) return;
            LastHaptic = h;
            LastPattern = pattern;
#if UNITY_IOS && !UNITY_EDITOR
            KHHangarHaptic((int)h, pattern, pattern.Length);
#endif
        }

        public static void Announce(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            LastAnnouncement = text;
#if UNITY_IOS && !UNITY_EDITOR
            KHHangarAnnounce(text);
#endif
        }

        /// <summary>The iOS Settings › Accessibility › Motion › Reduce Motion switch.</summary>
        public static bool SystemReduceMotion
        {
            get
            {
#if UNITY_IOS && !UNITY_EDITOR
                return KHHangarReduceMotion() != 0;
#else
                return false;
#endif
            }
        }
    }

    /// <summary>VoiceOver calls for flight state changes. Each moment speaks at most once per flight
    /// (<see cref="NewFlight"/>, from FlightDriver.Launch).</summary>
    public static class FlightVoice
    {
        public enum Moment { Liftoff, Lost, HandOver, Touchdown, Report }

        /// <summary>A new announcement cuts off the one being spoken, so a report that opens this soon after a
        /// touchdown or loss call repeats that call ahead of its headline.</summary>
        const float CarrySeconds = 3f;

        static int said;
        static string carry;
        static float carryAt;

        public static void NewFlight() { said = 0; carry = null; }

        /// <summary>A repeatable flight cue (a STAGE or max-Q prompt and its grade). Unlike <see cref="Say"/> it is not
        /// once per flight: the caller (SkillCues) speaks each prompt change once.</summary>
        public static void Cue(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            HangarNative.Announce(text);
        }

        public static bool Said(Moment m) => (said & (1 << (int)m)) != 0;

        public static void Say(Moment m, string text)
        {
            if (Said(m) || string.IsNullOrEmpty(text)) return;
            said |= 1 << (int)m;
            // A later announcement in the carry window (HandOver or Report after a loss, or
            // a second terminal moment) must keep the line already spoken; Lost cannot retry.
            bool terminal = m == Moment.Touchdown || m == Moment.Lost;
            if (carry != null && Time.unscaledTime - carryAt < CarrySeconds
                && (terminal || m == Moment.Report || m == Moment.HandOver))
                text = carry + " " + text;
            if (terminal) { carry = text; carryAt = Time.unscaledTime; }
            HangarNative.Announce(text);
        }
    }
}
