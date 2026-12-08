// Player-facing booster recovery after the first stage lets go. Boostback, entry and descent fly the
// auto-assist law; a planned landing's final burn is the player's (#79). The flight logic is Core's
// BoosterLanding (every released first stage gets its landing; an expendable one says
// why it is lost and still flies the attempt, ungraded); this class draws it, and draws only the one
// outcome BoosterLanding.ShowsLanding names: a lost stage is never followed, inset, given a deck, a landing
// callout or landing controls (Trevor 2026-11-09, KH-3). The raw Pitch/Thr stick and the numbers line are
// developer tools (DevControls), never shown in a release build (Trevor 2026-10-21). The picture is the separated
// stage: grid fins, legs, the landing plume, dust or splash, and a #247 break
// when the touchdown is too hard. The ascent camera stays on the rocket until
// entry, then follows the booster. Boostback keeps a corner inset.
using System;
using System.Collections.Generic;
using Kestrel.Core.Data;
using Kestrel.Core.Flight;
using Kestrel.Core.Vehicle;
using Kestrel.Game.Failure;
using Kestrel.Vehicle;
using UnityEngine;
using UnityEngine.UIElements;

namespace Kestrel.Slice
{
    public sealed class RecoveryShow : MonoBehaviour
    {
        readonly List<UnityEngine.Object> owned = new List<UnityEngine.Object>();

        FlightDriver flight;
        FlightStageShow staging;
        FinCluster fins;
        StrutCluster legs;
        VisualElement hud;
        Label callout, numbers;
        VisualElement stick;
        Camera inset;
        BoosterLanding landing;
        RecoveryCraft craft => landing != null ? landing.Craft : default;
        RecoveryBody body => landing != null ? landing.Body : default;
        Transform[] finBits = new Transform[4];
        Transform[] legBits = new Transform[4];
        Transform plume, deck, dustRoot;
        ParticleSystem dust;
        UnityEngine.Material hotMat, deckMat;
        Mesh cube;
        double downAge;
        // Metres from the booster's pivot (mid-stage, FlightStageShow.MakePiece) down to the bottom of its mesh.
        float baseBelowPivot;
        // Bullseye landing: body time the Landing phase opened (NaN before), for the coach's first-seconds tip.
        double burnStartT = double.NaN;
        LandingCoachCue lastCue;
        LandingSkillResult skill;
        // Fun review 2026-12: Engineer's throttle-limited landing burn (the autopilot brakes, then hands over).
        readonly ManualLandingBurn manualBurn = new ManualLandingBurn();
        float units = 1f;
        bool armed, started, engineer, reduce, boomed, puffed;
        double pitchCmd = Math.PI / 2;
        double throttleCmd;
        // #79: the player-flown landing burn. Hold-to-burn throttle and left/right tilt, read every
        // frame while the Landing phase flies on a planned landing. Engineer flies it Manual (no
        // assist floor); everyone else gets Assisted, so a player who never touches the controls
        // lands exactly as on Auto-assist.
        VisualElement burnPanel;
        Label burnTitle, burnNumbers;
        VisualElement burnRow;
        bool burnHeld, tiltLeftHeld, tiltRightHeld;

        public bool SteerCamera { get; private set; }

        /// <summary>PlayerPrefs key that turns on the raw recovery stick (Pitch −/+, Thr −/+) and the recovery numbers
        /// line ("Coast  sink 0.0 m/s  tilt 0.0°") outside the landing burn. Read only in development builds and the
        /// editor (<see cref="Debug.isDebugBuild"/>), so a TestFlight/App Store or WebGL release never shows them.</summary>
        public const string DevControlsPref = "kh.dev.recoveryStick";

        /// <summary>
        /// Trevor 2026-10-21 (stage-sep flow): the debug line and Pitch/Thr are hidden in normal play. They used to show
        /// for every Engineer-tier player (Trevor's KH-3 report, 2026-11-09: Pitch −/+ and Thr −/+ under a "BOOSTER LOST"
        /// booster, with "Coast sink 0.0 m/s tilt 0.0°" over it). They are developer tools now: a release build never
        /// shows them, whatever the tier; a planned landing's own burn panel stays every player's control.
        /// </summary>
        public static bool DevControls(bool isDebugBuild, Func<string, int> readPref)
            => isDebugBuild && readPref != null && readPref(DevControlsPref) == 1;

        bool DevControlsOn()
        {
            try { return DevControls(Debug.isDebugBuild, k => PlayerPrefs.GetInt(k, 0)); }
            catch (Exception) { return false; }
        }

        bool devControls;

        // Capture hooks (Kestrel.Capture.Tests AppStoreScreenshotTests). Nothing in play sets HoldForCapture.
        /// <summary>When set, the landing does not advance, so one moment can be shot at several screen sizes.</summary>
        public static bool HoldForCapture;

        /// <summary>True while the pause menu (or a backgrounded app) holds the booster: no presented time passes
        /// and the burn and tilt buttons read as released.</summary>
        public bool Held { get; private set; }

        /// <summary>The player's landing burn is open: a planned landing in its Landing phase, not yet down.
        /// Boostback, entry, descent and expendable attempts fly themselves.</summary>
        public bool BurnLive => armed && started && landing != null && !landing.Touched
            && landing.Fate == BoosterFate.Planned && landing.Body.Phase == RecoveryPhase.Landing
            && !landing.Concluding;

        /// <summary>The open burn, or a planned landing still in the air that the player is yet to see.</summary>
        public bool LandingOwed => BurnLive || (armed && started && landing != null && landing.ShowOwed);

        public void Hold(bool on)
        {
            Held = on;
            ReportWatchdog.PlayerBurnHeld = on && LandingOwed;
            if (on) burnHeld = tiltLeftHeld = tiltRightHeld = false;
        }
        /// <summary>The booster has separated and its landing is flying.</summary>
        public bool StartedForCapture => started;
        public RecoveryPhase PhaseForCapture => started && landing != null ? landing.Sample().Phase : RecoveryPhase.Idle;
        public double AltitudeForCapture => started && landing != null ? landing.Sample().Alt : double.NaN;
        public double ThrottleForCapture => started && landing != null ? landing.Sample().Throttle : double.NaN;

        /// <summary>
        /// Altitude the sky should be graded for while the camera follows the booster (else NaN). The sky used to stay on the
        /// ascent's altitude, so a booster landing at sea level was shown against black space (#381 landing frame, ascent at
        /// 159 km): what players saw too whenever Follow was on the booster.
        /// </summary>
        public double ViewAltitude => SteerCamera && started && landing != null ? Math.Max(0, landing.Sample().Alt) : double.NaN;

        /// <summary>The booster's HUD numbers from this frame's sample (read-only; valid while <see cref="SteerCamera"/>).
        /// SliceApp hands it to AscentHud so the strip reads the stage the camera is on.</summary>
        public BoosterHudReadout HudReadout { get; private set; }

        /// <summary>The dock while the HUD reads a planned landing's booster (status line, Skip to landing burn, Fins ◀ / ▶).
        /// Valid while <see cref="SteerCamera"/>.</summary>
        public BoosterDock Dock { get; private set; }

        /// <summary>The booster milestone ladder (BoosterRail) for this frame. Valid while <see cref="SteerCamera"/>.</summary>
        public TrajectoryPlan RailPlan { get; private set; }

