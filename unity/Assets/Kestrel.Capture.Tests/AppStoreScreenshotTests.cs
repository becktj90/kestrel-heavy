// App Store screenshot frames, rendered by CI at the exact store sizes and uploaded as the "appstore-screenshots"
// artifact (workflow: .github/workflows/appstore-screenshots.yml, a separate non-required job).
//   iPhone 6.9"  1320x2868        iPhone 6.3"  1206x2622        iPad 13"  2064x2752
// Scenes: the Starter screen, the Designer, the held countdown, the ascent and the booster landing, from the shipping flow
// (Boot -> Home LAUNCH -> briefing -> Starter -> count -> ascent -> landing for the KH-7 starter, whose first stage lands on Haven).
// Reuses the existing harness: FlightCapture.Png renders every camera and UI Toolkit panel into a RenderTexture of exactly
// W x H (the same path HomeCaptureTests, CountdownCaptureTests and FlightPhaseCaptureTests use), after the play-mode viewport
// has been set to the same size (PlayModeWindow.SetCustomRenderingResolution) so the layout is the one a device draws.
// The only assertions are about the picture: the PNG is exactly the requested size, is not blank, and is not magenta.
// Output: $KH_CAP_OUT/appstore or <project>/CaptureOut/appstore/<scene>-<device>.png.
// Opt-in: the tests skip unless Unity was started with -khAppStoreShots, so the required PlayMode jobs only report them as skipped.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Kestrel.Core.Features;
using Kestrel.Core.Designer;
using Kestrel.Core.Flight;
using Kestrel.Core.Ui;
using Kestrel.Game.Shell;
using Kestrel.Kit;
using Kestrel.Slice;
using Kestrel.UiChecks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Kestrel.Capture.Tests
{
    [Category("AppStoreShots")]
    public class AppStoreScreenshotTests
    {
        public const string Flag = "-khAppStoreShots";
        public const string Folder = "appstore";
        const int KhSevenCleared = 6;      // Home LAUNCH as if KH-1..KH-6 were cleared: the KH-7 starter, a planned booster landing on Haven
        const int StallFrames = 600;
        const int MaxFlightFrames = 9000;  // 900 s of sim at the 0.1 s capture step
        // Budgets for flying the ascent on past the "Short on speed" pill before the landing shot (see the landing block).
        const int FlyOnMaxFrames = 1800;          // 180 s of sim at the 0.1 s capture step
        const double FlyOnMaxSimSeconds = 180.0;
        const int FlyOnStallFrames = 300;         // flight clock not moving
        const float FlyOnMaxWallSeconds = 300f;

        // Nothing is shot between the count and T+60, so the start of the climb is flown without drawing the scene. The CPU
        // rasteriser on the runner can block for minutes in one draw there (measured: 492 s in one frame of particles at
        // T+19.9, 147 s at T+0.5), and which draws do it moves with the camera. Drawing resumes about 70 frames before the
        // shot, so the plume and the smoke are running again by then.
        const double DrawAgainFromT = 25.0;
        Camera hiddenCam;
        int hiddenMask;

        void HideScene()
        {
            var cam = Camera.main;
            if (hiddenCam != null || cam == null) return;
            hiddenCam = cam; hiddenMask = cam.cullingMask;
            cam.cullingMask = 0;
        }

        void ShowScene()
        {
            if (hiddenCam != null) hiddenCam.cullingMask = hiddenMask;
            hiddenCam = null;
        }

        /// <summary>The three App Store screenshot sizes this job produces (pixels, portrait).</summary>
        public static readonly FlightCapture.Device[] StoreSizes =
        {
            new FlightCapture.Device { Name = "iphone-1320x2868", W = 1320, H = 2868 },
            new FlightCapture.Device { Name = "iphone-1206x2622", W = 1206, H = 2622 },
            new FlightCapture.Device { Name = "ipad-2064x2752", W = 2064, H = 2752 },
        };

        // Flown at the smallest phone size so the ~2000 sim frames are cheap on the CPU-rendered runner; each moment then holds
        // while it is shot at every store size.
        static readonly FlightCapture.Device Flown = FlightCapture.Phones[0];

#if UNITY_EDITOR
        uint priorWidth, priorHeight;
#endif

        FeatureFlags savedFlags;
        bool savedLoaded;

        static bool Wanted() => Array.IndexOf(Environment.GetCommandLineArgs(), Flag) >= 0;

        [UnitySetUp]
        public IEnumerator Remember()
        {
            savedFlags = FeatureFlags.Active;
            savedLoaded = HomeFlagsBoot.Loaded;
#if UNITY_EDITOR
            UnityEditor.PlayModeWindow.GetRenderingResolution(out priorWidth, out priorHeight);
#endif
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator Restore()
        {
            FeatureFlags.Active = savedFlags;
            HomeFlagsBoot.Loaded = savedLoaded;
            SliceApp.HoldCountForCapture = false;
            RecoveryShow.HoldForCapture = false;
            ShowScene();
            Time.captureDeltaTime = 0f;
            if (AppShell.Instance != null) UnityEngine.Object.Destroy(AppShell.Instance.gameObject);
#if UNITY_EDITOR
            if (priorWidth > 0 && priorHeight > 0)
                UnityEditor.PlayModeWindow.SetCustomRenderingResolution(priorWidth, priorHeight, "Previous capture viewport");
#endif
            yield return null;
        }

        static string Dir => FlightCapture.OutDir(Folder);

#if UNITY_EDITOR
        /// <summary>Set the play-mode viewport to the device size. A viewport that will not take the size is reported, not asserted:
        /// the PNG is rendered into a W x H texture either way, so its size is exact.</summary>
        static IEnumerator Resize(FlightCapture.Device d, string name, List<string> problems)
        {
            UnityEditor.PlayModeWindow.SetCustomRenderingResolution((uint)d.W, (uint)d.H, "Kestrel " + name);
            for (int i = 0; i < 60 && (Screen.width != d.W || Screen.height != d.H); i++) yield return null;
            if (Screen.width != d.W || Screen.height != d.H)
                problems.Add(name + ": the game view is " + Screen.width + "x" + Screen.height + ", wanted " + d.W + "x" + d.H);
            yield return null;
        }

        /// <summary>Render the scene as it stands into a W x H PNG and check the file.</summary>
        static IEnumerator Shoot(FlightCapture.Device d, string scene, List<string> problems)
        {
            string name = scene + "-" + d.Name;
            for (int i = 0; i < 10; i++) yield return null;   // the panel re-lays out at the new size
            if (ShortBannerShown(UnityEngine.Object.FindAnyObjectByType<SliceApp>()?.UiForCapture))
                TestContext.WriteLine("WARNING " + name + ": the \"" + WebcastBoard.VerdictShort + "\" pill is on screen");
            if (scene == "flight")
            {
                var sa = UnityEngine.Object.FindAnyObjectByType<SliceApp>();
                var tr = sa != null ? sa.HudTraceForCapture : Vector4.zero;
                var nose = sa != null && Camera.main != null ? Camera.main.WorldToViewportPoint(sa.NoseTraceForCapture) : Vector3.zero;
                TestContext.WriteLine("flight framing " + d.Name + ": " + Framing(UnityEngine.Object.FindAnyObjectByType<FlightDriver>()) + " hud cover " + HudCover().ToString("0.000")
                    + "; camera trace cover " + tr.x.ToString("0.000") + " pitch aimed " + tr.y.ToString("0.0") + " kept " + tr.z.ToString("0.0") + " frame " + tr.w + " (now " + Time.frameCount + ") nose point vy " + nose.y.ToString("0.000")
                    + " projection shift " + (Camera.main != null ? Camera.main.projectionMatrix.m12.ToString("0.000") : "-"));
            }
            var recNow = UnityEngine.Object.FindAnyObjectByType<RecoveryShow>();
            TestContext.WriteLine("hud " + name + ": " + ClockAndCovers() + (recNow != null && recNow.SteerCamera ? "; " + BoosterView(recNow) : ""));
            int distinct = 0;
            var png = FlightCapture.Png(d, Dir, name, n => distinct = n);
            while (png.MoveNext()) yield return png.Current;
            Verify(Path.Combine(Dir, name + ".png"), d, name, problems);
        }

        static IEnumerator ShootAll(string scene, List<string> problems)
        {
            foreach (var d in StoreSizes)
            {
                var size = Resize(d, scene + "-" + d.Name, problems);
                while (size.MoveNext()) yield return size.Current;
                var shot = Shoot(d, scene, problems);
                while (shot.MoveNext()) yield return shot.Current;
            }
            var back = Resize(Flown, "flown", problems);
            while (back.MoveNext()) yield return back.Current;
        }
#endif

        /// <summary>The only gate: the PNG on disk is exactly W x H, is not (nearly) one colour, and is not magenta.</summary>
        public static void Verify(string path, FlightCapture.Device d, string name, List<string> problems)
        {
            if (!File.Exists(path)) { problems.Add(name + ": no PNG written"); return; }
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length < 33 || bytes[1] != (byte)'P' || bytes[2] != (byte)'N' || bytes[3] != (byte)'G') { problems.Add(name + ": not a PNG"); return; }
            int w = bytes[16] << 24 | bytes[17] << 16 | bytes[18] << 8 | bytes[19];
            int h = bytes[20] << 24 | bytes[21] << 16 | bytes[22] << 8 | bytes[23];
            if (w != d.W || h != d.H) problems.Add(name + ": PNG is " + w + "x" + h + ", wanted " + d.W + "x" + d.H);
            var tex = new Texture2D(2, 2, TextureFormat.RGB24, false);
            try
            {
                if (!ImageConversion.LoadImage(tex, bytes, false)) { problems.Add(name + ": PNG does not decode"); return; }
                if (tex.width != d.W || tex.height != d.H) problems.Add(name + ": decoded size " + tex.width + "x" + tex.height);
                var px = tex.GetPixels32();
                var seen = new HashSet<int>();
                int magenta = 0, sampled = 0;
                for (int i = 0; i < px.Length; i += 7)
                {
                    sampled++;
                    var p = px[i];
                    if (seen.Count < 64) seen.Add(p.r << 16 | p.g << 8 | p.b);
                    if (p.r >= 200 && p.b >= 200 && p.g <= 60) magenta++;
                }
                float share = sampled > 0 ? magenta / (float)sampled : 0f;
                TestContext.WriteLine("appstore frame " + name + ": " + w + "x" + h + " colours>=" + seen.Count + " magenta " + (share * 100f).ToString("0.00") + "%");
                if (seen.Count <= 8) problems.Add(name + ": blank (" + seen.Count + " colours)");
                if (share > 0.01f) problems.Add(name + ": " + (share * 100f).ToString("0.0") + "% magenta pixels (a missing material or shader)");
            }
            finally { UnityEngine.Object.DestroyImmediate(tex); }
        }

        [UnityTest]
        [Timeout(1800000)]
        public IEnumerator DesignerAtEveryStoreSize()
        {
#if !UNITY_EDITOR
            Assert.Ignore("Store captures need the editor play-mode viewport.");
            yield break;
#else
            if (!Wanted()) { Assert.Ignore("App Store captures run only with " + Flag); yield break; }
            FlightCapture.RequireGraphics("App Store designer captures");
            var problems = new List<string>();
            PadHandoff.Clear();
            GameSession.Clear();
            int prevEngineer = PlayerPrefs.GetInt(Kestrel.Slice.DesignerV3.DesignerV3Panel.EngineerPref, 0);
            foreach (var d in StoreSizes)
            {
                string name = "designer-" + d.Name;
                var size = Resize(d, name, problems);
                while (size.MoveNext()) yield return size.Current;
                CaptureCamera.Clear();
                SceneManager.LoadScene("Design", LoadSceneMode.Single);
                for (int i = 0; i < 60; i++) yield return null;
                var app = UnityEngine.Object.FindAnyObjectByType<SliceApp>();
                if (app == null) { problems.Add(name + ": no SliceApp in the Design scene"); continue; }
                app.ShowDesigner(true);
                if (app.Designer == null) { problems.Add(name + ": the designer panel did not open"); continue; }
                app.Designer.SetEngineer(true);
                app.Designer.FinishReference();
                for (int i = 0; i < 5; i++) yield return null;
                var shot = Shoot(d, "designer", problems);
                while (shot.MoveNext()) yield return shot.Current;
                CaptureCamera.Clear();
            }
            PlayerPrefs.SetInt(Kestrel.Slice.DesignerV3.DesignerV3Panel.EngineerPref, prevEngineer);
            Assert.That(problems, Is.Empty, UiTreeChecks.Report(problems, 120));
#endif
        }

        [UnityTest]
        [Timeout(3600000)]
        public IEnumerator StarterCountdownFlightAndLandingAtEveryStoreSize()
        {
#if !UNITY_EDITOR
            Assert.Ignore("Store captures need the editor play-mode viewport.");
            yield break;
#else
            if (!Wanted()) { Assert.Ignore("App Store captures run only with " + Flag); yield break; }
            FlightCapture.RequireGraphics("App Store flight captures");
            var problems = new List<string>();
            // The App Store shows the app as shipped: FullHomeFlagsFixture turns every home.* flag on for this assembly, so load
            // data/features.json the way Boot does (tier Starter: the Starter screen and the campaign-winner design).
            HomeFlagsBoot.Loaded = false;
            FeatureFlags.Active = new FeatureFlags();
            HomeFlagsBoot.Load();
            if (!StarterScreen.UseStarter(FeatureFlags.Active)) problems.Add("starter: data/features.json did not load as the Starter tier");
            SliceApp.HoldCountForCapture = true;
            Time.captureDeltaTime = 1f / 60f;
            var vp = Resize(Flown, "flown", problems);
            while (vp.MoveNext()) yield return vp.Current;

            // Boot -> Home LAUNCH (KH-7's route) -> briefing -> build: the Starter screen is up on the pad.
            SliceApp app = null;
            var boot = BootToStarter(a => app = a, problems);
            while (boot.MoveNext()) yield return boot.Current;
            if (app == null) { Assert.That(problems, Is.Empty, UiTreeChecks.Report(problems, 120)); yield break; }
            for (int i = 0; i < 30; i++) yield return null;
            if (app.UiForCapture == null || !app.UiForCapture.ClassListContains("starter-mode")) problems.Add("starter: the Starter screen is not up (no starter-mode)");
            var starter = ShootAll("starter", problems);
            while (starter.MoveNext()) yield return starter.Current;

            // Night launch: force pad night and re-shoot the pad/starter sky as night-launch.
            Kestrel.Pad.PadLights.ForceNight = true;
            yield return null; yield return null;
            var night = ShootAll("night-launch", problems);
            while (night.MoveNext()) yield return night.Current;
            Kestrel.Pad.PadLights.ForceNight = null;

            // Launch: the held count.
            if (!app.FlightHudVisible) app.PressLaunch();
            for (int i = 0; i < 600 && !app.CountingForCapture; i++) yield return null;
            if (!app.CountingForCapture) problems.Add("countdown: the count never came up");
            for (int i = 0; i < 150; i++) yield return null;   // FlightViewPose smoothing settles in about 1.5 s
            var count = ShootAll("countdown", problems);
            while (count.MoveNext()) yield return count.Current;
            // CoS 2026-11-09: "launch" is the held count (same frame as countdown).
            var launch = ShootAll("launch", problems);
            while (launch.MoveNext()) yield return launch.Current;

            // The ascent, at T+60.
            SliceApp.HoldCountForCapture = false;
            Time.captureDeltaTime = 0.1f;
            var driver = UnityEngine.Object.FindAnyObjectByType<FlightDriver>();
            bool reached = false;
            double last = app.FlightClockForCapture; int still = 0;
            float climbFrom = Time.realtimeSinceStartup;
            HideScene();
            for (int f = 0; f < MaxFlightFrames && still < StallFrames; f++)
            {
                yield return null;
                double now = app.FlightClockForCapture;
                if (now >= DrawAgainFromT) ShowScene();
                if (now >= 60) { reached = true; break; }
                // !(now <= last), not now > last: the clock is NaN until liftoff (no Sim during the held count), and
                // NaN > NaN is false, so the old test counted every frame from the count as a stall and gave up 600
                // frames (60 s) later, at T+47.9, while the sim was still climbing at 0.1 s a frame.
                if (!(now <= last)) { last = now; still = 0; } else still++;
                if (now > 1 && (still == 30 || still == 300)) TestContext.WriteLine("flight stall: " + StallState(driver));
            }
            ShowScene();
            TestContext.WriteLine("climb to T+" + app.FlightClockForCapture.ToString("0.0") + " took " + (Time.realtimeSinceStartup - climbFrom).ToString("0") + " s");
            if (!reached) problems.Add("flight: the flight stopped at T+" + app.FlightClockForCapture.ToString("0.0") + " before T+60 (" + StallState(driver) + ")");
            if (app.FlightClockForCapture >= 5)   // still shot where it stands, so the artifact shows what the flight looked like
            {
                if (driver != null) driver.Hold(true);
                TestContext.WriteLine("flight framing: " + Framing(driver));
                var fl = ShootAll("flight", problems);
                while (fl.MoveNext()) yield return fl.Current;
                if (driver != null) driver.Hold(false);
            }

            // The booster landing: the first stage lets go, boosts back, and comes down on its legs, shot in the landing burn while
            // the camera follows the booster (RecoveryShow.SteerCamera). Once the booster has separated the ascent is held: the
            // recovery show runs on its own clock, and an ascent that ends first makes the booster finish at once (t466 Conclude),
            // which in run 5 left the camera on the upper stage at T+412.7. The landing itself is the game's, unchanged.
            bool landing = false;
            if (reached)
            {
                last = app.FlightClockForCapture; still = 0;
                RecoveryShow rec = null;
                for (int f = 0; f < MaxFlightFrames && still < StallFrames; f++)
                {
                    yield return null;
                    rec = app.RecoveryForCapture;
                    if (rec != null && rec.StartedForCapture) break;
                    if (driver != null && !driver.Running) break;
                    double now = app.FlightClockForCapture;
                    if (!(now <= last)) { last = now; still = 0; } else still++;
                }
                if (rec != null && rec.StartedForCapture)
                {
                    TestContext.WriteLine("booster separated at T+" + app.FlightClockForCapture.ToString("0.0"));
                    // The separated stage's mesh only appears FlightStaging.SepDelaySec (3 s) after the separation event, on the
                    // ascent clock. Holding the ascent at once (run 40820418960: held at T+114.1) froze it hidden for the whole
                    // landing. Let the ascent run until the booster mesh is shown, then hold.
                    for (int f = 0; f < 600 && !BoosterShown(rec) && driver != null && driver.Running; f++) yield return null;
                    TestContext.WriteLine("booster shown " + BoosterShown(rec) + " at T+" + app.FlightClockForCapture.ToString("0.0") + "; ascent held while the booster flies");
                    if (driver != null) driver.Hold(true);
                    var stg = ShootAll("staging", problems);
                    while (stg.MoveNext()) yield return stg.Current;
                    var seen = rec.PhaseForCapture;
                    TestContext.WriteLine("recovery phase " + seen + " at frame " + Time.frameCount);
                    for (int f = 0; f < MaxFlightFrames; f++)
                    {
                        yield return null;
                        var ph = rec.PhaseForCapture;
                        if (ph != seen) { seen = ph; TestContext.WriteLine("recovery phase " + ph + " at frame " + Time.frameCount + " steer " + rec.SteerCamera + "; " + BoosterView(rec)); }
                        if (ph == RecoveryPhase.Landing && rec.SteerCamera) { landing = true; break; }
                        if (ph > RecoveryPhase.Landing || !rec.StartedForCapture) break;
                    }
                    if (landing)
                    {
                        // Higher in the burn first: Haven's whole deck under the booster and its flame (review alternative).
                        var high = LandingMoment(rec, 90.0, "landing-high", problems);
                        while (high.MoveNext()) yield return high.Current;
                        // Low in the burn, so Haven's deck is in the frame under the booster and its flame: 40 m up, unless it
                        // has already touched down.
                        for (int i = 0; i < 2000 && rec.PhaseForCapture == RecoveryPhase.Landing && !(rec.AltitudeForCapture < 40.0); i++) yield return null;
                        TestContext.WriteLine("landing burn at " + rec.AltitudeForCapture.ToString("0") + " m, throttle " + rec.ThrottleForCapture.ToString("0.00") + ", phase " + rec.PhaseForCapture);
                        RecoveryShow.HoldForCapture = true;
                        yield return null;
                        // The live webcast pill reads "Short on speed" while the live spare is held below zero (LiveSpare,
                        // DECISIONS #90), which on KH-7 can cover the ascent from MECO into the S3 burn: true of that moment,
                        // false as a picture of a flight that reaches GTO. With the booster frozen in its burn (camera still on
                        // it), let the ascent fly on until the pill moves off it, then hold the ascent and shoot. The banner rule
                        // itself is Gameplay's.
                        if (ShortBannerShown(app.UiForCapture) && driver != null)
                        {
                            driver.Hold(false);
                            // Bounded: run 41765048843 sat here for the whole 1 h test timeout (the pill never cleared while the
                            // booster was frozen in its burn). Stop at a sim-time budget, a flight clock that stops moving, or a
                            // wall-clock budget, warn, and shoot anyway; the per-frame pill warning in Shoot still reports it.
                            double flyFrom = app.FlightClockForCapture, flyLast = flyFrom;
                            float flyWall = Time.realtimeSinceStartup;
                            int flyStill = 0, flyFrames = 0;
                            string flyBudget = null;
                            while (driver.Running && ShortBannerShown(app.UiForCapture))
                            {
                                if (flyFrames >= FlyOnMaxFrames) { flyBudget = FlyOnMaxFrames + " frames"; break; }
                                if (app.FlightClockForCapture - flyFrom >= FlyOnMaxSimSeconds) { flyBudget = FlyOnMaxSimSeconds + " s of flight clock"; break; }
                                if (flyStill >= FlyOnStallFrames) { flyBudget = "flight clock stuck at T+" + flyLast.ToString("0.0") + " for " + FlyOnStallFrames + " frames"; break; }
                                if (Time.realtimeSinceStartup - flyWall >= FlyOnMaxWallSeconds) { flyBudget = FlyOnMaxWallSeconds + " s wall clock"; break; }
                                yield return null;
                                flyFrames++;
                                double now = app.FlightClockForCapture;
                                if (now > flyLast) { flyLast = now; flyStill = 0; } else flyStill++;
                            }
                            if (flyBudget != null)
                            {
                                string warn = "WARNING landing: the \"" + WebcastBoard.VerdictShort + "\" pill was still up after the fly-on budget (" + flyBudget
                                    + ", T+" + flyFrom.ToString("0.0") + " -> T+" + app.FlightClockForCapture.ToString("0.0") + "); shooting the landing anyway";
                                TestContext.WriteLine(warn);
                                Debug.LogWarning("[AppStoreShots] " + warn);
                            }
                            driver.Hold(true);
                            yield return null;
                            TestContext.WriteLine("ascent flown on to T+" + app.FlightClockForCapture.ToString("0.0") + " for the landing shot; short banner " + ShortBannerShown(app.UiForCapture) + ", running " + driver.Running);
                        }
                        TestContext.WriteLine("landing shot: phase " + rec.PhaseForCapture + " steer " + rec.SteerCamera + "; " + BoosterView(rec));
                        TestContext.WriteLine("landing deck: " + DeckView(rec));
                        var ld = ShootAll("landing", problems);
                        while (ld.MoveNext()) yield return ld.Current;
                        RecoveryShow.HoldForCapture = false;
                        // Lower still, legs over the deck (review alternatives for the barge frame).
                        var low = LandingMoment(rec, 18.0, "landing-low", problems);
                        while (low.MoveNext()) yield return low.Current;
                        var deckShot = LandingMoment(rec, 6.0, "landing-deck", problems);
                        while (deckShot.MoveNext()) yield return deckShot.Current;
                        // Touchdown: let the booster finish its burn and settle on Haven's deck (camera still on it), then shoot
                        // it standing on the barge. Soft: a missing frame is a warning, not a failure of this review-only job.
                        for (int i = 0; i < 2000 && rec.StartedForCapture && rec.PhaseForCapture == RecoveryPhase.Landing; i++) yield return null;
                        TestContext.WriteLine("after landing burn: phase " + rec.PhaseForCapture + " steer " + rec.SteerCamera + "; " + BoosterView(rec));
                        if (rec.PhaseForCapture == RecoveryPhase.Down)
                        {
                            for (int i = 0; i < 20; i++) yield return null;   // legs settle, plume fades
                            RecoveryShow.HoldForCapture = true;
                            yield return null;
                            TestContext.WriteLine("touchdown shot: steer " + rec.SteerCamera + "; " + BoosterView(rec) + "; deck " + DeckView(rec));
                            var td = ShootAll("touchdown", problems);
                            while (td.MoveNext()) yield return td.Current;
                            RecoveryShow.HoldForCapture = false;
                        }
                        else TestContext.WriteLine("WARNING touchdown: booster did not reach Down (phase " + rec.PhaseForCapture + ")");
                        // Mission complete: release holds so the ascent can finish and the report card can appear, then shoot it.
                        // Bounded by the flight budget, a stalled flight clock, and a short grace after the ascent stops running.
                        if (driver != null) driver.Hold(false);
                        {
                            double rLast = app.FlightClockForCapture; int rStill = 0, afterStop = 0;
                            for (int i = 0; i < MaxFlightFrames && !ReportVisible(app.UiForCapture); i++)
                            {
                                yield return null;
                                double now = app.FlightClockForCapture;
                                if (!(now <= rLast)) { rLast = now; rStill = 0; } else rStill++;
                                if (driver == null || !driver.Running) { if (++afterStop > 900) break; }
                                else if (rStill > StallFrames) break;
                            }
                            TestContext.WriteLine("report wait ended at T+" + app.FlightClockForCapture.ToString("0.0") + ", report " + ReportVisible(app.UiForCapture) + ", " + StallState(driver));
                        }
                        if (ReportVisible(app.UiForCapture))
                        {
                            for (int i = 0; i < 90; i++) yield return null;   // the card's entrance animation settles
                            var mc = ShootAll("mission-complete", problems);
                            while (mc.MoveNext()) yield return mc.Current;
                        }
                        else TestContext.WriteLine("WARNING mission-complete: report card never appeared (landing hold path); night-launch and staging frames still shipped");
                    }
                    else problems.Add("landing: the booster never reached its landing burn with the camera on it (last phase " + seen + ")");
                    if (driver != null) driver.Hold(false);
                }
                else problems.Add("landing: the booster never separated (flight clock T+" + app.FlightClockForCapture.ToString("0.0") + ")");
            }
            Assert.That(problems, Is.Empty, UiTreeChecks.Report(problems, 120));
#endif
        }

#if UNITY_EDITOR
        /// <summary>Hold the recovery show once the booster is below <paramref name="altM"/> in its landing burn and shoot it.
        /// Soft: a burn that already ended is a warning, not a failure (review-only alternatives).</summary>
        static IEnumerator LandingMoment(RecoveryShow rec, double altM, string scene, List<string> problems)
        {
            for (int i = 0; i < 2000 && rec.StartedForCapture && rec.PhaseForCapture == RecoveryPhase.Landing && !(rec.AltitudeForCapture < altM); i++) yield return null;
            if (!rec.StartedForCapture || rec.PhaseForCapture != RecoveryPhase.Landing)
            {
                TestContext.WriteLine("WARNING " + scene + ": the landing burn ended before " + altM.ToString("0") + " m (phase " + rec.PhaseForCapture + ")");
                yield break;
            }
            RecoveryShow.HoldForCapture = true;
            yield return null;
            TestContext.WriteLine(scene + " at " + rec.AltitudeForCapture.ToString("0") + " m: " + BoosterView(rec) + "; deck " + DeckView(rec));
            var shot = ShootAll(scene, problems);
            while (shot.MoveNext()) yield return shot.Current;
            RecoveryShow.HoldForCapture = false;
        }

        /// <summary>Where Haven's deck is for the main camera (viewport box), so a review can tell which frame shows it best.</summary>
        static string DeckView(RecoveryShow rec)
        {
            var cam = Camera.main;
            var f = typeof(RecoveryShow).GetField("deck", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var deck = f != null && rec != null ? f.GetValue(rec) as Transform : null;
            if (cam == null || deck == null) return "no camera or deck";
            var r = deck.GetComponent<Renderer>();
            if (r == null) return "deck has no renderer";
            var b = r.bounds;
            float x0 = 1e9f, x1 = -1e9f, y0 = 1e9f, y1 = -1e9f, z0 = 1e9f;
            for (int i = 0; i < 8; i++)
            {
                var v = cam.WorldToViewportPoint(new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z));
                x0 = Mathf.Min(x0, v.x); x1 = Mathf.Max(x1, v.x); y0 = Mathf.Min(y0, v.y); y1 = Mathf.Max(y1, v.y); z0 = Mathf.Min(z0, v.z);
            }
            return "active " + deck.gameObject.activeInHierarchy + " vp x " + x0.ToString("0.00") + ".." + x1.ToString("0.00") + " y " + y0.ToString("0.00") + ".." + y1.ToString("0.00") + " zmin " + z0.ToString("0.0");
        }

        /// <summary>One passing rocket from data/campaign-winners.json (the repo's catalog-legal winner per mission).</summary>
        static Kestrel.Core.Json.JsonObject Winner(string missionId, string designId)
        {
            string root = ScreenStub.RepoRoot();
            if (root == null) return null;
            string path = Path.Combine(root, "data", "campaign-winners.json");
            if (!File.Exists(path)) return null;
            var doc = Kestrel.Core.Json.MiniJson.ParseObject(File.ReadAllText(path));
            var missions = doc.Arr("missions");
            if (missions == null) return null;
            foreach (var m in missions)
            {
                var mo = m as Kestrel.Core.Json.JsonObject;
                if (mo == null || mo.Str("id") != missionId) continue;
                var designs = mo.Arr("designs");
                if (designs == null) continue;
                foreach (var d in designs)
                {
                    var dobj = d as Kestrel.Core.Json.JsonObject;
                    if (dobj != null && (designId == null || dobj.Str("id") == designId)) return dobj;
                }
            }
            return null;
        }

        static string ChipState(VisualElement ui)
        {
            var chip = ui?.Q<Label>("issue-chip");
            if (chip == null) return "no issue chip";
            return "issue chip \"" + chip.text + "\" display " + chip.resolvedStyle.display + " visibility " + chip.resolvedStyle.visibility + " w " + chip.worldBound.width.ToString("0");
        }

        static string ReportText(VisualElement ui)
        {
            var r = ui?.Q(ReportView.RootName);
            if (r == null) return "no report";
            var parts = new List<string>();
            foreach (var l in r.Query<Label>().ToList())
                if (!string.IsNullOrEmpty(l.text) && parts.Count < 16) parts.Add(l.text.Replace("\n", " "));
            return string.Join(" | ", parts);
        }
#endif

        /// <summary>
        /// Review captures for the store set: the full designer holding a repo campaign winner (no "things to fix" chip), and the
        /// report card after KH-2 flown with its winner (data/campaign-winners.json m2a-2500: 3 stars in the batch, margin 6.6%).
        /// The game state is driven only through the shipping route and PadHandoff; frames are not edited. Soft: a missing frame
        /// warns, so this review-only job still reports the rest.
        /// </summary>
        [UnityTest]
        [Timeout(3600000)]
        public IEnumerator ShowcaseDesignerAndReportAtEveryStoreSize()
        {
#if !UNITY_EDITOR
            Assert.Ignore("Store captures need the editor play-mode viewport.");
            yield break;
#else
            if (!Wanted()) { Assert.Ignore("App Store captures run only with " + Flag); yield break; }
            FlightCapture.RequireGraphics("App Store showcase captures");
            var problems = new List<string>();
            HomeFlagsBoot.Loaded = false;
            FeatureFlags.Active = new FeatureFlags();
            HomeFlagsBoot.Load();
            int prevEngineer = PlayerPrefs.GetInt(Kestrel.Slice.DesignerV3.DesignerV3Panel.EngineerPref, 0);
            Time.captureDeltaTime = 1f / 60f;
            var vp = Resize(Flown, "flown", problems);
            while (vp.MoveNext()) yield return vp.Current;

            var picks = new[]
            {
                new { Cleared = 6, Mission = "m7", Design = "n12-p416-m160-u42", Scene = "designer-kh7" },
                new { Cleared = 1, Mission = "m2", Design = "m2a-2500", Scene = "designer-kh2" },
            };
            foreach (var pick in picks)
            {
                var doc = Winner(pick.Mission, pick.Design);
                if (doc == null) { TestContext.WriteLine("WARNING " + pick.Scene + ": no winner " + pick.Design); continue; }
                CaptureCamera.Clear();
                SliceApp app = null;
                var boot = BootToMission(pick.Cleared, doc, a => app = a, problems);
                while (boot.MoveNext()) yield return boot.Current;
                if (app == null) continue;
                for (int i = 0; i < 30; i++) yield return null;
                app.ShowDesigner(true);
                if (app.Designer == null) { TestContext.WriteLine("WARNING " + pick.Scene + ": the designer panel did not open"); continue; }
                app.Designer.SetEngineer(true);
                app.Designer.FinishReference();
                for (int i = 0; i < 20; i++) yield return null;
                TestContext.WriteLine(pick.Scene + " (" + pick.Design + "): " + ChipState(app.UiForCapture));
                var shot = ShootAll(pick.Scene, problems);
                while (shot.MoveNext()) yield return shot.Current;
                CaptureCamera.Clear();
            }
            PlayerPrefs.SetInt(Kestrel.Slice.DesignerV3.DesignerV3Panel.EngineerPref, prevEngineer);

            // KH-2 with its winner, flown on auto-assist to the report card.
            var kh2 = Winner("m2", "m2a-2500");
            if (kh2 == null) TestContext.WriteLine("WARNING report-kh2: no winner m2a-2500");
            else
            {
                SliceApp fapp = null;
                var boot = BootToMission(1, kh2, a => fapp = a, problems);
                while (boot.MoveNext()) yield return boot.Current;
                if (fapp != null)
                {
                    for (int i = 0; i < 30; i++) yield return null;
                    if (!fapp.FlightHudVisible) fapp.PressLaunch();
                    for (int i = 0; i < 600 && !fapp.CountingForCapture; i++) yield return null;
                    Time.captureDeltaTime = 0.1f;
                    var driver = UnityEngine.Object.FindAnyObjectByType<FlightDriver>();
                    double last = fapp.FlightClockForCapture; int still = 0, afterStop = 0;
                    for (int f = 0; f < MaxFlightFrames && !ReportVisible(fapp.UiForCapture); f++)
                    {
                        yield return null;
                        if (driver == null) driver = UnityEngine.Object.FindAnyObjectByType<FlightDriver>();
                        double now = fapp.FlightClockForCapture;
                        if (!(now <= last)) { last = now; still = 0; } else still++;
                        if (driver != null && !driver.Running && now > 1) { if (++afterStop > 900) break; }
                        else if (now > 1 && still > StallFrames) break;
                    }
                    TestContext.WriteLine("report-kh2 wait ended at T+" + fapp.FlightClockForCapture.ToString("0.0") + ", report " + ReportVisible(fapp.UiForCapture) + ", " + StallState(driver));
                    if (ReportVisible(fapp.UiForCapture))
                    {
                        Time.captureDeltaTime = 1f / 60f;
                        for (int i = 0; i < 120; i++) yield return null;   // the card's entrance animation settles
                        TestContext.WriteLine("report-kh2 card: " + ReportText(fapp.UiForCapture));
                        var rep = ShootAll("report-kh2", problems);
                        while (rep.MoveNext()) yield return rep.Current;
                    }
                    else TestContext.WriteLine("WARNING report-kh2: the report card never appeared");
                }
            }
            Time.captureDeltaTime = 0f;
            Assert.That(problems, Is.Empty, UiTreeChecks.Report(problems, 120));
#endif
        }

#if UNITY_EDITOR
        /// <summary>Where the stack sits in the frame: camera pitch and FOV, the vehicle root and the stack's renderer bounds in
        /// viewport y (0 bottom, 1 top), at the current game-view aspect.</summary>
        static string Framing(FlightDriver d)
        {
            var cam = Camera.main;
            if (cam == null || d == null || d.Vehicle == null) return "no camera or vehicle";
            var root = cam.WorldToViewportPoint(d.Vehicle.position);
            float lo = 1e9f, hi = -1e9f; int n = 0;
            foreach (var r in d.Vehicle.GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled || r is ParticleSystemRenderer) continue;
                var b = r.bounds; n++;
                for (int i = 0; i < 8; i++)
                {
                    var c = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
                    float y = cam.WorldToViewportPoint(c).y;
                    lo = Mathf.Min(lo, y); hi = Mathf.Max(hi, y);
                }
            }
            return "aspect " + cam.aspect.ToString("0.000") + " fov " + cam.fieldOfView.ToString("0.0") + " pitch " + (-Mathf.DeltaAngle(0f, cam.transform.eulerAngles.x)).ToString("0.0")
                + " root vy " + root.y.ToString("0.000") + " stack vy " + lo.ToString("0.000") + "-" + hi.ToString("0.000") + " (" + n + " renderers) alt " + d.Altitude.ToString("0");
        }

        /// <summary>The live "Short on speed" webcast pill is laid out and visible.</summary>
        static bool ReportVisible(VisualElement ui)
        {
            if (ui == null) return false;
            var r = ui.Q(ReportView.RootName);
            return r != null && r.resolvedStyle.display != DisplayStyle.None && !r.ClassListContains("hidden");
        }

        static bool ShortBannerShown(VisualElement ui)
        {
            if (ui == null) return false;
            foreach (var l in ui.Query<Label>().ToList())
            {
                if (l.text == null || !l.text.StartsWith(WebcastBoard.VerdictShort, StringComparison.Ordinal)) continue;
                if (!(l.worldBound.width > 1f) || !(l.worldBound.height > 1f)) continue;
                bool shown = true;
                for (VisualElement e = l; e != null; e = e.parent)
                    if (e.resolvedStyle.display == DisplayStyle.None || e.resolvedStyle.visibility == Visibility.Hidden || e.resolvedStyle.opacity < 0.05f) { shown = false; break; }
                if (shown) return true;
            }
            return false;
        }

        static Transform BoosterOf(RecoveryShow rec)
        {
            var f = typeof(RecoveryShow).GetField("staging", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var staging = f != null && rec != null ? f.GetValue(rec) as FlightStageShow : null;
            return staging != null ? staging.Booster : null;
        }

        static bool BoosterShown(RecoveryShow rec)
        {
            var b = BoosterOf(rec);
            return b != null && b.gameObject.activeInHierarchy;
        }

        /// <summary>AscentHud.TopCover as the flight camera reads it (viewport fraction under the telemetry strip).</summary>
        /// <summary>The T+ clock face in points (style font size over the app's units per point) and the HUD covers.</summary>
        static string ClockAndCovers()
        {
            var app = UnityEngine.Object.FindAnyObjectByType<SliceApp>();
            if (app == null || app.UiForCapture == null) return "no app";
            var m = typeof(SliceApp).GetMethod("UnitsPerPoint", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            float upp = m != null ? (float)m.Invoke(app, null) : 0f;
            var clock = app.UiForCapture.Q<Label>("h-t");
            var f = typeof(SliceApp).GetField("ascentHud", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var hud = f != null ? f.GetValue(app) as Kestrel.Slice.AscentHud : null;
            string c = clock == null ? "no clock" : "clock \"" + clock.text + "\" " + clock.resolvedStyle.fontSize.ToString("0.0") + " units / upp "
                + upp.ToString("0.000") + " = " + (upp > 0f ? clock.resolvedStyle.fontSize / upp : 0f).ToString("0.0") + " pt, box "
                + clock.resolvedStyle.width.ToString("0") + "x" + clock.resolvedStyle.height.ToString("0") + " units";
            return c + "; cover top " + (hud != null ? hud.TopCover() : -1f).ToString("0.000") + " bottom " + (hud != null ? hud.BottomCover() : -1f).ToString("0.000");
        }

        static float HudCover()
        {
            var app = UnityEngine.Object.FindAnyObjectByType<SliceApp>();
            var f = typeof(SliceApp).GetField("ascentHud", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var hud = f != null && app != null ? f.GetValue(app) as Kestrel.Slice.AscentHud : null;
            return hud != null ? hud.TopCover() : -1f;
        }

        /// <summary>Where the recovered booster is for the main camera: active, renderers, distance and viewport box.</summary>
        static string BoosterView(RecoveryShow rec)
        {
            var cam = Camera.main;
            var b = BoosterOf(rec);
            if (cam == null || b == null) return "booster view: no camera or booster";
            float x0 = 1e9f, x1 = -1e9f, y0 = 1e9f, y1 = -1e9f, z0 = 1e9f; int n = 0, on = 0;
            foreach (var r in b.GetComponentsInChildren<Renderer>(true))
            {
                n++;
                if (!r.enabled || !r.gameObject.activeInHierarchy || r is ParticleSystemRenderer) continue;
                on++;
                var bb = r.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var c = new Vector3((i & 1) == 0 ? bb.min.x : bb.max.x, (i & 2) == 0 ? bb.min.y : bb.max.y, (i & 4) == 0 ? bb.min.z : bb.max.z);
                    var v = cam.WorldToViewportPoint(c);
                    x0 = Mathf.Min(x0, v.x); x1 = Mathf.Max(x1, v.x); y0 = Mathf.Min(y0, v.y); y1 = Mathf.Max(y1, v.y); z0 = Mathf.Min(z0, v.z);
                }
            }
            return "booster active " + b.gameObject.activeInHierarchy + " renderers " + on + "/" + n + " pos " + b.position.ToString("F0") + " cam " + cam.transform.position.ToString("F0")
                + " fwd " + cam.transform.forward.ToString("F2") + " dist " + Vector3.Distance(cam.transform.position, b.position).ToString("0") + " near " + cam.nearClipPlane + " far " + cam.farClipPlane.ToString("0")
                + " vp x " + x0.ToString("0.00") + ".." + x1.ToString("0.00") + " y " + y0.ToString("0.00") + ".." + y1.ToString("0.00") + " zmin " + z0.ToString("0.0")
                + " clear " + cam.clearFlags + " target " + (cam.targetTexture != null ? cam.targetTexture.width + "x" + cam.targetTexture.height : "screen");
        }

        static string StallState(FlightDriver d)
        {
            if (d == null) return "no FlightDriver";
            var sim = d.Sim;
            string lastEvent = sim != null && sim.Events.Count > 0 ? sim.Events[sim.Events.Count - 1].type + "@" + sim.Events[sim.Events.Count - 1].t.ToString("0.0") : "none";
            return "enabled " + d.enabled + ", activeAndEnabled " + d.isActiveAndEnabled + ", simT " + (sim != null ? sim.T.ToString("0.000") : "-")
                + ", alt " + d.Altitude.ToString("0") + ", thrusting " + (sim != null && sim.Thrusting) + ", events " + (sim != null ? sim.Events.Count : 0) + " last " + lastEvent
                + ", frame " + Time.frameCount + ", running " + d.Running + ", held " + d.Held + ", lost " + d.Lost + ", simDone " + (sim != null && sim.Done) + ", stage " + (sim != null ? sim.StageIdx : -1)
                + ", timeScale " + Time.timeScale + ", captureDt " + Time.captureDeltaTime + ", dt " + Time.deltaTime + ", presentation " + Kestrel.Kit.CinematicEvents.PresentationScale;
        }

        /// <summary>FlightCapture.BootToCount's first half: Boot -> Home LAUNCH for KH-7 -> briefing -> build, ending on the Starter screen.</summary>
        static IEnumerator BootToStarter(Action<SliceApp> got, List<string> problems) => BootToMission(KhSevenCleared, null, got, problems);

        /// <summary>Boot -> Home LAUNCH for the mission after <paramref name="cleared"/> -> briefing -> build. With a
        /// <paramref name="design"/>, that rocket replaces the starter in PadHandoff before the designer takes it.</summary>
        static IEnumerator BootToMission(int cleared, Kestrel.Core.Json.JsonObject design, Action<SliceApp> got, List<string> problems)
        {
            if (AppShell.Instance != null) { UnityEngine.Object.Destroy(AppShell.Instance.gameObject); yield return null; }
            SceneManager.LoadScene(SceneFlow.BootScene, LoadSceneMode.Single);
            SceneFlow flow = null;
            for (int i = 0; i < 600 && (flow == null || flow.Busy || flow.Current != AppScreen.Home); i++)
            {
                if (flow == null) flow = UnityEngine.Object.FindAnyObjectByType<SceneFlow>();
                yield return null;
            }
            if (flow == null || flow.Current != AppScreen.Home) { problems.Add("starter: Boot never settled on Home"); yield break; }
            flow.Present(FlightCapture.LaunchAfter(cleared));
            for (int i = 0; i < 600 && (flow.Busy || flow.Overlay != "Briefing"); i++) yield return null;
            if (flow.Overlay != "Briefing") { problems.Add("starter: LAUNCH did not open the briefing"); yield break; }
            if (design != null) PadHandoff.Arm(design, flyNow: false, fromHome: true);
            flow.BuildFromBriefing();
            SliceApp app = null;
            for (int i = 0; i < 600 && (flow.Busy || flow.Current != AppScreen.Design || app == null); i++)
            {
                app = UnityEngine.Object.FindAnyObjectByType<SliceApp>();
                yield return null;
            }
            if (app == null) { problems.Add("starter: no SliceApp after the briefing"); yield break; }
            got(app);
        }
#endif
    }
}
