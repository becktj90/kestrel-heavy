// Vertical-slice entry point: Hangar designer (UI Toolkit) -> flight liftoff..MECO -> HUD -> Game Center.
// The Hangar edits a Kestrel.Core.Hangar.HangarSession (undo/redo, validation, data sheet); HangarPanel is the view,
// HangarRocketView draws the rocket per part (paint, selection, exploded view) and HangarCamera orbits and focuses.
// Everything is created from code at runtime; the scene only needs one GameObject with this
// component (the editor bootstrap generates Assets/Scenes/Slice.unity).
using Kestrel.Core.Ui;
using System.Collections.Generic;
using System.Linq;
using Kestrel.Core.Designer;
using Kestrel.Core.Economy;
using Kestrel.Core.Features;
using Kestrel.Core.Flight;
using Kestrel.Core.Hangar;
using Kestrel.Core.Json;
using Kestrel.Core.Physics;
using Kestrel.Core.Timeline;
using Kestrel.Core.Vehicle;
using Kestrel.Game.Environment;
using Kestrel.Game.Shell;
using Kestrel.Kit.Contracts;
using Kestrel.Site;
using Kestrel.Slice.DesignerV3;
using UnityEngine;
using UnityEngine.UIElements;

namespace Kestrel.Slice
{
    public sealed class SliceApp : MonoBehaviour
    {
        public PanelSettings PanelSettings;   // assigned by the editor bootstrap (Resources/UI/KH_PanelSettings)
        Design design; HangarSession session; DesignLibrary library; HangarPanel panel; DesignerV3Panel designer; HangarRocketView rocketView = new HangarRocketView(); HangarCamera hangarCam;
        Button undoButton, redoButton, explodeButton; bool rocketDirty = true; float lastRocketBuild = -1f; Mesh combinedMesh; Material flightMat;
        public bool TankCutaway { get; private set; }
        HangarExplodedView explodedView; Material explodedMat;
        // Feedback (PR 3): haptics and VoiceOver announcements after edits; see HangarFeel / HangarNative.
        FeelState feelBase, feelNow; float lastSnap = -1f, announceAt = -1f; string pendingAnnounce; bool nextIsUndo, nextIsRedo, nextIsLoad = true;
        Camera cam; Transform worldRoot, vehicleRoot, tower, ground, deck, deckTop; FlightDriver flight; Kestrel.Pad.PadLights padLights; FlightJuice juice; FlightStageShow staging; FlightFailureShow failureShow; RecoveryShow recovery; GameObject rocketGO;
        readonly ReportWatchdog reportWatchdog = new ReportWatchdog();
        Kestrel.Vehicle.FinCluster landingFins; Kestrel.Vehicle.StrutCluster landingLegs;
        Kestrel.Vehicle.StrutCluster fairingSeams; // fairing seams + rings; FlightStageShow turns them off at separation
        FlightChrome chrome;
        FlightViewMode flightView = FlightViewMode.Auto;
        AscentHud ascentHud; Design flyingDesign;
        BirdFlockView birds;
        VisualElement ui, designPanel, designBody, hud; Button designToggle, homeButton; bool designCollapsed; float dragStartY; Label hT, hStage, hAlt, hVel, hMach, hQ, hThr, hDr, hMsg, hWarp; Button again;
        Material bodyMat, plumeMat; bool submitted; SkyRig sky;
        // U1 validation. Layer inputs are placeholders until save/Settings wiring (U4): simple by default.
        public int OrbitsCompleted; public bool EngineerEnabled;
        Label issueChip, launchReason; Button launchButton;
        // Fun review item 13: the reason line keeps its room so the sheet does not jump as a tweak crosses a limit.
        readonly LaunchReasonSlot reasonSlot = new LaunchReasonSlot();
        float reasonFont = 14f;
        LaunchSequence sequence; bool counting;
        readonly LiftoffHandoff handoff = new LiftoffHandoff();
        /// <summary>Fun pass: the RELEASE tap at the end of the count (ClampRelease). Skip count turns into RELEASE once the
        /// engines light; the release itself is the Skip count path, so the flight is the same whatever the tap.</summary>
        readonly ClampRelease clamp = new ClampRelease();
        bool clampSkipped, clampSpoken;
        SkillToastLine liftoffToast;
        /// <summary>Fun pass: the STAGE and max-Q grades on the webcast banner (SkillToasts).</summary>
        readonly SkillToasts skillToasts = new SkillToasts();
        bool ascentErrorLogged;
        double requiredMps, spareMps, hopGoalM; string orbitLabel = "";
        // Arcade P1: "Short on speed" reads the live spare (Δv on board against the Δv still needed), held below zero for
        // LiveSpare.HoldS of sim time. Null when the design or its target can't be read; the pill then never shows.
        LiveSpare liveSpare;
        VisualElement seqRow; Label hVerdict, hPulse, hCallout; Button skipCount;
        // Phase 1 Starter screen (PR 5): shown instead of the existing designer while every designer.* flag is off.
        SimpleDesignerPanel starter; StarterRocket starterRocket; JsonObject starterEntryDesign; bool starterMode; FeatureFlags flagsSeen;
        // Starter preview camera: frames the vehicle alone above the sheet while Starter is up (HangarCamera is off then).
        StarterPreviewCamera starterCam;

        void Awake()
        {
            Application.targetFrameRate = 60;
            if (!WebLayoutMode.IsLandscape(Screen.width, Screen.height))
                Screen.orientation = ScreenOrientation.Portrait;
            Debug.Log("[Count] boot");
            handoff.Transitioned += line => Debug.Log("[Count] " + line);
            // #416 item 9: the first liftoff marks the player as flown; every later count opens at T-5.
            handoff.Transitioned += _ => { if (handoff.Phase == "ascending" && PlayerPrefs.GetInt(FlownPref, 0) == 0) { PlayerPrefs.SetInt(FlownPref, 1); PlayerPrefs.Save(); } };
            bodyMat = Resources.Load<Material>("Materials/KH_Body");
            plumeMat = Resources.Load<Material>("Materials/KH_Plume");
            BuildScene();
            BuildUI();
            Kestrel.Game.Audio.AudioDirector.Attach(flight);
            _ = GameCenterBridge.TryAuthenticate();
            StartSession();
            // Report "Back to designer" (#311's ReportActions.Designer / report-designer): BackToDesign puts the rocket
            // on the pad and ReturnToPad's ApplyStarterMode shows the Starter screen in Phase 1, where .starter-mode
            // hides #design so ShowDesigner(true) only arms the sheet; with Starter off it opens the full designer.
            PostFlightSource.Bind(RestartFlight, ExitToHome, () => { BackToDesign(); ShowDesigner(true); });
            TestFlightRoutes.Bind(TestNewDesign);
        }

        /// <summary>Test Flight card's New Design (DECISIONS #102), no confirm: a mission's "Test it" goes back to the
        /// mission's Starter base (Reset); a free test gets the starter template. Then the designer, as Tweak &amp; Retry.</summary>
        void TestNewDesign()
        {
            try
            {
                if (starterRocket != null && !GameSession.IsFreeBuild) starterRocket.Reset();
                else
                {
                    var fresh = Kestrel.Game.Shell.TestFlightHome.Starter();
                    if (fresh != null && session != null) session.Load(fresh, null, fresh.Str("name"));
                }
            }
            catch (System.Exception e) { Debug.LogWarning("[Kestrel] test flight new design: " + e.Message); }
            BackToDesign();
            ShowDesigner(true);
        }

        /// <summary>Open a home handoff, else the most recent save, else the Workhorse template, else the stock preset.</summary>
        void StartSession()
        {
            var c = SliceData.Catalog;
            var h = SliceData.Hangar;
            library = SliceData.Library;
            JsonObject first = null; string id = null, name = null;
            bool flyNow = false, handed = false;
            try
            {
                if (PadHandoff.TryTake(out var pending, out flyNow) && pending != null)
                {
                    first = pending;
                    handed = true;
                    name = pending.Str("name");
                }
            }
            catch (System.Exception e) { Debug.LogWarning("[Hangar] pad handoff: " + e.Message); first = null; handed = false; flyNow = false; }
            if (!handed)
            {
                try
                {
                    var saves = library?.List();
                    if (saves != null && saves.Count > 0) { id = saves[0].id; first = library.Load(id); name = saves[0].name; }
                }
                catch (System.Exception e) { Debug.LogWarning("[Hangar] could not read saves: " + e.Message); first = null; id = null; }
                if (first == null)
                {
                    id = null;
                    var t = h?.Template("hopper") ?? h?.Template("workhorse") ?? (h != null && h.templates.Count > 0 ? h.templates[0] : null);
                    if (t != null) { first = HangarEditor.ForkTemplate(t); name = t.name; }
                    else first = DesignerValidation.ToJson(c.Preset("stock"));
                }
            }
            session = new HangarSession(c, h, first);
            if (id != null) session.Load(first, id, name);
            else if (name != null) session.Load(first, null, name);
            session.Changed += OnDesignChanged;
            session.DerivedChanged += ApplyValidation;
            session.SelectionChanged += OnSelectionChanged;
            session.SaveStateChanged += UpdateHandle;
            design = Design.FromJson(session.Design);
            OnDesignChanged();
            try { SaveHooks.Bind(session, library); }
            catch (System.Exception e) { Debug.LogWarning("[Hangar] save resume: " + e.Message); }
            TryBuildPanel();
            // #300's features.json boot load (idempotent): a Design scene opened before Home still reads the file.
            HomeFlagsBoot.Load();
            StarterBasesBoot.Load();
            SetupStarter();
            WatchFlags();
            if (!handed) return;
            try
            {
                // Starter path: briefing → designer → flight. "To the pad" opens the Starter screen (one tap to Launch)
                // instead of flying straight off the handoff.
                if (starterMode) return;
                if (flyNow && session.LaunchEnabled) Launch();
                else ShowDesigner(true);
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[Hangar] pad handoff: " + e.Message);
                ShowDesigner(true);
            }
        }

        void TryBuildPanel()
        {
            if (session == null || ui == null) return;
            float upp = UnitsPerPoint();
            if (panel == null)
            {
                panel = new HangarPanel(session, library ?? new DesignLibrary(new Kestrel.Core.Save.NativeStore(System.IO.Path.Combine(Application.temporaryCachePath, "kh-hangar"), () => System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), () => Random.value)), designBody, upp);
                panel.FocusRequested += FocusPart;
                panel.ReduceMotionChanged += _ => ApplyReduceMotion();
                panel.ExplodeRequested += SetExploded;
                panel.TankCutawayRequested += () => SetTankCutaway(!TankCutaway);
                panel.EngineerChanged += _ => ApplyValidation();
                // #213 is on main. One registration: portrait designer beside the Hangar.
                designer = DesignerV3Panel.Attach(session, ui, upp);
                designer?.SetLandscape(webWide);
                if (designer != null)
                {
                    designer.LaunchRequested += Launch;
                    designer.Sound += PlayPanelCue;
                    // Designer / Hangar and Guided / All parts switches re-decide which launch reason shows.
                    designer.ViewChanged += ApplyValidation;
                }
                // Static event: one subscription per live app. Without the -= (and OnDestroy below) every Design scene
                // load left a dead SliceApp subscribed; Fix it ran the dead one first, it threw on its destroyed Vehicle
                // (QA #417 NRE after "[Count] done->boot") and the live app's handler never ran: empty sky, no buttons.
                FixField.OnApply -= HandleReportedFix;
                FixField.OnApply += HandleReportedFix;
            }
            else
            {
                panel.SetScale(upp);
                designer?.SetScale(upp);
            }
            ApplyDesignPanelMetrics();
        }

        /// <summary>The portrait designer mounted beside the Hangar, once the design sheet exists.</summary>
        public DesignerV3Panel Designer => designer;

        /// <summary>Open the vehicle designer in the sheet, or return to the Hangar.</summary>
        public void ShowDesigner(bool on = true)
        {
            if (designer == null) TryBuildPanel();
            if (on && designCollapsed) SetDesignCollapsed(false);
            designer?.SetOpen(on);
        }

        /// <summary>Every document change: readout gate, chip, undo labels, and a (rate-limited) rocket rebuild.</summary>
        void OnDesignChanged()
        {
            if (session == null) return;
            try { design = Design.FromJson(session.Design); }
            catch (System.Exception e) { Debug.LogWarning("[Hangar] design parse: " + e.Message); }
            rocketDirty = true;
            ApplyValidation();
            Feedback();
            UpdateHandle();
        }

        /// <summary>Panel handle: collapse arrow, design name, and a dot while there are unsaved changes.</summary>
        /// <summary>The sheet's title. A name the player chose stays; a generated campaign id ("n5-200000-k6") reads as "KH-4 Weather Eye rocket".</summary>
        string headerKey, headerTitle;
        string HeaderName()
        {
            string raw = session.SavedName ?? session.Design.Str("name") ?? "Design";
            if (!DesignerPanelPlan.LooksLikeId(raw)) return raw;
            string mid = session.Design.Str("missionId");
            string key = raw + "|" + mid;
            if (headerKey == key) return headerTitle;   // the campaign file is parsed once per design, not on every edit
            var mission = Kestrel.Game.Shell.ScreenStub.LoadCampaign()?.ById(mid);
            headerKey = key;
            headerTitle = DesignerPanelPlan.FriendlyTitle(raw, mission?.Name, mission != null ? mission.Index : 0);
            return headerTitle;
        }

        void UpdateHandle()
        {
            if (designToggle == null) return;
            string name = session != null ? HeaderName() + (session.Dirty ? " •" : "") : "Design";
            designToggle.text = (designCollapsed ? "▲  " : "▼  ") + name;
        }

        void OnSelectionChanged(PartRef p)
        {
            rocketView.SetSelected(p, true);
            if (session != null && session.Loading) return; // a load moved the selection; the player did not
            PlayHaptic(Haptic.Snap);
            var info = session != null ? HangarParts.List(session.Design).Find(x => x.part == p) : null;
            Queue("Selected " + (info != null ? info.label : HangarParts.Short(p)) + ".");
        }

        /// <summary>After each change: a haptic now, and one announcement once the edits settle (a held stepper speaks once).</summary>
        void Feedback()
        {
            if (session == null) return;
            var before = feelNow;
            feelNow = FeelState.Of(session);
            // A load (open a save, start a template) clears history: no step to announce, no haptic.
            if (nextIsLoad || session.Loading || (!session.history.CanUndo && !session.history.CanRedo)) { nextIsLoad = false; feelBase = feelNow; pendingAnnounce = null; return; }
            if (pendingAnnounce == null) feelBase = before;
            var step = nextIsRedo ? session.history.NextUndo : nextIsUndo ? session.history.NextRedo : session.history.NextUndo;
            PlayHaptic(HangarFeel.For(before, feelNow, stepped: true));
            Queue(HangarFeel.Announce(step, feelBase, feelNow, nextIsUndo, nextIsRedo));
        }

        /// <summary>Build-panel sound cues go to the flight audio director's interface channel (muted by "Button sounds").</summary>
        void PlayPanelCue(string id)
        {
            var audio = flight != null ? flight.GetComponent<Kestrel.Game.Audio.AudioDirector>() : null;
            audio?.PlayUiCue(id);
        }

        void PlayHaptic(Haptic h)
        {
            if (h == Haptic.None) return;
            if (h == Haptic.Snap && Time.unscaledTime - lastSnap < HangarFeel.SnapMinSeconds) return;
            var pattern = HangarFeel.Pattern(h, SliceData.Feel);
            if (pattern.Length == 0) return; // designer-feel.json can turn a pattern off
            if (h == Haptic.Snap) lastSnap = Time.unscaledTime;
            HangarNative.Play(h, pattern);
        }

        void Queue(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            pendingAnnounce = text;
            announceAt = Time.unscaledTime + HangarFeel.AnnounceAfterSeconds;
        }

        void FlushAnnouncement()
        {
            if (pendingAnnounce == null || Time.unscaledTime < announceAt) return;
            HangarNative.Announce(pendingAnnounce);
            pendingAnnounce = null;
            feelBase = feelNow;
        }

        /// <summary>The iOS Reduce Motion switch can change while the game is in the background. Losing focus
        /// (a call, the notification shade, an app switch) pauses a live flight or booster burn; resuming is the player's call.</summary>
        void OnApplicationFocus(bool focused)
        {
            if (focused) ApplyReduceMotion();
            else PauseForBackground();
        }

        void OnApplicationPause(bool paused)
        {
            if (paused) PauseForBackground();
        }

        void PauseForBackground()
        {
            if (chrome == null || chrome.Paused || flight == null) return;
            if (ui != null && ui.Q(ReportView.RootName) != null) return;
            // Same gate as the Escape key: a live ascent that is not in the climax coast. The pause menu lives inside
            // the flight HUD; with the HUD hidden a hold would freeze the flight behind an empty screen (Trevor
            // 2026-12-05, TF 2.1.0 (65)), so SetFlightPaused refuses it and the flight keeps flying.
            if (flight.Running && flight.Result == null && !flight.Coasting) { SetFlightPaused(true); return; }
            // The ascent is over but the booster landing is still to be seen or flown: hold only the booster (the driver must not Hold here).
            // The hold also stops both report watchdogs, so the HUD and its Resume button stay up.
            if (hud == null || hud.ClassListContains("hidden")) return;
            if (recovery != null && recovery.LandingOwed && !flight.Coasting) { recovery.Hold(true); chrome.Show(true); }
        }

        /// <summary>Reduce Motion: the in-game switch or the iOS setting, whichever is on.</summary>
        void ApplyReduceMotion()
        {
            if (hangarCam == null) return;
            hangarCam.ReduceMotion = HangarNative.SystemReduceMotion
                || PlayerPrefs.GetInt(HangarCamera.ReduceMotionPref, 0) != 0
                || PlayerPrefs.GetInt(HangarCamera.ReduceFlashingPref, 0) != 0;
            if (starterCam != null) starterCam.ReduceMotion = hangarCam.ReduceMotion;
            if (birds != null) birds.FlapScale = hangarCam.ReduceMotion ? 0f : 1f;
        }

        void FocusPart(PartRef p)
        {
            if (hangarCam == null) return;
            if (rocketView.Bounds(p, out float y, out float h)) hangarCam.Focus(y, h);
        }

        void OnTapped(Vector2 screenPx)
        {
            if (session == null || hud == null || !hud.ClassListContains("hidden")) return;
            if (hangarCam != null && hangarCam.Exploded) return; // picking reads the assembled parts
            if (PartPicker.Pick(rocketView.Project(cam), screenPx, out var part))
            {
                session.Select(part);
                panel?.Show(HangarPanel.Tab.Part);
                FocusPart(part);
                if (designCollapsed) SetDesignCollapsed(false);
            }
        }