        /// <summary>Mission clock at separation of a shown (planned) landing; NaN before, or for a lost stage, whose clock
        /// the HUD never reads.</summary>
        public double SeparatedAt => started && landing != null && landing.ShowsLanding ? landing.SeparatedAt : double.NaN;
        /// <summary>The shown booster's own clock (0 at separation); NaN when <see cref="SeparatedAt"/> is.</summary>
        public double BoosterT => double.IsNaN(SeparatedAt) ? double.NaN : landing.Body.T;

        /// <summary>The warp the booster wants now (BoosterWarp): FlightDriver's ascent warp keeps its pace while the camera follows it.</summary>
        public double BoosterWarpFactor { get; private set; } = CoastWarp.Off;

        /// <summary>The warp the booster actually flew at last frame, for the HUD chip while the HUD reads it.</summary>
        public double WarpShown { get; private set; } = CoastWarp.Off;

        readonly BoosterRail rail = new BoosterRail();

        public void Bind(FinCluster finCluster, StrutCluster legCluster, VisualElement flightHud)
        {
            fins = finCluster;
            legs = legCluster;
            hud = flightHud;
        }

        public void Arm(FlightDriver driver, FlightStageShow stageShow, Catalog catalog, Design design, bool engineerDepth, bool reduceMotion)
        {
            Stop();
            flight = driver;
            staging = stageShow;
            engineer = engineerDepth;
            devControls = DevControlsOn();
            reduce = reduceMotion;
            // Before: only a design with recovery.mode and a landing craft armed here (TryFrom), so every
            // expendable starter (KH-3..KH-5 and the templates) dropped its booster with no landing and no word.
            landing = BoosterLanding.Arm(catalog, design);
            if (!landing.Armed) return;
            if (staging == null || !staging.CoreCanRelease || staging.CoreSerial != landing.CoreSerial)
            {
                landing.Release();
                return;
            }
            armed = true;
            pitchCmd = Math.PI / 2;
            throttleCmd = 0;
        }

        public void Layout(float unitsPerPoint)
        {
            units = unitsPerPoint > 0.5f ? unitsPerPoint : 1f;
            PlaceChrome();
        }

        public void Stop()
        {
            armed = false;
            started = false;
            SteerCamera = false;
            boomed = false;
            puffed = false;
            downAge = 0;
            burnStartT = double.NaN;
            lastCue = LandingCoachCue.None;
            skill = null;
            manualBurn.Reset();
            rail.Reset();
            BoosterWarpFactor = WarpShown = CoastWarp.Off;
            RailPlan = null;
            Dock = default;
            if (landing != null) landing.Release();
            if (staging != null) staging.SetRecoveryOwnsBooster(false);
            if (fins != null) fins.enabled = true;
            if (legs != null) legs.enabled = true;
            if (inset != null) inset.enabled = false;
            if (callout != null) callout.style.display = DisplayStyle.None;
            if (numbers != null) numbers.style.display = DisplayStyle.None;
            if (stick != null) stick.style.display = DisplayStyle.None;
            if (burnPanel != null) burnPanel.style.display = DisplayStyle.None;
            burnHeld = tiltLeftHeld = tiltRightHeld = false;
            Held = false;
            ReportWatchdog.PlayerBurnHeld = false;
            ReportWatchdog.ShownLandingT = double.NaN;
            ReportWatchdog.CardNotBefore = double.NegativeInfinity;
            if (deck != null) deck.gameObject.SetActive(false);
            if (plume != null) plume.gameObject.SetActive(false);
            RecoveryLog.Release();
        }

        /// <summary>
        /// One display frame. <paramref name="canWatch"/> is false when there is no flight picture to show the
        /// booster on (HUD folded, pumped capture clock): once the ascent is over it is then settled unseen so
        /// the report still opens (t466).
        /// </summary>
        public void Present(float dt, bool canWatch = true)
        {
            if (HoldForCapture || Held) dt = 0f;
            if (!armed || flight == null || flight.Sim == null || staging == null)
            {
                SteerCamera = false;
                // A banner left on from the last live frame would stay up for the rest of the flight (TOUCHDOWN over orbit).
                if (callout != null && callout.style.display != DisplayStyle.None) callout.style.display = DisplayStyle.None;
                if (numbers != null && numbers.style.display != DisplayStyle.None) numbers.style.display = DisplayStyle.None;
                return;
            }
            if (!started)
            {
                Watch(dt);
                return;
            }
            if (body.Phase == RecoveryPhase.Down) downAge += dt;
            // t466: once the ascent is over, a booster nobody can watch finishes at once so the report opens; a planned
            // landing on screen is played out instead (playtest KH-6: it was settled unseen and graded Gold).
            // #79: the sink is the flight sink, so the touchdown announces its camera beat (the slow-motion
            // touchdown) as the batch flight already does.
            bool wasDown = landing.Touched;
            bool ascentOver = flight.Result != null && !flight.Running;
            bool keeping = landing.WatchOrConclude(ascentOver, flight.Lost, canWatch, dt, Stick(), flight.CinematicSink);
            // Booster return pacing (BoosterWarp): with the ascent over, the coast and the high fall run ×10 on the same
            // fixed steps; the burns' ignitions, the grid-fin window and the landing burn stay ×1. While the ascent still
            // runs, FlightDriver warps both stages together (BoosterWarp → CoastWarpState) and CatchUp adds the extra.
            var before = landing.Sample();
            BoosterWarpFactor = BoosterWarp.Factor(before, landing.PhaseAge, flight.WarpOff);
            double warped = 0;
            if (keeping && ascentOver && dt > 0f && BoosterWarpFactor > CoastWarp.Off && !landing.Touched)
                warped = landing.Warp(Math.Min(dt, 0.1) * (BoosterWarpFactor - 1), Stick(), flight.CinematicSink, flight.WarpOff);
            var sample = landing.Step(dt, Stick(), flight.CinematicSink);
            WarpShown = ascentOver ? (warped > 0 ? BoosterWarpFactor : CoastWarp.Off) : flight.Warp;
            ReportWatchdog.ShownLandingT = keeping && !landing.Touched ? sample.T : double.NaN;
            // The touchdown and its score stay on screen for a moment before the card covers them.
            if (!wasDown && landing.Touched && landing.ShowsLanding && canWatch && dt > 0f && !flight.CaptureClock)
                ReportWatchdog.CardNotBefore = Time.unscaledTime + ReportWatchdog.TouchdownHoldSeconds;
            // B01 landing callouts: height above the landing surface during the burn, and the legs, only on a planned landing.
            var voice = flight.GetComponent<Kestrel.Game.Audio.NarrationPlayer>();
            if (voice != null)
                voice.OnBooster(landing.ShowsLanding, sample.Phase == RecoveryPhase.Landing, sample.Alt, sample.Legs01, sample.T);
            string cause = RecoveryLog.Current != null && RecoveryLog.Current.Attempted ? RecoveryLog.Current.Cause : null;
            var pic = RecoveryViews.Of(sample, landing.TrimMarks(), cause, craft.VLeg, sample.Phase == RecoveryPhase.Down);
            // One booster outcome (BoosterLanding.ShowsLanding): a lost stage is never followed, inset or shown touching down.
            pic = BoosterLanding.ForOutcome(landing.Fate, pic);
            pic.Call = landing.Callout(sample);
            Pose(sample);
            PoseHardware(sample);
            PosePlume(sample);
            PoseDeck();
            AnnounceHandOver(sample);
            Touch(pic, sample);
            Call(pic, sample);
            SteerCamera = pic.Follow && RecoveryViews.StillShowing(sample.Phase, downAge);
            HudReadout = BoosterHud.Read(sample, craft, landing.UnappliedDeckOffsetM);
            Dock = landing.ShowsLanding ? BoosterDescent.Dock(sample, craft.Mode) : default;
            RailPlan = landing.ShowsLanding ? rail.Plan(landing.TrimMarks(), landing.SeparatedAt, sample, craft.Mode) : null;
            AimInset(pic.Inset && !SteerCamera, sample);
        }

