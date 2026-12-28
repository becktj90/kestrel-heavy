// Real flight-phase captures for Trevor's t432 set: the shipping flow from the count through the ascent, one PNG at
// T+3, T+17, T+116 and T+192 (sim seconds) per phone size, Auto camera, no input. Each shot runs UiTreeChecks on the
// flight screen (the dock stack, the health strip, readouts, info panel and control row must not overlap; every label
// fits). The PNG is written first, so a failing shot still uploads its picture.
// The sim steps with the fixed capture frame (0.1 s, FlightDriver's own per-frame cap), so T+192 is about 2000 frames,
// flown once at the SE size; each phase holds the sim clock (FlightDriver.Hold, not the pause sheet) while all three sizes are shot.
// Output: $KH_CAP_OUT/flight-phase or <project>/CaptureOut/flight-phase/flight-<device>-t<sec>.png (flight-phase-captures).
using Kestrel.Game.Environment;
using System.Collections;
using System.Collections.Generic;
using Kestrel.Slice;
using Kestrel.UiChecks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Kestrel.Capture.Tests
{
    // CI runs this fixture in its own job (unity.yml PlayModeDevice, -testCategory DeviceCapture).
    [Category("DeviceCapture")]
    public class FlightPhaseCaptureTests
    {
        static readonly int[] Phases = { 3, 17, 116, 192 };
        // Keywords that can be switched off on a held frame. The captures run on High, where they are all on.
        static readonly (string Name, System.Action<bool> Set)[] Before =
        {
            ("bloom", on => Kestrel.Kit.FilmicLook.BloomTier = on),
            ("fog", on => Kestrel.Kit.FilmicLook.FogTier = on),
            ("scatter", on => Kestrel.Kit.FilmicLook.ScatterTier = on),
            ("greebles", on => { Kestrel.Vehicle.GreebleCluster.Enabled = on; Kestrel.Pad.PadDetailRenderer.Greebles = on; }),
            ("swing", on => Kestrel.Kit.CameraSwing.Enabled = on),   // last: switching it off ends the swing
        };
        const int StallFrames = 600;   // 60 s of capture time with no sim progress: something holds the flight
        const int OrbitalCleared = 2;  // Home LAUNCH as if KH-1 and KH-2 were cleared: the KH-3 Tiny Orbit starter

#if UNITY_EDITOR
        uint priorWidth, priorHeight;
#endif

        [UnitySetUp]
        public IEnumerator Remember()
        {
#if UNITY_EDITOR
            UnityEditor.PlayModeWindow.GetRenderingResolution(out priorWidth, out priorHeight);
#endif
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator Restore()
        {
            SliceApp.HoldCountForCapture = false;
            Time.captureDeltaTime = 0f;
            if (Kestrel.Game.Shell.AppShell.Instance != null) Object.Destroy(Kestrel.Game.Shell.AppShell.Instance.gameObject);
#if UNITY_EDITOR
            if (priorWidth > 0 && priorHeight > 0)
                UnityEditor.PlayModeWindow.SetCustomRenderingResolution(priorWidth, priorHeight, "Previous capture viewport");
#endif
            yield return null;
        }

#if UNITY_EDITOR
        /// <summary>The hangar shares the flight's camera. Shot with the tier's tone curve asked for and refused: both must look the same.</summary>
        static IEnumerator HangarWithAndWithoutTheCurve(FlightCapture.Device d, string dir, List<string> problems)
        {
            for (int i = 0; i < 30; i++) yield return null;
            bool tier = Kestrel.Kit.FilmicLook.Tier;
            foreach (bool on in new[] { true, false })
            {
                Kestrel.Kit.FilmicLook.Set(on);
                for (int i = 0; i < 3; i++) yield return null;
                if (Kestrel.Kit.FilmicLook.On) problems.Add("hangar: the flight's tone curve is running");
                var png = FlightCapture.Png(d, dir, "hangar-" + d.Name + (on ? "-tier-on" : "-tier-off"), _ => { });
                while (png.MoveNext()) yield return png.Current;
            }
            Kestrel.Kit.FilmicLook.Set(tier);
        }
#endif

        /// <summary>A dropped stage that has had time to pick up speed.</summary>
        static bool SpentStageFlying()
        {
            var fx = DebrisFx.Instance;
            if (fx == null || fx.World == null) return false;
            for (int i = 0; i < Kestrel.Kit.DebrisBudgets.RigidSlots; i++)
            {
                var b = fx.World.Bodies[i];
                if (b.Alive && b.Kind == Kestrel.Kit.DebrisKind.Stage && b.Age > 1f) return true;
            }
            return false;
        }

        /// <summary>B8's pair: the same frozen moment after staging, with and without motion blur on the stage.</summary>
        static IEnumerator SpentStagePair(FlightCapture.Device d, string dir)
        {
            var driver = Object.FindAnyObjectByType<FlightDriver>();
            if (driver != null) driver.Hold(true);
            DebrisFx.HoldForCapture = true;
            foreach (bool on in new[] { true, false })
            {
                MotionSmear.Enabled = on;
                for (int i = 0; i < 3; i++) yield return null;
                var png = FlightCapture.Png(d, dir, "flight-" + d.Name + "-staging" + (on ? "" : "-no-smear"), _ => { });
                while (png.MoveNext()) yield return png.Current;
            }
            MotionSmear.Enabled = true;
            DebrisFx.HoldForCapture = false;
            if (driver != null) driver.Hold(false);
        }

        /// <summary>The open sky between the HUD's top and bottom blocks. One colour over most of it means the sky was not drawn.</summary>
        static void SkyIsShaded(string png, string name, List<string> problems)
        {
            var tex = new Texture2D(2, 2);
            tex.LoadImage(System.IO.File.ReadAllBytes(png));
            var seen = new Dictionary<int, int>();
            int n = 0, most = 0;
            for (int y = tex.height * 30 / 100; y < tex.height * 70 / 100; y += 5)
                for (int x = tex.width * 30 / 100; x < tex.width * 95 / 100; x += 5)
                {
                    Color32 c = tex.GetPixel(x, y);
                    int key = (c.r << 16) | (c.g << 8) | c.b;
                    seen.TryGetValue(key, out int k);
                    seen[key] = ++k;
                    most = Mathf.Max(most, k);
                    n++;
                }
            Object.Destroy(tex);
            if (most > n * 0.6f) problems.Add(name + ": the sky is one flat colour (" + (100 * most / n) + "% of it)");
        }

        [UnityTest]
        [Timeout(3600000)]
        public IEnumerator AscentAtT17T116T192AtEveryPhoneSize()
        {
#if !UNITY_EDITOR
            Assert.Ignore("Device captures need the editor play-mode viewport.");
            yield break;
#else
            FlightCapture.RequireGraphics("flight-phase captures");
            var problems = new List<string>();
            var dir = FlightCapture.OutDir("flight-phase");
            SliceApp.HoldCountForCapture = false;
            Time.captureDeltaTime = 0.1f;
            // One flight, flown at the smallest phone; at each phase the sim clock holds (FlightDriver.Hold) while every phone
            // size is shot, so CI renders about 2000 small frames instead of three flights at Pro Max resolution.
            var first = FlightCapture.Phones[0];
            var vp = FlightCapture.Viewport(first, "flight-" + first.Name);
            while (vp.MoveNext()) yield return vp.Current;
            SliceApp app = null;
            // KH-3 Tiny Orbit: Home LAUNCH's starter for it burns to orbit (about T+517 headless), so T+192 is still
            // powered ascent. A fresh save would fly KH-1 First Hop, whose 10 km hop cuts off at T+25.7 and ends the flight.
            var boot = FlightCapture.BootToCount(a => app = a, OrbitalCleared, () => HangarWithAndWithoutTheCurve(first, dir, problems));
            while (boot.MoveNext()) yield return boot.Current;
            bool stageShot = false;
            foreach (int t in Phases)
            {
                double last = app.FlightClockForCapture; int still = 0;
                while (!(app.FlightClockForCapture >= t) && still < StallFrames)
                {
                    yield return null;
                    if (!stageShot && SpentStageFlying())
                    {
                        stageShot = true;
                        var pair = SpentStagePair(first, dir);
                        while (pair.MoveNext()) yield return pair.Current;
                    }
                    double now = app.FlightClockForCapture;
                    if (now > last) { last = now; still = 0; } else still++;
                }
                bool reached = app.FlightClockForCapture >= t;
                if (Kestrel.Kit.FilmicLook.On != Kestrel.Kit.FilmicLook.Tier) problems.Add("flight-t" + t.ToString("000") + ": the tone curve does not follow the tier in flight");
                if (!reached) problems.Add("flight-t" + t.ToString("000") + ": the flight stopped at T+" + app.FlightClockForCapture.ToString("0.0"));
                var driver = Object.FindAnyObjectByType<FlightDriver>();
                if (driver != null) driver.Hold(true);
                foreach (var d in FlightCapture.Phones)
                {
                    string name = "flight-" + d.Name + "-t" + t.ToString("000");
                    var size = FlightCapture.Viewport(d, name);
                    while (size.MoveNext()) yield return size.Current;
                    for (int i = 0; i < 10; i++) yield return null;   // the panel re-lays out at the new size
                    int distinct = 0;
                    var png = FlightCapture.Png(d, dir, name, n => distinct = n);
                    while (png.MoveNext()) yield return png.Current;
                    if (distinct <= 8) problems.Add(name + ": capture is flat colour (" + distinct + " colours)");
                    if (t >= 17 && t < 192) SkyIsShaded(System.IO.Path.Combine(dir, name + ".png"), name, problems);   // the tower fills T+3, black space by T+192
                    FlightCapture.HudChecks(app, name, problems);
                    if (d.Name != "iphone-390x844") continue;
                    // The same held frame with one keyword off: the before pictures for docs/graphics-keywords.md.
                    foreach (var off in Before)
                    {
                        off.Set(false);
                        for (int i = 0; i < 3; i++) yield return null;
                        var before = FlightCapture.Png(d, dir, name + "-no-" + off.Name, _ => { });
                        while (before.MoveNext()) yield return before.Current;
                        off.Set(true);
                    }
                    if (t == 17)
                    {
                        // The same frame at sunset, with and without scattered light.
                        TimeOfDayRig.Force(Kestrel.Core.Flight.LaunchTimeOfDay.Sunset);
                        foreach (bool on in new[] { true, false })
                        {
                            Kestrel.Kit.FilmicLook.ScatterTier = on;
                            for (int i = 0; i < 3; i++) yield return null;
                            var sunset = FlightCapture.Png(d, dir, name + (on ? "-sunset" : "-sunset-no-scatter"), _ => { });
                            while (sunset.MoveNext()) yield return sunset.Current;
                        }
                        Kestrel.Kit.FilmicLook.ScatterTier = true;
                        TimeOfDayRig.ClearForce();
                        if (TimeOfDayRig.Current == null) TimeOfDayRig.Set(Kestrel.Core.Flight.LaunchTimeOfDay.Day);   // later shots stay in daylight
                        for (int i = 0; i < 3; i++) yield return null;
                    }
                }
                var back = FlightCapture.Viewport(first, "flight-" + first.Name);
                while (back.MoveNext()) yield return back.Current;
                if (driver != null) driver.Hold(false);
                if (!reached) break;
            }
            Assert.That(problems, Is.Empty, UiTreeChecks.Report(problems, 120));
#endif
        }
    }
}