        void BuildScene()
        {
            cam = new GameObject("Camera").AddComponent<Camera>(); cam.tag = "MainCamera";
            cam.gameObject.AddComponent<AudioListener>();
            cam.clearFlags = CameraClearFlags.Skybox;
            // The coast disc has to reach the geometric horizon the chase camera frames. SkyRig still owns fog.
            cam.nearClipPlane = 0.5f; cam.farClipPlane = SiteView.FarClip; cam.fieldOfView = 50;
            hangarCam = cam.gameObject.AddComponent<HangarCamera>();
            starterCam = cam.gameObject.AddComponent<StarterPreviewCamera>();
            starterCam.enabled = false;
            var sun = new GameObject("Sun").AddComponent<Light>(); sun.type = LightType.Directional; sun.intensity = 1.3f; sun.transform.rotation = Quaternion.Euler(40, -30, 0);
            sky = SkyRig.Attach(cam, sun);
            Kestrel.Kit.CinematicEvents.CameraBeatRaised += OnSwingBeat;
            hangarCam.Tapped += OnTapped;
            ApplyReduceMotion();
            worldRoot = new GameObject("World").transform;
            vehicleRoot = new GameObject("Vehicle").transform; vehicleRoot.SetParent(worldRoot, false);
            flight = gameObject.AddComponent<FlightDriver>(); flight.World = worldRoot; flight.Vehicle = vehicleRoot;
            juice = gameObject.AddComponent<FlightJuice>();
            juice.Arm(worldRoot, bodyMat);
            // Pier 7: scrub, road, coast and curved ocean. Sea level stays at GroundY so the chase-camera
            // clamp still looks down onto the shore. The site is pad-anchored (it does not slide with the rocket).
            var site = SiteView.Create(worldRoot, SiteGenerator.Pier7Seed, SiteView.LodForQuality(QualitySettings.GetQualityLevel()));
            site.BindSun(sun);
            ground = site.transform;
            flight.Anchor(ground, 0, PadGround.GroundY, 0);
            birds = BirdFlockView.Create(worldRoot);
            birds.Bind(new BirdTrack(flight));
            birds.BindSun(sun);
            birds.FlapScale = hangarCam != null && hangarCam.ReduceMotion ? 0f : 1f;
            PadGround.ApplyHaze(cam.farClipPlane);
            var pad = GameObject.CreatePrimitive(PrimitiveType.Cylinder); pad.name = "Pad"; deck = pad.transform; deck.SetParent(worldRoot, false);
            Destroy(pad.GetComponent<Collider>());
            deck.localScale = new Vector3(2 * PadGround.MinDeckRadius, -PadGround.GroundY * 0.5f, 2 * PadGround.MinDeckRadius); // plinth GroundY..0
            if (bodyMat != null) { var dm = new Material(bodyMat) { color = new Color(0.55f, 0.55f, 0.53f) }; pad.GetComponent<Renderer>().sharedMaterial = dm; }
            flight.Anchor(deck, 0, PadGround.GroundY * 0.5, 0);
            deckTop = new GameObject("DeckTop").transform; deckTop.SetParent(worldRoot, false); // plume collision plane (+Y)
            flight.Anchor(deckTop, 0, 0, 0);
            tower = PadTower.Create(bodyMat); tower.SetParent(worldRoot, false);
            flight.Anchor(tower, 0, 0, 0); // sized per design in BuildRocket
            flight.OnMeco += OnMeco;
            // Shell Design scene is loaded additively, so Awake runs while Boot is still the active scene:
            // keep everything SliceApp builds in its own scene so it unloads with Design.
            foreach (var root in new[] { cam.gameObject, sun.gameObject, worldRoot.gameObject })
                if (root.scene != gameObject.scene) UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, gameObject.scene);
            // After PadGround's one-shot haze, the sky owns the live fog colour so the horizon matches.
            if (sky != null) sky.Refresh();
        }

        void BuildUI()
        {
            var doc = gameObject.AddComponent<UIDocument>();
            doc.panelSettings = PanelSettings != null ? PanelSettings : Resources.Load<PanelSettings>("UI/KH_PanelSettings");
            // Landscape web: 1280x720 matched halfway, not the 1179-wide phone reference (WebPanelScale).
            panelScale.Tick(doc.panelSettings);
            slicePanel = doc.panelSettings;
            doc.visualTreeAsset = Resources.Load<VisualTreeAsset>("UI/Slice");
            ui = doc.rootVisualElement;
            // Web: no grey desktop scrollers; a bottom fade shows there is more (#416 item 8).
            Kestrel.Game.Shell.WebScrollChrome.Watch(ui);
            designPanel = ui.Q("design"); hud = ui.Q(UiIds.ScreenFlight);
            designBody = ui.Q("design-body"); designToggle = ui.Q<Button>("design-toggle");
            ui.RegisterCallback<GeometryChangedEvent>(_ => { ApplyHudSafeArea(); ApplyDesignPanelMetrics(); ApplyDesignFraming(); });
            designPanel.RegisterCallback<GeometryChangedEvent>(_ => ApplyDesignFraming());
            designToggle.clicked += () => SetDesignCollapsed(!designCollapsed);
            // Drag on the handle: down collapses, up expands (tap still toggles via clicked).
            designToggle.RegisterCallback<PointerDownEvent>(e => dragStartY = e.position.y, TrickleDown.TrickleDown);
            designToggle.RegisterCallback<PointerUpEvent>(e =>
            {
                float dy = e.position.y - dragStartY, min = 24f * UnitsPerPoint();
                if (Mathf.Abs(dy) >= min) { SetDesignCollapsed(dy > 0); e.StopImmediatePropagation(); }
            }, TrickleDown.TrickleDown);
            homeButton = ui.Q<Button>("home");
            homeButton.clicked += GoHome;
            homeButton.userData = (System.Action)GoHome;
            homeButton.tooltip = "Home. Back to the title screen.";
            hT = ui.Q<Label>("h-t"); hWarp = FlightWarpChip.Build(hT); hStage = ui.Q<Label>("h-stage"); hAlt = ui.Q<Label>("h-alt"); hVel = ui.Q<Label>("h-vel");
            hMach = ui.Q<Label>("h-mach"); hQ = ui.Q<Label>("h-q"); hThr = ui.Q<Label>("h-thr"); hDr = ui.Q<Label>("h-dr"); hMsg = ui.Q<Label>("h-msg");
            hVerdict = ui.Q<Label>("h-verdict"); hPulse = ui.Q<Label>("h-pulse"); hCallout = ui.Q<Label>("h-callout");
            seqRow = ui.Q("h-seq"); skipCount = ui.Q<Button>(UiIds.FlightSkipCount);
            if (skipCount != null) skipCount.clicked += SkipCount;
            again = ui.Q<Button>(UiIds.FlightExit);
            launchButton = ui.Q<Button>("launch");
            launchButton.clicked += LaunchFromButton;
            undoButton = ui.Q<Button>("undo"); redoButton = ui.Q<Button>("redo"); explodeButton = ui.Q<Button>("explode");
            undoButton.clicked += () => { nextIsUndo = true; var st = session?.Undo(); nextIsUndo = false; if (st != null) undoButton.tooltip = "Undid: " + st.Spoken; };
            redoButton.clicked += () => { nextIsRedo = true; var st = session?.Redo(); nextIsRedo = false; if (st != null) redoButton.tooltip = "Redid: " + st.Spoken; };
            explodeButton.clicked += () => SetExploded(!(hangarCam != null && hangarCam.Exploded));
            explodeButton.tooltip = "Exploded view: pull the parts apart";
            issueChip = ui.Q<Label>("issue-chip"); launchReason = ui.Q<Label>("launch-reason");
            launchReason?.RegisterCallback<GeometryChangedEvent>(e =>
            {
                if (string.IsNullOrEmpty(launchReason.text)) return;
                if (reasonSlot.Saw(reasonFont, e.newRect.height)) launchReason.style.minHeight = reasonSlot.Reserve(reasonFont);
            });
            issueChip.RegisterCallback<ClickEvent>(_ => { panel?.Show(HangarPanel.Tab.Data); if (designCollapsed) SetDesignCollapsed(false); });
            again.clicked += BackToDesign;
            chrome = gameObject.AddComponent<FlightChrome>();
            flightView = FlightCameraStore.Load();
            chrome.Bind(hud, SetFlightPaused, RestartFlight, ExitToHome, OnFlightView, flightView);
            chrome.Layout(UnitsPerPoint());
            // Accessibility labels (VoiceOver wiring via UnityEngine.Accessibility is a listed gap; see RESULTS.md)
            launchButton.tooltip = "Roll out and launch the current design";
            SetDesignCollapsed(false);
            ui.RegisterCallback<GeometryChangedEvent>(_ => { if (session != null) TryBuildPanel(); });
        }

        /// <summary>Pad the flight HUD to Screen.safeArea (+8 pt sides) so the top band clears the notch /
        /// Dynamic Island and stays above the vehicle (see HudLayout).</summary>
        void ApplyHudSafeArea()
        {
            var size = ui.layout.size; if (size.x <= 0 || size.y <= 0) return;
            float dpr = Screen.dpi > 0 ? Mathf.Max(1f, Mathf.Round(Screen.dpi / 160f)) : 3f;
            var p = HudLayout.SafePadding(new Vector2(Screen.width, Screen.height), Screen.safeArea, size, dpr);
            hud.style.paddingLeft = p.x; hud.style.paddingTop = p.y; hud.style.paddingRight = p.z; hud.style.paddingBottom = p.w;
            // Portrait web keeps the phone HUD, but the page EXIT sits in the top-right CSS corner.
            if (WebLayoutMode.ReserveExit && !WebLayoutMode.UseWide(Screen.width, Screen.height))
            {
                Kestrel.Game.Shell.WebViewport.Css(out float cssW, out _);
                float ux = cssW > 1f && Screen.width > 1 ? ui.layout.width / cssW : UnitsPerPoint();
                hud.style.paddingRight = p.z + (HomeCornerLayout.ExitW + HomeCornerLayout.Edge) * ux;
            }
            chrome?.Layout(UnitsPerPoint());
            ascentHud?.Layout(UnitsPerPoint());
            // #395: pass the banner height so the staging callout sits below the banner, not on top of it.
            staging?.Layout(UnitsPerPoint(), ascentHud != null ? ascentHud.BannerRowPt : 0f);
        }

        readonly Kestrel.Game.Shell.WebPanelScale.Watch panelScale = new Kestrel.Game.Shell.WebPanelScale.Watch();
        PanelSettings slicePanel;
        bool webWide;

        /// <summary>Landscape web: re-applies the panel reference on a resize and toggles .kh-web-wide (Slice.uss caps).</summary>
        void TickWebScale()
        {
            panelScale.Tick(slicePanel);
            bool wide = Kestrel.Game.Shell.WebPanelScale.Wide;
            if (ui == null || wide == webWide) return;
            webWide = wide;
            ui.EnableInClassList("kh-web-wide", wide);
            designer?.SetLandscape(wide);
        }

        /// <summary>Panel units per iOS point (panel scales with screen width, so this differs per device).
        /// Landscape web: the 1280x720 panel's units are the points the type caps are written in.</summary>
        float UnitsPerPoint()
        {
            if (Kestrel.Game.Shell.WebPanelScale.Wide) return 1f;
            float wPt = Screen.width / DesignFraming.PixelsPerPoint(Screen.width, Screen.height, Screen.dpi);
            // Portrait web: a CSS px is the point. Screen.width is device px and Screen.dpi is a desktop
            // value, so at devicePixelRatio 1 the iOS fallback (2x/3x) halved the points and doubled the type.
            if (Application.platform == RuntimePlatform.WebGLPlayer)
            {
                Kestrel.Game.Shell.WebViewport.Css(out float cssW, out _);
                if (cssW > 1f) wPt = cssW;
            }
            return ui != null && ui.layout.width > 0 && wPt > 0 ? ui.layout.width / wPt : 3f;
        }

        /// <summary>
        /// Phones: bottom sheet with a 56 pt handle, scrolling content capped so the rocket keeps at least
        /// DesignFraming.MinVisibleFraction of the screen, and the thumb row above the bottom safe area.
        /// iPad (portrait, wider than 0.6): a 400 pt panel on the right, full height inside the safe area.
        /// </summary>
        void ApplyDesignPanelMetrics()
        {
            if (ui == null || ui.layout.height <= 0) return;
            float upp = UnitsPerPoint();
            designToggle.style.height = 56f * upp;
            designToggle.style.minHeight = 44f * upp;
            designToggle.style.flexShrink = 0;
            designToggle.style.fontSize = 20f * upp;
            designToggle.style.paddingTop = 0; designToggle.style.paddingBottom = 0;
            designToggle.style.marginTop = 0; designToggle.style.marginBottom = 0;
            float sx = ui.layout.width / Mathf.Max(1, Screen.width), sy = ui.layout.height / Mathf.Max(1, Screen.height);
            float bottom = Screen.safeArea.yMin * sy;
            float top = (Screen.height - Screen.safeArea.yMax) * sy;
            designPanel.style.paddingTop = 0;
            designPanel.style.paddingLeft = Mathf.Max(12f * upp, Screen.safeArea.xMin * sx + 8f * upp);
            designPanel.style.paddingRight = Mathf.Max(12f * upp, (Screen.width - Screen.safeArea.xMax) * sx + 8f * upp);
            // Home control: top-left inside the safe area (+8 pt), 44 pt min target. Home is hidden whenever the HUD is shown.
            homeButton.style.left = Screen.safeArea.xMin * sx + HomeButtonMetrics.InsetPt * upp;
            homeButton.style.top = top + HomeButtonMetrics.InsetPt * upp;
            HomeButtonMetrics.Apply(homeButton.style, upp);
            // Summary chip under Home (DESIGNER_SPEC §6).
            issueChip.style.left = homeButton.style.left;
            issueChip.style.top = top + (HomeButtonMetrics.InsetPt * 2 + HomeButtonMetrics.HeightPt) * upp;
            issueChip.style.fontSize = 15f * upp;
            issueChip.style.minHeight = 32f * upp;
            issueChip.style.paddingLeft = 12f * upp; issueChip.style.paddingRight = 12f * upp;
            issueChip.style.paddingTop = 6f * upp; issueChip.style.paddingBottom = 6f * upp;
            // Thumb row: 44 pt tools and a 52 pt Launch.
            var designerToggle = ui.Q<Button>(DesignerV3Panel.ToggleName);
            bool narrowThumb = ui.layout.width <= 420f || WebLayoutMode.UseWide(Screen.width, Screen.height);
            foreach (var b in new[] { undoButton, redoButton, explodeButton, designerToggle })
            {
                if (b == null) continue;
                b.style.height = narrowThumb ? StyleKeyword.Auto : 52f * upp;
                b.style.minHeight = 44f * upp;
                b.style.minWidth = (narrowThumb ? 44f : 56f) * upp;
                b.style.fontSize = (narrowThumb ? 13f : 15f) * upp;
                b.style.flexShrink = 1;
                b.style.whiteSpace = WhiteSpace.Normal;
                b.style.overflow = Overflow.Visible;
                b.style.marginRight = 6f * upp;
                float r = 12f * upp;
                b.style.borderTopLeftRadius = r; b.style.borderTopRightRadius = r; b.style.borderBottomLeftRadius = r; b.style.borderBottomRightRadius = r;
            }
            launchButton.style.height = narrowThumb ? StyleKeyword.Auto : 52f * upp;
            launchButton.style.minHeight = 44f * upp;
            launchButton.style.fontSize = (narrowThumb ? 16f : 20f) * upp;
            launchButton.style.flexShrink = 1;
            launchButton.style.whiteSpace = WhiteSpace.Normal;
            launchButton.style.overflow = Overflow.Visible;
            reasonFont = 14f * upp;
            launchReason.style.fontSize = reasonFont;
            launchReason.style.minHeight = reasonSlot.Reserve(reasonFont);

            bool side = HangarPanelLayout.SidePanel(Screen.width, Screen.height);
            designPanel.EnableInClassList("side", side);
            float hPt = ui.layout.height / Mathf.Max(0.01f, upp);
            float safeBottomPt = bottom / Mathf.Max(0.01f, upp);
            if (side)
            {
                designPanel.style.width = DesignFraming.SidePanelPoints * upp;
                designPanel.style.top = top;
                designPanel.style.paddingBottom = Mathf.Max(8f * upp, bottom + 8f * upp);
                panel?.SetContentMax(-1f);
                designer?.SetContentMax(-1f);
                designBody.style.flexGrow = 1;
                if (designer != null) designer.Root.style.flexGrow = 1;
            }
            else
            {
                designPanel.style.width = StyleKeyword.Null;
                designPanel.style.top = StyleKeyword.Null;
                designPanel.style.paddingBottom = designCollapsed ? bottom : Mathf.Max(8f * upp, bottom + 8f * upp);
                float contentCap = DesignerV3Layout.ContentMaxPt(hPt, safeBottomPt, true) * upp;
                float minPx = DesignerV3Layout.MinContentPt * upp;
                if (contentCap < minPx) contentCap = -1f;
                panel?.SetContentMax(HangarPanelLayout.ContentMaxPt(hPt, safeBottomPt) * upp);
                designer?.SetContentMax(contentCap);
                designBody.style.flexGrow = 1;
                designBody.style.minHeight = 0;
                if (designer != null)
                {
                    designer.Root.style.flexGrow = 1;
                    designer.Root.style.flexShrink = 1;
                    designer.Root.style.minHeight = minPx;
                }
            }
            var thumb = ui.Q("launch-row");
            float thumbW = thumb != null && thumb.resolvedStyle.width > 8f ? thumb.resolvedStyle.width : designPanel.resolvedStyle.width;
            if (thumbW < 8f) thumbW = ui.layout.width;
            DesignerV3Layout.FitThumbRow(thumb, narrowThumb ? Mathf.Min(thumbW, 420f) : thumbW, upp);
            LayoutStarter();
            ApplyWebDesignFrame();
            // A geometry pass rebuilds the web readout column. If the flight HUD is up, hide it again.
            if (hud != null && !hud.ClassListContains("hidden")) FlightEntry.Show(ui);
        }

        /// <summary>Landscape web only. Parts on the left, readouts on the right, rocket in the middle.</summary>
        void ApplyWebDesignFrame()
        {
            if (ui == null) return;
            if (starterMode || !WebLayoutMode.UseWide(Screen.width, Screen.height) || ui.layout.width < 8f || ui.layout.height < 8f)
            {
                WebDesignChrome.Clear(ui);
                designer?.SetWebColumn(0f, 0f);
                return;
            }
            // Lay out in panel units: the landscape panel is the 1280x720 reference (WebPanelScale), so the
            // 1280 band and the 200-360 side columns are panel points, the same units as the type caps.
            float pw = ui.layout.width, ph = ui.layout.height;
            if (Screen.width < 2 || Screen.height < 2) { WebDesignChrome.Clear(ui); return; }
            float perX = Screen.width / pw;
            float perY = Screen.height / ph;
            var safe = Screen.safeArea;
            var frame = WebDesignerLayout.Place(pw, ph,
                (Screen.height - safe.yMax) / perY, safe.yMin / perY, safe.xMin / perX, (Screen.width - safe.xMax) / perX);
            WebDesignChrome.Apply(ui, frame);
            ApplyWebDesignChrome(frame);
        }

        /// <summary>Web overlap audit, landscape: the pill in its own band under Home, the panel title
        /// wrapping inside the panel, thumb-row words on one line, and the stepper told its column.</summary>
        void ApplyWebDesignChrome(WebDesignerFrame frame)
        {
            if (frame == null || !frame.Wide) return;
            if (issueChip != null)
            {
                issueChip.style.left = frame.Issue.X;
                issueChip.style.top = frame.Issue.Y;
                issueChip.style.maxWidth = frame.Issue.W;
                issueChip.style.minHeight = frame.Issue.H;
                issueChip.style.whiteSpace = WhiteSpace.NoWrap;
            }
            // "▼ Hopper •": a long mission name wraps inside the panel instead of running under the pill.
            designToggle.style.height = StyleKeyword.Auto;
            designToggle.style.minHeight = WebDesignerLayout.HomeH;
            designToggle.style.whiteSpace = WhiteSpace.Normal;
            foreach (var b in new[] { undoButton, redoButton, explodeButton, ui.Q<Button>(DesignerV3Panel.ToggleName) })
            {
                if (b == null) continue;
                // "Parts" wrapped to "Part / s": whole words, and the row wraps whole buttons instead.
                b.style.flexShrink = 0;
                b.style.whiteSpace = WhiteSpace.NoWrap;
            }
            float padX = Mathf.Max(12f, designPanel.resolvedStyle.paddingLeft) + Mathf.Max(12f, designPanel.resolvedStyle.paddingRight);
            float toggleH = designToggle.resolvedStyle.height > 1f ? designToggle.resolvedStyle.height : 56f;
            float padY = Mathf.Max(8f, designPanel.resolvedStyle.paddingBottom) + Mathf.Max(0f, designPanel.resolvedStyle.paddingTop);
            designer?.SetWebColumn(frame.Parts.W - padX, frame.Parts.H - toggleH - padY);
        }

        void SetDesignCollapsed(bool collapsed)
        {
            designCollapsed = collapsed;
            designPanel.EnableInClassList("collapsed", collapsed);
            designer?.SetSheetCollapsed(collapsed);
            if (ui != null) ApplyDesignPanelMetrics();
            var row = ui.Q("launch-row"); if (row != null) row.style.display = collapsed ? DisplayStyle.None : DisplayStyle.Flex;
            if (launchReason != null) launchReason.style.display = collapsed ? DisplayStyle.None : StyleKeyword.Null;
            UpdateHandle();
            // Accessibility pattern in this project is tooltip text (VoiceOver bridge is a listed gap, RESULTS.md).
            designToggle.tooltip = collapsed ? "Design panel, collapsed. Tap to expand." : "Design panel, expanded. Tap to collapse and see the whole rocket.";
        }

        /// <summary>Frame rocket + pad deck in the band above the panel's top edge (live rect, any device).
        /// On iPad the panel is on the side, so the whole height is free and HangarCamera shifts left instead.</summary>
        void ApplyDesignFraming()
        {
            // Flight owns the camera. A Starter-launched flight kept starterMode, so a screen geometry change mid-flight
            // (rotation, an iPad multitasking resize) ran FrameCamera: it moved the camera and left the design screen's
            // off-centre projection on the chase camera for the rest of the flight. The stack sat high, under the HUD's
            // telemetry strip, and the juice FOV no longer applied (#381 iPad flight and landing frames).
            if (hud != null && !hud.ClassListContains("hidden")) return;
            if (starterMode && starter != null && cam != null && ui.layout.height > 0)
            {
                // Starter: the vehicle alone fills ~62% of the preview box (StarterFrame.Rocket), not the whole pad.
                if (starterCam != null && starterCam.enabled)
                {
                    float upp = UnitsPerPoint();
                    if (starter.Frame != null) starterCam.SetPreview(starter.Frame.Rocket, ui.layout.width / upp, ui.layout.height / upp);
                    return;
                }
                // Starter: the rocket window sits above the sheet (portrait) or left of the side panel (landscape web).
                float top = starter.SheetTopPanel;
                float sf = starter.Frame == null || float.IsNaN(top) ? 1f : DesignFraming.VisibleFraction(ui.layout.height, top);
                if (hangarCam != null && hangarCam.enabled) hangarCam.SetBottomVisible(sf);
                else FrameCamera(frameHeight, sf);
                return;
            }
            if (cam == null || ui.layout.height <= 0 || designPanel.ClassListContains("hidden")) return;
            bool side = HangarPanelLayout.SidePanel(Screen.width, Screen.height);
            float f = side ? 1f : DesignFraming.VisibleFraction(ui.layout.height, designPanel.worldBound.yMin - ui.worldBound.yMin);
            if (hangarCam != null && hangarCam.enabled) hangarCam.SetBottomVisible(f);
            else FrameCamera(frameHeight, f);
        }

        /// <summary>Vehicle + tower/arms + deck rim, refreshed in BuildRocket; the camera fits all of them.</summary>
        System.Collections.Generic.List<Vector3> framePoints;

        /// <summary>Launch gate, summary chip and reason from the session's advisories (kid words unless Engineer is on).</summary>
        void ApplyValidation()
        {
            if (session == null || issueChip == null) return;
            bool engineer = panel != null ? panel.Engineer : PlayerPrefs.GetInt(HangarPanel.EngineerPref, 0) != 0;
            var adv = session.Advisories;
            System.Collections.Generic.IList<FlightRisk> risks = null;
            try { risks = Readout.Quick(session.catalog, session.Design).risks; }
            catch (System.Exception) { risks = null; }
            var notices = DesignerNotices.Collect(adv, risks);
            int blocks = 0;
            foreach (var a in adv) if (a.severity == AdvisorySeverity.Block) blocks++;
            string chip = DesignerNotices.Chip(notices);
            issueChip.text = chip;
            issueChip.EnableInClassList("hidden", chip.Length == 0 || designPanel.ClassListContains("hidden"));
            issueChip.EnableInClassList("warn-only", blocks == 0);
            string first = notices.Count > 0 ? notices[0].text : "";
            issueChip.tooltip = chip.Length == 0 ? "" : chip + ". " + first + " Tap to see them all.";
            // B-10: the designer's gate (blocks, deterministic red, fit, speed; stale ascent is "Checking…").
            var gate = LaunchGateNow();
            bool ok = gate.Ready;
            // "Checking…" keeps the button live: a press finishes the check (LaunchFromButton), never flies blind.
            // F1: only a hard (validation) block disables it. A predicted failure may launch and fail.
            launchButton.SetEnabled(gate.CanLaunch);
            var firstBlock = adv.Find(a => a.severity == AdvisorySeverity.Block);
            string reasonBody = firstBlock == null
                ? DesignerValidation.KidFallback
                : engineer
                    ? ShownText.Screen(string.IsNullOrEmpty(firstBlock.engineer) ? firstBlock.kid : firstBlock.engineer)
                    : ShownText.Plain(firstBlock.code, firstBlock.kid, firstBlock.engineer);
            string reason = ok ? "" : firstBlock != null ? "Fix first: " + reasonBody : gate.Line;
            launchReason.text = reason;
            // The free designer's launch row already shows this reason with its Fix it. Showing it here
            // too printed the out-of-fuel warning twice on the first designer view.
            bool designerSaysIt = designer != null && designer.ShowsLaunchRow;
            // Keep the slot (empty when ready) instead of hiding it, so the sheet height holds still.
            launchReason.EnableInClassList("hidden", designerSaysIt);
            launchReason.style.minHeight = reasonSlot.Reserve(reasonFont);
            launchButton.tooltip = ok ? "Roll out and launch the current design"
                : gate.state == LaunchGateState.Checking ? LaunchGate.Checking
                : gate.CanLaunch ? "Launch anyway. " + reason : "Launch unavailable. " + reason;
            if (undoButton != null)
            {
                undoButton.SetEnabled(session.history.CanUndo);
                redoButton.SetEnabled(session.history.CanRedo);
                undoButton.tooltip = session.history.CanUndo ? "Undo " + session.history.NextUndo.Spoken : "Nothing to undo";
                redoButton.tooltip = session.history.CanRedo ? "Redo " + session.history.NextRedo.Spoken : "Nothing to redo";
            }
            rocketView.SetIssues(adv);
            if (starterMode) starter?.Refresh();
        }

        /// <summary>
        /// Rebuild the vehicle: per-part Hangar meshes (paint, selection, exploded view), tank shells on their stage,
        /// plume, tower and framing. The combined flight mesh still sizes the plume and tower (same stations).
        /// Any failure leaves the previous rocket and logs a warning; the panel keeps working.
        /// </summary>
        void BuildRocket()
        {
            rocketDirty = false;
            lastRocketBuild = Time.unscaledTime;
            if (design == null) return;
            RocketMeshBuilder.Result r;
            List<RocketMeshBuilder.PartMesh> parts;
            try { r = RocketMeshBuilder.Build(SliceData.Catalog, design); parts = RocketMeshBuilder.BuildParts(SliceData.Catalog, design); }
            catch (System.Exception e) { Debug.LogWarning("[Hangar] rocket build skipped: " + e.Message); return; }
            rocketView.Clear();
            if (rocketGO != null) Destroy(rocketGO);
            if (combinedMesh != null) Destroy(combinedMesh);
            combinedMesh = r.mesh;
            rocketGO = new GameObject("Rocket"); rocketGO.transform.SetParent(vehicleRoot, false);
            // The combined flight mesh sits on the root, undrawn in the Hangar (the parts are the picture). Its
            // renderer is the gate the instanced bells, struts and livery marks follow, and the mesh FailureHost
            // splits in flight. Launch swaps it in for the parts.
            rocketGO.AddComponent<MeshFilter>().sharedMesh = r.mesh;
            var mr = rocketGO.AddComponent<MeshRenderer>();
            if (flightMat != null) Destroy(flightMat);
            flightMat = bodyMat != null ? new Material(bodyMat) : null;
            if (flightMat != null)
            {
                FlightSolidBody.Apply(flightMat, HangarRocketView.Hex(design.liveryPrimary, Color.white));
                mr.sharedMaterial = flightMat;
            }
            if (juice != null) juice.BindBody(flightMat);
            mr.forceRenderingOff = true;
            rocketView.Build(parts, rocketGO.transform, bodyMat);
            rocketView.ApplyLook(session?.Design, SliceData.Hangar);
            if (session != null) { rocketView.SetSelected(session.Selected, true); rocketView.SetIssues(session.Advisories); }
            var plates = new List<AttachPoint>();
            AddTankShells(r, plates);
            rocketView.Repaint(); // the shells hide most of each tank body, so they take its paint
            AddBells(r);
            AddAirframe(r);
            AddLanding(r);
            AddLivery(r);
            AddGreebles(r);
            AddFairing(r);
            flight.Plume = PlumeController.Create(rocketGO.transform, Vector3.zero, PlumeCluster.Footprint(PlumeCluster.LiftoffEngineCount(design), r.exitDiameter, r.nozzleExits), plumeMat);
            if (design.stages != null && design.stages.Count > 0)
            {
                string fuelId = design.strapOns != null && design.StrapOnCount > 0 ? design.strapOns.propellant : design.stages[0].propellant;
                flight.Plume.SetFuel(PropellantFlight.Flame(fuelId));
            }
            flight.Plume.SetDeck(deckTop);
            flight.Plume.Configure(r.height, r.mesh.bounds.extents.x);
            flight.Plume.Apply(0, Atmosphere.P0, 0);
            vehicleRoot.localPosition = Vector3.zero; vehicleRoot.localRotation = Quaternion.identity;
            float rr = r.mesh.bounds.extents.x;
            // Archetype from Pad.For (first-stage diameter + liquid), not mesh half-width: strap-ons must not
            // promote a small core onto a tower, and liquid towers get the strongback the timeline already names.
            var padR = PadTower.Apply(tower, r.height, rr, PadTower.ArchetypeFor(SliceData.Catalog, design), PadTower.DefaultSeed, plates.Count > 0 ? plates : null, rocketGO.transform, PadTower.FarmFor(design));
            padLights = padR != null ? padR.GetComponent<Kestrel.Pad.PadLights>() : null;   // plume splash/light (time of day)
            float deckR = PadGround.DeckRadius(padR != null ? padR.Layout : null); // deck under every tower leg
            deck.localScale = new Vector3(2 * deckR, deck.localScale.y, 2 * deckR);
            framePoints = DesignFraming.SubjectPoints(r.height, rr, deckR,
                padR != null ? DesignFraming.PadBounds(padR.Layout, tower.localToWorldMatrix) : null);
            // Tower top (levels + cap) x TowerMargin (1.06) is in the fit points, so the point fit never clips it.
            float towerTop = TowerTop(padR);
            if (towerTop > 0f)
            {
                float topY = DesignFraming.FrameHeight(0f, towerTop);
                foreach (var c in DesignFraming.PadBounds(padR.Layout, tower.localToWorldMatrix))
                    framePoints.Add(new Vector3(c.x, Mathf.Max(c.y, tower.position.y + topY), c.z));
            }
            flight.Plume.AttachGroundCloud(tower, deckR, PadTower.Fit(r.height, rr).height);
            PadDetailLink.Apply(flight.Plume, tower, ground, deck, padR != null ? padR.Layout : null);
            rocketHeight = r.height; frameHeight = r.height; rocketRadius = rr; padSight = null;
            // Starter frames the vehicle (bell exits on the deck, y = 0, to the nose, widest point incl. strap-ons) together with the pad art
            // (tower crown, base plates, pad circle): the same PadShowcase points the pad tests check, in world space (TestFlight 208: KH-1
            // showed the tower cropped, no crown, no plates, no circle).
            if (starterCam != null) starterCam.SetVehicle(0f, r.height, VehicleRadius(r.mesh.bounds), Kestrel.Slice.StarterPadPoints.For(padR != null ? padR.Layout : null, r.height, rr, tower.position));
            if (hangarCam != null)
            {
                hangarCam.SetVehicle(frameHeight, framePoints);
                // A focused part may have moved or gone; aim at where the selection is now.
                if (hangarCam.Focused)
                {
                    if (session != null && rocketView.Bounds(session.Selected, out float fy, out _)) hangarCam.Refocus(fy);
                    else hangarCam.ClearFocus();
                }
            }
            BuildExploded();
            ApplyTankCutaway();
            ApplyDesignFraming();
            // One registration: failure visuals and the post-flight card.
            var host = Kestrel.Game.Failure.FailureHost.Attach(rocketGO, flight, ui, r);
            // Debrief telemetry during a skip: the frame sampler starves while the sim fast-forwards between
            // rendered frames, so the host samples the stepped state through the driver's skip sink instead
            // (StageSkip.Advance hands it one sample per 0.1 sim-seconds). One sampler per rocket — BuildRocket
            // destroyed the old rocket above, so re-assigning here drops the dead host.
            if (flight != null) flight.SkipSampler = host != null ? (System.Action<AscentSample>)host.SampleSkip : null;
            AttachStaging(r);
        }

        /// <summary>Staging picture for this rocket. A failed prepare leaves the combined mesh as the flight picture.</summary>
        void AttachStaging(RocketMeshBuilder.Result built)
        {
            if (rocketGO == null) return;
            staging = rocketGO.GetComponent<FlightStageShow>();
            if (staging == null) staging = rocketGO.AddComponent<FlightStageShow>();
            // The painted parts are the flight picture (#288): staging hides each one its moving piece replaces.
            try { staging.Prepare(SliceData.Catalog, design, built, hud, rocketView, fairingSeams); }
            catch (System.Exception e) { Debug.LogWarning("[Staging] " + e.Message); }
            failureShow = rocketGO.GetComponent<FlightFailureShow>();
            if (failureShow == null) failureShow = rocketGO.AddComponent<FlightFailureShow>();
            failureShow.Prepare(hud);
            recovery = rocketGO.GetComponent<RecoveryShow>();
            if (recovery == null) recovery = rocketGO.AddComponent<RecoveryShow>();
            recovery.Bind(landingFins, landingLegs, hud);
        }

        /// <summary>R2's exploded view (HangarExplodedView), rebuilt with the rocket and painted in the livery's main colour.
        /// It keeps its open/closed state across rebuilds so a held stepper doesn't snap it shut.</summary>
        void BuildExploded()
        {
            bool open = hangarCam != null && hangarCam.Exploded;
            if (explodedMat != null) Destroy(explodedMat);
            explodedMat = bodyMat != null ? new Material(bodyMat) : null;
            if (explodedMat != null) explodedMat.color = HangarRocketView.Hex(session?.Design.Obj("livery")?.Str("primary"), Color.white);
            var explodedGo = new GameObject("Exploded");
            explodedView = explodedGo.AddComponent<HangarExplodedView>();
            explodedView.AttachTo(rocketGO.transform);
            explodedView.Build(SliceData.Catalog, design, explodedMat);
            if (hangarCam != null) hangarCam.ExplodedView = explodedView;
            if (open) explodedView.SetExploded(true, true);
            SetAssembledDrawn(!open);
        }

        /// <summary>Separated parts live on the vehicle. The assembled rocket draws only while the view is closed.</summary>
        void SetExploded(bool on) => SetExploded(on, false);

        void SetExploded(bool on, bool immediate)
        {
            if (on && TankCutaway) SetTankCutaway(false);
            if (explodeButton != null) { explodeButton.text = on ? "Join" : "Parts"; explodeButton.tooltip = on ? "Put the rocket back together" : "Exploded view: pull the parts apart"; }
            if (hangarCam != null) { hangarCam.ClearFocus(); hangarCam.SetExploded(on, immediate); }
            else if (explodedView != null) explodedView.SetExploded(on, immediate);
            // While the ease is still open, the separated parts are the picture. The assembled
            // rocket comes back only once they have seated (or immediately, when Reduce Motion snaps shut).
            if (!on && explodedView != null && explodedView.Shown > 0.001f && !immediate) return;
            SetAssembledDrawn(!on);
        }

        /// <summary>
        /// The painted parts and tank shells are the solid body in the Hangar and in flight.
        /// The combined lathe stays hidden until a failure cut needs it (FailureHost splits that mesh).
        /// </summary>
        void ShowFlightPicture() => ShowFlightPicture(failureShow != null && failureShow.Showing);

        void ShowFlightPicture(bool cut)
        {
            if (rocketView != null) rocketView.SetVisible(!cut);
            var mr = rocketGO != null ? rocketGO.GetComponent<MeshRenderer>() : null;
            if (mr != null) mr.forceRenderingOff = !cut;
        }

        void OnFlightView(FlightViewMode mode)
        {
            flightView = mode;
            FlightCameraStore.Save(mode);
        }

        /// <summary>The air load that breaks this airframe, kPa: what the live Q reading and HEATING are judged against. Null before launch.</summary>
        double? QLimitKpa(bool flying)
        {
            var vehicle = flying && flight != null && flight.Decisions != null ? flight.Decisions.Vehicle : null;
            return vehicle != null && vehicle.QLimPa > 1000 ? vehicle.QLimPa / 1000.0 : (double?)null;
        }

        /// <summary>Orbit easing rate (per second). Fast enough to track a drag, never a cut.</summary>
        const float OrbitRate = 12f;
        Vector3 orbitDelta; bool framedPrimed;
        /// <summary>B6: short swings of the Auto chase at liftoff, max-Q, staging and space (CameraSwing).</summary>
        readonly Kestrel.Kit.CameraSwing swing = new Kestrel.Kit.CameraSwing();
        double swingClock;

        void OnSwingBeat(Kestrel.Kit.CameraBeatEvent e)
        {
            if (e.Reduce) return;
            if (e.Beat == Kestrel.Kit.CameraBeat.Liftoff) swing.Trigger(Kestrel.Kit.SwingBeat.Liftoff);
            else if (e.Beat == Kestrel.Kit.CameraBeat.MaxQ) swing.Trigger(Kestrel.Kit.SwingBeat.MaxQ);
            else if (e.Beat == Kestrel.Kit.CameraBeat.Staging && e.Intensity01 >= 0.5f) swing.Trigger(Kestrel.Kit.SwingBeat.Staging);   // a fairing drop is weaker and keeps the plain chase
        }

        /// <summary>Moves the chase position for the running swing. The aim, the HUD margin and the ground floor all come after it.</summary>
        Vector3 Swung(Vector3 offset, double altitude, float height)
        {
            double clock = flight != null ? flight.SimTime : 0;
            float dt = clock != swingClock ? Time.deltaTime : 0f;   // a held or paused flight holds its swing
            swingClock = clock;
            bool blocked = flightView != FlightViewMode.Auto || (chrome != null && !chrome.Following)
                || flight == null || flight.Coasting || flight.BurnPlaying || flight.Lost;   // the coast, the transfer burn and a loss are framed by their own code
            var p = swing.Step(dt, altitude, blocked, hangarCam != null && hangarCam.ReduceMotion);
            if (p.IsZero) return offset;
            offset = Quaternion.AngleAxis(p.YawDeg, Vector3.up) * offset * (1f + p.Dolly);
            offset.y -= p.Drop * height;
            return offset;
        }

        /// <summary>
        /// One camera step for the saved view: pose, smoothing, orbit and aim. The ascent passes the juice;
        /// the countdown passes none (no shake, no lead) and altitude 0.
        /// </summary>
        void StepFlightCamera(float juiceFov, double altitude, FlightJuice fx = null)
        {
            if (cam == null || vehicleRoot == null || ground == null) return;
            // The chrome owns the live view (a Pad fallback is not saved, so OnFlightView does not hear of it).
            if (chrome != null) flightView = chrome.View;
            var v = vehicleRoot.position; var up = vehicleRoot.up;
            var pose = DesiredFlightPose(up, v, juiceFov);
            // Out of the pad camera's range the Pad chip dims and a live Pad view goes back to the chase (FlightCameraControl).
            chrome?.SetPadInRange(FlightViewPose.PadInRange(lastPoseInput));
            // One smoothing rate for the offset, the look point and the FOV: a view switch, a staging event or
            // the Pad zoom glides over about a second. No cuts, no FOV pops (photosensitivity, 60 fps).
            camOffset = ChaseCamera.StepOffset(camOffset, U(pose.Offset), FlightViewPose.SmoothRate, Time.deltaTime);
            lookOffset = lookPrimed
                ? ChaseCamera.StepOffset(lookOffset, U(pose.LookAt) - v, FlightViewPose.SmoothRate, Time.deltaTime)
                : U(pose.LookAt) - v;
            lookPrimed = true;
            // Smooth only the Pad zoom factor; the juice FOV punch stays as tuned.
            viewZoom = (float)FlightViewPose.StepFov(viewZoom, pose.Fov / Mathf.Max(1f, juiceFov), FlightViewPose.SmoothRate, Time.deltaTime);
            chrome?.SetViewNote(pose.Note);
            // Manual orbit/zoom rides on the chase offset. Follow leaves the chase pose unchanged.
            // Lead is this frame only. Folding it into camOffset would be smoothed back in and grow about 15×.
            // The orbit eases too (fast, so a drag still tracks the finger): Follow glides back to the view.
            // Only the orbit's delta eases, so the view's own smoothing (and the Pad anchor) is unchanged.
            var orbitNow = (chrome != null ? chrome.Frame(camOffset) : camOffset) - camOffset;
            orbitDelta = framedPrimed ? ChaseCamera.StepOffset(orbitDelta, orbitNow, OrbitRate, Time.deltaTime) : orbitNow;
            framedPrimed = true;
            var framed = camOffset + orbitDelta;
            if (fx != null) framed = Swung(framed, altitude, (float)pose.Height);
            // Grow the far plane with altitude so the coast under the framed horizon is never clipped.
            cam.farClipPlane = SiteHorizon.ClipFor((float)altitude);
            // Sea level is the anchored site root. Do not slide it: the coast has to stay under the pad.
            float fov = juiceFov * (viewZoom > 0f ? viewZoom : 1f);
            cam.fieldOfView = fov;
            Vector3 lead = fx != null ? fx.Lead : Vector3.zero;
            // The floor comes with the pose: 3 m, or the Below pad hold's low floor (it stands on the deck, 0.6-1.5 m over its top, BelowFraming).
            float clearance = (float)pose.Clearance;
            cam.transform.position = PadGround.ClampAboveGround(v + framed + lead, ground.position.y, clearance);
            var cp = cam.transform.position;
            Vector3 look = v + lookOffset;
            if (flightView == FlightViewMode.Auto)
            {
                cam.transform.rotation = ChaseCamera.Aim(cp, look, fov, (float)altitude, cp.y - ground.position.y);
                // The nose stays under the HUD's telemetry strip, measured as laid out (it reaches further down a 4:3 iPad).
                float cover = ascentHud != null ? ascentHud.TopCover() : 0f;
                float aimed = cam.transform.eulerAngles.x;
                if (cover > 0f)
                {
                    var stackBase = U(pose.LookAt) - up * (float)(pose.Height * 0.5);
                    cam.transform.rotation = ChaseCamera.KeepBelow(cam.transform.rotation, cp, stackBase + up * (float)pose.Height,
                        stackBase, fov, 1f - cover - ChaseCamera.HudMargin);
                    noseTrace = stackBase + up * (float)pose.Height;
                }
                hudTrace = new Vector4(cover, -Mathf.DeltaAngle(0f, aimed), -Mathf.DeltaAngle(0f, cam.transform.eulerAngles.x), Time.frameCount);
            }
            else
                cam.transform.LookAt(look, Vector3.up);
            FrameTheCoast(pose, up, fov);
            if (fx != null)
                cam.transform.position = PadGround.ClampAboveGround(
                    cam.transform.position + cam.transform.right * fx.Shake.x + cam.transform.up * fx.Shake.y,
                    ground.position.y, clearance);
        }

        /// <summary>Seconds the climax framing glides in over (no cut when the coast starts).</summary>
        const float CoastFrameSeconds = 0.6f;
        float coastBlend;
        readonly Vector3[] coastPts = new Vector3[8];

        /// <summary>
        /// #431 climax, for tests: x, y = the coast band (viewport y, 0 = bottom); z, w = the lowest and highest the
        /// stack projects this frame; all 0 outside the coast or with no band.
        /// </summary>
        public Vector4 CoastTrace { get; private set; }

        /// <summary>
        /// #431 climax: during the coast the stack sat behind the Apogee! banner and Follow / Auto / Pause
        /// (climax-apogee.png at 1085e8b7 and 38e8e1b5). Back the chase off along its own axes, rotation unchanged
        /// (ChaseCamera.FitBand, the booster follow's framing), so the whole stack sits between the banner and the
        /// tools row. Recomputed from this frame's chase pose, so nothing accumulates; it glides in over
        /// CoastFrameSeconds and lets go when the coast ends.
        /// </summary>
        void FrameTheCoast(FlightPose pose, Vector3 up, float fov)
        {
            CoastTrace = Vector4.zero;
            if (flight == null || !flight.Coasting || ascentHud == null || cam == null) { coastBlend = 0f; return; }
            if (!FlightHudLayout.CoastBand(ascentHud.BannerCover(), ascentHud.BottomCover(), out float yMin, out float yMax)) return;
            var rot = cam.transform.rotation;
            var from = cam.transform.position;
            var stackBase = U(pose.LookAt) - up * (float)(pose.Height * 0.5);
            int n = ChaseCamera.StackPoints(coastPts, stackBase, up, (float)pose.Height, rocketRadius);
            var fit = ChaseCamera.FitBand(rot, from, coastPts, n, fov, cam.aspect, yMin, yMax);
            coastBlend = Mathf.MoveTowards(coastBlend, 1f, Time.unscaledDeltaTime / CoastFrameSeconds);
            float w = coastBlend * coastBlend * (3f - 2f * coastBlend);
            cam.transform.position = Vector3.Lerp(from, fit, w);
            float lo = float.PositiveInfinity, hi = float.NegativeInfinity;
            for (int i = 0; i < n; i++)
            {
                float y = cam.WorldToViewportPoint(coastPts[i]).y;
                lo = Mathf.Min(lo, y);
                hi = Mathf.Max(hi, y);
            }
            CoastTrace = new Vector4(yMin, yMax, lo, hi);
        }

        /// <summary>
        /// The pure pose for the saved view (FlightViewPose): the stack still attached after staging, the Below
        /// pad hold clear of the deck and trench, and the Pad view's clamped zoom. Pad is anchored to the ground,
        /// so a floating-origin rebase does not leave it behind.
        /// </summary>
        FlightPose DesiredFlightPose(Vector3 up, Vector3 vehiclePos, float baseFov)
        {
            if (trenchPad == null && tower != null)
            {
                var t = tower.Find("Pad");
                if (t != null) trenchPad = t.GetComponent<Kestrel.Pad.PadRenderer>();
            }
            var padRenderer = trenchPad;
            var trench = padRenderer != null && padRenderer.Layout != null ? padRenderer.Layout.Trench : null;
            var g = ground != null ? ground.position : Vector3.zero;
            lastPoseInput = new FlightPoseInput
            {
                Mode = flightView,
                Vehicle = V(vehiclePos),
                Up = V(up),
                Height = rocketHeight,
                KeptBase = staging != null ? staging.KeptBase : 0f,
                Altitude = flight != null ? flight.Altitude : 0,
                GroundY = g.y,
                DeckY = deckTop != null ? deckTop.position.y : g.y,
                HasDeck = deckTop != null,
                Pad = V(g),
                TrenchBearingDeg = trench != null ? trench.BearingDeg : double.NaN,
                BaseFovDeg = baseFov,
                // The trench bearing and the Below hold's side are in the pad frame (+Z at the tower).
                PadYawDeg = padRenderer != null ? padRenderer.transform.eulerAngles.y : 0f,
                DeckRadius = deck != null ? deck.localScale.x * 0.5f : 0f,
                // The Below hold (BelowFraming): stack width, the screen's shape and the pad structure it must clear.
                Radius = rocketRadius,
                Aspect = cam != null ? cam.aspect : 0f,
                Obstacles = flightView == FlightViewMode.Below ? PadSight(padRenderer) : null,
            };
            return FlightViewPose.Pose(lastPoseInput);
        }

        /// <summary>The inputs of the last camera pose (the Pad range check reuses them).</summary>
        FlightPoseInput lastPoseInput;

        float rocketRadius;
        PoseObstacle[] padSight;
        Matrix4x4 padSightFor;
        Kestrel.Pad.PadLayout padSightLayout;

        /// <summary>Pad members as world-space capsules (PadSightlines), rebuilt only when the pad or its world
        /// placement changes (floating-origin rebase), so the Below hold is a fixed point on the pad.</summary>
        PoseObstacle[] PadSight(Kestrel.Pad.PadRenderer pad)
        {
            if (pad == null || pad.Layout == null) return null;
            var m = pad.transform.localToWorldMatrix;
            if (padSight != null && padSightLayout == pad.Layout && m == padSightFor) return padSight;
            padSight = PadSightObstacles(pad.Layout, m); padSightFor = m; padSightLayout = pad.Layout;
            return padSight;
        }

        /// <summary>A pad layout's members and link masts as world capsules for the Below hold (CountdownBelowDeviceTests
        /// feeds its camera through this too).</summary>
        public static PoseObstacle[] PadSightObstacles(Kestrel.Pad.PadLayout layout, Matrix4x4 padToWorld)
        {
            if (layout == null) return null;
            var caps = Kestrel.Pad.PadSightlines.Capsules(layout);
            var list = new PoseObstacle[caps.Count];
            for (int i = 0; i < caps.Count; i++)
            {
                var c = caps[i];
                list[i] = new PoseObstacle(V(padToWorld.MultiplyPoint3x4(new Vector3(c.A.X, c.A.Y, c.A.Z))),
                    V(padToWorld.MultiplyPoint3x4(new Vector3(c.B.X, c.B.Y, c.B.Z))), c.Radius, c.Id);
            }
            return list;
        }

        Kestrel.Pad.PadRenderer trenchPad;
        static PoseVec V(Vector3 v) => new PoseVec(v.x, v.y, v.z);
        static Vector3 U(PoseVec v) => new Vector3((float)v.X, (float)v.Y, (float)v.Z);

        void SetAssembledDrawn(bool drawn)
        {
            if (rocketGO == null) return;
            var renderers = rocketGO.GetComponentsInChildren<Renderer>(true);
            if (renderers == null) return;
            for (int i = 0; i < renderers.Length; i++)
            {
                var r = renderers[i];
                if (r == null || UnderExploded(r.transform)) continue;
                r.enabled = drawn;
            }
        }

        /// <summary>Expose the existing tank interior and isogrid in the real designer.</summary>
        public void SetTankCutaway(bool on)
        {
            if (on) SetExploded(false, true);
            TankCutaway = on;
            panel?.SetTankCutaway(on);
            SetAssembledDrawn(true);
            ApplyTankCutaway();
        }

        void ApplyTankCutaway()
        {
            if (rocketGO == null) return;
            foreach (var shell in rocketGO.GetComponentsInChildren<Kestrel.Vehicle.TankShellView>(true))
            {
                shell.SetCutaway(TankCutaway);
                // The original solid lathe behind this overlay would fill the removed sector.
                var solid = shell.transform.parent.GetComponent<MeshRenderer>();
                if (TankCutaway && solid != null) solid.enabled = false;
            }
        }

        static bool UnderExploded(Transform t)
        {
            for (; t != null; t = t.parent)
                if (t.GetComponent<HangarExplodedView>() != null) return true;
            return false;
        }

        float rocketHeight = 70, frameHeight = 70; Vector3 camOffset, lookOffset; bool lookPrimed; float viewZoom;

        /// <summary>Tower top above the pad (levels + open cap) from the generated layout. The pad steel is drawn
        /// instanced, so there are no Renderers to measure; the layout is the source of truth.</summary>
        static float TowerTop(Kestrel.Pad.PadRenderer pad)
        {
            var t = pad != null && pad.Layout != null ? pad.Layout.Tower : null;
            return t != null ? t.Height + t.CapHeight : 0f;
        }

        void FrameCamera(float h, float visible)
        {
            if (cam == null || !DesignFraming.ValidViewport(cam.pixelWidth, cam.pixelHeight)) return;
            h = DesignFraming.SafeHeight(h); visible = DesignFraming.SafeVisible(visible);
            rocketHeight = h;
            if (hangarCam != null && hangarCam.enabled)
            {
                hangarCam.SetBottomVisible(visible);
                hangarCam.SetVehicle(h, framePoints);
                camOffset = cam.transform.position - (vehicleRoot != null ? vehicleRoot.position : Vector3.zero);
                return;
            }
            float aspect = Screen.height > 0 ? (float)Screen.width / Screen.height : cam.aspect;
            float k = DesignFraming.FitDistanceScale(framePoints, h, aspect, cam.fieldOfView, visible);
            var pos = DesignFraming.CameraPosition(h, k, out var aim);
            if (!DesignFraming.IsFinite(pos) || (pos - aim).sqrMagnitude < 1e-6f) return;
            cam.transform.position = pos;
            cam.transform.LookAt(aim);
            cam.ResetProjectionMatrix();
            var proj = DesignFraming.ShiftedProjection(cam.projectionMatrix, visible);
            if (DesignFraming.IsFinite(proj)) cam.projectionMatrix = proj; camOffset = cam.transform.position - (vehicleRoot != null ? vehicleRoot.position : Vector3.zero); }

        /// <summary>V2a: overlay a procedural tank shell (welds, stiffener rings, isogrid normal map, LOD by distance)
        /// on every tank barrel. The shell sits 0.5% proud of the lathe body; its domes stay inside the body.</summary>
        void AddTankShells(RocketMeshBuilder.Result r, List<AttachPoint> plates)
        {
            ulong seed = (ulong)(design.id ?? "kh").GetHashCode();
            int strapIndex = 1, strapShell = 0;
            var cat = SliceData.Catalog;
            for (int i = 0; i < r.tanks.Count; i++)
            {
                var t = r.tanks[i];
                if (t.BarrelLength <= 0.1f || t.Radius <= 0.05f) continue;
                var spec = Kestrel.Vehicle.TankShellSpec.Default(t.Radius * 1.005f, t.BarrelLength, seed + (ulong)i * 7919UL);
                if (spec.Validate().Count > 0) continue;
                var go = new GameObject($"TankShell_S{t.Stage + 1}{(t.StrapOn ? "_strap" + i : "")}", typeof(MeshFilter), typeof(MeshRenderer));
                var origin = t.Offset + Vector3.up * (t.BarrelBottom - spec.DomeHeight);
                // Ride on the Hangar part so the shell moves with it in the exploded view.
                Transform host = rocketGO.transform; var local = origin;
                if (t.StrapOn && rocketView.TryGet(PartRef.Boosters, out var bp) && strapShell < bp.copies.Count) { host = bp.copies[strapShell]; local = origin - t.Offset; }
                else if (!t.StrapOn && rocketView.RootOf(PartRef.Stage(t.Stage)) is Transform sr) host = sr;
                if (t.StrapOn) strapShell++;
                go.transform.SetParent(host, false);
                go.transform.localPosition = local;
                var view = go.AddComponent<Kestrel.Vehicle.TankShellView>();
                view.ViewCamera = cam;
                view.Init(spec, Kestrel.Kit.KitBudgets.Medium);
                if (plates == null || cat == null) continue;
                var part = t.StrapOn ? design.strapOns : (t.Stage >= 0 && t.Stage < design.stages.Count ? design.stages[t.Stage] : null);
                if (part == null) continue;
                bool liquid = cat.PropellantById.TryGetValue(part.propellant ?? "", out var prop) && prop.storability != "solid";
                bool gimbal = false, purge = false;
                if (part.engine != null && cat.EngineById.TryGetValue(part.engine, out var eng))
                {
                    gimbal = eng.gimbal > 0;
                    purge = liquid && eng.cycle != "pressure-fed" && eng.cycle != "solid";
                }
                var release = !liquid || t.StrapOn ? ReleaseStyle.LanyardPull
                    : t.Stage == 0 ? ReleaseStyle.TailServiceMastDrop : ReleaseStyle.SwingArmRetract;
                int index = t.StrapOn ? strapIndex++ : 0;
                plates.AddRange(Kestrel.Vehicle.TankShellUmbilicals.ForStage(spec, t.Stage, index,
                    new Vec3(origin.x, origin.y, origin.z), liquid, gimbal, purge, release));
            }
        }

        /// <summary>V1a: one instanced bell per engine, shaped by expansion ratio and cycle. The body mesh no longer
        /// carries a cloned cone. The cluster watches the body renderer so exploded view does not draw both.</summary>
        void AddBells(RocketMeshBuilder.Result r)
        {
            if (r.engines == null || r.engines.Count == 0) return;
            ulong seed = Kestrel.Vehicle.BellVariation.HashId(design.id ?? "kh");
            var mounts = new List<Kestrel.Vehicle.BellMount>(r.engines.Count);
            for (int i = 0; i < r.engines.Count; i++)
            {
                var e = r.engines[i];
                mounts.Add(new Kestrel.Vehicle.BellMount
                {
                    EngineId = e.EngineId, Cycle = e.Cycle, ExpansionRatio = e.Expansion, ExitDiameter = e.ExitDiameter,
                    X = e.Exit.x, Y = e.Exit.y, Z = e.Exit.z, Stage = e.Stage, Slot = e.Slot, Seed = seed,
                    SkinRadius = e.StageRadius, Gimbal = e.GimbalDeg > 0.01f,
                    Propellant = e.Propellant(design)   // fuel cue: sooty kerosene, clean methane, cool hydrogen (BellFinish)
                });
            }
            var gate = rocketGO.GetComponent<MeshRenderer>();
            var cluster = rocketGO.AddComponent<Kestrel.Vehicle.BellCluster>();
            cluster.ViewCamera = cam;
            cluster.Gate = gate;
            cluster.Init(mounts, Kestrel.Kit.KitBudgets.Medium);
            var bay = rocketGO.AddComponent<Kestrel.Vehicle.BayCluster>();
            bay.ViewCamera = cam;
            bay.Gate = gate;
            bay.Init(mounts, Kestrel.Kit.KitBudgets.Medium);
        }

        /// <summary>Interstage stringers and joint rings, plus one raceway on the tower side of each tank.
        /// The lathe cone and barrel stay the silhouette; these tubes sit just outside them.</summary>
        void AddAirframe(RocketMeshBuilder.Result r)
        {
            var poses = new List<Kestrel.Vehicle.StrutPose>();
            if (r.interstages != null)
                for (int i = 0; i < r.interstages.Count; i++)
                {
                    var s = r.interstages[i];
                    poses.AddRange(Kestrel.Vehicle.AirframeLayout.Interstage(s.Y0, s.Y1, s.R0, s.R1));
                }
            if (r.tanks != null)
                for (int i = 0; i < r.tanks.Count; i++)
                {
                    var t = r.tanks[i];
                    if (t.BarrelLength <= 0.2f || t.Radius <= 0.05f) continue;
                    poses.Add(Kestrel.Vehicle.AirframeLayout.RacewayRun(t.Offset.x, t.Offset.y, t.Offset.z, t.Radius, t.BarrelBottom, t.BarrelLength));
                }
            if (poses.Count == 0) return;
            var cluster = rocketGO.AddComponent<Kestrel.Vehicle.StrutCluster>();
            cluster.ViewCamera = cam;
            cluster.Gate = rocketGO.GetComponent<MeshRenderer>();
            cluster.Init(poses, Kestrel.Kit.KitBudgets.Medium);
        }

        /// <summary>Deployed legs and grid fins, only when the design asks for them. Stock Kestrel Heavy has both.</summary>
        void AddLanding(RocketMeshBuilder.Result r)
        {
            landingLegs = null;
            landingFins = null;
            if (design == null || (!design.legs && !design.gridFins)) return;
            float radius = 0f;
            if (r.tanks != null)
                for (int i = 0; i < r.tanks.Count; i++)
                    if (r.tanks[i].Stage == 0 && !r.tanks[i].StrapOn) radius = r.tanks[i].Radius;
            if (radius < 0.05f) return;
            var gate = rocketGO.GetComponent<MeshRenderer>();
            if (design.legs)
            {
                var legs = Kestrel.Vehicle.LandingLayout.Legs(radius, r.stage1AftY);
                var cluster = rocketGO.AddComponent<Kestrel.Vehicle.StrutCluster>();
                cluster.ViewCamera = cam;
                cluster.Gate = gate;
                cluster.Init(legs, Kestrel.Kit.KitBudgets.Medium);
                landingLegs = cluster;
            }
            if (design.gridFins)
            {
                float station = r.stage1Top;
                if (r.interstages != null && r.interstages.Count > 0) station = r.interstages[0].Y0;
                var fins = Kestrel.Vehicle.LandingLayout.Fins(radius, station);
                var cluster = rocketGO.AddComponent<Kestrel.Vehicle.FinCluster>();
                cluster.ViewCamera = cam;
                cluster.Gate = gate;
                cluster.Init(fins, Kestrel.Kit.KitBudgets.Medium);
                landingFins = cluster;
            }
        }

        /// <summary>Circumferential panel lines and two seams on every tank, plus an accent band and decal blocks
        /// on the first stage. Paint comes from the livery colours, not a stripe texture.</summary>
        void AddLivery(RocketMeshBuilder.Result r)
        {
            if (r.tanks == null || r.tanks.Count == 0) return;
            var marks = new List<Kestrel.Vehicle.LiveryMark>();
            bool accentUsed = false;
            for (int i = 0; i < r.tanks.Count; i++)
            {
                var t = r.tanks[i];
                if (t.BarrelLength <= 0.5f || t.Radius <= 0.05f) continue;
                bool accent = !accentUsed && t.Stage == 0 && !t.StrapOn;
                if (accent) accentUsed = true;
                marks.AddRange(Kestrel.Vehicle.LiveryLayout.Tank(t.Offset.x, t.Offset.y, t.Offset.z, t.Radius, t.BarrelBottom, t.BarrelLength, accent));
            }
            if (marks.Count == 0) return;
            var accentCol = new Color(0.10f, 0.24f, 0.43f);
            if (design != null) ColorUtility.TryParseHtmlString(design.liveryAccent, out accentCol);
            var cluster = rocketGO.AddComponent<Kestrel.Vehicle.LiveryCluster>();
            cluster.ViewCamera = cam;
            cluster.Gate = rocketGO.GetComponent<MeshRenderer>();
            cluster.Init(marks, Kestrel.Kit.KitBudgets.Medium, accentCol);
        }

        Kestrel.Vehicle.GreebleCluster greebles;

        /// <summary>B7: conduits, seams, hatches, vents and fasteners on the core tanks. Strap-ons stay plain: they leave one by one.</summary>
        void AddGreebles(RocketMeshBuilder.Result r)
        {
            greebles = null;
            if (r.tanks == null) return;
            var boxes = new List<Kestrel.Vehicle.GreebleBox>();
            foreach (var t in r.tanks)
                if (!t.StrapOn) boxes.AddRange(Kestrel.Vehicle.GreebleLayout.Tank(t.Offset.x, t.Offset.y, t.Offset.z, t.Radius, t.BarrelBottom, t.BarrelLength, t.Stage == 0));
            if (boxes.Count == 0) return;
            greebles = rocketGO.AddComponent<Kestrel.Vehicle.GreebleCluster>();
            greebles.ViewCamera = cam;
            greebles.Gate = rocketGO.GetComponent<MeshRenderer>();
            greebles.Init(boxes);
        }

        /// <summary>Separation seams, base ring and shoulder on the fairing. The ogive lathe is unchanged, so plume height stays put.</summary>
        void AddFairing(RocketMeshBuilder.Result r)
        {
            fairingSeams = null;
            if (!r.fairing.Present) return;
            var f = r.fairing;
            var poses = Kestrel.Vehicle.FairingLayout.Build(f.BaseY, f.Radius, f.Length, f.NoseFraction, f.Conic, f.JointRadius);
            if (poses.Count == 0) return;
            var cluster = rocketGO.AddComponent<Kestrel.Vehicle.StrutCluster>();
            cluster.ViewCamera = cam;
            cluster.Gate = rocketGO.GetComponent<MeshRenderer>();
            cluster.Init(poses, Kestrel.Kit.KitBudgets.Medium);
            fairingSeams = cluster;
        }

        // ---- Phase 1 Starter screen (PR 5) ----

        /// <summary>Mount the Starter screen for the mission on the pad. Its base rocket is the mission's campaign
        /// winner (StarterBasesBoot), else the design on the pad. No mission (sandbox / free build) keeps the
        /// existing designer, unchanged, whatever the flags say.</summary>
        void SetupStarter()
        {
            if (starter != null || session == null || ui == null) return;
            var ctx = GameSession.Current;
            string mid = ctx != null && !ctx.IsFree ? ctx.MissionId : null;
            if (string.IsNullOrEmpty(mid)) return;
            var mission = Kestrel.Game.Shell.ScreenStub.LoadCampaign()?.ById(mid);
            var baseDesign = StarterBases.For(mid) ?? (session.Design != null ? JsonMut.CloneObject(session.Design) : null);
            if (mission == null || baseDesign == null) return;
            Kestrel.Game.Shell.StarterBasesBoot.LoadCopy();
            try
            {
                starterRocket = new StarterRocket(session.catalog, mission, baseDesign);
                try { StarterScreen.Restore(CreditsPlay.Store, starterRocket); }
                catch (System.Exception e) { Debug.LogWarning("[Starter] restore: " + e.Message); }
                starterEntryDesign = session.Design != null ? JsonMut.CloneObject(session.Design) : null;
                var hudEl = ui.Q("hud");
                var parent = hudEl != null && hudEl.parent != null ? hudEl.parent : ui;
                // Simple designer v2 (PROPOSAL.md): the orbit meter, a labelled rocket and fixed big buttons replace
                // the Starter sheet; StarterPanel stays for its device tests until the old screen is retired.
                starter = new SimpleDesignerPanel(starterRocket, parent, hudEl != null ? parent.IndexOf(hudEl) : -1);
                starter.LaunchRequested += StarterLaunch;
                starter.BackRequested += StarterBack;
                starter.TestRequested += StarterTest;   // DECISIONS #102: "Test it" left of LAUNCH
                starter.ShowTestIt(true);
                starter.RocketBoxChanged += ApplyDesignFraming;   // a Why? card resized the rocket window
                starterRocket.Changed += OnStarterChanged;
                starter.SetVisible(false);
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[Starter] " + e.Message);
                starter?.Detach();
                starter = null; starterRocket = null;
            }
        }

        /// <summary>Re-read the flags (never cached): Starter, or the existing designer with its own flags.</summary>
        void ApplyStarterMode()
        {
            if (ui == null) return;
            var flags = FeatureFlags.Active;
            bool want = starter != null && StarterScreen.UseStarter(flags);
            if (want && !starterMode) LoadStarterDesign();
            starterMode = want;
            ui.EnableInClassList("starter-mode", starterMode);
            // The existing designer opened by its flags shows its pill and Undo/Redo only when their flags are on.
            bool byFlags = flags != null && !StarterScreen.UseStarter(flags);
            ui.EnableInClassList("no-fix-pill", byFlags && !flags.IsOn(FeatureKeys.DesignerFixPill));
            ui.EnableInClassList("no-undo", byFlags && !flags.IsOn(FeatureKeys.DesignerUndoRedo));
            if (starter != null)
            {
                starter.SetVisible(starterMode && !FlightHudVisible);
                if (starterMode) { starter.Refresh(); LayoutStarter(); }
            }
            bool entered = UseStarterCamera();
            ApplyWebDesignFrame();
            ApplyDesignFraming();
            if (entered) starterCam.Snap();
        }

        /// <summary>On the pad, Starter mode drives the camera with StarterPreviewCamera and HangarCamera rests; the
        /// existing designer gets HangarCamera back. In flight neither is touched. True when the preview just took over.</summary>
        bool UseStarterCamera()
        {
            if (starterCam == null || hangarCam == null || FlightHudVisible) return false;
            if (starterMode)
            {
                if (hangarCam.enabled) hangarCam.enabled = false;
                if (starterCam.enabled) return false;
                starterCam.ReduceMotion = hangarCam.ReduceMotion;
                starterCam.enabled = true;
                return true;
            }
            if (starterCam.enabled) { starterCam.enabled = false; hangarCam.enabled = true; hangarCam.Reframe(); }
            return false;
        }

        /// <summary>Widest horizontal reach of the built vehicle (core, strap-ons) from its axis.</summary>
        static float VehicleRadius(Bounds b) =>
            Mathf.Max(Mathf.Max(Mathf.Abs(b.min.x), Mathf.Abs(b.max.x)), Mathf.Max(Mathf.Abs(b.min.z), Mathf.Abs(b.max.z)));

        void WatchFlags()
        {
            var now = FeatureFlags.Active;
            if (ReferenceEquals(now, flagsSeen)) return;
            if (flagsSeen != null) flagsSeen.Changed -= OnFlagsChanged;
            flagsSeen = now;
            if (now != null) now.Changed += OnFlagsChanged;
            ApplyStarterMode();
        }

        void OnFlagsChanged(FeatureFlags _) => ApplyStarterMode();

        void OnDestroy()
        {
            FixField.OnApply -= HandleReportedFix;
            Kestrel.Kit.CinematicEvents.CameraBeatRaised -= OnSwingBeat;
        }

        void OnDisable()
        {
            Kestrel.Kit.FilmicLook.InFlight = false;
            if (flagsSeen != null) flagsSeen.Changed -= OnFlagsChanged;
            flagsSeen = null;
            if (starterRocket != null) starterRocket.Changed -= OnStarterChanged;
        }

        /// <summary>Points for the Starter layout: the panel size and Screen.safeArea, like the design sheet.</summary>
        void LayoutStarter()
        {
            if (starter == null || ui == null || ui.layout.width < 8f || ui.layout.height < 8f) return;
            float upp = UnitsPerPoint();
            float sx = ui.layout.width / Mathf.Max(1, Screen.width), sy = ui.layout.height / Mathf.Max(1, Screen.height);
            var safe = Screen.safeArea;
            starter.Layout(ui.layout.width / upp, ui.layout.height / upp,
                (Screen.height - safe.yMax) * sy / upp, safe.yMin * sy / upp, safe.xMin * sx / upp, (Screen.width - safe.xMax) * sx / upp,
                upp, Kestrel.Game.Shell.WebPanelScale.Wide, WebLayoutMode.WantExitReserve);
            var root = starter.Root;
            root.schedule.Execute(() => TextFit.Apply(root));
        }

        /// <summary>The rocket on the pad follows the controls: BuildDesign replays them onto the base with the
        /// HangarEditor ops, and the session loads that JSON, so the pad, Launch and the flight read the same design.</summary>
        void LoadStarterDesign()
        {
            if (starterRocket == null || session == null) return;
            JsonObject d = null;
            try { d = starterRocket.BuildDesign(); }
            catch (System.Exception e) { Debug.LogWarning("[Starter] design: " + e.Message); }
            if (d == null && starterEntryDesign != null) d = JsonMut.CloneObject(starterEntryDesign);
            if (d == null) return;
            nextIsLoad = true;
            // Never through the credits gate: a refused Load kept the old rocket on the pad (and on Launch) while the
            // Starter readout described the new one. The setting is a gift, like the mission handoff it starts from.
            StarterSettingLoad.Apply(session, d, d.Str("name") ?? StarterScreen.Title(starterRocket.Mission), RegiftStarter);
        }

        /// <summary>CreditsWallet.CatchUp on the loaded Starter rocket: it becomes the gifted baseline; the balance never moves.</summary>
        static void RegiftStarter(JsonObject design)
        {
            try
            {
                var wallet = CreditsPlay.Current;
                if (wallet != null && wallet.Table != null && design != null) wallet.CatchUp(wallet.Table.Quote(design));
            }
            catch (System.Exception e) { Debug.LogWarning("[Starter] credits: " + e.Message); }
        }

        void OnStarterChanged(StarterRocket _)
        {
            LoadStarterDesign();
            SaveStarter();
            starter?.Refresh();
            ApplyDesignFraming();   // the sheet can change height with the readiness line; the rebuild reframes again
        }

        void SaveStarter()
        {
            try { StarterScreen.Save(CreditsPlay.Store, starterRocket); }
            catch (System.Exception e) { Debug.LogWarning("[Starter] save: " + e.Message); }
        }

        /// <summary>Starter Launch: exactly the rocket the controls built, through the existing Launch path. Only a hard
        /// Validate block (session.LaunchEnabled) stops it; the reference-ascent check never holds it, and a rocket
        /// the readout calls short still flies (and may explode).</summary>
        void StarterLaunch()
        {
            if (starterRocket == null) return;
            LoadStarterDesign();
            SaveStarter();
            if (!session.LaunchEnabled) { starter?.Refresh(); return; }
            Launch();
        }

        /// <summary>"Test it" (DECISIONS #102): fly this rocket as a test copy of the mission (MissionContext.TestOf), so
        /// nothing is spent or scored and Tweak &amp; Retry comes back to this mission. No Honest Ready gate: any rocket
        /// may fly as a test. A design the sim cannot fly at all (session.LaunchEnabled off) keeps the mission.</summary>
        void StarterTest()
        {
            if (starterRocket == null) return;
            var mission = GameSession.Current;
            if (mission == null || mission.IsFree || mission.TestFlight) return;
            LoadStarterDesign();
            SaveStarter();
            GameSession.Carry(MissionContext.TestOf(mission));
            if (!session.LaunchEnabled) { GameSession.Carry(mission); starter?.Refresh(); return; }
            Launch();
        }

        /// <summary>◀ Back: the briefing (SceneFlow DesignerBack), like the designer's own Back.</summary>
        void StarterBack()
        {
            SaveStarter();
            if (flight != null) flight.enabled = false;
            var shell = Kestrel.Game.Shell.AppShell.Instance;
            if (shell != null && shell.Flow != null) { shell.Flow.BackFromDesigner(); return; }
            GoHome();
        }

        /// <summary>Back to the title screen. In the shell, SceneFlow unloads the Design scene, which owns every
        /// object SliceApp built (camera, sun, world, UI); ShellDesignHost restores the shell camera and UI.
        /// Opened standalone (Slice.unity), load build index 0 (Boot), which rebuilds the shell and enters Home.</summary>
        void GoHome()
        {
            if (flight != null) flight.enabled = false;
            var shell = Kestrel.Game.Shell.AppShell.Instance;
            if (shell != null && shell.Flow != null) { shell.Flow.Go(Kestrel.Game.Shell.AppScreen.Home); return; }
            UnityEngine.SceneManagement.SceneManager.LoadScene(0, UnityEngine.SceneManagement.LoadSceneMode.Single);
        }

        /// <summary>◀ Home: 88 x 44 pt, 17 pt bold, 12 pt corners, 8 pt inset from the safe area.</summary>
        public static class HomeButtonMetrics
        {
            public const float WidthPt = 88f, HeightPt = 44f, FontPt = 17f, RadiusPt = 12f, PadPt = 8f, InsetPt = 8f;
            public static void Apply(IStyle st, float upp)
            {
                st.width = WidthPt * upp; st.height = HeightPt * upp;
                st.minWidth = WidthPt * upp; st.minHeight = HeightPt * upp;
                st.maxWidth = WidthPt * upp; st.maxHeight = HeightPt * upp;
                st.fontSize = FontPt * upp;
                st.paddingLeft = PadPt * upp; st.paddingRight = PadPt * upp; st.paddingTop = 0; st.paddingBottom = 0;
                float r = RadiusPt * upp;
                st.borderTopLeftRadius = r; st.borderTopRightRadius = r; st.borderBottomLeftRadius = r; st.borderBottomRightRadius = r;
                st.unityTextAlign = TextAnchor.MiddleCenter;
            }
        }

        void Launch()
        {
            if (session == null || !session.LaunchEnabled) return; // blocks gate Launch; warnings never do
            if (rocketDirty) BuildRocket();
            flyingDesign = design;
            EnterFlight();
        }

        /// <summary>B-10 gate for the Launch controls. With the designer mounted it is the full gate, and its
        /// reference ascent resolves "Checking…". Without it nothing fills the ascent cache, so only a Blocked
        /// result refuses (otherwise Launch would wait on a check that never runs).</summary>
        LaunchGateResult LaunchGateNow(bool settle = false)
        {
            if (session == null) return new LaunchGateResult { state = LaunchGateState.Blocked, reason = LaunchGate.Fallback };
            if (designer != null) return designer.Gate(settle);
            QuickReadout quick = null;
            try { quick = Readout.Quick(session.catalog, session.Design); } catch (System.Exception) { quick = null; }
            var gate = LaunchGate.Evaluate(session.Report, quick);
            if (gate.state == LaunchGateState.Checking && session.LaunchEnabled) gate = new LaunchGateResult { state = LaunchGateState.Ready };
            return gate;
        }

        /// <summary>The on-screen Launch button: never flies a design the gate refuses.</summary>
        void LaunchFromButton()
        {
            if (!LaunchGateNow(settle: true).CanLaunch) { ApplyValidation(); return; }
            Launch();
        }

        /// <summary>The flight HUD is up. The designer launch control is hidden behind it.</summary>
        public bool FlightHudVisible => hud != null && !hud.ClassListContains("hidden");

        /// <summary>Designer launch control. Home auto-build calls <see cref="Launch"/> itself.</summary>
        public void PressLaunch() => Launch();

        // Capture hooks (Kestrel.Capture.Tests): hold the count on its current second, pick a camera the way the Cam
        // button does, and read what the camera and pad are doing. Nothing in play sets HoldCountForCapture.
        /// <summary>When set, the count does not advance (the clock, holds and liftoff all wait).</summary>
        public static bool HoldCountForCapture;
        /// <summary>The count is on screen and has not handed off to the ascent.</summary>
        public bool CountingForCapture => handoff != null && !handoff.Closed && !handoff.Ascending && sequence != null;
        /// <summary>The Cam picker's own path (FlightChrome.Choose): label, pose and Following all follow.</summary>
        public void ChooseViewForCapture(FlightViewMode mode) { if (chrome != null) chrome.Choose(mode); }
        public FlightViewMode ViewForCapture => flightView;
        public Camera CameraForCapture => cam;
        public Transform VehicleForCapture => vehicleRoot;
        /// <summary>The stack the flight camera frames (height along the vehicle's up from its root, widest radius).</summary>
        public float VehicleHeightForCapture => rocketHeight;
        public float VehicleRadiusForCapture => rocketRadius;
        public float DeckTopForCapture => deckTop != null ? deckTop.position.y : (ground != null ? ground.position.y : 0f);
        public Kestrel.Pad.PadRenderer PadForCapture => trenchPad;
        public VisualElement UiForCapture => ui;
        public double FlightClockForCapture => flight != null && flight.Sim != null ? flight.Sim.T : double.NaN;
        /// <summary>The booster landing, for the App Store captures (started? which phase?). Null before the stage is armed.</summary>
        public RecoveryShow RecoveryForCapture => recovery;
        /// <summary>Last Auto flight-camera frame: HUD cover, pitch after Aim, pitch after KeepBelow, frame; and the nose point used.</summary>
        public Vector4 HudTraceForCapture => hudTrace;
        public Vector3 NoseTraceForCapture => noseTrace;
        Vector4 hudTrace; Vector3 noseTrace;

        /// <summary>Same design that left the pad. The launch gate already passed.</summary>
        /// <remarks>
        /// One more launch and Restart used to go straight to <see cref="EnterFlight"/>: the count ran over the last
        /// flight (rocket and camera still in the sky, fireballs, the old HUD and BACK TO DESIGN), and after a
        /// mid-flight Restart the old sim was still Running, so T-0 resumed it instead of launching. The flight is
        /// cleared and the rocket rebuilt on the pad first, the same as Back to design.
        /// </remarks>
        void RestartFlight()
        {
            SetFlightPaused(false);
            if (flyingDesign != null) design = flyingDesign;
            if (design == null) return;
            ClearFlight();
            BuildRocket();
            EnterFlight();
        }

        /// <summary>
        /// Everything a flight leaves behind, put back: the count, the driver (sim, result, floating origin, pad
        /// anchors, vehicle), the booster landing, the camera juice, the ascent HUD, debris and fireballs.
        /// Shared by <see cref="RestartFlight"/> and <see cref="ReturnToPad"/>.
        /// </summary>
        void ClearFlight()
        {
            Kestrel.Game.Shell.MenuBack.FlightEscape = null;
            ReportCardChrome.Dismiss(ui);
            SetFlightPaused(false);
            handoff.Reset();
            ascentErrorLogged = false;
            counting = false; sequence = null;
            CountVoice()?.EndCount();
            if (flight != null) { flight.ResetToPad(); flight.enabled = false; }
            if (cam != null) cam.ResetProjectionMatrix();
            recovery?.Stop();
            ApplyHudFocus(FlightHudFocus.Ascent);
            RecoveryLog.Clear();
            reportWatchdog.Reset();
            ReportWatchdog.BlockRecoveryPresent = false;
            reportSeenThisFlight = false;
            uiWatchdog.Reset();
            if (juice != null) juice.Reset();
            if (cam != null) cam.fieldOfView = FlightJuice.BaseFov;
            ascentHud?.Close();
            Kestrel.Kit.CinematicEvents.DebrisClear();
            if (again != null) again.AddToClassList("hidden");
            var grid = hud != null ? hud.Q("hud-grid") : null;
            if (grid != null) grid.style.display = StyleKeyword.Null;
            if (hMsg != null) hMsg.text = "";
        }

        void ExitToHome()
        {
            SetFlightPaused(false);
            GoHome();
        }

        void SetFlightPaused(bool on)
        {
            // During the climax coast the wall clock must keep moving (FlightDriver.StepCoast). Holding the
            // driver here used to freeze Orbit!/Apogee! with no report (Trevor KH-3). Pause UI may still open
            // for Exit / Home; the coast and its handoff to the report continue underneath.
            // The pause menu is a child of the flight HUD. Pausing with the HUD hidden held the clock behind an
            // invisible menu: the stage hung in space with its plume running and no way out (TF 2.1.0 (65)).
            if (on && !Kestrel.Core.Flight.FlightUiWatchdog.MayHoldForPause(HudDisplayed()))
            {
                Debug.LogWarning("[Kestrel] pause refused: the flight HUD (and so the pause menu) is not on screen");
                return;
            }
            bool hold = on && !(flight != null && flight.Coasting);
            // The menu first: it is the way back out of a hold, so nothing below may skip it.
            chrome?.Show(on);
            if (flight != null) flight.Hold(hold);
            void Quiet(System.Action a) { try { a(); } catch (System.Exception e) { Debug.LogException(e); } }
            Quiet(() => recovery?.Hold(hold));
            Quiet(() =>
            {
                var audio = flight != null ? flight.GetComponent<Kestrel.Game.Audio.AudioDirector>() : null;
                if (audio != null) audio.Hold(hold);
            });
            Quiet(() =>
            {
                var voice = flight != null ? flight.GetComponent<Kestrel.Game.Audio.NarrationPlayer>() : null;
                if (voice != null) voice.Hold(hold);
            });
            Quiet(() => Kestrel.Game.Audio.MusicPlayer.Instance?.SetPaused(on));
        }

        /// <summary>The flight HUD is really on screen: in a panel, and neither it nor a parent is hidden.</summary>
        bool HudDisplayed() => Displayed(hud);

        /// <summary>In a panel, and neither it nor any parent carries "hidden", display:none or visibility:hidden.</summary>
        static bool Displayed(VisualElement el)
        {
            if (el == null || el.panel == null) return false;
            for (var e = el; e != null; e = e.parent)
            {
                if (e.ClassListContains("hidden")) return false;
                if (e.style.display.keyword == StyleKeyword.Undefined && e.style.display.value == DisplayStyle.None) return false;
                if (e.resolvedStyle.display == DisplayStyle.None) return false;
                if (e.resolvedStyle.visibility == Visibility.Hidden) return false;
            }
            return true;
        }

        // ---- Flight UI watchdog (Trevor 2026-12-05: "It's stuck here") ----
        readonly Kestrel.Core.Flight.FlightUiWatchdog uiWatchdog = new Kestrel.Core.Flight.FlightUiWatchdog();
        /// <summary>A result card was on screen for the current flight (reset when a flight starts or is cleared).</summary>
        bool reportSeenThisFlight;
        /// <summary>Rescues fired this session; PlayMode tests assert the normal flow never needs one.</summary>
        public int FlightUiRescues => uiWatchdog.Fired;
        /// <summary>The last rescue, for tests.</summary>
        public Kestrel.Core.Flight.FlightUiRescue LastFlightUiRescue => uiWatchdog.Last;

        Kestrel.Core.Flight.FlightUiState ReadFlightUi()
        {
            var report = ui != null ? ui.Q(ReportView.RootName) : null;
            if (report != null) reportSeenThisFlight = true;
            bool owns = flight != null && flight.enabled
                && (flight.Running || flight.Result != null || (flight.Sim != null && flight.Sim.Done));
            var shell = Kestrel.Game.Shell.AppShell.Instance;
            var flow = shell != null ? shell.Flow : null;
            return new Kestrel.Core.Flight.FlightUiState
            {
                FlightOwnsScreen = owns,
                AscentRunning = flight != null && flight.Running && flight.Result == null,
                ReportWasShown = reportSeenThisFlight,
                HudShown = HudDisplayed(),
                ReportShown = report != null && Displayed(report),
                DesignerShown = Displayed(designPanel) || (starter != null && starter.Visible),
                OtherScreenShown = flow != null && (flow.Busy || flow.Overlay != Kestrel.Core.Flight.SessionScreens.None),
            };
        }

        /// <summary>
        /// Last line of defence: a flight owns the screen but neither the HUD, a card, the designer nor another
        /// screen has been displayed for FlightUiWatchdog.StuckAfterSeconds. Bring the HUD back, open the card,
        /// or land in the designer. Runs before the pause early-return so a hold behind a hidden menu is caught.
        /// </summary>
        void TickFlightUiWatchdog()
        {
            Kestrel.Core.Flight.FlightUiState state;
            try { state = ReadFlightUi(); }
            catch (System.Exception e) { Debug.LogException(e); return; }
            var rescue = uiWatchdog.Tick(state, Time.unscaledTime);
            if (rescue == Kestrel.Core.Flight.FlightUiRescue.None) return;
            Debug.LogWarning("[Kestrel] flight UI watchdog: nothing on screen for "
                + Kestrel.Core.Flight.FlightUiWatchdog.StuckAfterSeconds + " s (running=" + state.AscentRunning
                + ", paused=" + (chrome != null && chrome.Paused) + ", reportShown=" + state.ReportWasShown + "): " + rescue);
            void Step(System.Action a) { try { a(); } catch (System.Exception e) { Debug.LogException(e); } }
            switch (rescue)
            {
                case Kestrel.Core.Flight.FlightUiRescue.RestoreHud:
                    Step(() => ReportCardChrome.RestoreFlight(ui));
                    Step(() => { if (hud != null) { hud.RemoveFromClassList("hidden"); hud.style.display = StyleKeyword.Null; hud.style.visibility = StyleKeyword.Null; } });
                    Step(() => { if (designPanel != null) designPanel.AddToClassList("hidden"); });
                    break;
                case Kestrel.Core.Flight.FlightUiRescue.OpenReport:
                    Step(() =>
                    {
                        var host = rocketGO != null ? rocketGO.GetComponent<Kestrel.Game.Failure.FailureHost>() : null;
                        if (host != null) host.RequestCard();
                    });
                    break;
                default:
                    ForceDesigner("flight UI watchdog: no HUD, card or designer on screen");
                    break;
            }
        }

        /// <summary>NAV-08: web Escape and the hardware back key open the pause menu in flight (and resume when it is already open).</summary>
        void ToggleFlightPauseFromEscape()
        {
            if (chrome == null) return;
            if (ui != null && ui.Q(ReportView.RootName) != null) return;
            // Only while a live ascent is running. A stuck Escape after MECO or on the pad must not Hold the driver.
            if (flight == null || !flight.Running || flight.Result != null) return;
            // Climax coast: allow Escape to Resume an open pause menu, but never Hold/freeze the coast (#472 / KH-3 freeze).
            if (flight.Coasting)
            {
                if (chrome.Paused) SetFlightPaused(false);
                return;
            }
            SetFlightPaused(!chrome.Paused);
        }

        void EnterFlight()
        {
            if (session == null || design == null) return;
            // The result card used to stay in the tree. LateUpdate then called handoff.Finish
            // and the retry never left the pad. Dismiss it, and put the HUD back.
            ReportCardChrome.Dismiss(ui);
            ReportCardChrome.RestoreFlight(ui);
            reportSeenThisFlight = false;
            uiWatchdog.Reset();
            // NAV-08: Escape / hardware back opens (and toggles) the in-flight pause menu.
            Kestrel.Game.Shell.MenuBack.FlightEscape = ToggleFlightPauseFromEscape;
            if (rocketGO != null)
            {
                var host = rocketGO.GetComponent<Kestrel.Game.Failure.FailureHost>();
                if (host != null) host.ResetFlight();
            }
            SetFlightPaused(false);
            reportWatchdog.Reset();
            Kestrel.Game.Audio.MusicPlayer.Instance?.Play(Kestrel.Game.Audio.MusicBed.Flight);
            submitted = false;
            SetTankCutaway(false);
            SetExploded(false, true);
            // Nothing queued from the Hangar is spoken after the flight.
            pendingAnnounce = null; feelBase = feelNow;
            // The Starter preview hands the camera back first (resets its projection), so liftoff starts exactly as before.
            if (starterCam != null) starterCam.enabled = false;
            if (hangarCam != null)
            {
                // Snap back to the assembled pose before sampling the chase offset, so liftoff
                // does not inherit the closer exploded camera.
                hangarCam.ApplyPose();
                hangarCam.enabled = false;
            }
            SetAssembledDrawn(true);
            if (explodeButton != null) explodeButton.text = "Parts";
            rocketView.SetSelected(session.Selected, false);
            rocketView.SetIssues(null);
            ShowFlightPicture(false);
            camOffset = cam.transform.position - (vehicleRoot != null ? vehicleRoot.position : Vector3.zero);
            lookPrimed = false; viewZoom = 0f; framedPrimed = false; swing.Reset();
            designPanel.AddToClassList("hidden"); homeButton.AddToClassList("hidden"); issueChip.AddToClassList("hidden");
            starter?.SetVisible(false);
            hud.RemoveFromClassList("hidden");
            // Inline display:none beats the .hidden class, and the web readout column is a sibling of #design.
            FlightEntry.Show(ui);
            cam.ResetProjectionMatrix(); hMsg.text = "";
            var sheet = session.Sheet;
            requiredMps = sheet != null ? sheet.requiredDeltaV_mps : 0;
            spareMps = sheet != null ? sheet.totalDeltaV_mps - sheet.requiredDeltaV_mps : 0;
            var hop = AscentFlight.CurrentMission();
            hopGoalM = hop != null && hop.TargetKind == "apogee" ? hop.ApoKm * 1000.0 : 0;
            // #473: hop required is the mission hop Δv, not the sheet's orbital required. Keep spare against the same need.
            if (hopGoalM > 0)
            {
                requiredMps = hop.RequiredDeltaV();
                if (sheet != null) spareMps = sheet.totalDeltaV_mps - requiredMps;
            }
            orbitLabel = sheet != null ? sheet.orbitLabel : "";
            try
            {
                verdictKey = session.Design != null ? ReferenceAscent.CanonicalKey(session.catalog, session.Design) : null;
                // DECISIONS #83 / #473: count card and Starter Ready share one remembered predictor verdict.
                if (verdictKey != null && session.Design != null)
                    StarterVerdict.EnsureRemembered(session.catalog, session.Design, hop);
            }
            catch (System.Exception) { verdictKey = null; }
            try { liveSpare = session.Design != null ? LiveSpare.For(session.catalog, Design.FromJson(session.Design).payloadOrbit) : null; }
            catch (System.Exception) { liveSpare = null; }
            bool clampReduced = false;
            try { clampReduced = hangarCam != null && hangarCam.ReduceMotion; }
            catch (System.Exception) { clampReduced = false; }
            clamp.Reset(clampReduced);
            clampSkipped = false;
            clampSpoken = false;
            liftoffToast = default;
            skillToasts.Reset();
            // Fun pass bug fix: this opened the sequence twice (a full TimelineGenerator run thrown away each launch).
            handoff.Enter(OpenSequence(), LiftoffHandoff.OpenFor(PlayerPrefs.GetInt(FlownPref, 0)));
            sequence = handoff.Sequence;
            counting = handoff.Counting;
            ascentErrorLogged = false;
            BeginCountNarration();
            var gates = LiveBlockers();
            Debug.Log("[Count] gates audio=" + gates.AudioDeviceReady
                + " clip=" + gates.ClipLoadFinished
                + " voice=" + gates.VoiceGateOpen
                + " guideHold=" + gates.GuideLineHolding);
            if (skipCount != null) skipCount.EnableInClassList("hidden", handoff.Ascending);
            var pad = tower != null ? tower.Find("Pad") : null;
            var renderer = pad != null ? pad.GetComponent<Kestrel.Pad.PadRenderer>() : null;
            if (renderer != null) renderer.ResetSequence();
            if (counting) HideCountGrid();
            if (!counting) handoff.Tick(0, TryAscend, LiveBlockers());
            else if (sequence != null) RefreshWebcast(sequence.Time, false);
            NoteAscentError();
            chrome?.OnFlightStarted();
        }

        Kestrel.Core.Flight.Narration.CallSchedule flightCalls;

        /// <summary>Set after the first liftoff ever (#416 item 9): later counts open at LiftoffHandoff.RepeatOpenAt.</summary>
        public const string FlownPref = "kh.count.flown";

        LaunchSequence OpenSequence()
        {
            flightCalls = null;
            try
            {
                var cat = SliceData.Catalog;
                if (cat == null || design == null || design.stages == null || design.stages.Count == 0) return null;
                string mode = EngineerEnabled ? "engineer" : "standard";
                var tl = TimelineGenerator.Generate(cat, design, Kestrel.Core.Timeline.Pad.For(cat, design), new Mission { mode = mode }, 1);
                // The same timeline says when the calls are due, so a color exchange is only offered with room before the next one.
                flightCalls = Kestrel.Core.Flight.Narration.CallSchedule.From(tl);
                return LaunchSequence.Open(tl);
            }
            catch (System.Exception) { return null; }
        }

        void SkipCount()
        {
            if (handoff.Ascending) return;
            if (sequence != null && clamp.Holding(sequence.Time)) return; // the pad is holding an early RELEASE for full thrust
            if (sequence != null && clamp.Open(sequence.Time))
            {
                // RELEASE: graded on the count clock. An early tap waits for full thrust (TickCount releases it).
                clamp.Tap(sequence.Time);
                if (!clamp.ReleaseDue(sequence.Time)) return;
            }
            else if (clamp.Grade == LiftoffGrade.None && !clamp.Offered) clampSkipped = true;
            handoff.Skip(TryAscend, LiveBlockers());
            sequence = handoff.Sequence;
            counting = handoff.Counting;
            NoteAscentError();
            if (skipCount != null) skipCount.EnableInClassList("hidden", handoff.Ascending);
        }

        /// <summary>
        /// Start the sim, then the HUD. False or a throw leaves the handoff short of ascent so the next frame tries again.
        /// The old path cleared the count before <see cref="FlightDriver.Launch"/> and never came back, which froze T+0:00.
        /// </summary>
        bool TryAscend()
        {
            if (flight == null || design == null) return false;
            flight.enabled = true;
            bool engineer = EngineerEnabled;
            try
            {
                if (Kestrel.Core.Features.ExperienceSettings.IsEngineer(PlayerPrefs.HasKey, k => PlayerPrefs.GetInt(k, 0))) engineer = true;
            }
            catch (System.Exception e) { Debug.LogWarning("[Ascent] engineer pref: " + e.Message); }
            if (flight.Sim != null && flight.Running)
            {
                PresentAscent(engineer);
                return flight.Sim != null;
            }
            bool reduced = false;
            try { reduced = hangarCam != null && hangarCam.ReduceMotion; }
            catch (System.Exception) { reduced = false; }
            AscentHook hook = null;
            var doc = session != null ? session.Design : null;
            try { PostFlightSource.Arm(SliceData.Catalog, design, doc, engineer, starterMode, starterRocket != null ? starterRocket.CanFix : (System.Func<string, bool>)null); }
            catch (System.Exception e) { Debug.LogWarning("[Ascent] " + e.Message); }
            try { hook = AscentFlight.Prepare(SliceData.Catalog, design, doc, engineer, reduced); }
            catch (System.Exception e) { Debug.LogWarning("[Ascent] " + e.Message); }
            flight.Calls = flightCalls;
            flight.Launch(design, hook);
            if (flight.Sim == null) return false;
            try
            {
                clamp.NoteLiftoff(clampSkipped);
                if (flight.Decisions != null) flight.Decisions.NoteLiftoff(clamp.Grade, clamp.Offered);
                liftoffToast = SkillToastText.Liftoff(clamp.Grade, clamp.AfterFullS);
                if (clamp.Touched) FlightVoice.Cue(liftoffToast.Title.ToLowerInvariant());
            }
            catch (System.Exception e) { Debug.LogWarning("[Count] clamp: " + e.Message); }
            PresentAscent(engineer);
            return flight.Sim != null;
        }

        void PresentAscent(bool engineer)
        {
            try
            {
                counting = false;
                if (skipCount != null) skipCount.AddToClassList("hidden");
                if (juice != null) juice.Reset();
                if (ascentHud == null) ascentHud = new AscentHud();
                ascentHud.BoosterSkip = () => recovery != null && recovery.SkipToLandingBurn();
                ascentHud.BoosterFins = dir => recovery != null && recovery.TrimFins(dir);
                ascentHud.Open(hud, UnitsPerPoint());
                ascentHud.Present(flight);
                bool reduced = hangarCam != null && hangarCam.ReduceMotion;
                staging?.Arm(flight, reduced);
                // #395: pass the banner height so the staging callout sits below the banner.
                staging?.Layout(UnitsPerPoint(), ascentHud != null ? ascentHud.BannerRowPt : 0f);
                failureShow?.Arm(flight, reduced);
                failureShow?.Layout(UnitsPerPoint());
                recovery?.Arm(flight, staging, SliceData.Catalog, design, engineer, reduced);
                recovery?.Layout(UnitsPerPoint());
            }
            catch (System.Exception e) { Debug.LogException(e); }
        }

        void NoteAscentError()
        {
            if (ascentErrorLogged || handoff.LastError == null) return;
            ascentErrorLogged = true;
            Debug.LogException(handoff.LastError);
        }

        void HandleReportedFix(FixField link)
        {
            if (this == null) { FixField.OnApply -= HandleReportedFix; return; } // a destroyed app never routes
            if (link == null || !isActiveAndEnabled) return;
            landing.Arm(Time.unscaledTime);
            try
            {
                // Starter has no tabs to jump to: back on the pad, the four knobs are the fix.
                if (starterMode) { ReturnToPad(); return; }
                ReturnToPad();
                ShowDesigner(true);
                designer?.ApplyReportedFix(link.Kind, link.Tab);
                if (rocketDirty) BuildRocket();
                if (hangarCam != null) { hangarCam.enabled = true; hangarCam.Reframe(); }
                ApplyWebDesignFrame();
            }
            catch (System.Exception e)
            {
                Debug.LogException(e);
                ForceDesigner("fix it threw");
            }
        }

        void BackToDesign()
        {
            landing.Arm(Time.unscaledTime);
            try
            {
                ReturnToPad();
                ApplyValidation();
            }
            catch (System.Exception e)
            {
                Debug.LogException(e);
                ForceDesigner("back to designer threw");
            }
        }

        /// <summary>Fix it / Back to designer must always land in the designer (UX fun review 2026-11-03 #1).</summary>
        readonly Kestrel.Core.Flight.DesignerLanding landing = new Kestrel.Core.Flight.DesignerLanding();

        /// <summary>Times the fallback fired this session; PlayMode tests assert the normal route never needs it.</summary>
        public int ForcedDesignerLandings { get; private set; }

        bool DesignerOnScreen => designPanel != null && !designPanel.ClassListContains("hidden");

        void TickReportFailsafe()
        {
            if (flight == null) return;
            flight.EnsureReportReady(Time.unscaledTime);
            bool reported = ui != null && ui.Q(ReportView.RootName) != null;
            bool over = flight.Result != null || (flight.Sim != null && flight.Sim.Done);
            reportWatchdog.TryRelease(over, RecoveryLog.Active, reported, Time.unscaledTime);
            if (flight.Coasting) flight.EnsureReportReady(Time.unscaledTime);
        }

        /// <summary>Present a frame outside the live flight picture. <paramref name="paused"/> keeps a planned
        /// landing waiting for Resume; otherwise nobody can watch it, so it is settled.</summary>
        void PresentRecoveryIfAscentOver(bool paused = false)
        {
            if (ReportWatchdog.BlockRecoveryPresent) return;
            if (recovery != null && flight != null && flight.Result != null && !flight.Running)
                recovery.Present(0f, paused);
        }

        void CheckDesignerLanding()
        {
            if (!landing.Armed) return;
            bool report = ui != null && ui.Q(ReportView.RootName) != null;
            if (landing.Check(Time.unscaledTime, DesignerOnScreen, report, FlightHudVisible))
                ForceDesigner("no designer " + Kestrel.Core.Flight.DesignerLanding.GraceSeconds + " s after the route");
        }

        /// <summary>Last-resort landing: every step on its own so one broken piece cannot strand the player on an empty
        /// sky. Never launches, never charges, never re-opens a card.</summary>
        void ForceDesigner(string why)
        {
            ForcedDesignerLandings++;
            landing.Clear();
            Debug.LogWarning("[Hangar] forced the designer: " + why);
            void Step(System.Action a) { try { a(); } catch (System.Exception e) { Debug.LogException(e); } }
            Step(() => ReportCardChrome.Dismiss(ui));
            Step(() => SetFlightPaused(false));
            Step(() => { if (flight != null) flight.enabled = false; });
            Step(() => { var host = rocketGO != null ? rocketGO.GetComponent<Kestrel.Game.Failure.FailureHost>() : null; if (host != null) host.ResetFlight(); });
            Step(() => { if (hud != null) hud.AddToClassList("hidden"); });
            Step(() => { if (designPanel != null) designPanel.RemoveFromClassList("hidden"); });
            Step(() => { if (homeButton != null) homeButton.RemoveFromClassList("hidden"); });
            Step(() => FlightEntry.Release(ui));
            Step(() => ShowFlightPicture(false));
            Step(() => { if (cam != null) { cam.ResetProjectionMatrix(); cam.fieldOfView = FlightJuice.BaseFov; } });
            Step(() => { if (hangarCam != null) { hangarCam.enabled = true; hangarCam.Reframe(); } });
            Step(() => ApplyStarterMode());
            Step(() => { if (!starterMode) ShowDesigner(true); });
        }

        /// <summary>
        /// Leave the chase camera and put the rocket back on the pad.
        /// Fix it used to unhide the sheet while the camera was still looking at empty sky.
        /// </summary>
        void ReturnToPad()
        {
            ClearFlight();
            Kestrel.Game.Audio.MusicPlayer.Instance?.Select(false);
            FlightEntry.Release(ui);
            if (hud != null) hud.AddToClassList("hidden");
            if (designPanel != null) designPanel.RemoveFromClassList("hidden");
            if (homeButton != null) homeButton.RemoveFromClassList("hidden");
            ShowFlightPicture(false);
            if (designer != null) designer.SetOpen(designer.Open);
            if (hangarCam != null) hangarCam.enabled = true;
            if (session != null && rocketView != null) rocketView.SetSelected(session.Selected, true);
            BuildRocket();
            if (hangarCam != null) hangarCam.Reframe();
            ApplyStarterMode();
        }

        /// <summary>Hangar per-frame work: a rate-limited rocket rebuild while a stepper is held.</summary>
        void Update()
        {
            TickWebScale();
            WatchFlags();
            bool claimed = Kestrel.Game.Shell.MenuBack.Claimed;
            Kestrel.Game.Shell.MenuBack.Claimed = false;
            if (!claimed && ReportCardChrome.ConsumeKey(ui)) return;
            if (hud != null && !hud.ClassListContains("hidden")) { chrome?.TickInput(); return; }
            designer?.TickReference();
            if (starterMode && starter != null && starter.Visible) starter.TickPrediction();
            if (rocketDirty && Time.unscaledTime - lastRocketBuild >= RebuildEverySeconds) BuildRocket();
            FlushAnnouncement();
        }

        /// <summary>Longest a held stepper waits for the 3D rocket to catch up (the readout updates every tick).</summary>
        public const float RebuildEverySeconds = 0.12f;

        void LateUpdate()
        {
            if (padLights != null && flight != null) padLights.SetPlume((float)flight.ThrustFraction, (float)flight.Altitude);
            bool flightView = !(hangarCam != null && hangarCam.enabled) && !(starterCam != null && starterCam.enabled);
            if (Kestrel.Kit.FilmicLook.InFlight != flightView)
            {
                Kestrel.Kit.FilmicLook.InFlight = flightView;
                if (sky != null) sky.Refresh();
            }
            if (ground != null) GroundFog.GroundY = ground.position.y;
            if (greebles != null) greebles.KeptBase = staging != null ? staging.KeptBase : 0f;
            if (sky != null && flight != null)
            {
                // The sky is graded for where the camera is: the booster's altitude while it is followed down, else the ascent's.
                double viewAlt = recovery != null && !flight.BurnPlaying ? recovery.ViewAltitude : double.NaN;
                sky.SetAltitude(double.IsNaN(viewAlt) ? flight.Altitude : viewAlt);
            }
            if (explodedView != null && hangarCam != null && hangarCam.enabled)
            {
                SetAssembledDrawn(!explodedView.IsExploded && explodedView.Shown <= 0.001f);
                ApplyTankCutaway();
            }
            if (birds != null) birds.TrackFlight = hud != null && !hud.ClassListContains("hidden");
            if (ui != null && ui.Q(ReportView.RootName) != null)
            {
                // Report owns Escape via ReportCardChrome.Escape; do not open pause over the card.
                Kestrel.Game.Shell.MenuBack.FlightEscape = null;
                handoff.Finish();
            }
            CheckDesignerLanding();
            TickReportFailsafe();
            TickFlightUiWatchdog();
            if (chrome != null && chrome.Paused)
            {
                // Pause must not stop BoosterLanding.Conclude: after insertion the report waits on
                // RecoveryLog.Active, and Present is the only place that Settles it (KH-3 freeze).
                PresentRecoveryIfAscentOver(true);
                return;
            }
            // Capture tests pump Advance + recovery.Present at a fixed dt. Don't also tick them
            // from wall-clock here (that would double-step). Still run the report failsafe and
            // Conclude once Result is in (unless a test is holding Present to reproduce the freeze).
            if (flight != null && flight.CaptureClock)
            {
                PresentRecoveryIfAscentOver();
                return;
            }
            bool inFlight = hud != null && !hud.ClassListContains("hidden");
            if (!handoff.Closed && !handoff.Ascending && (counting || (inFlight && (sequence != null || handoff.StartAttempts > 0))))
            {
                TickCount();
                if (!handoff.Ascending)
                {
                    // The count is live camera time too: the saved view, the picker, drag and Follow all
                    // act on the pad before T-0 (the live build left the camera frozen, so Follow did nothing).
                    try { StepFlightCamera(FlightJuice.BaseFov, 0.0); }
                    catch (System.Exception e) { Debug.LogException(e); }
                    return;
                }
            }
            if (flight != null && flight.Running && tower != null)
            {
                var pad = tower.Find("Pad");
                var renderer = pad != null ? pad.GetComponent<Kestrel.Pad.PadRenderer>() : null;
                if (renderer != null) renderer.AdvanceTo(flight.SimTime);
            }
            if (flight == null || flight.Sim == null || hud.ClassListContains("hidden"))
            {
                // HUD folded or hidden used to skip Conclude, leaving a sky / lone stage / no card
                // (Trevor, TestFlight 218/219). The failsafe and a post-ascent Present still run.
                PresentRecoveryIfAscentOver();
                return;
            }
            PaintAscentReadout();
            try
            {
            // Chase camera, in floating-origin space (vehicle stays near the origin).
            // Smooth the offset from the vehicle, not the absolute position: the vehicle teleports on every
            // floating-origin rebase and moves ~800 m/s at max-Q (see ChaseCamera).
            bool reduced = hangarCam != null && hangarCam.ReduceMotion;
            if (juice != null) juice.Present(flight, rocketHeight, reduced, Time.deltaTime);
            StepFlightCamera(juice != null ? juice.Fov : FlightJuice.BaseFov, flight.Altitude, juice);
            if (flight.Plume != null) flight.Plume.SetHeightAboveDeck((float)flight.Altitude);
            staging?.Present();
            if (recovery != null && flight != null && flight.SkipAdvancedSimS > 0)
            {
                // Skip to next stage (#78): the booster advances by the sim-seconds the ascent just skipped, in
                // lockstep; when it enters its next burn phase (or touches down), the ascent skip stops there — the
                // first event on either timeline wins.
                var reached = recovery.SkipAdvance(flight.SkipAdvancedSimS);
                if (reached != StageSkipTarget.None) flight.HaltSkip(reached);
            }
            // Coast warp: boostback and coast keep pace with the warped ascent, so the entry burn (and the
            // camera, which holds the warp at ×1) arrives before the ascent is over.
            if (flight.WarpedAheadSimS > 0) recovery?.CatchUp(flight.WarpedAheadSimS);
            recovery?.Present(Time.unscaledDeltaTime);
            if (recovery != null && ground != null && !flight.BurnPlaying)
                recovery.Aim(cam, ground.position.y, ascentHud != null ? ascentHud.TopCover() : 0f, ascentHud != null ? ascentHud.BottomCover() : 0f);
            failureShow?.Present(hangarCam != null && hangarCam.ReduceMotion);
            ShowFlightPicture();
            RefreshWebcast(flight.SimTime, true);
            // Booster follow: the HUD reads the stage the camera is on (polled, like recovery.Aim above).
            bool onBooster = recovery != null && recovery.SteerCamera && !flight.BurnPlaying;
            flight.CameraOnBooster = onBooster; // PR5: coast warp holds ×1 while the camera follows the booster...
            flight.BoosterWarp = onBooster ? recovery.BoosterWarpFactor : 0; // ...unless the booster's own warp runs: both keep one pace
            // Narrator Voice (#436): a non-interruptible line holds ×1; the picker sees the warp's lead.
            var voice = flight.GetComponent<Kestrel.Game.Audio.NarrationPlayer>();
            if (voice != null)
            {
                flight.NarrationBusy = voice.HoldsWarp;
                voice.UseWarp(flight.Running ? flight.SecondsToNext : double.PositiveInfinity, flight.Warp, !flight.WarpOff);
            }
            ascentHud?.SetBooster(onBooster ? recovery.HudReadout : (BoosterHudReadout?)null);
            ascentHud?.SetBoosterDock(onBooster && recovery.RailPlan != null ? recovery.Dock : (BoosterDock?)null, onBooster ? recovery.RailPlan : null);
            ApplyHudFocus(BoosterHud.Focus(onBooster));
            ascentHud?.Present(flight);
            }
            catch (System.Exception e) { Debug.LogException(e); }
        }

        /// <summary>
        /// The upper stage's own header chrome (the S3 stage chip, BACK TO DESIGN) hides while the HUD reads the
        /// booster and comes back with the ascent focus. Visibility, not display, so the header and dock never move;
        /// the "hidden" class still decides whether BACK TO DESIGN is shown at all.
        /// </summary>
        void ApplyHudFocus(FlightHudFocus focus)
        {
            bool ascent = BoosterHud.ShowsAscentChrome(focus);
            if (hStage != null)
            {
                if (ascent) hStage.style.visibility = StyleKeyword.Null;
                else hStage.style.visibility = Visibility.Hidden;
            }
            if (again != null)
            {
                // #431 climax: during the time-warped coast (and the transfer burn, #591) the report is on its way and any
                // tap skips the coast, so the exit stays off the climax frame (climax-apogee.png).
                bool coasting = flight != null && (flight.Coasting || flight.BurnPlaying);
                if (ascent && !coasting) again.style.visibility = StyleKeyword.Null;
                else again.style.visibility = Visibility.Hidden;
                // Out of the flow too while coasting, and the MECO line with it (the Apogee! / Orbit! banner is the
                // call): on a short panel they held the tools row up into the coast band (FrameTheCoast).
                if (coasting) again.style.display = DisplayStyle.None;
                else again.style.display = StyleKeyword.Null;
            }
            if (hMsg != null)
            {
                if (flight != null && flight.Coasting) hMsg.style.display = DisplayStyle.None;
                else hMsg.style.display = StyleKeyword.Null;
            }
        }

        void PaintAscentReadout()
        {
            if (hT != null)
            {
                // Playtest build 66: this read flight.SimTime only, the ascent sim's clock, which stops at insertion, so it sat
                // at T+ 323.0 for the whole booster return. It reads the mission time of the stage the HUD shows now
                // (MissionClock): the booster's (separation + its own clock, the time its callouts quote) in booster focus.
                bool boosterFocus = recovery != null && recovery.SteerCamera && !flight.BurnPlaying;
                bool ascentOver = flight.Result != null && !flight.Running && !flight.Coasting;
                double sepT = recovery != null ? recovery.SeparatedAt : double.NaN;
                double boosterT = recovery != null ? recovery.BoosterT : double.NaN;
                hT.text = MissionClock.Text(MissionClock.Shown(BoosterHud.Focus(boosterFocus), flight.SimTime, ascentOver, sepT, boosterT));
                FlightWarpChip.Show(hWarp, hT, boosterFocus ? recovery.WarpShown : flight.Warp, UnitsPerPoint());
                DressClock(hT);
            }
            if (hStage != null) hStage.text = $"S{flight.Sim.StageIdx + 1}";
            if (hAlt != null) hAlt.text = $"ALT {flight.Altitude / 1000:F1} km";
            if (hVel != null) hVel.text = $"VEL {flight.Speed:N0} m/s";
            if (hMach != null) hMach.text = $"MACH {flight.Mach:F2}";
            if (hQ != null) hQ.text = $"Q {flight.DynPressure / 1000:F1} kPa";
            if (juice != null && hQ != null)
            {
                hQ.EnableInClassList("q-hot", juice.Call == "MAX-Q");
                hQ.EnableInClassList("q-crit", juice.Call == "AIRFRAME" || juice.Band == "critical" || juice.Band == "lost");
            }
            if (hThr != null) hThr.text = $"THR {flight.ThrustFraction * 100:F0}%";
            if (hDr != null) hDr.text = $"DR {flight.Downrange / 1000:F1} km";
            if (flight.Lost) { if (hMsg != null) hMsg.text = "Vehicle lost"; }
            else if (!flight.Running && !flight.Meco && flight.Sim.Done)
            {
                if (hMsg != null) hMsg.text = "Flight ended before MECO";
            }
            // The transfer / departure burn plays after Running drops (#591): a stage is still flying until it ends.
            bool ended = flight.Lost || (!flight.Running && flight.Sim.Done && !flight.BurnPlaying);
            again?.EnableInClassList("hidden", !BoosterHud.ShowsBackToDesign(ended, RecoveryLog.Active));
        }

        void TickCount()
        {
            if (handoff.Closed) return;
            if (!handoff.Ascending && counting && sequence != null)
            {
                clamp.Observe(sequence.Time);
                // An early RELEASE was held for full thrust: let go now (the Skip count path).
                if (clamp.ReleaseDue(sequence.Time)) SkipCount();
                else if (clamp.Open(sequence.Time) && !clampSpoken) { clampSpoken = true; FlightVoice.Cue(ClampRelease.Spoken); }
            }
            double dt = HoldCountForCapture ? 0 : LiftoffHandoff.FrameDt(UnityEngine.Time.deltaTime, UnityEngine.Time.unscaledDeltaTime);
            handoff.Tick(dt, TryAscend, LiveBlockers());
            sequence = handoff.Sequence;
            counting = handoff.Counting;
            NoteAscentError();
            if (skipCount != null) skipCount.EnableInClassList("hidden", handoff.Ascending);
            if (handoff.Ascending) UndressCount();
            if (handoff.Ascending || sequence == null) return;
            if (skipCount != null)
            {
                bool release = clamp.Open(sequence.Time) || clamp.Holding(sequence.Time);
                string want = release ? ClampRelease.ReleaseLabel : CountdownStack.SkipText;
                if (skipCount.text != want)
                {
                    skipCount.text = want;
                    skipCount.tooltip = release
                        ? "Release the clamps. Tap at full thrust; before it the pad holds you until thrust is up."
                        : "Skip the rest of the count.";
                }
            }
            var pad = tower != null ? tower.Find("Pad") : null;
            var renderer = pad != null ? pad.GetComponent<Kestrel.Pad.PadRenderer>() : null;
            if (renderer != null) renderer.AdvanceTo(TimelineClock.RealSeconds(sequence.Time, sequence.Mode));
            if (hT != null)
            {
                hT.text = sequence.Clock;
                DressClock(hT);
            }
            if (hStage != null)
            {
                hStage.text = CountdownStack.TagText;
                CountdownChrome.DressTag(hStage, UnitsPerPoint());
                countTagDressed = true;
            }
            HideCountGrid();
            RefreshWebcast(sequence.Time, false);
            if (counting) CountVoice()?.CountTick(sequence.Time, sequence.Fired, GuideSpeaking(), sequence.Held);
        }

        static bool GuideSpeaking()
        {
            var box = UnityEngine.Object.FindAnyObjectByType<Kestrel.Game.Guide.GuideBoxDriver>();
            return box != null && box.Stage != null && box.Stage.Count > 0;
        }

        Kestrel.Game.Audio.NarrationPlayer CountVoice() => flight != null ? flight.GetComponent<Kestrel.Game.Audio.NarrationPlayer>() : null;

        // Pad and tank-press calls belong to the count: they get the design's facts and timeline when it opens.
        void BeginCountNarration()
        {
            var voice = CountVoice();
            if (voice == null || !counting || sequence == null) return;
            try
            {
                var mission = AscentFlight.CurrentMission();
                voice.BeginCount(Kestrel.Core.Flight.Narration.NarrationFacts.From(design, null).With("mission", Kestrel.Core.Flight.TestFlight.NarrationMission(mission != null ? mission.Id : null)), flightCalls);
                voice.CountTick(sequence.Time, sequence.Fired, GuideSpeaking(), sequence.Held);
            }
            catch (System.Exception e) { Debug.LogWarning("[Count] narration: " + e.Message); }
        }

        bool countTagDressed;

        /// <summary>Liftoff: the count card and the COUNT tag go back to the Slice.uxml tree before AscentHud adopts it.</summary>
        void UndressCount()
        {
            var cast = hVerdict != null ? hVerdict.parent : null;
            if (CountdownChrome.Dressed(hud != null ? hud.Q("webcast") : cast))
                CountdownChrome.Undress(hud.Q("webcast"), hVerdict, hPulse, hCallout, skipCount);
            if (countTagDressed) { CountdownChrome.UndressTag(hStage); countTagDressed = false; }
        }

        /// <summary>The count card's outer width (pt): the HUD's content box, as laid out.</summary>
        float CountCardWidthPt(float upp)
        {
            var host = hud != null ? hud.Q("webcast")?.parent : null;
            float w = host != null ? host.contentRect.width : float.NaN;
            if (float.IsNaN(w) || w < 8f) w = ui != null ? ui.layout.width - 2f * FlightHudLayout.SideMarginPt * upp : float.NaN;
            return float.IsNaN(w) || w < 8f ? 375f - 2f * FlightHudLayout.SideMarginPt : w / upp;
        }

        void HideCountGrid()
        {
            var grid = hud != null ? hud.Q("hud-grid") : null;
            if (grid != null) grid.style.display = DisplayStyle.None;
        }

        /// <summary>Live device gates. The handoff reads them and does not wait.</summary>
        LiftoffBlockers LiveBlockers()
        {
            var gates = new LiftoffBlockers
            {
                AudioDeviceReady = false,
                ClipLoadFinished = false,
                VoiceGateOpen = false,
                GuideLineHolding = true,
            };
            try
            {
                gates.AudioDeviceReady = AudioSettings.outputSampleRate > 0;
                var clip = UnityEngine.Object.FindAnyObjectByType<Kestrel.Game.Guide.GuideClipPlayer>();
                gates.ClipLoadFinished = clip == null || !clip.IsLoading;
                gates.VoiceGateOpen = Kestrel.Core.Guide.GuideClipPack.AllowsVoice(true);
                var box = UnityEngine.Object.FindAnyObjectByType<Kestrel.Game.Guide.GuideBoxDriver>();
                gates.GuideLineHolding = box != null && box.Stage != null && box.Stage.Count > 0;
            }
            catch (System.Exception e) { Debug.LogWarning("[Count] gates: " + e.Message); }
            return gates;
        }

        string verdictKey;

        void RefreshWebcast(double time, bool flying)
        {
            if (hVerdict == null) return;
            double alt = flying && flight != null ? flight.Altitude : 0;
            double spd = flying && flight != null ? flight.Speed : 0;
            double q = flying && flight != null ? flight.DynPressure : 0;
            // DECISIONS #90: the in-flight "short" cue reads the live spare, held below zero for 3 s.
            bool shortOnSpeed = false;
            bool? spareOk = null;
            if (flying && flight != null && flight.Sim != null && liveSpare != null)
            {
                double spareNow = liveSpare.Spare(flight.Sim);
                shortOnSpeed = liveSpare.Short(flight.Sim.T, spareNow);
                if (!double.IsNaN(spareNow)) spareOk = spareNow >= 0;
            }
            // DECISIONS #83: the count line and in-flight "short" cue follow the predictor's verdict for this design.
            var countVerdict = verdictKey != null ? FlightVerdict.Recall(verdictKey) : null;
            var pulse = flying && flight != null && flight.Coasting
                ? WebcastBoard.Coast(flight.Coast)
                : flying && flight != null && flight.Lost
                ? WebcastBoard.Lost(flight.Result.failure.kind, alt)
                : WebcastBoard.Pulse(flying, alt, spd, requiredMps, spareMps, q, QLimitKpa(flying), orbitLabel, hopGoalM, countVerdict, shortOnSpeed);
            hVerdict.text = pulse.Verdict;
            if (ascentHud != null) ascentHud.OnTrack = pulse.Verdict == WebcastBoard.VerdictOnTrack;
            hPulse.text = pulse.Detail;
            string skillLine = null;
            // B01 mission-status calls hear the board verdict (pulse.Verdict), only while the ascent itself flies.
            // The LIFTOFF banner below is a one-second visual overlay and is not a board verdict.
            if (flying && flight != null && flight.Sim != null && flight.Running && !flight.Coasting && !flight.Lost)
            {
                try { CountVoice()?.OnVerdict(pulse.Verdict, q, flight.Sim.Thrusting, spareOk); }
                catch (System.Exception e) { Debug.LogWarning("[Flight] status narration: " + e.Message); }
            }
            // Pad clear owns the banner for FlightPresenter.LiftoffHoldSec so the first second of flight
            // reads as a product beat (the $0.99 / five-star bar), not a quiet "Climbing" pill.
            // Coast climax (Apogee!/Orbit!) and Lost always win — never paint LIFTOFF over them.
            if (flying && flight != null && !flight.Coasting && !flight.Lost
                && juice != null && juice.Call == "LIFTOFF")
            {
                hVerdict.text = "LIFTOFF";
                // Fun pass: the RELEASE grade rides on the LIFTOFF banner's line.
                if (hPulse != null) hPulse.text = liftoffToast.Empty ? "Clear of the tower" : liftoffToast.Title + " Clear of the tower.";
                if (!liftoffToast.Empty) skillLine = liftoffToast.Title + " " + liftoffToast.Detail;
            }
            // Flight moments (fun review 2026-12): Mach 1, max-Q (CLOSE CALL near the airframe limit) and the Kármán
            // line take the banner the same way, after LIFTOFF and never over the coast climax, a loss or an alarm.
            else if (flying && flight != null && !flight.Coasting && !flight.Lost && juice != null
                && juice.Moment.Kind != Kestrel.Core.Feel.FlightMomentKind.None && juice.Call != "AIRFRAME"
                && (pulse.Verdict == null || pulse.Verdict.IndexOf("lost", System.StringComparison.OrdinalIgnoreCase) < 0))
            {
                hVerdict.text = juice.Moment.Title;
                if (hPulse != null) hPulse.text = juice.Moment.Detail;
            }
            // Fun pass: a STAGE or max-Q grade takes the banner for a moment (what you did and how close it was). After
            // LIFTOFF, over a flight moment, never over the coast climax, a loss, an alarm or the departure burn.
            if (flying && flight != null && flight.Decisions != null)
            {
                double wallNow = UnityEngine.Time.unscaledTime;
                skillToasts.Watch(flight.Decisions, wallNow);
                if (!flight.Coasting && !flight.Lost && !flight.BurnPlaying && skillToasts.TryCurrent(wallNow, out var toast)
                    && (juice == null || (juice.Call != "LIFTOFF" && juice.Call != "AIRFRAME"))
                    && (pulse.Verdict == null || pulse.Verdict.IndexOf("lost", System.StringComparison.OrdinalIgnoreCase) < 0))
                {
                    hVerdict.text = toast.Title;
                    if (hPulse != null) hPulse.text = toast.Detail;
                    skillLine = toast.Detail;
                }
            }
            // In flight the stages card shows only the banner (AscentHud hides h-pulse there: the card has no room for
            // a sentence), so the grade's detail (timing, tip) goes on the dock's medal line, which is always on screen.
            if (ascentHud != null) ascentHud.SkillLine = flying ? skillLine : null;
            // The transfer / departure burn owns the banner: the burn's name, then the cutoff call. AscentHud shows the
            // live counter in its dock; h-pulse carries it where the stages card does not hide it.
            if (flying && flight != null && flight.BurnPlaying)
            {
                hVerdict.text = flight.Departure.Title;
                if (hPulse != null) hPulse.text = flight.Departure.Detail;
            }
            if (!flying && handoff != null && !handoff.Ascending)
            {
                RefreshCountCard();
                return;
            }
            UndressCount();
            var cast = hVerdict.parent;
            if (cast != null) cast.style.backgroundColor = new Color(0f, 0f, 0f, 0f);
            bool alarm = pulse.Verdict != null && pulse.Verdict.IndexOf("lost", System.StringComparison.OrdinalIgnoreCase) >= 0;
            FlightDusk.Banner(hVerdict, UnitsPerPoint(), alarm);
            if (hPulse != null)
            {
                hPulse.style.display = string.IsNullOrEmpty(hPulse.text) ? DisplayStyle.None : DisplayStyle.Flex;
                FlightDusk.Sentence(hPulse, UnitsPerPoint());
            }
            // Trevor: the raw event-id chips (tl.*.short) do not belong on the flight screen.
            if (seqRow != null)
            {
                seqRow.Clear();
                seqRow.style.display = DisplayStyle.None;
            }
            if (hCallout == null) return;
            string line = "";
            // DECISIONS #89: the max-Q beat (the design's own throttle law starting and ending) outranks the generic
            // q line, never an airframe alarm. Null on a design with no max-Q setting.
            string maxQBeat = flight != null && flight.Decisions != null ? flight.Decisions.MaxQBeatText : null;
            if (!string.IsNullOrEmpty(maxQBeat) && !alarm && (juice == null || juice.Call != "AIRFRAME")) line = maxQBeat;
            else if (juice != null && !string.IsNullOrEmpty(juice.Line)) line = juice.Line;
            else if (!flying && sequence != null)
            {
                if (!string.IsNullOrEmpty(sequence.Label) && !Kestrel.Core.PlayerText.Leak(sequence.Label))
                    line = sequence.Label;
                else if (!string.IsNullOrEmpty(sequence.Banner) && !Kestrel.Core.PlayerText.Leak(sequence.Banner))
                    line = sequence.Banner;
            }
            hCallout.text = line;
            if (string.IsNullOrEmpty(hCallout.text)) hCallout.style.display = DisplayStyle.None;
            else
            {
                hCallout.style.display = DisplayStyle.Flex;
                FlightDusk.Callout(hCallout, UnitsPerPoint(), alarm);
            }
        }

        /// <summary>The count: one card (title, the spare line on the card, status pill + Skip count). #332.</summary>
        void RefreshCountCard()
        {
            if (seqRow != null) { seqRow.Clear(); seqRow.style.display = DisplayStyle.None; }
            string line = "";
            string clampLine = sequence != null ? clamp.Line(sequence.Time) : "";
            if (!string.IsNullOrEmpty(clampLine)) line = clampLine;
            else if (juice != null && !string.IsNullOrEmpty(juice.Line)) line = juice.Line;
            else if (sequence != null)
            {
                if (!string.IsNullOrEmpty(sequence.Label) && !Kestrel.Core.PlayerText.Leak(sequence.Label)) line = sequence.Label;
                else if (!string.IsNullOrEmpty(sequence.Banner) && !Kestrel.Core.PlayerText.Leak(sequence.Banner)) line = sequence.Banner;
            }
            if (hCallout != null)
            {
                hCallout.text = line;
                hCallout.style.display = string.IsNullOrEmpty(line) ? DisplayStyle.None : DisplayStyle.Flex;
            }
            float upp = UnitsPerPoint();
            var cast = hud != null ? hud.Q("webcast") : hVerdict.parent;
            bool skipShown = skipCount != null && !skipCount.ClassListContains("hidden");
            CountdownChrome.Dress(cast, hVerdict, hPulse, hCallout, skipCount, upp, CountCardWidthPt(upp), skipShown);
        }

        /// <summary>The clock's .hud-big face in panel units (Slice.uss); on a scaled-up iPad panel the header clock keeps at least this.</summary>
        const float RestingClockUnits = 56f;

        void DressClock(Label clock)
        {
            if (clock == null) return;
            float upp = UnitsPerPoint();
            var row = clock.parent;
            if (clock.resolvedStyle.position != Position.Absolute && row != null && row.contentRect.width > 8f)
            {
                // Portrait header: size from the row (FlightHudLayout.HeaderClockFontPt), not the content-sized label,
                // or the face chases its own box down to the floor (tiny iPad clock, #381).
                float sib = 0f;
                foreach (var c in row.Children())
                {
                    if (c == clock || c.resolvedStyle.display == DisplayStyle.None || c.resolvedStyle.position == Position.Absolute) continue;
                    float cw = c.layout.width;
                    if (!float.IsNaN(cw)) sib += cw + c.resolvedStyle.marginLeft + c.resolvedStyle.marginRight;
                }
                FlightDusk.Clock(clock, upp, FlightHudLayout.HeaderClockFontPt(row.contentRect.width / upp, sib / upp, RestingClockUnits / upp));
                return;
            }
            float w = clock.resolvedStyle.width;
            float h = clock.resolvedStyle.height;
            if (float.IsNaN(w) || w < 8f)
            {
                float panel = ui != null ? ui.layout.width : 0f;
                w = panel > 8f ? panel * 0.55f : 160f * upp;
            }
            if (float.IsNaN(h) || h < 8f) h = FlightHudLayout.HeaderPt * upp;
            // Portrait: the warp chip sits out of flow past the content-sized clock (FlightWarpChip), so the face is not cut for it.
            FlightDusk.Clock(clock, upp, FlightHudLayout.ClockFontPt(w / upp, h / upp));
        }

        async void OnMeco(FlightDriver f)
        {
            if (submitted) return; submitted = true;
            hMsg.text = $"MECO  ·  {f.Altitude / 1000:F1} km  ·  {f.Speed:N0} m/s";
            // A test flight is not a scored flight (DECISIONS #102): nothing leaves the device.
            if (GameSession.IsTestFlight) return;
            bool ok = await GameCenterBridge.TrySubmitScore(GameCenterBridge.MecoAltitudeBoard, (long)System.Math.Round(f.Altitude));
            hMsg.text += ok ? "\nScore sent to Game Center" : "";
        }

        sealed class BirdTrack : BirdFlockView.FlightDriverSource
        {
            readonly FlightDriver flight;
            public BirdTrack(FlightDriver flight) { this.flight = flight; }
            public double Downrange => flight != null ? flight.Downrange : 0;
            public double Altitude => flight != null ? flight.Altitude : 0;
            public double OriginX => flight != null ? flight.OriginX : 0;
            public double OriginY => flight != null ? flight.OriginY : 0;
        }
    }
}