        /// <summary>
        /// Skip to next stage (DECISIONS #78): advance the booster by <paramref name="simSeconds"/> — the same
        /// sim-seconds the ascent skip just advanced, so the two sims stay in lockstep — at the fixed recovery
        /// steps, and report the burn phase (or touchdown) the advance entered, so the ascent skip can stop there:
        /// the first event on either timeline wins. None when it entered nothing, or when the booster has not
        /// started or is already down.
        /// </summary>
        public StageSkipTarget SkipAdvance(double simSeconds)
        {
            if (HoldForCapture || Held || !(simSeconds > 0) || landing == null || !landing.Started || landing.Touched) return StageSkipTarget.None;
            int maxSteps = (int)Math.Ceiling(simSeconds / RecoverySim.NearDt) + 8;
            var entered = landing.AdvanceSkip(Stick(), maxSteps, simSeconds);
            // A lost stage keeps its clock in lockstep, but its burns are not events the skip stops for.
            if (!landing.ShowsLanding) return StageSkipTarget.None;
            if (entered == RecoveryPhase.Entry) return StageSkipTarget.EntryBurn;
            if (entered == RecoveryPhase.Landing || entered == RecoveryPhase.Down) return StageSkipTarget.LandingBurn;
            return StageSkipTarget.None;
        }

        /// <summary>The ascent warped <paramref name="seconds"/> of sim time past this frame's presented time:
        /// the booster takes the same on its way to the entry burn (BoosterLanding.CatchUp).</summary>
        public void CatchUp(double seconds)
        {
            if (HoldForCapture || Held || !armed || !started || landing == null || flight == null) return;
            var phase = landing.Body.Phase;
            if (phase == RecoveryPhase.Boostback || phase == RecoveryPhase.Coast) landing.CatchUp(seconds, Stick(), flight.CinematicSink);
            // Past the coast the booster keeps the warped ascent's pace only where its own warp allows (BoosterWarp):
            // the entry burn's ignition, the grid-fin window and the landing burn stay on presented time.
            else landing.Warp(seconds, Stick(), flight.CinematicSink, flight.WarpOff);
        }

        /// <summary>The dock's "Skip to landing burn": fly the rest of the fall now (BoosterLanding.SkipToLandingBurn).</summary>
        public bool SkipToLandingBurn()
        {
            if (HoldForCapture || Held || !armed || !started || landing == null || flight == null || !landing.ShowsLanding) return false;
            return landing.SkipToLandingBurn(Stick(), flight.CinematicSink);
        }

        /// <summary>The dock's Fins ◀ (−1) / Fins ▶ (+1) in the grid-fin window (BoosterLanding.TrimFins).</summary>
        public bool TrimFins(int dir)
        {
            if (HoldForCapture || Held || !armed || !started || landing == null) return false;
            return landing.TrimFins(dir);
        }

        public void Aim(Camera cam, float groundY) => Aim(cam, groundY, 0f, 0f);

        /// <summary>Margin (viewport) kept between the booster's framing points and the HUD's top strip and bottom row.</summary>
        public const float HudMargin = 0.03f;
        /// <summary>How far under the booster's lowest point the shot keeps in view (booster heights): its flame and, low down, the deck.</summary>
        public const float BelowHeights = 1.6f;
        /// <summary>Portrait aspects at or above this (iPad 11/13 ~0.70–0.75; phones ~0.46) also frame Haven's deck
        /// above the bottom controls for the whole landing burn. Narrow phone frames keep the tighter follow.</summary>
        public const float WideAspect = 0.65f;

        public static bool IncludeDeckInFrame(float aspect) => aspect >= WideAspect;

        /// <summary>
        /// Follow the booster, and keep the whole booster (renderer bounds: body, fins, legs, landing flame) plus the sea or deck
        /// up to <see cref="BelowHeights"/> under it inside the band between the HUD's top strip (<paramref name="topCover"/>)
        /// and its bottom control row (<paramref name="bottomCover"/>), both measured viewport fractions. ChaseCamera.FitBand
        /// backs the camera off (a wider shot on a 4:3 iPad) without turning it, so the held horizon stays where Aim put it.
        /// </summary>
        public void Aim(Camera cam, float groundY, float topCover, float bottomCover)
        {
            if (!SteerCamera || cam == null || staging == null || staging.Booster == null) return;
            var target = staging.Booster.position;
            float h = 26f;
            float alt = (float)Math.Max(0, landing.Sample().Alt);
            var offset = ChaseCamera.DesiredOffset(Vector3.up, h, alt);
            // The deck's top face is a floor too: at touchdown the camera used to sink below it (ground plane only).
            float floorY = RecoveryCameraFloor.Surface(groundY, DeckTopY());
            var pos = PadGround.ClampAboveGround(target + offset, floorY);
            var rot = ChaseCamera.Aim(pos, target + Vector3.up * (h * 0.25f), cam.fieldOfView, alt, pos.y - groundY);
            if (topCover > 0f || bottomCover > 0f)
            {
                int n = FramePoints(groundY, h, cam.aspect);
                if (n > 0)
                {
                    float yMax = 1f - Mathf.Clamp01(topCover) - HudMargin, yMin = Mathf.Clamp01(bottomCover) + HudMargin;
                    float minY = RecoveryCameraFloor.MinCameraY(groundY, DeckTopY());
                    pos = ChaseCamera.FitBandAbove(ref rot, pos, framePts, n, cam.fieldOfView, cam.aspect, yMin, yMax, minY);
                    pos.y = Mathf.Max(pos.y, minY);
                }
            }
            cam.transform.position = pos;
            cam.transform.rotation = rot;
        }

        /// <summary>World y of the live deck's top face, or NaN when no deck is up.</summary>
        float DeckTopY()
            => deck != null && deck.gameObject.activeInHierarchy ? deck.position.y + Mathf.Abs(deck.lossyScale.y) * 0.5f : float.NaN;

        readonly System.Collections.Generic.List<Renderer> boosterRenderers = new System.Collections.Generic.List<Renderer>();
        readonly Vector3[] framePts = new Vector3[16];

        /// <summary>The booster's drawn bounds (8 corners), the point <see cref="BelowHeights"/> under it (not below the
        /// sea or deck), and the live deck (Haven, or the pad's landing slab) so it stays above the bottom controls: through
        /// the whole landing burn on wide / iPad aspects, and on phones on the final approach (RecoveryCameraFloor.FrameDeck).</summary>
        int FramePoints(float groundY, float h, float aspect)
        {
            staging.Booster.GetComponentsInChildren(false, boosterRenderers);
            bool any = false; var bounds = new Bounds();
            foreach (var r in boosterRenderers)
            {
                if (r == null || !r.enabled || r is ParticleSystemRenderer) continue;
                if (!any) { bounds = r.bounds; any = true; } else bounds.Encapsulate(r.bounds);
            }
            if (!any) return 0;
            var mn = bounds.min; var mx = bounds.max; int n = 0;
            for (int i = 0; i < 8; i++)
                framePts[n++] = new Vector3((i & 1) == 0 ? mn.x : mx.x, (i & 2) == 0 ? mn.y : mx.y, (i & 4) == 0 ? mn.z : mx.z);
            float floorY = Mathf.Max(groundY, mn.y - BelowHeights * h);
            framePts[n++] = new Vector3(bounds.center.x, floorY, bounds.center.z);
            var now = landing != null ? landing.Sample() : default;
            bool frameDeck = RecoveryCameraFloor.FrameDeck(IncludeDeckInFrame(aspect), now.Alt, now.MissM - (landing != null ? landing.UnappliedDeckOffsetM : 0));
            if (frameDeck && deck != null && deck.gameObject.activeInHierarchy && n + 3 <= framePts.Length)
            {
                var c = deck.position;
                float r = Mathf.Abs(deck.lossyScale.x) * 0.5f;
                float y = c.y + Mathf.Abs(deck.lossyScale.y) * 0.5f;
                framePts[n++] = new Vector3(c.x, y, c.z);
                framePts[n++] = new Vector3(c.x - r, y, c.z);
                framePts[n++] = new Vector3(c.x + r, y, c.z);
            }
            return n;
        }

        void Watch(float dt)
        {
            bool over = flight.Lost || (flight.Result != null && !flight.Running);
            if (landing.Watch(flight.SimTime, flight.Sim.StageIdx, flight.Downrange, flight.Altitude, flight.Speed, flight.AttitudeDeg, flight.HasAttitude, over))
            {
                Begin();
                return;
            }
            if (!landing.Armed) armed = false;
        }

        void Begin()
        {
            started = true;
            staging.SetRecoveryOwnsBooster(true);
            if (fins != null) fins.enabled = false;
            if (legs != null) legs.enabled = false;
            BuildHardware();
            // The Haven deck is drawn only for a landing the flight shows (BoosterLanding.ShowsLanding).
            if (landing != null && landing.ShowsLanding) BuildDeck();
            EnsureChrome();
        }

        RecoveryStick Stick()
        {
            // #79: the final landing burn is the player's on a planned landing: throttle and tilt into
            // the same sim the autopilot flies. Boostback, entry and descent keep Auto-assist (or the
            // engineer's free stick), as do expendable attempts, which never get a burn panel.
            if (started && landing != null && landing.Fate == BoosterFate.Planned
                && landing.Sample().Phase == RecoveryPhase.Landing)
            {
                double tilt = (tiltRightHeld ? 1 : 0) - (tiltLeftHeld ? 1 : 0);
                var input = new LandingBurnInput { Throttle01 = burnHeld ? 1 : 0, Tilt01 = tilt };
                // Engineer: the autopilot brakes the fall, then the throttle-limited burn is the player's (ManualLandingBurn).
                if (engineer) return manualBurn.Stick(landing.Body, landing.Craft, input);
                return LandingBurnDirector.Stick(landing.Body, landing.Craft, input, LandingBurnAssist.Assisted);
            }
            // The free pitch/throttle stick is a developer tool (DevControls), and only for a landing the flight shows.
            if (!devControls || landing == null || !landing.ShowsLanding) return RecoveryStick.Assisted;
            return new RecoveryStick
            {
                Auto = false,
                PitchRad = pitchCmd,
                Throttle = throttleCmd,
                PlayerInput = throttleCmd > 0 || Math.Abs(RecoveryFrames.Wrap(pitchCmd - Math.PI / 2)) > 1e-9,
            };
        }

        /// <summary>The developer stick and numbers line: dev builds with <see cref="DevControlsPref"/> set, on a shown landing only.</summary>
        bool DevReadout() => devControls && landing != null && landing.ShowsLanding;

        /// <summary>Capture/test hook: the recovery chrome currently displayed (callout, numbers, stick, burn panel).</summary>
        public bool CalloutShownForCapture => callout != null && callout.style.display == DisplayStyle.Flex;
        public string CalloutTextForCapture => callout != null ? callout.text : null;
        public bool NumbersShownForCapture => numbers != null && numbers.style.display == DisplayStyle.Flex;
        public bool StickShownForCapture => stick != null && stick.style.display == DisplayStyle.Flex;
        public bool BurnPanelShownForCapture => burnPanel != null && burnPanel.style.display == DisplayStyle.Flex;
        public string BurnNumbersForCapture => burnNumbers != null ? burnNumbers.text : null;
        /// <summary>Bullseye landing: the burn panel's top line (the coach hint during the burn, the skill line after touchdown).</summary>
        public string BurnTitleForCapture => burnTitle != null ? burnTitle.text : null;
        /// <summary>Bullseye landing: the touchdown skill score, once a planned landing is down. Null before or when lost.</summary>
        public LandingSkillResult SkillForCapture => skill;
        public bool InsetShownForCapture => inset != null && inset.enabled;
        public bool DeckShownForCapture => deck != null && deck.gameObject.activeSelf;
        public BoosterFate FateForCapture => landing != null ? landing.Fate : BoosterFate.None;

        /// <summary>#79: true while the burn panel is the player's (planned landing, Landing phase).</summary>
        bool BurnActive(in RecoverySample sample)
            => started && landing != null && landing.Fate == BoosterFate.Planned && sample.Phase == RecoveryPhase.Landing;

        void Pose(in RecoverySample sample)
        {
            var pivot = staging != null ? staging.Booster : null;
            if (pivot == null || flight == null) return;
            var space = flight.Vehicle != null ? flight.Vehicle.parent : null;
            var local = new Vector3((float)(sample.Arc - flight.OriginX), (float)(sample.Alt - flight.OriginY), 0f);
            var world = space != null ? space.TransformPoint(local) : local;
            var spin = Quaternion.Euler(0f, 0f, (float)((sample.Pitch - Math.PI / 2) * Mathf.Rad2Deg));
            if (boomed && sample.Phase == RecoveryPhase.Down)
            {
                var cue = new FailureCue
                {
                    Radius = (float)Math.Max(0.4, craft.DiameterM * 0.5),
                    Sink = (float)sample.Sink,
                    VLeg = (float)craft.VLeg,
                };
                var plan = FailureFx.Plan(BoomNow(sample), "", cue, (float)downAge, reduce);
                spin = spin * Quaternion.Euler(0f, 0f, plan.AngleDeg);
            }
            var rot = space != null ? space.rotation * spin : spin;
            // The sim's height is the booster's base; the pivot is mid-stage (playtest KH-6: half of it under the pad).
            pivot.SetPositionAndRotation(world + rot * (Vector3.up * baseBelowPivot), rot);
        }

        string BoomNow(in RecoverySample sample)
        {
            var judged = RecoveryLog.Current;
            if (judged != null && judged.Failure != null) return RecoveryViews.Boom(judged.Cause, sample.Sink, craft.VLeg);
            return null;
        }

        /// <summary>How far the mesh's lowest point sits under the pivot, for a mesh child at <paramref name="meshY"/>.</summary>
        public static float BaseBelowPivot(float meshY, float meshMinY) => Math.Max(0f, -(meshY + meshMinY));

        void PoseHardware(in RecoverySample sample)
        {
            // Grid fins fold flat up the skin and swing out to horizontal as the GRID FINS call deploys them; the legs lie
            // up the skin and swing down and out, feet level with the engine, before touchdown (BoosterHardware).
            float fin = (float)sample.Fins;
            float leg = (float)sample.Legs01;
            for (int i = 0; i < finBits.Length; i++)
                if (finBits[i] != null) finBits[i].localRotation = Quaternion.Euler(0f, BoosterHardware.FinYawDeg(i), 0f) * Quaternion.Euler(0f, 0f, BoosterHardware.FinAngleDeg(fin));
            for (int i = 0; i < legBits.Length; i++)
                if (legBits[i] != null) legBits[i].localRotation = Quaternion.Euler(0f, BoosterHardware.LegYawDeg(i), 0f) * Quaternion.Euler(0f, 0f, -BoosterHardware.LegAngleDeg(leg));
        }

        void PosePlume(in RecoverySample sample)
        {
            if (plume == null) return;
            bool on = sample.Throttle > 0.02 && sample.Phase != RecoveryPhase.Down;
            plume.gameObject.SetActive(on);
            if (!on) return;
            float len = 2.2f + 10f * (float)sample.Throttle;
            plume.localScale = new Vector3(0.55f, len, 0.55f);
            plume.localPosition = new Vector3(0f, -len * 0.5f, 0f);
        }

        void PoseDeck()
        {
            if (deck == null || flight == null) return;
            deck.gameObject.SetActive(true);
            var space = flight.Vehicle != null ? flight.Vehicle.parent : null;
            // #79: the deck rides the swell: it slides along the ground arc from its charted centre and
            // rolls a touch with it. The sim grades the touchdown against the same moved deck, and the
            // burn panel's offset reads it live, so what the player sees is what they are graded on.
            // The roll is presentation only; the sim's deck is the horizontal offset.
            double sway = landing != null ? landing.DeckOffsetM : 0;
            var local = new Vector3((float)(body.BargeArc + sway - flight.OriginX), (float)(0 - flight.OriginY), 0f);
            deck.position = space != null ? space.TransformPoint(local) : local;
            float roll = (float)(sway * 0.12);
            if (roll > 3f) roll = 3f;
            else if (roll < -3f) roll = -3f;
            var rot = space != null ? space.rotation : Quaternion.identity;
            deck.rotation = rot * Quaternion.Euler(0f, 0f, roll);
        }

        void Touch(in RecoveryPicture pic, in RecoverySample sample)
        {
            if (sample.Phase != RecoveryPhase.Down) return;
            if (!puffed)
            {
                puffed = true;
                Burst(pic);
                FeelTouchdown();
            }
            if (!boomed && !string.IsNullOrEmpty(pic.BoomKind))
            {
                boomed = true;
                Shatter(pic.BoomKind, sample);
            }
        }

        /// <summary>The burn panel became the player's: at the Landing phase, or for Engineer once the autopilot hands over.
        /// An automatic Conclude still settling through Landing is not player control.</summary>
        void AnnounceHandOver(in RecoverySample sample)
        {
            if (!BurnActive(sample) || landing.Concluding || (engineer && !manualBurn.HandedOver)) return;
            FlightVoice.Say(FlightVoice.Moment.HandOver,
                engineer ? "Landing burn. You have the throttle." : "Landing burn. You can burn and tilt.");
        }

        /// <summary>One haptic and one VoiceOver line for a shown booster's touchdown (a lost expendable stage gets neither).</summary>
        void FeelTouchdown()
        {
            if (landing == null || !landing.ShowsLanding || landing.Verdict == null) return;
            var verdict = landing.Verdict;
            bool safe = verdict.Cause == null;
            var haptic = safe ? Haptic.Payoff : Haptic.Warning;
            HangarNative.Play(haptic, HangarFeel.Pattern(haptic, SliceData.Feel));
            var score = LandingSkill.Score(verdict, craft);
            string line = !safe ? "Booster lost. " + FlightDebrief.TitleOf(verdict.Cause) + "."
                : score.Landed ? "Booster landed. " + score.Headline.TrimEnd('!').ToLowerInvariant() + ", " + score.Points + " out of 100."
                : "Booster landed.";
            FlightVoice.Say(FlightVoice.Moment.Touchdown, line);
        }

        void Burst(in RecoveryPicture pic)
        {
            if (dust == null || staging == null || staging.Booster == null) return;
            var main = dust.main;
            main.startColor = pic.Splash ? new Color(0.55f, 0.75f, 0.95f, 0.85f) : new Color(0.72f, 0.62f, 0.45f, 0.9f);
            dust.transform.position = staging.Booster.position - staging.Booster.up * baseBelowPivot;
            dust.Play(true);
        }

        void Shatter(string kind, in RecoverySample sample)
        {
            if (staging == null || staging.Booster == null) return;
            var bp = staging.Booster.position;
            if (!Kestrel.Kit.CinematicEvents.FlightSinkActive)   // a bound CinematicFlightSink raises the crash from OnCrash
                Kestrel.Kit.CinematicEvents.Crash(bp.x, bp.y, bp.z, Mathf.Clamp01((float)(sample.Sink / Math.Max(0.1, craft.VLeg * 4.0))), (float)Math.Max(0.4, craft.DiameterM * 0.5), true, reduce);
            if (reduce) return;
            var cue = new FailureCue
            {
                Radius = (float)Math.Max(0.4, craft.DiameterM * 0.5),
                Sink = (float)sample.Sink,
                VLeg = (float)craft.VLeg,
            };
            var plan = FailureFx.Plan(kind, "", cue, 0.2f, false);
            int n = plan.Burst > 0 ? plan.Burst : 8;
            if (n > 12) n = 12;
            for (int i = 0; i < n; i++)
            {
                var shard = FailureFx.Shard(i, n, Mathf.Max(1.5f, plan.Gap), 0f, 0.35f);
                var bit = MakeBit("Shard", hotMat != null ? hotMat : deckMat);
                bit.transform.position = staging.Booster.position + new Vector3(shard.X, shard.Y, shard.Z);
                bit.transform.localScale = Vector3.one * Mathf.Max(0.25f, shard.Scale);
            }
        }

        void Call(in RecoveryPicture pic, in RecoverySample sample)
        {
            EnsureChrome();
            if (callout != null)
            {
                if (pic.Call.Visible && !string.IsNullOrEmpty(pic.Call.Line) && RecoveryViews.StillShowing(sample.Phase, downAge))
                {
                    callout.text = pic.Call.Line;
                    callout.style.display = DisplayStyle.Flex;
                }
                else callout.style.display = DisplayStyle.None;
            }
            if (numbers != null)
            {
                // #79: during the landing burn the sink / offset / tilt readouts are the player's
                // instruments, so every player sees them, not just Engineer. Outside the burn the
                // numbers stay the engineer's extended line.
                bool burn = BurnActive(sample);
                bool dev = DevReadout();
                numbers.style.display = !burn && dev ? DisplayStyle.Flex : DisplayStyle.None;
                if (burn)
                {
                    var burnReadout = LandingBurnDirector.Readout(sample, craft, landing != null ? landing.DeckOffsetM : 0);
                    if (burnNumbers != null)
                    {
                        string line = burnReadout.Line();
                        burnNumbers.text = line;
                        float u = units > 0.5f ? units : 1f;
                        var box = burnPanel != null ? burnPanel.parent : null;
                        float w = box != null && box.resolvedStyle.width > 0 ? box.resolvedStyle.width / u : 335f;
                        burnNumbers.style.fontSize = LandingBurnHud.FontFor(line, w - 2f * LandingCoachPalette.PlatePadXPt) * u;
                    }
                }
                else if (dev)
                {
                    // An expendable booster reports no landing miss or propellant: it was never going to land, so
                    // those numbers would read as a failed landing under the upper stage's "On track" badge.
                    numbers.text = BoosterHud.EngineerLine(sample, landing != null && landing.Expendable);
                }
            }
            // The engineer's free pitch/throttle row stands down during the burn: the burn panel
            // is the control then, Manual for Engineer, Assisted for everyone else.
            if (stick != null) stick.style.display = DevReadout() && !BurnActive(sample) && sample.Phase != RecoveryPhase.Down ? DisplayStyle.Flex : DisplayStyle.None;
            bool showSkill = SkillShowing(sample);
            if (burnPanel != null) burnPanel.style.display = BurnActive(sample) || showSkill ? DisplayStyle.Flex : DisplayStyle.None;
            if (burnRow != null) burnRow.style.display = showSkill ? DisplayStyle.None : DisplayStyle.Flex;
            if (BurnActive(sample)) Coach(sample);
            else if (showSkill) ShowSkill();
        }

        /// <summary>Bullseye landing: how long the touchdown score holds the burn panel's slot after a planned landing.</summary>
        public const float SkillShowSec = 6f;

        bool SkillShowing(in RecoverySample sample)
        {
            if (sample.Phase != RecoveryPhase.Down || landing == null || !landing.ShowsLanding) return false;
            if (skill == null && landing.Verdict != null) skill = LandingSkill.Score(landing.Verdict, craft);
            return skill != null && skill.Landed && downAge < SkillShowSec;
        }

        /// <summary>Bullseye landing: the burn panel's top line is the coach (LandingCoach): the first-seconds tip, then
        /// which way the moving deck is, or BURN for Engineer. It reads the sample only; the stick is still Stick().</summary>
        void Coach(in RecoverySample sample)
        {
            if (burnTitle == null) return;
            if (double.IsNaN(burnStartT)) burnStartT = sample.T;
            var hint = LandingCoach.Hint(sample, craft, landing != null ? landing.SwellAmpM : 0,
                engineer ? LandingBurnAssist.Manual : LandingBurnAssist.Assisted, sample.T - burnStartT,
                engineer ? manualBurn : null, lastCue);
            lastCue = hint.Cue;
            SetPanelLine(burnTitle, hint.Cue == LandingCoachCue.None ? LandingBurnHud.Title : hint.Text);
            burnTitle.style.color = Ui(LandingCoachPalette.For(hint));
        }

        /// <summary>Bullseye landing: after a planned landing the panel shows the touchdown score and its moments for
        /// <see cref="SkillShowSec"/>. The grade and medal are still RecoveryScore's; this is the skill read of them.</summary>
        void ShowSkill()
        {
            if (skill == null) return;
            if (burnTitle != null)
            {
                ScoreLine(burnTitle, skill.Line, LandingBurnHud.ScoreFontPt, LandingBurnHud.ScoreLinePt);
                burnTitle.style.color = Ui(skill.Bullseye ? LandingCoachPalette.Bullseye : LandingCoachPalette.Good);
            }
            if (burnNumbers != null) ScoreLine(burnNumbers, skill.Moments, LandingBurnHud.MomentsFontPt, LandingBurnHud.MomentsLinePt);
        }

        /// <summary>Playtest KH-6: the score read as two small tags floating on the tower. It is a solid card across
        /// the panel's slot now, in headline type. PlaceChrome puts the burn lines back every frame before this.</summary>
        void ScoreLine(Label line, string text, float fontPt, float linePt)
        {
            SetPanelLine(line, text);
            float u = units > 0.5f ? units : 1f;
            line.style.fontSize = LandingBurnHud.FontFor(line.text, PanelWidthPt(u) - 2f * LandingCoachPalette.PlatePadXPt, fontPt) * u;
            line.style.height = linePt * u;
            line.style.marginBottom = 0;
            line.style.alignSelf = Align.Stretch;
            line.style.backgroundColor = FlightDusk.Ink;
        }

        float PanelWidthPt(float u)
        {
            var box = burnPanel != null ? burnPanel.parent : null;
            return box != null && box.resolvedStyle.width > 0 ? box.resolvedStyle.width / u : 335f;
        }

        static Color Ui(CountdownStack.Rgba c) => new Color(c.R, c.G, c.B, c.A);

        /// <summary>Contrast pass (fun review 2026-12): each burn-panel line rides an ink plate, so it reads on the pale sky.</summary>
        static void Plate(Label line, float u)
        {
            line.style.backgroundColor = Ui(LandingCoachPalette.Plate);
            float r = LandingCoachPalette.PlateRadiusPt * u;
            line.style.borderTopLeftRadius = r;
            line.style.borderTopRightRadius = r;
            line.style.borderBottomLeftRadius = r;
            line.style.borderBottomRightRadius = r;
            line.style.paddingLeft = LandingCoachPalette.PlatePadXPt * u;
            line.style.paddingRight = LandingCoachPalette.PlatePadXPt * u;
            line.style.alignSelf = Align.Center;
        }

        void SetPanelLine(Label line, string text)
        {
            line.text = text ?? "";
            float u = units > 0.5f ? units : 1f;
            line.style.fontSize = LandingBurnHud.FontFor(line.text, PanelWidthPt(u) - 2f * LandingCoachPalette.PlatePadXPt) * u;
        }

        void AimInset(bool on, in RecoverySample sample)
        {
            if (on) EnsureInset();
            if (inset == null || staging == null || staging.Booster == null)
            {
                if (inset != null) inset.enabled = false;
                return;
            }
            inset.enabled = on;
            if (!on) return;
            var target = staging.Booster.position;
            inset.transform.position = target + new Vector3(-18f, 10f, -24f);
            inset.transform.LookAt(target + Vector3.up * 4f, Vector3.up);
        }

        void BuildHardware()
        {
            var pivot = staging != null ? staging.Booster : null;
            if (pivot == null) return;
            var mesh = Cube();
            var src = pivot.GetComponentInChildren<MeshRenderer>();
            hotMat = null;
            if (src != null && src.sharedMaterial != null) hotMat = new UnityEngine.Material(src.sharedMaterial);
            else
            {
                var shader = Shader.Find("Sprites/Default");
                if (shader == null) shader = Shader.Find("Unlit/Color");
                if (shader != null) hotMat = new UnityEngine.Material(shader);
            }
            if (hotMat != null) owned.Add(hotMat);
            if (hotMat != null)
            {
                hotMat.color = new Color(1f, 0.42f, 0.12f);
                if (hotMat.HasProperty("_BaseColor")) hotMat.SetColor("_BaseColor", hotMat.color);
            }
            var vis = src != null ? src.transform : pivot;
            float top = 8f, bot = 0.4f;
            var filter = vis.GetComponent<MeshFilter>();
            baseBelowPivot = 0f;
            for (int i = 0; i < 4; i++) { finBits[i] = null; legBits[i] = null; }
            if (filter != null && filter.sharedMesh != null)
            {
                baseBelowPivot = BaseBelowPivot(vis == pivot ? 0f : vis.localPosition.y, filter.sharedMesh.bounds.min.y);
                top = filter.sharedMesh.bounds.max.y - 0.4f;
                bot = filter.sharedMesh.bounds.min.y + 0.6f;
            }
            // Playtest build 66: the fins and legs were cubes on the stage's axis, inside the tube, so the booster read as a
            // plain white tube. They hinge on the skin now, sized from the stage's diameter (BoosterHardware), in dark metal.
            float radius = filter != null && filter.sharedMesh != null
                ? Mathf.Max(filter.sharedMesh.bounds.extents.x, filter.sharedMesh.bounds.extents.z) : 1.8f;
            if (craft.DiameterM > 0.2) radius = (float)craft.DiameterM * 0.5f;
            float meshTop = filter != null && filter.sharedMesh != null ? filter.sharedMesh.bounds.max.y : top + 0.4f;
            float meshBot = filter != null && filter.sharedMesh != null ? filter.sharedMesh.bounds.min.y : bot - 0.6f;
            var dims = BoosterHardware.Size(radius, meshTop - meshBot);
            var finMat = Tinted(src, new Color(0.20f, 0.21f, 0.23f));
            var legMat = Tinted(src, new Color(0.09f, 0.09f, 0.10f));
            for (int i = 0; i < 4; i++)
            {
                if (craft.GridFins)
                {
                    var hinge = Hinge("GridFin", vis, BoosterHardware.FinYawDeg(i), radius, meshTop - dims.FinLen - dims.FinBelowTop);
                    foreach (var bar in BoosterHardware.FinBars(dims))
                        Bar(hinge, finMat, new Vector3(bar.CX, bar.CY, bar.CZ), new Vector3(bar.SX, bar.SY, bar.SZ));
                    finBits[i] = hinge;
                }
                if (craft.Legs)
                {
                    var hinge = Hinge("Leg", vis, BoosterHardware.LegYawDeg(i), radius, meshBot + dims.LegHingeAboveBase);
                    Bar(hinge, legMat, new Vector3(0f, dims.LegLen * 0.5f, 0f), new Vector3(dims.LegThick, dims.LegLen, dims.LegThick));
                    Bar(hinge, legMat, new Vector3(0f, dims.LegLen, 0f), new Vector3(dims.FootSize, dims.LegThick * 0.6f, dims.FootSize));
                    legBits[i] = hinge;
                }
            }
            PoseHardware(default);
            var flame = MakeBit("LandingPlume", hotMat);
            flame.transform.SetParent(vis, false);
            plume = flame.transform;
            plume.gameObject.SetActive(false);
            dustRoot = new GameObject("Touchdown").transform;
            dustRoot.SetParent(transform, false);
            owned.Add(dustRoot.gameObject);
            dust = dustRoot.gameObject.AddComponent<ParticleSystem>();
            dust.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = dust.main;
            main.playOnAwake = false;
            main.duration = 0.8f;
            main.loop = false;
            main.startLifetime = 1.1f;
            main.startSpeed = 7f;
            main.startSize = 0.8f;
            main.maxParticles = 48;
            var emission = dust.emission;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, reduce ? (short)8 : (short)28) });
        }

        void BuildDeck()
        {
            if (deck != null) return;
            if (hotMat != null) deckMat = new UnityEngine.Material(hotMat);
            else
            {
                var shader = Shader.Find("Sprites/Default");
                if (shader == null) shader = Shader.Find("Unlit/Color");
                if (shader != null) deckMat = new UnityEngine.Material(shader);
            }
            if (deckMat != null) owned.Add(deckMat);
            if (deckMat != null)
            {
                deckMat.color = new Color(0.16f, 0.28f, 0.38f);
                if (deckMat.HasProperty("_BaseColor")) deckMat.SetColor("_BaseColor", deckMat.color);
            }
            var go = MakeBit("Haven", deckMat);
            go.transform.localScale = new Vector3((float)RecoverySim.DeckRadiusM * 2f, 0.35f, (float)RecoverySim.DeckRadiusM * 2f);
            deck = go.transform;
        }

        Transform Hinge(string label, Transform parent, float yawDeg, float radius, float y)
        {
            var go = new GameObject(label);
            go.layer = gameObject.layer;
            owned.Add(go);
            var t = go.transform;
            t.SetParent(parent, false);
            t.localPosition = Quaternion.Euler(0f, yawDeg, 0f) * new Vector3(radius, y, 0f);
            return t;
        }

        void Bar(Transform hinge, UnityEngine.Material mat, Vector3 center, Vector3 size)
        {
            var bit = MakeBit(hinge.name + "Bar", mat).transform;
            bit.SetParent(hinge, false);
            bit.localPosition = center;
            bit.localScale = size;
        }

        UnityEngine.Material Tinted(MeshRenderer src, Color color)
        {
            UnityEngine.Material mat = null;
            if (src != null && src.sharedMaterial != null) mat = new UnityEngine.Material(src.sharedMaterial);
            else
            {
                var shader = Shader.Find("Sprites/Default");
                if (shader == null) shader = Shader.Find("Unlit/Color");
                if (shader != null) mat = new UnityEngine.Material(shader);
            }
            if (mat == null) return null;
            owned.Add(mat);
            mat.color = color;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            return mat;
        }

        GameObject MakeBit(string label, UnityEngine.Material mat)
        {
            var go = new GameObject(label);
            go.layer = gameObject.layer;
            owned.Add(go);
            var filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = Cube();
            var rend = go.AddComponent<MeshRenderer>();
            if (mat != null) rend.sharedMaterial = mat;
            return go;
        }

        Mesh Cube()
        {
            if (cube != null) return cube;
            var temp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube = temp.GetComponent<MeshFilter>().sharedMesh;
            if (Application.isPlaying) Destroy(temp);
            else DestroyImmediate(temp);
            return cube;
        }

        void EnsureChrome()
        {
            if (hud == null) return;
            var host = hud.Q("ascent-hud");
            if (host == null) host = hud;
            if (callout == null || callout.parent != host)
            {
                callout = host.Q<Label>("recovery-callout");
                if (callout == null)
                {
                    callout = new Label { name = "recovery-callout", pickingMode = PickingMode.Ignore };
                    callout.style.position = Position.Absolute;
                    callout.style.unityTextAlign = TextAnchor.MiddleCenter;
                    callout.style.unityFontStyleAndWeight = FontStyle.Bold;
                    callout.style.whiteSpace = WhiteSpace.Normal;
                    callout.style.display = DisplayStyle.None;
                    host.Add(callout);
                }
            }
            // The numbers line is everyone's during the landing burn (#79: sink / offset / tilt), and
            // the engineer's extended line outside it — so it is built for every player, not just Engineer.
            if (numbers == null || numbers.parent != host)
            {
                numbers = host.Q<Label>("recovery-numbers");
                if (numbers == null)
                {
                    numbers = new Label { name = "recovery-numbers", pickingMode = PickingMode.Ignore };
                    numbers.style.position = Position.Absolute;
                    numbers.style.unityTextAlign = TextAnchor.MiddleLeft;
                    numbers.style.whiteSpace = WhiteSpace.Normal;
                    numbers.style.color = new Color(0.85f, 0.92f, 0.96f);
                    numbers.style.display = DisplayStyle.None;
                    host.Add(numbers);
                }
            }
            if (devControls && (stick == null || stick.parent != host))
            {
                stick = host.Q("recovery-stick");
                if (stick == null)
                {
                    stick = new VisualElement { name = "recovery-stick" };
                    stick.style.position = Position.Absolute;
                    stick.style.flexDirection = FlexDirection.Row;
                    stick.style.display = DisplayStyle.None;
                    stick.Add(Hold("Pitch −", () => pitchCmd -= 0.08));
                    stick.Add(Hold("Pitch +", () => pitchCmd += 0.08));
                    stick.Add(Hold("Thr −", () => throttleCmd = Math.Max(0, throttleCmd - 0.1)));
                    stick.Add(Hold("Thr +", () => throttleCmd = Math.Min(1, throttleCmd + 0.1)));
                    host.Add(stick);
                }
            }
            // #79: the landing-burn panel, for every player (not just Engineer). Hold-to-burn
            // throttle and left/right tilt, in the same bottom row the engineer's stick uses.
            if (burnPanel == null || burnPanel.parent != host)
            {
                burnPanel = host.Q("recovery-burn");
                if (burnPanel == null)
                {
                    burnPanel = new VisualElement { name = "recovery-burn" };
                    burnPanel.style.position = Position.Absolute;
                    burnPanel.style.flexDirection = FlexDirection.Column;
                    burnPanel.style.display = DisplayStyle.None;
                    burnTitle = new Label { name = "recovery-burn-title", pickingMode = PickingMode.Ignore };
                    burnTitle.text = LandingBurnHud.Title;   // the buttons say hold to burn, tilt to steer
                    burnTitle.style.unityTextAlign = TextAnchor.MiddleCenter;
                    burnTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
                    burnTitle.style.whiteSpace = WhiteSpace.Normal;
                    burnTitle.style.color = Ui(LandingCoachPalette.Call);
                    burnPanel.Add(burnTitle);
                    // Playthrough 2026-11-11: the SINK / OFF / TILT instruments ride in the panel, not over the ladder.
                    var burnLine = new Label { name = "recovery-burn-numbers", pickingMode = PickingMode.Ignore };
                    burnLine.style.unityTextAlign = TextAnchor.MiddleCenter;
                    burnLine.style.whiteSpace = WhiteSpace.Normal;
                    burnLine.style.color = Ui(LandingCoachPalette.Numbers);
                    burnPanel.Add(burnLine);
                    var row = new VisualElement { name = "recovery-burn-row" };
                    row.style.flexDirection = FlexDirection.Row;
                    row.Add(HoldBurn("◀ TILT", held => tiltLeftHeld = held));
                    row.Add(HoldBurn("HOLD TO BURN", held => burnHeld = held, grow: true));
                    row.Add(HoldBurn("TILT ▶", held => tiltRightHeld = held));
                    burnPanel.Add(row);
                    host.Add(burnPanel);
                }
                else burnTitle = burnPanel.Q<Label>("recovery-burn-title");
                burnNumbers = burnPanel.Q<Label>("recovery-burn-numbers");
                burnRow = burnPanel.Q("recovery-burn-row");
            }
            PlaceChrome();
        }

        /// <summary>Press-and-hold button, after HangarUi's stepper: down latches, any release clears.</summary>
        Button HoldBurn(string label, Action<bool> held, bool grow = false)
        {
            var button = new Button { text = label };
            button.style.height = LandingBurnHud.ButtonPt * units;
            button.style.marginRight = 4f * units;
            button.style.marginTop = 0;
            button.style.marginBottom = 0;
            button.style.fontSize = 14f * units;
            if (grow) button.style.flexGrow = 1;
            button.RegisterCallback<PointerDownEvent>(e => { held(true); e.StopPropagation(); });
            button.RegisterCallback<PointerUpEvent>(e => held(false));
            button.RegisterCallback<PointerLeaveEvent>(e => held(false));
            button.RegisterCallback<PointerCancelEvent>(e => held(false));
            button.RegisterCallback<DetachFromPanelEvent>(e => held(false));
            return button;
        }

        Button Hold(string label, Action tap)
        {
            var button = new Button(tap) { text = label };
            button.style.height = 36f * units;
            button.style.marginRight = 4f * units;
            button.style.fontSize = 12f * units;
            return button;
        }

        void PlaceChrome()
        {
            float u = units > 0.5f ? units : 1f;
            float top = (FlightStaging.CalloutTopInsideHud() + FlightStaging.CalloutPt + 6f) * u;
            if (callout != null)
            {
                callout.style.left = FlightHudLayout.SideMarginPt * u;
                callout.style.right = FlightHudLayout.SideMarginPt * u;
                FlightDusk.Callout(callout, u, false);
                callout.style.top = top;
            }
            if (numbers != null)
            {
                numbers.style.top = top + (FlightStaging.CalloutPt * 2f + 4f) * u;
                numbers.style.left = FlightHudLayout.SideMarginPt * u;
                numbers.style.right = FlightHudLayout.SideMarginPt * u;
                numbers.style.fontSize = 11f * u;
            }
            if (stick != null)
            {
                stick.style.bottom = 18f * u;
                stick.style.left = 12f * u;
                stick.style.right = 12f * u;
            }
            if (burnPanel != null)
            {
                burnPanel.style.top = LandingBurnHud.TopPt * u;
                burnPanel.style.bottom = StyleKeyword.Auto;
                burnPanel.style.left = LandingBurnHud.SideInsetPt * u;
                burnPanel.style.right = LandingBurnHud.SideInsetPt * u;
                burnPanel.style.height = LandingBurnHud.HeightPt * u;
            }
            foreach (var line in new[] { burnTitle, burnNumbers })
            {
                if (line == null) continue;
                line.style.fontSize = LandingBurnHud.FontPt * u;
                line.style.height = LandingBurnHud.LinePt * u;
                line.style.marginTop = 0;
                line.style.marginBottom = LandingBurnHud.RowGapPt * u;
                line.style.paddingTop = 0;
                line.style.paddingBottom = 0;
                Plate(line, u);
            }
        }

        void OnDestroy()
        {
            ReportWatchdog.PlayerBurnHeld = false;
            ReportWatchdog.ShownLandingT = double.NaN;
            ReportWatchdog.CardNotBefore = double.NegativeInfinity;
            for (int i = 0; i < owned.Count; i++)
                if (owned[i] != null) Destroy(owned[i]);
            if (callout != null && callout.parent != null) callout.RemoveFromHierarchy();
            if (numbers != null && numbers.parent != null) numbers.RemoveFromHierarchy();
            if (stick != null && stick.parent != null) stick.RemoveFromHierarchy();
            if (burnPanel != null && burnPanel.parent != null) burnPanel.RemoveFromHierarchy();
        }

        void EnsureInset()
        {
            if (inset != null) return;
            var go = new GameObject("HavenInset");
            go.transform.SetParent(transform, false);
            inset = go.AddComponent<Camera>();
            inset.rect = new Rect(0.56f, 0.64f, 0.40f, 0.28f);
            inset.depth = 8f;
            inset.clearFlags = CameraClearFlags.Depth;
            inset.fieldOfView = 42f;
            inset.enabled = false;
            owned.Add(go);
        }
    }
}
