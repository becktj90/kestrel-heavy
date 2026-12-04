// UI Toolkit layer for the dusk Home screen. It sits over the live 3D hangar scene. The overlay paints the
// sky, ridges and hero rocket, and replaces the 3D title, launch bar and glass rows. Glass is a baked
// translucent fill (no realtime blur). Static classes + USS.
// Motion follows motion-spec.md where cheap: staggered intro by class toggle + USS transition, :active press,
// :focus ring. Reduce Motion: no intro, no transitions (root gets kh-mm-reduce).
using System;
using System.Linq;
using Kestrel.Core.Features;
using Kestrel.Core.Flight;
using Kestrel.Core.Save;
using Kestrel.Core.Ui;
using Kestrel.Game.Audio;
using Kestrel.Game.Guide;
using UnityEngine;
using UnityEngine.UIElements;

namespace Kestrel.Game.Shell
{
    public static class MainMenuOverlay
    {
        public const string RootName = UiIds.ScreenHome;

        /// <summary>True once a Home intro has played this session. Tests reset it.</summary>
        public static bool IntroPlayed;
        /// <summary>Zero-duration intro (USS): the controls are shown on the first frame.</summary>
        public const string InstantClass = "kh-mm-instant";

        /// <summary>
        /// EditMode seam. Null follows <see cref="WebLayoutMode.UseWide(float, float)"/> (phone column
        /// in the editor and on iOS). True lays the landscape web frames out using the panel size, so a
        /// device test can exercise wide Home without a WebGL player.
        /// </summary>
        public static bool? ForceWide;

        /// <summary>Home record opens the patch collection. Null shows a short note instead.</summary>
        public static Action OpenPatches;

        /// <summary>Codex tile opens the reader. Null shows "Coming soon."</summary>
        public static Action OpenCodex;

        /// <summary>Settings → Restart career (after confirm). Host wipes the save and refreshes Home.</summary>
        public static Action RestartCareer;

        /// <summary>Builds the overlay. <paramref name="safe"/> holds the controls (safe-area inset);
        /// <paramref name="full"/> holds the full-bleed bars and grain. Returns the root parented in <paramref name="safe"/>.</summary>
        public static VisualElement Build(VisualElement full, VisualElement safe, Action launch, Action design, Action missions, bool reduceMotion, string missionLine = null, Action testFlight = null)
        {
            MainMenuLayout.HeroLift = 0f;
            var root = new VisualElement { name = RootName, pickingMode = PickingMode.Ignore };
            root.AddToClassList("kh-mm");
            // Fill the host even when the stylesheet has not applied yet (device, or a panel test).
            root.style.position = Position.Absolute;
            root.style.left = 0;
            root.style.right = 0;
            root.style.top = 0;
            root.style.bottom = 0;
            root.style.flexDirection = FlexDirection.Column;
            if (reduceMotion)
            {
                root.AddToClassList("kh-mm-reduce");
                // The gear lives on the shell, outside screen-home, so the zero-duration rule has to see the class there too.
                if (full != null) full.AddToClassList("kh-mm-reduce");
            }

            // Full-bleed dusk, then a light grain. Reel bars stay in the tree for the mix tests; USS hides them.
            var dusk = new HomeDuskBackdrop();
            var grain = new VisualElement { name = "mm-grain", pickingMode = PickingMode.Ignore };
            grain.AddToClassList("kh-mm-full"); grain.AddToClassList("kh-home-grain");
            grain.style.backgroundImage = new StyleBackground(HomeBackdrop.GrainTexture());
            grain.style.backgroundRepeat = new BackgroundRepeat(Repeat.Repeat, Repeat.Repeat);
            grain.style.backgroundSize = new BackgroundSize(new Length(HomeArt.GrainSize), new Length(HomeArt.GrainSize));
            var top = new Reel { name = "mm-bar-top" }; top.AddToClassList("kh-mm-bar"); top.AddToClassList("kh-mm-bar-top");
            var bottom = new Reel { name = "mm-bar-bottom" }; bottom.AddToClassList("kh-mm-bar"); bottom.AddToClassList("kh-mm-bar-bottom");
            var layer = new VisualElement { name = "mm-full", pickingMode = PickingMode.Ignore };
            layer.AddToClassList("kh-mm-full");
            layer.Add(dusk); layer.Add(grain); layer.Add(top); layer.Add(bottom);
            // Behind the safe column. full.Add paints this opaque plate over LAUNCH and the title.
            PlaceSky(full, layer, safe);

            // Title card: eyebrow, gold wordmark with a hard under-shadow, italic HEAVY between brass rules.
            var title = new VisualElement { name = "mm-title", pickingMode = PickingMode.Ignore };
            title.AddToClassList("kh-mm-title-card"); title.AddToClassList("kh-mm-anim");
            var eye = new Label(MainMenuCopy.Eyebrow) { name = "mm-eyebrow", pickingMode = PickingMode.Ignore };
            eye.AddToClassList("kh-mm-eyebrow");
            var word = new VisualElement { pickingMode = PickingMode.Ignore }; word.AddToClassList("kh-mm-word");
            var shadow = new Label(MainMenuCopy.TitleTop) { name = "mm-kestrel-shadow", pickingMode = PickingMode.Ignore };
            shadow.AddToClassList("kh-mm-kestrel"); shadow.AddToClassList("kh-mm-kestrel-shadow");
            var kestrel = new Label(MainMenuCopy.TitleTop) { name = "mm-kestrel", pickingMode = PickingMode.Ignore };
            kestrel.AddToClassList("kh-mm-kestrel");
            word.Add(shadow); word.Add(kestrel);
            var rule = new VisualElement { pickingMode = PickingMode.Ignore }; rule.AddToClassList("kh-mm-rule-row");
            var l = new VisualElement { pickingMode = PickingMode.Ignore }; l.AddToClassList("kh-mm-rule");
            var heavy = new Label(MainMenuCopy.TitleBottom) { name = "mm-heavy", pickingMode = PickingMode.Ignore };
            heavy.AddToClassList("kh-mm-heavy");
            var r = new VisualElement { pickingMode = PickingMode.Ignore }; r.AddToClassList("kh-mm-rule");
            rule.Add(l); rule.Add(heavy); rule.Add(r);
            title.Add(eye); title.Add(word); title.Add(rule);
            root.Add(title);

            var spacer = new VisualElement { pickingMode = PickingMode.Ignore }; spacer.style.flexGrow = 1; root.Add(spacer);

            // Controls: tidy stats, the big LAUNCH, a smaller Design first, then Missions and Codex.
            var stats = StatsStrip(full);
            root.Add(stats);
            // ONE primary CTA (feat(home-simple)): LAUNCH, or CONTINUE once HomeResumeBar hands it the save.
            Button launchKey = null;
            launchKey = LaunchBar(() =>
            {
                var cont = launchKey != null ? (launchKey.userData as CtaState)?.Continue : null;
                if (cont != null) cont();
                else launch?.Invoke();
            }, missionLine);
            launchKey.userData = new CtaState { MissionLine = missionLine };
            root.Add(launchKey);
            var designKey = DesignBar(design);
            root.Add(designKey);
            // Test Flight (DECISIONS #102): a full-width tile under LAUNCH / Design first, over the MISSIONS row. Only
            // built when the game turns it on (HomeFeatures.TestFlightTile), so a Home without it has the old tree.
            if (HomeFeatures.TestFlightTile && testFlight != null) root.Add(Tile(MainMenuCopy.TestFlight, testFlight));
            var grid = new VisualElement { name = "mm-grid", pickingMode = PickingMode.Ignore };
            grid.AddToClassList("kh-mm-grid");
            grid.style.flexShrink = 0;
            foreach (var it in MainMenuCopy.Tiles)
            {
                Action act = null;
                if (it.Id == "missions") act = missions;
                else if (it.Id == "codex") act = () => OpenCodexOrSoon(full);
                grid.Add(Tile(it, act));
            }
            root.Add(grid);
            Gear(full);

            var hint = ThrumStrip(full);
            root.Add(hint);
            ApplyFeatures(root);
            safe.Add(root);
            // Arcade (or Settings) can flip a home.* flag while Home is up: re-apply visibility, and the display
            // change re-runs the geometry pass below, which re-lays the column for the new set.
            var flags = FeatureFlags.Active;
            Action<FeatureFlags> flagsChanged = _ => { ApplyFeatures(root); ApplySettingsFeatures(full); };
            if (flags != null)
            {
                flags.Changed += flagsChanged;
                root.RegisterCallback<DetachFromPanelEvent>(_ => flags.Changed -= flagsChanged);
            }
            MainMenuFonts.Apply(root);

            // Bars follow the safe insets so the hint always sits inside the bottom bar.
            root.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                float h = full.resolvedStyle.height;
                if (h <= 0f) return;
                float w = full.resolvedStyle.width;
                root.EnableInClassList("kh-mm-narrow", MainMenuCopy.IsNarrow(w));
                float topInset = Mathf.Max(0f, safe.worldBound.yMin - full.worldBound.yMin);
                float botInset = Mathf.Max(0f, full.worldBound.yMax - safe.worldBound.yMax);
                ApplyFeatures(root);
                var z = MenuTypeScale.Compute(w, h, topInset, botInset, SideInset(full, root), RecordText(root), MissionLineOf(root),
                    HomeFeatures.Current(), CtaIsContinue(root));
                WriteCta(root, z.CtaLabel, z.CtaCaption);
                TraceTitle("geometry in", root);
                ApplyScale(root, z);
                TraceTitle("after ApplyScale", root);
                bool wide = ForceWide.HasValue
                    ? ForceWide.Value && WebLayoutMode.IsLandscape(w, h)
                    : WebLayoutMode.UseWide(Screen.width, Screen.height);
                bool wasWide = root.ClassListContains("kh-mm-wide");
                ApplyWebWide(root, wide);
                if (!wide && wasWide)
                {
                    // Wide frames pin their own max-heights. Drop them and measure the phone
                    // column on the next geometry pass, once this layout has caught up.
                    ClearContainment(root);
                    ForgetColumnFit(root);
                }
                else if (!root.ClassListContains("kh-mm-wide")) ContainColumn(root, z);
                TraceTitle("after ContainColumn", root);
                PlaceHero(root, full, dusk);
                top.style.height = MainMenuCopy.BarHeight(h, topInset);
                bottom.style.height = MainMenuCopy.BarHeight(h, botInset);
                MainMenuLayout.HeroLift = MeasureLift(root, safe, full, z, h, topInset);
                TextFit.Apply(root);
                if (full != null) TextFit.Apply(full);
                TraceTitle("after TextFit", root);
            });
            // The Thrum corner pop rests under the gear and the wordmark while Home is up (phone column only).
            GuideBoxDriver.ClearTopPanel = () => PopClearTop(root, full);
            GuideBoxDriver.MenuFooterPanel = () => PopMenuFooter(root, full);
            GuideBoxDriver.ClearBottomPanel = (left, width) => PopClearBottom(root, left, width);
            GuideBoxDriver.SheetStopX = (left, width) => PopSheetStopX(root, left, width);
            // Starter Home (home.thrum off) has no Thrum: his corner pop stays off Home too, so nothing floats over the rocket.
            GuideBoxDriver.HideOnMenu = () => !HomeFeatures.Current().Thrum;
            root.RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                GuideBoxDriver.ClearTopPanel = null;
                GuideBoxDriver.HideOnMenu = null;
                GuideBoxDriver.MenuFooterPanel = null;
                GuideBoxDriver.ClearBottomPanel = null;
                GuideBoxDriver.SheetStopX = null;
            });
            launchKey.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                float h = full.resolvedStyle.height; if (h <= 0f) return;
                float topInset = Mathf.Max(0f, safe.worldBound.yMin - full.worldBound.yMin);
                float botInset = Mathf.Max(0f, full.worldBound.yMax - safe.worldBound.yMax);
                MainMenuLayout.HeroLift = MeasureLift(root, safe, full, MenuTypeScale.Compute(full.resolvedStyle.width, h, topInset, botInset, 0f, null, MissionLineOf(root), HomeFeatures.Current(), CtaIsContinue(root)), h, topInset);
            });
            // F8 (live web): Back from the briefing showed only the sky and the credits for seconds, because every rebuild
            // replayed the staggered intro (controls start at opacity 0). Only the first Home of a session plays it, and
            // never on WebGL, where the first frames after a scene load are long; otherwise Home is whole on its first frame.
            bool intro = !reduceMotion && !IntroPlayed && Application.platform != RuntimePlatform.WebGLPlayer;
            IntroPlayed = true;
            if (!intro)
            {
                root.AddToClassList(InstantClass);
                if (full != null) full.AddToClassList(InstantClass);
            }
            PlayIntro(root, full, !intro);
            return root;
        }

        /// <summary>Panel width outside the safe column, so the column type is sized for the root it lands in.</summary>
        static float SideInset(VisualElement full, VisualElement root)
        {
            if (full == null || root == null) return 0f;
            float fw = full.resolvedStyle.width, rw = root.resolvedStyle.width;
            if (float.IsNaN(fw) || float.IsNaN(rw) || fw < 8f || rw < 8f) return 0f;
            return Mathf.Max(0f, fw - rw);
        }

        /// <summary>The whole record line (SetRecord keeps it in userData; the label may show the short form).</summary>
        static string RecordText(VisualElement root)
        {
            var label = root != null ? root.Q<Label>("mm-record") : null;
            if (label == null) return null;
            return label.userData as string ?? label.text;
        }

        // ---- Starter Home (feat(home-simple)) ------------------------------------------------------

        /// <summary>Home elements each home.* flag hides (Kestrel.Core.Features.HomeFeatures). Starter: all hidden.</summary>
        /// <summary>Test Flight's Home tile (DECISIONS #102).</summary>
        public const string TestFlightId = UiIds.HomeTestFlight;
        public const string DesignId = UiIds.HomeDesign, CodexId = UiIds.HomeCodex, ThrumId = UiIds.HomeThrum, StatsId = "mm-stats";
        public const string CtaContinueClass = "kh-mm-cta-continue";

        sealed class CtaState
        {
            public Action Continue;
            public string MissionLine;
            /// <summary>What CONTINUE opens (ResumeActions.Caption); its sub-line instead of the next mission.</summary>
            public string ContinueLine;
        }

        /// <summary>Shows or hides the flagged extras. Display none, so a hidden block takes no column height and
        /// draws nothing; the element stays in the tree for the Settings toggle feat(flags) will add.</summary>
        public static void ApplyFeatures(VisualElement root)
        {
            if (root == null) return;
            var show = HomeFeatures.Current();
            Show(root.Q(DesignId), show.DesignFirst);
            Show(root.Q(CodexId), show.Codex);
            Show(root.Q(ThrumId), show.Thrum);
            Show(root.Q(StatsId), show.Stats);
            Show(root.Q(HomeResumeBar.BarName), show.Credits);
        }

        static void Show(VisualElement e, bool on)
        {
            if (e == null) return;
            e.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>CONTINUE on the one CTA (null puts LAUNCH back). False when <paramref name="root"/> holds no Home
        /// LAUNCH key, so the caller keeps its own button.</summary>
        public static bool UseContinue(VisualElement root, Action onContinue) => UseContinue(root, onContinue, null);

        /// <summary>As above, with CONTINUE's sub-line naming what it opens (<paramref name="caption"/>).</summary>
        public static bool UseContinue(VisualElement root, Action onContinue, string caption)
        {
            var mm = root == null ? null : root.name == RootName ? root : root.Q(RootName);
            var key = mm != null ? mm.Q<Button>("home-primary") : null;
            if (key == null) return false;
            var state = key.userData as CtaState ?? new CtaState();
            key.userData = state;
            state.Continue = onContinue;
            state.ContinueLine = onContinue != null ? caption : null;
            key.EnableInClassList(CtaContinueClass, onContinue != null);
            WriteCtaShort(mm);
            return true;
        }

        /// <summary>True when the CTA reads CONTINUE.</summary>
        public static bool CtaIsContinue(VisualElement root)
        {
            var key = root != null ? root.Q<Button>("home-primary") : null;
            return key != null && (key.userData as CtaState)?.Continue != null;
        }

        /// <summary>The next mission line ("KH-3 · Tiny Orbit") the CTA speaks for; null before Career knows it.</summary>
        static string MissionLineOf(VisualElement root)
        {
            var key = root != null ? root.Q<Button>("home-primary") : null;
            var state = key != null ? key.userData as CtaState : null;
            if (state == null) return null;
            // Playthrough 2026-11-11: CONTINUE's sub-line names the rocket it opens, not the next mission.
            if (state.Continue != null && !string.IsNullOrEmpty(state.ContinueLine)) return state.ContinueLine;
            return state.MissionLine;
        }

        /// <summary>The CTA's sub-line as written (tests).</summary>
        public static string CtaCaptionText(VisualElement root)
        {
            var key = root != null ? root.Q<Button>("home-primary") : null;
            var c = key != null ? key.Q<Label>("mm-launch-caption") : null;
            return c != null ? c.text : null;
        }

        /// <summary>The words before a layout pass has measured the column: the short form, which fits everywhere.</summary>
        static void WriteCtaShort(VisualElement root)
        {
            HomePhoneLayout.Cta(CtaIsContinue(root), MissionLineOf(root), _ => false, out var label, out var caption);
            WriteCta(root, label, caption);
        }

        /// <summary>STARTER_COPY.md CTA: the label, and the sub-line (hidden when empty).</summary>
        static void WriteCta(VisualElement root, string label, string caption)
        {
            var key = root != null ? root.Q<Button>("home-primary") : null;
            if (key == null || string.IsNullOrEmpty(label)) return;
            var l = key.Q<Label>("mm-launch-label");
            var c = key.Q<Label>("mm-launch-caption");
            if (l != null && l.text != label) l.text = label;
            if (c != null)
            {
                string text = caption ?? "";
                if (c.text != text) c.text = text;
                c.style.display = text.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            }
            string spoken = CtaIsContinue(root)
                ? ResumeOffer.Spoken(caption)
                : (label + (string.IsNullOrEmpty(caption) ? "" : " " + caption) + ".").Replace(" \u00B7 ", ", ");
            key.tooltip = spoken;
        }

        /// <summary>MISSIONS sub-line (STARTER_COPY.md): "{done} of {total} flown". A zero total keeps the caption.</summary>
        public static void SetMissionsFlown(VisualElement root, int done, int total)
        {
            string line = HomePhoneLayout.Flown(done, total);
            var tile = root != null ? root.Q("home-missions") : null;
            var cap = tile != null ? tile.Q<Label>(className: "kh-mm-tile-caption") : null;
            if (cap != null && !string.IsNullOrEmpty(line)) cap.text = line;
        }

        /// <summary>Lowest edge the guide corner pop must clear on Home, in panel units from the panel top: the gear and
        /// the wordmark block. 0 on the wide frame (it keeps the old corner) or before layout.</summary>
        public static float PopClearTop(VisualElement root, VisualElement full)
        {
            if (root == null || root.panel == null || root.ClassListContains("kh-mm-wide")) return 0f;
            if (root.resolvedStyle.display == DisplayStyle.None) return 0f;
            float origin = full != null ? full.worldBound.yMin : 0f;
            float clear = 0f;
            var title = root.Q("mm-title");
            if (title != null && title.worldBound.height > 1f) clear = Mathf.Max(clear, title.worldBound.yMax - origin);
            var gear = full != null ? full.Q("home-settings") : null;
            if (gear != null && gear.worldBound.height > 1f) clear = Mathf.Max(clear, gear.worldBound.yMax - origin);
            return float.IsNaN(clear) ? 0f : clear;
        }

        /// <summary>Panel pixels from the bottom of Home up to the top of LAUNCH, so the welcome box clears the key.</summary>
        public static float PopMenuFooter(VisualElement root, VisualElement full)
        {
            if (root == null || full == null || root.panel == null) return 0f;
            if (root.resolvedStyle.display == DisplayStyle.None) return 0f;
            var key = root.Q("home-primary");
            if (key == null || key.worldBound.height < 1f || full.worldBound.height < 1f) return 0f;
            float footer = full.worldBound.yMax - key.worldBound.yMin;
            return float.IsNaN(footer) || footer < 1f ? 0f : footer;
        }

        /// <summary>Panel pixels from the panel bottom up to the top of the highest Home control that crosses the
        /// opening sheet's column (<paramref name="columnLeft"/>, <paramref name="columnWidth"/>).</summary>
        public static float PopClearBottom(VisualElement root, float columnLeft, float columnWidth)
        {
            if (root == null || root.panel == null) return 0f;
            if (root.resolvedStyle.display == DisplayStyle.None) return 0f;
            var panel = root.panel.visualTree;
            float bottom = panel != null && panel.worldBound.height > 1f ? panel.worldBound.yMax : root.worldBound.yMax;
            float top = bottom;
            float columnRight = columnWidth > 1f ? columnLeft + columnWidth : float.PositiveInfinity;
            if (columnWidth <= 1f) columnLeft = float.NegativeInfinity;
            // The wordmark and a top-corner control (web CONTINUE) share the header. The sheet clears the stack under that.
            float header = root.worldBound.yMin;
            var title = root.Q("mm-title");
            if (title != null && title.worldBound.height > 1f) header = Mathf.Max(header, title.worldBound.yMax);
            foreach (var id in new[] { "mm-stats", "mm-fuel", "mm-thrust", "mm-record", "home-primary", "home-design", UiIds.HomeTestFlight, "home-missions", "home-codex", "mm-grid", "home-thrum" })
            {
                var e = root.Q(id);
                if (e == null || e.resolvedStyle.display == DisplayStyle.None) continue;
                var b = e.worldBound;
                if (b.height < 1f || float.IsNaN(b.y)) continue;
                if (b.y < header - 1f) continue;
                if (b.xMax <= columnLeft + 0.5f || b.xMin >= columnRight - 0.5f) continue;
                if (b.y < top) top = b.y;
            }
            float clear = bottom - top;
            return float.IsNaN(clear) || clear < 0f ? 0f : clear;
        }

        /// <summary>Left edge, in panel pixels, of the first control to the right of the sheet. 0 when the column is full width.</summary>
        public static float PopSheetStopX(VisualElement root, float columnLeft, float columnWidth)
        {
            if (root == null || root.panel == null || columnWidth < 80f) return 0f;
            if (!root.ClassListContains("kh-mm-wide")) return 0f;
            float header = root.worldBound.yMin;
            var title = root.Q("mm-title");
            if (title != null && title.worldBound.height > 1f) header = Mathf.Max(header, title.worldBound.yMax);
            float stop = float.PositiveInfinity;
            foreach (var id in new[] { "mm-stats", "home-primary", "home-design", UiIds.HomeTestFlight, "home-missions", "home-codex", "mm-grid" })
            {
                var e = root.Q(id);
                if (e == null || e.resolvedStyle.display == DisplayStyle.None) continue;
                var b = e.worldBound;
                if (b.height < 1f || float.IsNaN(b.xMin)) continue;
                if (b.yMax < header - 1f) continue;
                if (b.xMin <= columnLeft + 48f) continue;
                if (b.xMin < stop) stop = b.xMin;
            }
            return float.IsInfinity(stop) ? 0f : stop;
        }

        /// <summary>Landscape web: the wordmark sits on the hero, and the action cards sit in a column
        /// beside it, sized to the free space. Portrait and iOS leave the phone column from ApplyScale.</summary>
        public static void ApplyWebWide(VisualElement root, bool wide)
        {
            if (root == null) return;
            // .kh-screen caps the phone column at 600. Wide web needs the whole safe width.
            var host = root.parent;
            if (host != null)
            {
                if (wide) host.style.maxWidth = Length.Percent(100);
                else host.style.maxWidth = StyleKeyword.Null;
                if (wide) host.style.alignSelf = Align.Stretch;
                else host.style.alignSelf = StyleKeyword.Null;
            }
            root.EnableInClassList("kh-mm-wide", wide);
            if (!wide) { ClearWebWide(root); return; }
            ResetPhoneBlocks(root);
            float rw = root.resolvedStyle.width;
            float rh = root.resolvedStyle.height;
            if (rw < 8f || rh < 8f) return;
            float cssW, cssH, safeTop, safeBottom, safeLeft, safeRight;
            if (ForceWide == true)
            {
                // The editor's Screen is not the device under test. Lay the wide frames out in the panel.
                cssW = rw;
                cssH = rh;
                safeTop = safeBottom = safeLeft = safeRight = 0f;
            }
            else
            {
                WebViewport.Css(out cssW, out cssH);
                if (cssW < 8f || cssH < 8f) { cssW = rw; cssH = rh; }
                CssSafe(cssW, cssH, out safeTop, out safeBottom, out safeLeft, out safeRight);
                // Lay out in panel units, not CSS px. The landscape panel is a 1280x720 reference
                // (WebPanelScale), and WebHomeLayout's caps are panel points (LANDSCAPE_WEB_BRIEF §1).
                float ux = rw / Mathf.Max(1f, cssW - safeLeft - safeRight);
                float uy = rh / Mathf.Max(1f, cssH - safeTop - safeBottom);
                cssW *= ux; safeLeft *= ux; safeRight *= ux;
                cssH *= uy; safeTop *= uy; safeBottom *= uy;
            }
            var frame = WebHomeLayout.Place(cssW, cssH, safeTop, safeBottom, safeLeft, safeRight, HomeFeatures.Current(), CtaIsContinue(root), MissionLineOf(root));
            WriteCta(root, frame.CtaLabel, frame.CtaCaption);
            // The host was just released from the 600px cap, so this pass can still be the phone
            // column. Keep the wide class and place on the next geometry.
            if (!frame.Wide || frame.Type == null) return;
            // screen-home already fills the safe rect, so CSS boxes are shifted back to that origin.
            float innerW = Mathf.Max(1f, cssW - safeLeft - safeRight);
            float innerH = Mathf.Max(1f, cssH - safeTop - safeBottom);
            float sx = rw / innerW;
            float sy = rh / innerH;
            float fs = Mathf.Min(sx, sy);
            HudBox Sc(HudBox b) => new HudBox
            {
                X = (b.X - safeLeft) * sx,
                Y = (b.Y - safeTop) * sy,
                W = b.W * sx,
                H = b.H * sy,
            };
            frame.Title = Sc(frame.Title); frame.Stats = Sc(frame.Stats);
            frame.Launch = Sc(frame.Launch); frame.Design = Sc(frame.Design); frame.TestFlight = Sc(frame.TestFlight);
            frame.Missions = Sc(frame.Missions); frame.Codex = Sc(frame.Codex);
            frame.Menu = Sc(frame.Menu); frame.Hint = Sc(frame.Hint);
            root.style.paddingTop = 0;
            root.style.paddingBottom = 0;
            root.style.paddingLeft = 0;
            root.style.paddingRight = 0;
            Reparent(root, "mm-title");
            Reparent(root, "mm-stats");
            Reparent(root, "home-primary");
            Reparent(root, "home-design");
            Reparent(root, TestFlightId);
            Reparent(root, "mm-grid");
            Reparent(root, "home-thrum");
            Pin(root.Q("mm-title"), frame.Title);
            Pin(root.Q("mm-stats"), frame.Stats);
            Clip(root.Q("mm-title"));
            Clip(root.Q("mm-stats"));
            var type = frame.Type;
            Font(root.Q("mm-kestrel"), WidePt(type.Title * fs), 0.02f);
            Font(root.Q("mm-kestrel-shadow"), WidePt(type.Title * fs), 0.02f);
            Font(root.Q("mm-eyebrow"), Mathf.Clamp(type.Title * fs * 0.18f, 10f, 18f), 0.12f);
            Font(root.Q("mm-heavy"), WidePt(type.Tagline * fs), 0.42f);
            var kestrel = root.Q("mm-kestrel");
            if (kestrel != null) { kestrel.style.whiteSpace = WhiteSpace.NoWrap; kestrel.style.overflow = Overflow.Hidden; }
            var heavy = root.Q("mm-heavy");
            if (heavy != null) { heavy.style.whiteSpace = WhiteSpace.NoWrap; heavy.style.overflow = Overflow.Hidden; }
            SeatWideTitle(root, frame.Title.H, type.Title, type.Tagline, sy);
            root.Query(className: "kh-mm-stat").ForEach(e => e.style.fontSize = type.Stat * fs);
            var record = root.Q("mm-record");
            if (record != null) record.style.fontSize = Mathf.Max(11f, type.Stat * fs);

            bool scroll = frame.Scroll;
            var scroller = WideScroll(root, scroll);
            // `host` above is the safe column (.kh-screen). This is where the wide actions go.
            VisualElement slot = scroll ? scroller : root;
            PlaceAction(root, slot, "home-primary", frame.Launch, scroll, sx, sy);
            PlaceAction(root, slot, "home-design", frame.Design, scroll, sx, sy);
            PlaceTestFlight(root, slot, frame.TestFlight, scroll, sx, sy);
            var grid = root.Q("mm-grid");
            if (grid != null)
            {
                if (scroll)
                {
                    if (grid.parent != scroller) scroller.Add(grid);
                    grid.style.position = Position.Relative;
                    grid.style.left = StyleKeyword.Auto;
                    grid.style.top = StyleKeyword.Auto;
                    grid.style.width = Length.Percent(100);
                    grid.style.height = StyleKeyword.Auto;
                    grid.style.marginTop = 0;
                    grid.style.marginBottom = WebHomeLayout.Gap * sy;
                }
                else
                {
                    Reparent(root, "mm-grid");
                    float top = frame.Missions.Y;
                    float bottom = Mathf.Max(frame.Missions.Bottom, frame.Codex.Bottom);
                    Pin(grid, new HudBox { X = frame.Menu.X, Y = top, W = frame.Menu.W, H = Mathf.Max(1f, bottom - top) });
                }
                grid.style.flexDirection = FlexDirection.Column;
                grid.style.flexWrap = Wrap.NoWrap;
                grid.style.justifyContent = StyleKeyword.Null;
                grid.style.overflow = Overflow.Hidden;
            }
            float tileGap = scroll ? WebHomeLayout.Gap * sy : Mathf.Max(0f, frame.Codex.Y - frame.Missions.Bottom);
            foreach (var it in MainMenuCopy.Tiles)
            {
                var tile = root.Q("home-" + it.Id);
                if (tile == null) continue;
                float h = it.Id == "codex" ? frame.Codex.H : frame.Missions.H;
                if (scroll) h = Mathf.Max(h, 44f * sy);
                tile.style.position = Position.Relative;
                tile.style.left = StyleKeyword.Auto;
                tile.style.top = StyleKeyword.Auto;
                tile.style.width = Length.Percent(100);
                tile.style.marginLeft = 0f;
                tile.style.height = h;
                tile.style.minHeight = h;
                tile.style.maxHeight = h;
                tile.style.marginTop = 0;
                tile.style.marginBottom = it.Id == "missions" ? tileGap : 0f;
                tile.style.flexShrink = 0;
                tile.style.overflow = Overflow.Hidden;
                tile.style.paddingLeft = 10f * sx;
                tile.style.paddingRight = 10f * sx;
                tile.style.paddingTop = 10f * sy;
                tile.style.paddingBottom = 10f * sy;
            }
            PlaceAction(root, slot, "home-thrum", frame.Hint, scroll, sx, sy);
            // Layout already sized these to the box. A 14px floor here is what clipped
            // "Next flight…" and "Thrust 850 kN" on a landscape web window.
            Font(root.Q(className: "kh-mm-launch-label"), type.Launch * fs, 0.10f);
            Font(root.Q(className: "kh-mm-launch-caption"), type.LaunchCaption * fs, 0f);
            Font(root.Q(className: "kh-mm-design-label"), type.Design * fs, 0.03f);
            Font(root.Q(className: "kh-mm-design-caption"), type.DesignCaption * fs, 0f);
            root.Query(className: "kh-mm-tile-name").ForEach(e =>
            {
                float name = type.TileName * fs;
                e.style.fontSize = name;
                e.style.letterSpacing = name * 0.03f;
                e.style.whiteSpace = WhiteSpace.NoWrap;
                e.style.overflow = Overflow.Hidden;
            });
            root.Query(className: "kh-mm-tile-caption").ForEach(e =>
            {
                e.style.fontSize = type.TileCaption * fs;
                e.style.marginLeft = 0f;   // flush with the name: the glyph trails the name (Tile)
                e.style.whiteSpace = WhiteSpace.Normal;
                e.style.overflow = Overflow.Hidden;
            });
            root.Query(className: "kh-mm-soon").ForEach(e =>
            {
                float soon = type.Soon * fs;
                e.style.fontSize = soon;
                e.style.letterSpacing = soon * 0.15f;
            });
            var hint = root.Q<Label>("mm-hint-line");
            // The row is sized for this text (WebHomeLayout.FitHint). Tap opens the whole line.
            if (hint != null) hint.text = type.HintShort ? MainMenuCopy.ThrumShort : MainMenuCopy.ThrumLine;
            Font(hint, type.Hint * fs, 0f);
            if (hint != null) { hint.style.whiteSpace = WhiteSpace.Normal; hint.style.overflow = Overflow.Hidden; }
            FitCardText(root.Q("home-primary"), true);
            FitCardText(root.Q("home-design"), false);
            if (scroll) Pin(scroller, frame.Menu);
        }

        static void CssSafe(float cssW, float cssH, out float top, out float bottom, out float left, out float right)
        {
            top = bottom = left = right = 0f;
            if (Screen.width <= 1f || Screen.height <= 1f || cssW <= 1f || cssH <= 1f) return;
            var safe = Screen.safeArea;
            float perX = Screen.width / cssW;
            float perY = Screen.height / cssH;
            if (perX <= 0f || perY <= 0f) return;
            top = Mathf.Max(0f, (Screen.height - safe.yMax) / perY);
            bottom = Mathf.Max(0f, safe.yMin / perY);
            left = Mathf.Max(0f, safe.xMin / perX);
            right = Mathf.Max(0f, (Screen.width - safe.xMax) / perX);
        }

        static void PlaceAction(VisualElement root, VisualElement host, string name, HudBox box, bool scroll, float sx, float sy)
        {
            var e = root.Q(name);
            if (e == null) return;
            if (scroll)
            {
                if (e.parent != host) host.Add(e);
                e.style.position = Position.Relative;
                e.style.left = StyleKeyword.Auto;
                e.style.top = StyleKeyword.Auto;
                e.style.right = StyleKeyword.Auto;
                e.style.bottom = StyleKeyword.Auto;
                e.style.width = Length.Percent(100);
                float h = name == "home-thrum" ? box.H : Mathf.Max(box.H, 44f * sy);
                e.style.height = h;
                e.style.minHeight = h;
                e.style.maxHeight = h;
                e.style.marginTop = 0;
                e.style.marginBottom = WebHomeLayout.Gap * sy;
                e.style.flexShrink = 0;
            }
            else
            {
                Reparent(root, name);
                Pin(e, box);
            }
            e.style.overflow = Overflow.Hidden;
            if (name == "home-primary")
            {
                // Whole pixels, so the absolute 6 px lip (bottom 0) is never rounded past the button (see LaunchH).
                var set = e.style.height;
                if (set.keyword == StyleKeyword.Undefined && set.value.value > 0f)
                {
                    float whole = Mathf.Ceil(set.value.value - 0.001f);
                    e.style.height = whole;
                    e.style.minHeight = whole; e.style.maxHeight = whole;
                }
            }
            if (name == "home-primary" || name == "home-design")
            {
                float padX = Mathf.Round(12f * sx);
                float padY = Mathf.Round((name == "home-primary" ? 8f : 6f) * sy);
                e.style.paddingLeft = padX;
                e.style.paddingRight = padX;
                e.style.paddingTop = padY;
                e.style.paddingBottom = padY + (name == "home-primary" ? LipH : 0f);
            }
        }

        static void FitCardText(VisualElement card, bool launch)
        {
            if (card == null) return;
            card.style.overflow = Overflow.Hidden;
            var label = card.Q(className: launch ? "kh-mm-launch-label" : "kh-mm-design-label");
            var cap = card.Q(className: launch ? "kh-mm-launch-caption" : "kh-mm-design-caption");
            // The wide CTA label is fitted to one line (WebHomeLayout.Place), so it never wraps into a one-line box; a
            // string TextCore still finds too wide is shrunk by TextFit instead of growing a second line under the clip.
            if (label != null) { label.style.whiteSpace = launch ? WhiteSpace.NoWrap : WhiteSpace.Normal; label.style.textOverflow = TextOverflow.Clip; label.style.overflow = Overflow.Hidden; }
            if (cap != null) { cap.style.whiteSpace = WhiteSpace.Normal; cap.style.textOverflow = TextOverflow.Clip; cap.style.overflow = Overflow.Hidden; }
            // WebHomeLayout's card heights are border + pad + lines x 1.25 em: no room for the theme's vertical Label
            // padding and margin, which made the CTA column taller than its card once the sub-line came back.
            foreach (var l in new[] { label, cap })
            {
                if (l == null) continue;
                l.style.paddingTop = 0f; l.style.paddingBottom = 0f; l.style.marginTop = 0f; l.style.marginBottom = 0f;
            }
        }

        /// <summary>
        /// Wide web type is already fitted to the card. A 14 pt floor here is what pushed
        /// "DESIGN FIRST" and the captions out of a narrow landscape column.
        /// </summary>
        static float WidePt(float size) => size;

        static void Font(VisualElement e, float size, float trackEm)
        {
            if (e == null) return;
            size = TextFit.Cap(e, size);
            e.style.fontSize = size;
            e.style.letterSpacing = trackEm > 0f ? size * trackEm : 0f;
        }

        static void Clip(VisualElement e)
        {
            if (e != null) e.style.overflow = Overflow.Hidden;
        }

        static void Reparent(VisualElement root, string name)
        {
            var e = root.Q(name);
            if (e != null && e.parent != root) root.Add(e);
        }

        static ScrollView WideScroll(VisualElement root, bool on)
        {
            var scroller = root.Q<ScrollView>("mm-wide-scroll");
            if (!on)
            {
                if (scroller != null) scroller.RemoveFromHierarchy();
                return null;
            }
            if (scroller == null)
            {
                scroller = new ScrollView(ScrollViewMode.Vertical) { name = "mm-wide-scroll" };
                scroller.mode = ScrollViewMode.Vertical;
                scroller.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
                scroller.verticalScrollerVisibility = ScrollerVisibility.Auto;
                root.Add(scroller);
            }
            return scroller;
        }

        static void Pin(VisualElement e, HudBox b)
        {
            if (e == null || !b.Live) return;
            e.style.position = Position.Absolute;
            e.style.left = b.X;
            e.style.top = b.Y;
            e.style.width = b.W;
            e.style.height = b.H;
            e.style.minHeight = b.H;
            e.style.maxHeight = b.H;
            e.style.right = StyleKeyword.Auto;
            e.style.bottom = StyleKeyword.Auto;
            e.style.marginTop = 0;
            e.style.marginBottom = 0;
            e.style.flexGrow = 0;
            e.style.flexShrink = 0;
        }

        static void ClearWebWide(VisualElement root)
        {
            void Drop(VisualElement e)
            {
                if (e == null) return;
                e.style.position = StyleKeyword.Null;
                e.style.left = StyleKeyword.Null;
                e.style.top = StyleKeyword.Null;
                e.style.right = StyleKeyword.Null;
                e.style.bottom = StyleKeyword.Null;
                e.style.width = StyleKeyword.Null;
                e.style.maxHeight = StyleKeyword.Null;
                e.style.overflow = StyleKeyword.Null;
            }
            Reparent(root, "mm-title");
            Reparent(root, "mm-stats");
            Reparent(root, "home-primary");
            Reparent(root, "home-design");
            Reparent(root, TestFlightId);
            Reparent(root, "mm-grid");
            Reparent(root, "home-thrum");
            var scroller = root.Q("mm-wide-scroll");
            if (scroller != null) scroller.RemoveFromHierarchy();
            var title = root.Q("mm-title");
            Drop(title);
            if (title != null)
            {
                title.style.height = StyleKeyword.Null;
                title.style.minHeight = StyleKeyword.Null;
            }
            Drop(root.Q("mm-stats"));
            Drop(root.Q("home-primary"));
            var design = root.Q("home-design");
            Drop(design);
            if (design != null)
            {
                design.style.paddingTop = StyleKeyword.Null;
                design.style.paddingBottom = StyleKeyword.Null;
                design.style.paddingLeft = StyleKeyword.Null;
                design.style.paddingRight = StyleKeyword.Null;
            }
            var hint = root.Q("home-thrum");
            Drop(hint);
            if (hint != null)
            {
                hint.style.height = StyleKeyword.Null;
                hint.style.minHeight = StyleKeyword.Null;
            }
            var hintLine = root.Q<Label>("mm-hint-line");
            if (hintLine != null) hintLine.text = MainMenuCopy.ThrumLine;
            var grid = root.Q("mm-grid");
            Drop(grid);
            if (grid != null)
            {
                grid.style.height = StyleKeyword.Null;
                grid.style.minHeight = StyleKeyword.Null;
                grid.style.flexDirection = StyleKeyword.Null;
                grid.style.flexWrap = StyleKeyword.Null;
            }
            foreach (var it in MainMenuCopy.Tiles) Drop(root.Q("home-" + it.Id));
            Drop(root.Q(TestFlightId));
            ClearWideTitle(root);
        }

        /// <summary>
        /// Wide web: lays the pinned title box as WebHomeLayout's title model (eyebrow row, wordmark row of
        /// <see cref="WebHomeLayout.WordmarkLine"/>, the gap, HEAVY's rule row), every row fixed and without the
        /// label theme's vertical padding. The rows used to flex inside the pinned box: the 48 px KESTREL (drawn 60 px)
        /// was squeezed into a 48 px row with a 34 px content box and ran over HEAVY at every web size.
        /// Sizes are panel px: <paramref name="titleH"/> is the scaled title box, the faces' rows are scaled by the
        /// same vertical factor (the applied face uses min(sx, sy), so it is never taller than its row).
        /// </summary>
        static void SeatWideTitle(VisualElement root, float titleH, float titleFont, float tagFont, float sy)
        {
            var title = root.Q("mm-title");
            var eye = root.Q("mm-eyebrow");
            var kestrel = root.Q("mm-kestrel");
            var heavy = root.Q("mm-heavy");
            var word = kestrel?.parent;
            var rule = heavy?.parent;
            if (title == null || word == null || rule == null || word == title || rule == title) return;
            float wordH = titleFont * WebHomeLayout.WordmarkLine * sy;
            float gap = WebHomeLayout.TitleGap * sy;
            float ruleH = tagFont * WebHomeLayout.Line * sy;
            // The eyebrow takes what the block leaves (WebHomeLayout: TitleBrow, unless the box was capped).
            float browH = Mathf.Max(0f, titleH - wordH - gap - ruleH);
            title.style.paddingTop = 0f;
            title.style.paddingBottom = 0f;
            title.style.justifyContent = Justify.FlexStart;
            if (eye != null)
            {
                UnpadY(eye);
                Row(eye, browH);
            }
            UnpadY(word);
            Row(word, wordH);
            UnpadY(kestrel);
            Row(kestrel, wordH);
            Row(rule, ruleH);
            rule.style.marginTop = gap;
            rule.style.marginBottom = 0f;
            UnpadY(heavy);
        }

        static void Row(VisualElement e, float h)
        {
            e.style.height = h;
            e.style.minHeight = h;
            e.style.maxHeight = h;
            e.style.flexShrink = 0;
            e.style.flexGrow = 0;
        }

        /// <summary>No theme padding or margin above or below (MissionBoardScreen.Unpad, vertical only: the rules
        /// beside HEAVY keep their spacing).</summary>
        static void UnpadY(VisualElement e)
        {
            e.style.paddingTop = 0f;
            e.style.paddingBottom = 0f;
            e.style.marginTop = 0f;
            e.style.marginBottom = 0f;
        }

        /// <summary>Back to the USS title block for the phone column.</summary>
        static void ClearWideTitle(VisualElement root)
        {
            void Free(VisualElement e)
            {
                if (e == null) return;
                e.style.height = StyleKeyword.Null;
                e.style.minHeight = StyleKeyword.Null;
                e.style.maxHeight = StyleKeyword.Null;
                e.style.flexShrink = StyleKeyword.Null;
                e.style.flexGrow = StyleKeyword.Null;
                e.style.paddingTop = StyleKeyword.Null;
                e.style.paddingBottom = StyleKeyword.Null;
                e.style.marginTop = StyleKeyword.Null;
                e.style.marginBottom = StyleKeyword.Null;
            }
            var title = root.Q("mm-title");
            if (title != null)
            {
                title.style.paddingTop = StyleKeyword.Null;
                title.style.paddingBottom = StyleKeyword.Null;
                title.style.justifyContent = StyleKeyword.Null;
            }
            var kestrel = root.Q("mm-kestrel");
            var heavy = root.Q("mm-heavy");
            Free(root.Q("mm-eyebrow"));
            Free(kestrel);
            Free(kestrel?.parent);
            Free(heavy);
            Free(heavy?.parent);
        }

        /// <summary>
        /// Full-bleed dusk goes behind the safe column. The plate is opaque; a later sibling covers
        /// every control that lives under Safe. Gear and the audio row are added after this, so they
        /// stay on top. A host that is not under <paramref name="full"/> (the mix tests) still receives the plate.
        /// </summary>
        static void PlaceSky(VisualElement full, VisualElement layer, VisualElement safe)
        {
            layer.style.position = Position.Absolute;
            layer.style.left = 0;
            layer.style.top = 0;
            layer.style.right = 0;
            layer.style.bottom = 0;
            if (full == null) return;
            var branch = safe;
            while (branch != null && branch.parent != null && branch.parent != full)
                branch = branch.parent;
            if (branch != null && branch.parent == full)
            {
                if (layer.parent != null) layer.RemoveFromHierarchy();
                full.Insert(full.IndexOf(branch), layer);
                return;
            }
            full.Add(layer);
        }

        /// <summary>Natural title height and the column height it was measured in.
        /// A later pass cannot read the natural height off <c>layout</c> once the title is pinned.</summary>
        sealed class ColumnFit
        {
            public float Host;
            public float TitleH;
        }

        /// <summary>Height of the Thrum strip for a two-to-four line caption at the hint face.
        /// The portrait and the button padding eat width the column total does not.</summary>
        static float ThrumBlock(VisualElement root, MenuTypeScale.Sizes z)
        {
            float col = root.resolvedStyle.width;
            if (float.IsNaN(col) || col < 8f) col = root.layout.width;
            float inner = Mathf.Max(48f, col - 24f - 20f - 30f);
            float size = Mathf.Max(14f, z.Hint);
            float textW = MainMenuCopy.ThrumWidth100 * size / 100f;
            int lines = (int)Mathf.Ceil(textW * 1.08f / inner);
            if (lines < 1) lines = 1;
            if (lines > 4) lines = 4;
            float name = Mathf.Max(14f, z.Hint) * MenuTypeScale.LineH;
            return 8f + name + lines * size * MenuTypeScale.LineH + 6f;
        }

        static void PinThrum(VisualElement root, float h)
        {
            var hint = root != null ? root.Q("home-thrum") : null;
            if (hint == null || h < 8f) return;
            hint.style.height = h;
            hint.style.minHeight = h;
            hint.style.maxHeight = h;
            hint.style.flexShrink = 0;
            hint.style.overflow = Overflow.Hidden;
        }

        /// <summary>
        /// Phone column only. Portrait already fits, so this returns without touching styles.
        /// A short landscape column (SE 667×375) overflows once the spacer hits zero; shrink padding
        /// and the blocks, never below a 44pt hit target, and keep the Thrum strip's band.
        /// Caps are cleared when the column grows or the natural stack fits again, so a rotation
        /// back to portrait does not leave max-height and a clipped title behind.
        /// </summary>
        /// <summary>HomeResumeBar sits in this column's top band (portrait and iOS; the wide home has its own top bar).</summary>
        static bool HasCreditsBar(VisualElement root) =>
            root != null && !root.ClassListContains("kh-mm-wide") && root.Q(HomeResumeBar.BarName) is VisualElement bar
            && bar.resolvedStyle.display != DisplayStyle.None && bar.style.display.value != DisplayStyle.None;

        /// <summary>Phone column pieces ClearWebWide resets every pass (it runs after ApplyScale): the tile share and
        /// the Thrum words (whole line, or the short teaser when the whole one would need a third line).</summary>
        static void ColumnText(VisualElement root, MenuTypeScale.Sizes z)
        {
            bool pair = z.Show.Codex;
            // Whole-pixel tiles (z.TileW is floored): the lamp ends flush with the tile head and Codex with the grid
            // row, so a fractional width let Yoga round either 1 px past its parent. Codex sits a whole-pixel gutter
            // after MISSIONS instead of being pushed to the row's fractional right edge.
            var grid = root.Q("mm-grid");
            if (grid != null) grid.style.justifyContent = Justify.FlexStart;
            float gutter = pair ? Mathf.Max(0f, Mathf.Floor(z.Column - 2f * z.TileW) - 1f) : 0f;   // 1 px spare: never wraps
            foreach (var it in MainMenuCopy.Tiles)
            {
                var tile = root.Q("home-" + it.Id);
                // Starter: MISSIONS alone takes the whole row.
                if (tile == null) continue;
                tile.style.width = z.TileW;
                tile.style.marginLeft = it.Id == "codex" ? gutter : 0f;
            }
            var words = root.Q<Label>("mm-hint-line");
            if (words != null && !string.IsNullOrEmpty(z.ThrumText) && words.text != z.ThrumText) words.text = z.ThrumText;
        }

        static void ContainColumn(VisualElement root, MenuTypeScale.Sizes z)
        {
            if (root == null || root.ClassListContains("kh-mm-wide")) return;
            ColumnText(root, z);
            float host = root.layout.height;
            if (host < 8f) return;
            var title = root.Q("mm-title");
            if (title == null) return;
            // A title at 0 while LAUNCH has a height has already been flex-crushed, not "not laid out".
            // Skipping here left the short column uncapped. Use the type-scale block until a real height exists.
            bool titleLaidOut = title.layout.height >= 1f;
            if (!titleLaidOut)
            {
                var launchProbe = root.Q("home-primary");
                if (launchProbe == null || launchProbe.layout.height < 1f) return;
            }
            float naturalTitle = titleLaidOut ? title.layout.height : TitleBlock(z);

            var fit = root.userData as ColumnFit;
            // The column height changed (landscape to portrait, or the reverse). The saved
            // title belongs to the previous scale. Drop the caps and let the next pass
            // measure the title ApplyScale just restored.
            if (fit != null && Mathf.Abs(host - fit.Host) > 1f)
            {
                ClearContainment(root);
                ForgetColumnFit(root);
                // Nothing re-fires a geometry event once the caps are gone, so the face a short pass
                // sealed would stay small. Put the design type back now; the next pass re-cuts it if
                // the new column is still short.
                RestoreTitleType(root, title, z);
                return;
            }

            float titleH = fit != null && fit.TitleH > 1f ? fit.TitleH : naturalTitle;
            bool credits = HasCreditsBar(root);
            float padTop = MenuTypeScale.TopPadFor(credits);
            float padBot = z.HintBand;
            // The Thrum strip sits under the tiles and is not part of ControlsH. Leaving it out
            // let a wrapped caption grow over the Missions tile on a short landscape column.
            float hint = root.Q("home-thrum") != null && z.Show.Thrum ? (z.ThrumH > 1f ? z.ThrumH : ThrumBlock(root, z)) : 0f;
            float need = padTop + padBot + titleH + z.ControlsH + hint;
            if (need <= host + 1f)
            {
                ClearContainment(root);
                ForgetColumnFit(root);
                PinThrum(root, hint);
                RestoreTitleType(root, title, z);
                return;
            }

            // Recompute from the natural title. Clearing first drops a cap this pass no longer needs,
            // and the wordmark goes back to the design face unless the title cut below shrinks it again.
            ClearContainment(root);
            RestoreTitleType(root, title, z);
            float overflow = need - host;
            // The credits chip and the gear own the top band; a short column cuts the blocks, not that band.
            float topFloor = MenuTypeScale.CreditsBand;
            const float botFloor = 32f;
            float eatTop = Mathf.Min(overflow, Mathf.Max(0f, padTop - topFloor));
            padTop -= eatTop;
            overflow -= eatTop;
            float eatBot = Mathf.Min(overflow, Mathf.Max(0f, padBot - botFloor));
            padBot -= eatBot;
            overflow -= eatBot;
            root.style.paddingTop = padTop;
            root.style.paddingBottom = Mathf.Max(botFloor, padBot);

            void Cut(VisualElement el, ref float box, float floor, bool whole = false)
            {
                if (overflow <= 1f || el == null || el.resolvedStyle.display == DisplayStyle.None) return;
                float cut = Mathf.Min(overflow, Mathf.Max(0f, box - floor));
                // LAUNCH stays a whole number of pixels so its absolute lip cannot round below it (LaunchH).
                if (whole) cut = box - Mathf.Max(Mathf.Ceil(floor), Mathf.Floor(box - cut));
                if (cut <= 0f) return;
                box -= cut;
                overflow -= cut;
                el.style.height = box;
                el.style.minHeight = box;
                el.style.maxHeight = box;
                el.style.flexShrink = 1;
            }

            float stats = z.StatsH, launch = z.LaunchH, design = z.DesignH, tile = z.TileH;
            Cut(root.Q("home-thrum"), ref hint, MenuTypeScale.HitMin);
            // The stats card is the home-patches hit target: never under 44 (SE full Home cut it to 42).
            Cut(root.Q("mm-stats"), ref stats, MenuTypeScale.HitMin);
            Cut(root.Q("home-design"), ref design, MenuTypeScale.HitMin);
            Cut(root.Q("home-primary"), ref launch, MenuTypeScale.HitMin, true);
            if (overflow > 1f)
            {
                float cut = Mathf.Min(overflow, Mathf.Max(0f, tile - MenuTypeScale.HitMin));
                if (cut > 0f)
                {
                    tile -= cut;
                    overflow -= cut;
                    foreach (var it in MainMenuCopy.Tiles)
                    {
                        var b = root.Q("home-" + it.Id);
                        if (b == null) continue;
                        b.style.height = tile;
                        b.style.minHeight = tile;
                        b.style.maxHeight = tile;
                        b.style.flexShrink = 1;
                    }
                }
            }
            if (overflow > 1f)
            {
                const float floor = 36f;
                float cut = Mathf.Min(overflow, Mathf.Max(0f, titleH - floor));
                if (cut > 0f)
                {
                    float next = titleH - cut;
                    title.style.height = next;
                    title.style.minHeight = next;
                    title.style.maxHeight = next;
                    title.style.overflow = Overflow.Hidden;
                    title.style.flexShrink = 1;
                    float size = Mathf.Max(18f, next * 0.42f);
                    var kestrel = root.Q("mm-kestrel");
                    var shadow = root.Q("mm-kestrel-shadow");
                    var heavy = root.Q("mm-heavy");
                    var eye = root.Q("mm-eyebrow");
                    if (kestrel != null) kestrel.style.fontSize = size;
                    if (shadow != null) shadow.style.fontSize = size;
                    TraceTitle("title cut " + next.ToString("0.#") + "px", root);
                    if (heavy != null) heavy.style.fontSize = Mathf.Max(11f, size * 0.45f);
                    if (eye != null) eye.style.fontSize = Mathf.Max(9f, size * 0.32f);
                }
            }

            PinThrum(root, hint);
            var saved = root.userData as ColumnFit;
            if (saved == null)
            {
                saved = new ColumnFit { TitleH = naturalTitle };
                root.userData = saved;
            }
            saved.Host = host;
        }

        /// <summary>Drops the fitted faces under the title and writes the design type scale back.</summary>
        static void RestoreTitleType(VisualElement root, VisualElement title, MenuTypeScale.Sizes z)
        {
            TextFit.Release(title);
            var word = root.Q("mm-kestrel");
            var shadow = root.Q("mm-kestrel-shadow");
            var heavy = root.Q("mm-heavy");
            var eye = root.Q("mm-eyebrow");
            if (word != null) word.style.fontSize = z.Title;
            if (shadow != null) shadow.style.fontSize = z.Title;
            if (heavy != null) heavy.style.fontSize = z.Tagline;
            if (eye != null) eye.style.fontSize = Mathf.Max(14f, z.Hint);
            TraceTitle("RestoreTitleType", root);
        }

        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<VisualElement, string> TitleTraced =
            new System.Runtime.CompilerServices.ConditionalWeakTable<VisualElement, string>();

        /// <summary>Logs the wordmark's written and resolved face with the column state, editor and development only,
        /// and only in batch mode (CI) or with <see cref="TextFit.Trace"/> set. Repeats of the same state are skipped.</summary>
        [System.Diagnostics.Conditional("UNITY_EDITOR"), System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
        static void TraceTitle(string where, VisualElement root)
        {
            if (root == null || !TextFit.TraceOn) return;
            var word = root.Q<Label>("mm-kestrel");
            if (word == null) return;
            var title = root.Q("mm-title");
            var set = word.style.fontSize;
            string state = "set " + (set.keyword == StyleKeyword.Undefined ? set.value.value.ToString("0.###") : set.keyword.ToString())
                + " resolved " + word.resolvedStyle.fontSize.ToString("0.###")
                + " word " + word.layout.width.ToString("0.#") + "x" + word.layout.height.ToString("0.#")
                + " title " + (title != null ? title.layout.height.ToString("0.#") + (title.style.height.keyword == StyleKeyword.Undefined ? " pinned" : "") : "-")
                + " root " + root.layout.height.ToString("0.#")
                + (root.ClassListContains("kh-mm-wide") ? " wide" : "")
                + (root.userData is ColumnFit fit ? " fit@" + fit.Host.ToString("0.#") : "")
                + " | " + TextFit.HoldInfo(word);
            if (TitleTraced.TryGetValue(word, out var last) && last == where + state) return;
            TitleTraced.Remove(word);
            TitleTraced.Add(word, where + state);
            Debug.Log("[kh-title] " + where + ": " + state);
        }

        /// <summary>Eyebrow, wordmark and tagline when the title's layout height is not the content size.</summary>
        static float TitleBlock(MenuTypeScale.Sizes z)
        {
            float eye = Mathf.Max(11f, z.Title * 0.22f);
            return eye * MenuTypeScale.LineH + z.Title * 1.3f + z.Tagline * MenuTypeScale.LineH;
        }

        /// <summary>Removes the inline max-heights, the pinned title, and the clipped title fonts' box.
        /// Control heights and fonts belong to <see cref="ApplyScale"/>, which runs before this.</summary>
        static void ClearContainment(VisualElement root)
        {
            if (root == null) return;
            void Free(VisualElement el)
            {
                if (el == null) return;
                el.style.maxHeight = StyleKeyword.Null;
                el.style.flexShrink = 0;
            }
            Free(root.Q("mm-stats"));
            Free(root.Q("home-primary"));
            Free(root.Q("home-design"));
            foreach (var it in MainMenuCopy.Tiles) Free(root.Q("home-" + it.Id));
            var title = root.Q("mm-title");
            if (title == null) return;
            title.style.height = StyleKeyword.Null;
            title.style.minHeight = StyleKeyword.Null;
            title.style.maxHeight = StyleKeyword.Null;
            title.style.overflow = StyleKeyword.Null;
            title.style.flexShrink = StyleKeyword.Null;
        }

        static void ForgetColumnFit(VisualElement root)
        {
            if (root != null && root.userData is ColumnFit) root.userData = null;
        }

        /// <summary>Shows the real next mission on the LAUNCH bar when Career knows it. The static caption stays the fallback.</summary>
        public static void SetMissionLine(VisualElement root, string line)
        {
            if (root == null || string.IsNullOrEmpty(line)) return;
            var key = root.Q<Button>("home-primary");
            if (key == null) return;
            var state = key.userData as CtaState ?? new CtaState();
            key.userData = state;
            state.MissionLine = line;
            WriteCtaShort(root);
        }

        /// <summary>Paints the hero rocket in the open pad between the title and the controls.</summary>
        static void PlaceHero(VisualElement root, VisualElement full, HomeDuskBackdrop dusk)
        {
            if (root == null || full == null || dusk == null) return;
            float w = full.resolvedStyle.width;
            float h = full.resolvedStyle.height;
            if (w < 8f || h < 8f) return;
            float originY = full.worldBound.yMin;
            float originX = full.worldBound.xMin;
            var title = root.Q("mm-title");
            var stats = root.Q("mm-stats");
            var launch = root.Q("home-primary");
            float top = h * 0.16f;
            if (title != null && title.worldBound.height > 1f)
                top = title.worldBound.yMax - originY + 4f;
            bool wide = root.ClassListContains("kh-mm-wide");
            float left = w * 0.22f;
            float right = w * 0.78f;
            float bottom = h * 0.72f;
            if (wide)
            {
                if (stats != null && stats.worldBound.width > 1f)
                    left = stats.worldBound.xMax - originX + 8f;
                if (launch != null && launch.worldBound.width > 1f)
                    right = launch.worldBound.xMin - originX - 8f;
                bottom = h - MainMenuCopy.BarHeight(h, 0f);
            }
            else if ((stats != null && stats.worldBound.height > 1f) || (launch != null && launch.worldBound.height > 1f))
            {
                var top_ = stats != null && stats.worldBound.height > 1f ? stats : launch;
                bottom = top_.worldBound.yMin - originY - 6f;
                left = w * 0.18f;
                right = w * 0.82f;
            }
            float width = right - left;
            if (width < 24f || bottom - top < 24f) return;
            dusk.SetHero(new Rect(left, top, width, bottom - top), root.ClassListContains("kh-mm-reduce"));
        }

        // The Home hint strip is gated by the home.thrum flag only. Settings > Show corner character does not touch it (DECISIONS #72).
        static VisualElement ThrumStrip(VisualElement full)
        {
            var row = new Button { name = "home-thrum", text = string.Empty, tooltip = MainMenuCopy.ThrumLine };
            row.AddToClassList("kh-mm-thrum");
            row.AddToClassList("kh-mm-glass");
            row.AddToClassList("kh-mm-anim");
            row.style.backgroundColor = new Color(0f, 0f, 0f, 0f);
            row.style.borderTopWidth = 0f;
            row.style.borderRightWidth = 0f;
            row.style.borderBottomWidth = 0f;
            row.style.borderLeftWidth = 0f;
            var face = new VisualElement { name = "mm-thrum-portrait", pickingMode = PickingMode.Ignore };
            face.AddToClassList("kh-mm-thrum-portrait");
            var tex = Resources.Load<Texture2D>("Guide/thrum");
            if (tex != null)
            {
                tex.filterMode = FilterMode.Point;
                face.style.backgroundImage = new StyleBackground(tex);
            }
            var col = new VisualElement { pickingMode = PickingMode.Ignore };
            col.AddToClassList("kh-mm-col");
            var who = new Label("Thrum") { name = "mm-thrum-name", pickingMode = PickingMode.Ignore };
            who.AddToClassList("kh-mm-thrum-name");
            var line = new Label(MainMenuCopy.ThrumLine) { name = "mm-hint-line", pickingMode = PickingMode.Ignore };
            line.AddToClassList("kh-mm-hint");
            line.style.whiteSpace = WhiteSpace.Normal;
            col.Add(who); col.Add(line);
            row.Add(face); row.Add(col);
            row.clicked += () => ShowNote(full, UiIds.HomeThrumNote, "Thrum", MainMenuCopy.ThrumLine);
            return row;
        }

        static VisualElement StatsStrip(VisualElement full)
        {
            var row = new VisualElement { name = "mm-stats", pickingMode = PickingMode.Ignore };
            row.AddToClassList("kh-mm-stats"); row.AddToClassList("kh-mm-glass"); row.AddToClassList("kh-mm-anim");
            row.style.flexDirection = FlexDirection.Column;
            row.style.justifyContent = Justify.Center;
            // The USS padding would shrink the hit target inside the 46px box. Inset the words instead.
            row.style.paddingTop = 0f;
            row.style.paddingBottom = 0f;
            row.style.paddingLeft = 0f;
            row.style.paddingRight = 0f;
            var text = new VisualElement { pickingMode = PickingMode.Ignore };
            text.style.flexDirection = FlexDirection.Column;
            text.style.justifyContent = Justify.Center;
            text.style.flexGrow = 1;
            text.style.paddingTop = HomePhoneLayout.StatsPadY;
            text.style.paddingBottom = HomePhoneLayout.StatsPadY;
            // The words sit StatsPadX inside the card's border on both sides ("8.88M Kc · 20 patches" ran to the edge).
            text.style.paddingLeft = HomePhoneLayout.StatsPadX;
            text.style.paddingRight = HomePhoneLayout.StatsPadX;
            var pills = new VisualElement { pickingMode = PickingMode.Ignore };
            pills.style.flexDirection = FlexDirection.Row;
            pills.style.flexShrink = 0;
            pills.Add(Stat("mm-fuel", MainMenuCopy.FuelStat));
            pills.Add(Stat("mm-thrust", MainMenuCopy.ThrustStat));
            text.Add(pills);
            var line = new Label(HomeRecord.Line(0, 0, 1, 0)) { name = "mm-record", pickingMode = PickingMode.Ignore };
            line.AddToClassList("kh-mm-stat");
            line.style.whiteSpace = WhiteSpace.Normal;
            line.style.flexShrink = 0;
            text.Add(line);
            row.Add(text);
            // Covers the whole stats box, border included. Absolute offsets are measured from the padding box (inside
            // the 1 px border), so 0/0/0/0 made the hit 2 px shorter than the card: 42 on a 44 SE card (GameCI,
            // HomeChromeIsOnScreenAboveTheDuskPlate). -StatsBorder puts it on the border box, so the hit is the card's
            // height in panel px at every panel scale, and the card never goes under HitMin (ContainColumn's floor).
            var hit = new Button { name = UiIds.HomePatches, text = string.Empty, tooltip = "Patches. Flights you have cleared." };
            hit.AddToClassList(HitOverlayClass);
            hit.style.position = Position.Absolute;
            hit.style.left = -HomePhoneLayout.StatsBorder;
            hit.style.right = -HomePhoneLayout.StatsBorder;
            hit.style.top = -HomePhoneLayout.StatsBorder;
            hit.style.bottom = -HomePhoneLayout.StatsBorder;
            hit.style.marginTop = 0f;
            hit.style.marginBottom = 0f;
            hit.style.marginLeft = 0f;
            hit.style.marginRight = 0f;
            hit.style.paddingTop = 0f;
            hit.style.paddingBottom = 0f;
            hit.style.paddingLeft = 0f;
            hit.style.paddingRight = 0f;
            hit.style.backgroundColor = new Color(0f, 0f, 0f, 0f);
            hit.style.borderTopWidth = 0f;
            hit.style.borderRightWidth = 0f;
            hit.style.borderBottomWidth = 0f;
            hit.style.borderLeftWidth = 0f;
            hit.clicked += () =>
            {
                if (OpenPatches != null) OpenPatches();
                else ShowNote(full, UiIds.HomePatchesNote, "Patches", "Your patches are on this device once a flight is cleared.");
            };
            row.Add(hit);
            return row;
        }

        /// <summary>Rewrite the home record after the save is read. A missing save stays at zero.</summary>
        public static void SetRecord(VisualElement root, string line)
        {
            var label = root != null ? root.Q<Label>("mm-record") : null;
            if (label == null || string.IsNullOrEmpty(line)) return;
            label.userData = line;
            label.text = line;
            label.tooltip = line;
        }

        static Label Stat(string name, string text)
        {
            var line = new Label(text) { name = name, pickingMode = PickingMode.Ignore };
            line.AddToClassList("kh-mm-stat");
            return line;
        }

        static Button LaunchBar(Action launch, string missionLine)
        {
            var b = new Button(launch) { name = UiIds.HomePrimary, tooltip = MainMenuCopy.Launch.Spoken };
            b.AddToClassList("kh-button"); b.AddToClassList("kh-mm-launch"); b.AddToClassList("kh-mm-anim");
            // The dark lip is a child inside the button's rounded box, not an 8 px bottom border: UI Toolkit drew the
            // uneven border with its own corner arcs, so the lip stuck out under the button as an offset strip.
            b.style.overflow = Overflow.Hidden;
            b.Add(Lip());
            var lamp = new VisualElement { name = "lamp", pickingMode = PickingMode.Ignore }; lamp.AddToClassList("kh-mm-lamp"); lamp.AddToClassList("kh-mm-lamp--on");
            var col = new VisualElement { pickingMode = PickingMode.Ignore }; col.AddToClassList("kh-mm-col");
            var label = new Label(MainMenuCopy.Launch.Label) { name = "mm-launch-label", pickingMode = PickingMode.Ignore }; label.AddToClassList("kh-mm-launch-label");
            var cap = new Label(string.IsNullOrEmpty(missionLine) ? MainMenuCopy.Launch.Caption : missionLine) { name = "mm-launch-caption", pickingMode = PickingMode.Ignore };
            cap.AddToClassList("kh-mm-launch-caption");
            col.Add(label); col.Add(cap);
            var icon = new HomeGlyph("rocket") { name = "mm-launch-icon" };
            icon.AddToClassList("kh-mm-launch-icon");
            icon.Ink = Color.white;
            b.Add(lamp); b.Add(col); b.Add(icon);
            b.text = string.Empty;
            b.style.backgroundImage = new StyleBackground(HomeDuskBackdrop.LaunchFill());
            return b;
        }

        public const string LipName = "home-primary-lip";
        /// <summary>Hit-only overlays (the stats card's home-patches button) that cover their card on purpose.</summary>
        public const string HitOverlayClass = "kh-hit-overlay";
        public const float LipH = 6f;

        static VisualElement Lip()
        {
            var lip = new VisualElement { name = LipName, pickingMode = PickingMode.Ignore };
            lip.AddToClassList("kh-mm-launch-lip");
            lip.style.position = Position.Absolute;
            lip.style.left = 0f;
            lip.style.right = 0f;
            lip.style.bottom = 0f;
            lip.style.height = LipH;
            lip.style.backgroundColor = new Color(0x9A / 255f, 0x24 / 255f, 0x38 / 255f, 1f);
            lip.style.borderBottomLeftRadius = 18f;
            lip.style.borderBottomRightRadius = 18f;
            return lip;
        }

        static Button DesignBar(Action design)
        {
            var b = new Button(design) { name = UiIds.HomeDesign, tooltip = MainMenuCopy.Design.Spoken };
            b.AddToClassList("kh-button"); b.AddToClassList("kh-mm-design"); b.AddToClassList("kh-mm-anim");
            var lamp = new VisualElement { name = "lamp", pickingMode = PickingMode.Ignore }; lamp.AddToClassList("kh-mm-lamp"); lamp.AddToClassList("kh-mm-lamp--on");
            var col = new VisualElement { pickingMode = PickingMode.Ignore }; col.AddToClassList("kh-mm-col");
            var label = new Label(MainMenuCopy.Design.Label) { pickingMode = PickingMode.Ignore }; label.AddToClassList("kh-mm-design-label");
            var cap = new Label(MainMenuCopy.Design.Caption) { pickingMode = PickingMode.Ignore }; cap.AddToClassList("kh-mm-design-caption");
            col.Add(label); col.Add(cap);
            var icon = new HomeGlyph("blueprint") { name = "mm-design-icon" };
            icon.style.width = 22; icon.style.height = 22; icon.style.marginLeft = 8;
            b.Add(lamp); b.Add(col); b.Add(icon);
            b.text = string.Empty;
            return b;
        }

        static void Gear(VisualElement full)
        {
            var sheet = new VisualElement { name = UiIds.ScreenSettings };
            sheet.AddToClassList("kh-mm-sheet");
            sheet.style.display = DisplayStyle.None;
            sheet.style.flexDirection = FlexDirection.Column;
            sheet.style.overflow = Overflow.Hidden;
            // Scrim before any click handler that closes the sheet (CS0165 if HideSheet captures it unassigned).
            var scrim = new VisualElement { name = SettingsScrimName };
            scrim.style.position = Position.Absolute;
            scrim.style.left = 0f; scrim.style.right = 0f; scrim.style.top = 0f; scrim.style.bottom = 0f;
            scrim.style.backgroundColor = new Color(0.02f, 0.03f, 0.07f, 0.62f);
            scrim.style.display = DisplayStyle.None;
            void HideSheet()
            {
                sheet.style.display = DisplayStyle.None;
                scrim.style.display = DisplayStyle.None;
            }
            scrim.RegisterCallback<ClickEvent>(_ => HideSheet());
            sheet.RegisterCallback<GeometryChangedEvent>(_ => scrim.style.display = sheet.style.display.value);

            var title = new Label("Settings") { name = "settings-title", pickingMode = PickingMode.Ignore };
            title.AddToClassList("kh-mm-sheet-title");
            title.style.fontSize = 16;
            title.style.flexShrink = 0;
            SettingFont(title, "SpaceGrotesk-Bold");

            var list = new ScrollView(ScrollViewMode.Vertical) { name = "settings-list" };
            list.style.flexDirection = FlexDirection.Column;
            list.style.flexGrow = 1f;
            list.style.flexShrink = 1f;
            list.style.minHeight = 0f;
            list.style.alignItems = Align.Stretch;
            // L7 (live web): the sheet had both scrollbars and cut the On/Off chips. Never scroll sideways; rows stretch
            // to the viewport (a fixed row width plus the vertical bar is what made the horizontal one appear).
            list.mode = ScrollViewMode.Vertical;
            list.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            list.verticalScrollerVisibility = ScrollerVisibility.Auto;
            list.contentContainer.style.width = Length.Percent(100);
            // 1 px under the last row: rows wrap to fractional heights, and the last one ending flush with the content
            // box rounded 1 px past it.
            list.contentContainer.style.paddingBottom = 1f;

            var music = SettingButton(UiIds.SettingsMusic, "Music");
            var sound = SettingButton(UiIds.SettingsSound, "Sound");
            var uiSounds = SettingButton(UiIds.SettingsUiSounds, "Button sounds");
            var voice = SettingButton(UiIds.SettingsVoice, "Voice");
            var subtitles = SettingButton(UiIds.SettingsSubtitles, "Subtitles");
            var sandbox = SettingButton(UiIds.SettingsSandbox, "Sandbox");
            var motion = SettingButton(UiIds.SettingsReduceMotion, "Reduce motion");
            var flashing = SettingButton(UiIds.SettingsReduceFlashing, "Reduce flashing");
            var haptics = SettingButton(UiIds.SettingsHaptics, "Haptics");
            var fullDesigner = SettingButton(FullDesignerId, "Show full designer");
            var cornerCharacter = SettingButton(UiIds.SettingsCornerCharacter, CornerCharacterLabel);
            motion.tooltip = "Reduce motion. Holds the menu still.";
            flashing.tooltip = "Reduce flashing. Softens flashes and camera punch.";
            haptics.tooltip = "Haptics. Light taps for key moments.";
            // UX after #384/#436: two choice rows. Same row as the others, with a wider state chip for "Calls only".
            var commentary = SettingButton(UiIds.SettingsCommentary, Kestrel.Core.Features.ExperienceSettings.CommentaryLabel);
            var timeWarp = SettingButton(UiIds.SettingsTimeWarp, Kestrel.Core.Features.ExperienceSettings.TimeWarpLabel);
            WidenState(commentary, ChoiceStateW);
            WidenState(timeWarp, ChoiceStateW);

            void PaintMix()
            {
                PaintToggle(music, "Music", AudioPrefs.MusicMuted);
                PaintToggle(sound, "Sound", AudioPrefs.SfxMuted);
                PaintToggle(uiSounds, "Button sounds", AudioPrefs.UiSoundsMuted);
                uiSounds.tooltip = AudioPrefs.UiSoundsMuted
                    ? "Button sounds are off. Flight sounds still play."
                    : "Button sounds are on. Taps and the build panel's fix sounds.";
                PaintToggle(voice, "Voice", AudioPrefs.NarrationMuted);
                PaintCommentary();
                AudioBar.Sync(full);
            }
            void PaintCommentary()
            {
                var mode = AudioPrefs.CommentaryMode;
                PaintChoice(commentary, Kestrel.Core.Features.ExperienceSettings.CommentaryLabel,
                    Kestrel.Core.Features.ExperienceSettings.CommentaryState(mode), mode != Kestrel.Core.Flight.Narration.CommentaryMode.Off);
                commentary.tooltip = Kestrel.Core.Features.ExperienceSettings.CommentaryTooltip(mode);
            }
            void PaintTimeWarp()
            {
                var mode = Kestrel.Core.Features.ExperienceSettings.TimeWarp(PlayerPrefs.HasKey, k => PlayerPrefs.GetInt(k, 0));
                PaintChoice(timeWarp, Kestrel.Core.Features.ExperienceSettings.TimeWarpLabel,
                    Kestrel.Core.Features.ExperienceSettings.TimeWarpState(mode), mode == Kestrel.Core.Flight.TimeWarpMode.Auto);
                timeWarp.tooltip = Kestrel.Core.Features.ExperienceSettings.TimeWarpTooltip(mode);
            }
            void PaintSubs()
            {
                bool on = AudioPrefs.SubtitlesOn;
                PaintCaption(subtitles, AudioPrefs.Caption("Subtitles", !on), on);
                subtitles.tooltip = on ? "Subtitles are on." : "Subtitles are off.";
            }
            void PaintSandbox()
            {
                bool on = AudioPrefs.SandboxUnlocked;
                PaintCaption(sandbox, AudioPrefs.Caption("Sandbox", !on), on);
                sandbox.tooltip = on ? "Sandbox is available on the mission board." : "Sandbox is off. The mission board keeps it locked.";
            }
            void PaintFullDesigner()
            {
                bool on = Kestrel.Core.Features.ExperienceSettings.ShowFullDesigner(PlayerPrefs.HasKey, k => PlayerPrefs.GetInt(k, 0));
                PaintCaption(fullDesigner, "Show full designer", on);
                fullDesigner.tooltip = "Show full designer. " + FullDesignerNote + (on ? " On." : " Off.");
            }
            void PaintCornerCharacter()
            {
                bool on = GuideBoxDriver.SpriteOn();
                PaintCaption(cornerCharacter, CornerCharacterLabel, on);
                cornerCharacter.tooltip = CornerCharacterLabel + ". " + CornerCharacterNote + (on ? " On." : " Off.");
            }
            void PaintMotion()
            {
                bool on = PlayerPrefs.GetInt(MainMenuLayout.ReduceMotionPref, 0) != 0;
                PaintCaption(motion, on ? "Reduce motion on" : "Reduce motion", on);
                motion.tooltip = on ? "Reduce motion is on." : "Reduce motion is off.";
            }
            void PaintFlashing()
            {
                bool on = PlayerPrefs.GetInt(MainMenuLayout.ReduceFlashingPref, 0) != 0;
                PaintCaption(flashing, on ? "Reduce flashing on" : "Reduce flashing", on);
                flashing.tooltip = on ? "Reduce flashing is on." : "Reduce flashing is off.";
            }
            void PaintHaptics()
            {
                bool on = PlayerPrefs.GetInt(MainMenuLayout.HapticsPref, 1) != 0;
                PaintCaption(haptics, on ? "Haptics on" : "Haptics", on);
                haptics.tooltip = on ? "Haptics are on." : "Haptics are off.";
            }

            music.clicked += () => { AudioPrefs.SetMusicMuted(!AudioPrefs.MusicMuted); PaintMix(); };
            sound.clicked += () => { AudioPrefs.SetSfxMuted(!AudioPrefs.SfxMuted); PaintMix(); };
            uiSounds.clicked += () => { AudioPrefs.SetUiSoundsMuted(!AudioPrefs.UiSoundsMuted); PaintMix(); };
            voice.clicked += () => { AudioPrefs.SetNarrationMuted(!AudioPrefs.NarrationMuted); PaintMix(); };
            // Full, then Calls only, then Off. AudioPrefs keeps the old voice mute in step, so Voice repaints too.
            commentary.clicked += () => { AudioPrefs.SetCommentary(Kestrel.Core.Flight.Narration.Commentary.Next(AudioPrefs.CommentaryMode)); PaintMix(); };
            // FlightDriver reads kh.flight.timewarp at launch, so the next flight uses it.
            timeWarp.clicked += () =>
            {
                var cur = Kestrel.Core.Features.ExperienceSettings.TimeWarp(PlayerPrefs.HasKey, k => PlayerPrefs.GetInt(k, 0));
                Kestrel.Core.Features.ExperienceSettings.SetTimeWarp(Kestrel.Core.Features.ExperienceSettings.NextTimeWarp(cur), PlayerPrefs.SetInt);
                PlayerPrefs.Save();
                PaintTimeWarp();
            };
            subtitles.clicked += () =>
            {
                AudioPrefs.SetSubtitlesOn(!AudioPrefs.SubtitlesOn);
                PaintSubs();
                GuideSession.Engine?.PullSettings();
            };
            sandbox.clicked += () => { AudioPrefs.SetSandboxUnlocked(!AudioPrefs.SandboxUnlocked); PaintSandbox(); };
            motion.clicked += () =>
            {
                int cur = PlayerPrefs.GetInt(MainMenuLayout.ReduceMotionPref, 0);
                PlayerPrefs.SetInt(MainMenuLayout.ReduceMotionPref, cur == 0 ? 1 : 0);
                PlayerPrefs.Save();
                PaintMotion();
            };
            flashing.clicked += () =>
            {
                int cur = PlayerPrefs.GetInt(MainMenuLayout.ReduceFlashingPref, 0);
                PlayerPrefs.SetInt(MainMenuLayout.ReduceFlashingPref, cur == 0 ? 1 : 0);
                PlayerPrefs.Save();
                PaintFlashing();
            };
            haptics.clicked += () =>
            {
                int cur = PlayerPrefs.GetInt(MainMenuLayout.HapticsPref, 1);
                PlayerPrefs.SetInt(MainMenuLayout.HapticsPref, cur == 0 ? 1 : 0);
                PlayerPrefs.Save();
                PaintHaptics();
            };
            fullDesigner.clicked += () =>
            {
                bool next = !Kestrel.Core.Features.ExperienceSettings.ShowFullDesigner(PlayerPrefs.HasKey, k => PlayerPrefs.GetInt(k, 0));
                Kestrel.Core.Features.ExperienceSettings.SetShowFullDesigner(next, PlayerPrefs.SetInt);
                PlayerPrefs.Save();
                Kestrel.Core.Features.FeatureFlags.Active.ShowFullDesigner = next;
                PaintFullDesigner();
            };
            // The driver reads the pref every frame, so the portrait comes or goes the moment this is pressed.
            cornerCharacter.clicked += () =>
            {
                Kestrel.Core.Features.ExperienceSettings.SetCornerCharacter(!GuideBoxDriver.SpriteOn(), PlayerPrefs.SetInt);
                PlayerPrefs.Save();
                PaintCornerCharacter();
            };
            PaintMix();
            PaintSubs();
            PaintFullDesigner();
            PaintCornerCharacter();
            PaintSandbox();
            PaintMotion();
            PaintFlashing();
            PaintHaptics();
            PaintTimeWarp();

            list.Add(music);
            list.Add(sound);
            list.Add(uiSounds);
            list.Add(voice);
            list.Add(commentary);
            list.Add(SettingNote("settings-commentary-note", Kestrel.Core.Features.ExperienceSettings.CommentaryNote));
            list.Add(timeWarp);
            list.Add(SettingNote("settings-time-warp-note", Kestrel.Core.Features.ExperienceSettings.TimeWarpNote));
            list.Add(subtitles);
            list.Add(sandbox);
            list.Add(motion);
            list.Add(flashing);
            list.Add(haptics);
            {
                // Starter Home: Codex leaves the tiles and lives here (PHASED_DESIGNER_PLAN, Phase 1) while home.codexTile is off.
                var codex = SettingButton(UiIds.SettingsCodex, "Codex");
                codex.tooltip = "Codex. Parts, places and flight notes.";
                var state = codex.Q(codex.name + "-state");
                if (state != null) state.style.display = DisplayStyle.None;
                codex.style.paddingRight = 10;
                codex.style.backgroundColor = new Color(0.10f, 0.14f, 0.22f, 1f);
                codex.style.color = new Color(0.96f, 0.93f, 0.86f, 1f);
                codex.clicked += () => { sheet.style.display = DisplayStyle.None; var sc = full?.Q(SettingsScrimName); if (sc != null) sc.style.display = DisplayStyle.None; OpenCodexOrSoon(full); };
                list.Add(codex);
            }
            // STARTER_COPY.md Settings toggle: "Show full designer", default off, instant and reversible, no confirm.
            var fullNote = new Label(FullDesignerNote) { name = "settings-full-designer-note", pickingMode = PickingMode.Ignore };
            fullNote.style.fontSize = 14;
            fullNote.style.whiteSpace = WhiteSpace.Normal;
            fullNote.style.marginLeft = 10; fullNote.style.marginRight = 10; fullNote.style.marginBottom = 6;
            fullNote.style.color = new Color(0.86f, 0.84f, 0.78f, 1f);
            SettingFont(fullNote, "SpaceGrotesk-Medium");
            list.Add(fullDesigner);
            list.Add(fullNote);
            var cornerNote = new Label(CornerCharacterNote) { name = "settings-corner-character-note", pickingMode = PickingMode.Ignore };
            cornerNote.style.fontSize = 14;
            cornerNote.style.whiteSpace = WhiteSpace.Normal;
            cornerNote.style.marginLeft = 10; cornerNote.style.marginRight = 10; cornerNote.style.marginBottom = 6;
            cornerNote.style.color = new Color(0.86f, 0.84f, 0.78f, 1f);
            SettingFont(cornerNote, "SpaceGrotesk-Medium");
            list.Add(cornerCharacter);
            list.Add(cornerNote);

            // Optional campaign wipe: LAUNCH follows Cleared+1, so without this a mid-career player cannot open KH-1 as next.
            var restart = SettingButton(UiIds.SettingsRestartCareer, RestartCareerLabel);
            var restartState = restart.Q(restart.name + "-state");
            if (restartState != null) restartState.style.display = DisplayStyle.None;
            restart.style.paddingRight = 10;
            restart.style.backgroundColor = new Color(0.10f, 0.14f, 0.22f, 1f);
            restart.style.color = new Color(0.96f, 0.93f, 0.86f, 1f);
            restart.tooltip = RestartCareerTooltip;
            bool restartArmed = false;
            void PaintRestart()
            {
                restart.text = restartArmed ? RestartCareerConfirm : RestartCareerLabel;
                restart.style.backgroundColor = restartArmed
                    ? new Color(0.42f, 0.18f, 0.14f, 1f)
                    : new Color(0.10f, 0.14f, 0.22f, 1f);
                restart.tooltip = restartArmed ? RestartCareerConfirmTooltip : RestartCareerTooltip;
            }
            restart.clicked += () =>
            {
                if (!restartArmed)
                {
                    restartArmed = true;
                    PaintRestart();
                    return;
                }
                restartArmed = false;
                PaintRestart();
                RestartCareer?.Invoke();
                HideSheet();
            };
            PaintRestart();
            list.Add(restart);
            list.Add(SettingNote("settings-restart-career-note", RestartCareerNote));

            var close = new Button { name = UiIds.SettingsClose, text = "Close" };
            close.AddToClassList("kh-button");
            close.tooltip = "Close settings.";
            close.style.minHeight = 44;
            close.style.height = 44;
            close.style.fontSize = 14;
            close.style.flexShrink = 0;
            close.style.whiteSpace = WhiteSpace.Normal;
            // In the sheet's column under the list, not pinned over it: pinned to the sheet's bottom, Close sat on the
            // list's last rows whenever the row estimate came up short (GameCI RealTree: settings-full-designer-note on
            // settings-close at every size, 36 reports). In flow, the list ends where Close starts and scrolls inside
            // its own viewport, so nothing in it can draw on Close.
            close.style.position = Position.Relative;
            close.style.marginTop = SheetCloseGap;
            close.style.marginBottom = 0;
            close.style.marginLeft = 0;
            close.style.marginRight = 0;
            close.style.alignSelf = Align.Stretch;
            SettingFont(close, "SpaceGrotesk-Bold");
            close.clicked += HideSheet;

            sheet.Add(title);
            sheet.Add(list);
            sheet.Add(close);

            float fitW = -1f, fitH = -1f, measuredExtra = 0f;
            // After layout: when the rows came out taller than the estimate (wrapped note, theme Label chrome), grow the
            // sheet by the difference so the list does not scroll while the screen has room. Bounded, so it settles.
            void MeasureRows()
            {
                if (sheet.style.display.value == DisplayStyle.None) return;
                float rows = list.contentContainer.layout.height;
                float view = list.layout.height;
                if (float.IsNaN(rows) || float.IsNaN(view) || view < 1f) return;
                float short_ = rows - view;
                if (short_ <= 0.5f || measuredExtra > 400f) return;
                measuredExtra += Mathf.Ceil(short_);
                fitW = -1f;
                FitSheet();
            }
            list.contentContainer.RegisterCallback<GeometryChangedEvent>(_ => MeasureRows());
            list.RegisterCallback<GeometryChangedEvent>(_ => MeasureRows());
            void FitSheet()
            {
                if (full == null || sheet.style.display.value == DisplayStyle.None) return;
                float hostW = full.resolvedStyle.width;
                float hostH = full.resolvedStyle.height;
                if (hostW < 8f) hostW = full.worldBound.width;
                if (hostH < 8f) hostH = full.worldBound.height;
                if (hostW < 8f || hostH < 8f) return;
                if (Mathf.Abs(hostW - fitW) < 0.5f && Mathf.Abs(hostH - fitH) < 0.5f) return;
                fitW = hostW;
                fitH = hostH;
                // Under the gear when the rows fit; otherwise the top of the screen, so a 390-tall
                // landscape still keeps Close inside the window. The list scrolls; Close stays pinned.
                const float edge = 8f;
                // Sheet border and padding (1 + 12 top, 1 + SheetPadBottom), the title line and its margin, and Close
                // in flow under the list (its gap and 44 px).
                const float chrome = 1f + 12f + 24f + 8f + SheetCloseGap + 44f + SheetPadBottom + 1f;
                float width = Mathf.Min(320f, Mathf.Max(200f, hostW - 16f));
                float rowsH = 0f;
                foreach (var child in list.contentContainer.Children())
                {
                    if (child.style.display.value == DisplayStyle.None) continue;
                    if (child is Button) { rowsH += 44f + 2f; continue; }
                    if (child is TextElement note && !string.IsNullOrEmpty(note.text))
                    {
                        // The full-designer note wraps; measure it at the row width so the sheet does not need to scroll.
                        float noteW = Mathf.Max(80f, width - 24f - 20f);
                        var need = note.MeasureTextSize(note.text, noteW, VisualElement.MeasureMode.AtMost, 0f, VisualElement.MeasureMode.Undefined);
                        float h = float.IsNaN(need.y) || need.y < 1f ? 40f : need.y;
                        rowsH += h + 6f + 2f;
                    }
                }
                float content = chrome + rowsH + measuredExtra;
                // Under the gear, wherever the gear sits (iOS puts it at the safe top now, not the panel top).
                var gearEl = full.Q("home-settings");
                float below = 52f;
                if (gearEl != null && gearEl.layout.height > 1f && !float.IsNaN(gearEl.layout.yMax))
                    below = Mathf.Max(52f, gearEl.layout.yMax + edge);
                float roomBelowGear = hostH - below - edge;
                // Too tall to sit under the gear: start level with the gear (the safe top on iOS), never in the status bar.
                float level = gearEl != null && gearEl.layout.height > 1f && !float.IsNaN(gearEl.layout.yMin) ? Mathf.Max(edge, gearEl.layout.yMin) : edge;
                float top = content <= roomBelowGear ? below : level;
                float maxH = Mathf.Max(120f, hostH - top - edge);
                float height = Mathf.Min(content, maxH);
                float left = Mathf.Max(edge, hostW - width - edge);
                sheet.style.position = Position.Absolute;
                sheet.style.top = top;
                sheet.style.left = left;
                sheet.style.right = StyleKeyword.Auto;
                sheet.style.width = width;
                sheet.style.height = height;
                sheet.style.maxHeight = height;
                sheet.style.paddingBottom = SheetPadBottom;
                // The list takes what the title and Close leave (flex), never a fixed guess that could run under Close.
                list.style.height = StyleKeyword.Null;
                list.style.maxHeight = StyleKeyword.Null;
                list.style.minHeight = 0f;
                list.style.flexBasis = 0f;
                list.style.flexGrow = 1f;
                list.style.flexShrink = 1f;
                list.Query<Button>().ForEach(b =>
                {
                    if (b.name != null && b.name.StartsWith("settings-")) { b.style.width = StyleKeyword.Auto; b.style.alignSelf = Align.Stretch; }
                });
            }

            var gear = new Button { name = UiIds.HomeSettings, text = string.Empty, tooltip = "Settings. Sound, motion, accessibility." };
            gear.AddToClassList("kh-button"); gear.AddToClassList("kh-mm-gear"); gear.AddToClassList("kh-mm-anim");
            // .kh-button's 8 px vertical margin drew the gear 8 below its placed box, onto the eyebrow (SE, Starter Home).
            gear.style.marginTop = 0f; gear.style.marginBottom = 0f; gear.style.marginLeft = 0f; gear.style.marginRight = 0f;
            var mark = new HomeGlyph("gear");
            mark.style.width = 22; mark.style.height = 22;
            gear.Add(mark);
            gear.style.width = HomeCornerLayout.Gear;
            gear.style.height = HomeCornerLayout.Gear;
            gear.style.minWidth = HomeCornerLayout.Gear;
            gear.style.minHeight = HomeCornerLayout.Gear;
            gear.clicked += () =>
            {
                PaintMix();
                PaintSubs();
                PaintSandbox();
                PaintMotion();
                PaintFlashing();
                PaintHaptics();
                PaintFullDesigner();
                PaintCornerCharacter();
                restartArmed = false;
                PaintRestart();
                ApplySettingsFeatures(full);
                sheet.style.display = DisplayStyle.Flex;
                scrim.style.display = DisplayStyle.Flex;
                fitW = -1f;
                measuredExtra = 0f;
                FitSheet();
                scrim.BringToFront();
                sheet.BringToFront();
            };
            gear.tooltip = "Settings";
            if (full != null)
            {
                full.Add(gear);
                full.Add(scrim);
                full.Add(sheet);
                ApplySettingsFeatures(full);
            }
        }

        public const string FullDesignerId = UiIds.SettingsFullDesigner;
        public const string SettingsScrimName = "settings-scrim";
        /// <summary>Settings sheet: the gap above Close and the sheet's bottom padding under it.</summary>
        public const float SheetCloseGap = 8f, SheetPadBottom = 8f;

        public const string FullDesignerNote = "Every part and number, including Landing (legs and Haven). For older kids and engineers.";
        public const string CornerCharacterLabel = "Show corner character";
        public const string CornerCharacterNote = "A little helper in the corner. Off by default.";
        public const string RestartCareerLabel = "Restart career";
        public const string RestartCareerConfirm = "Confirm restart";
        public const string RestartCareerNote = "Opens KH-1 again. Bank, unlocks, and mission records reset. Your designs stay.";
        public const string RestartCareerTooltip = "Restart career. Starts again at KH-1.";
        public const string RestartCareerConfirmTooltip = "Confirm restart. Wipes campaign progress back to KH-1.";

        /// <summary>The Settings Codex row stands in for the Codex tile: shown only while home.codexTile is off.</summary>
        static void ApplySettingsFeatures(VisualElement full)
        {
            var codex = full != null ? full.Q("settings-codex") : null;
            if (codex != null) codex.style.display = HomeFeatures.On(HomeFeatures.CodexTile) ? DisplayStyle.None : DisplayStyle.Flex;
        }

        static void PaintToggle(Button b, string label, bool muted)
        {
            PaintCaption(b, AudioPrefs.Caption(label, muted), !muted);
            b.tooltip = label + ". " + b.text + ".";
        }

        /// <summary>Settings: the state chip for a choice row ("Calls only", "Auto") is wider than On/Off.</summary>
        public const float ChoiceStateW = 84f;

        static void WidenState(Button b, float w)
        {
            var state = b?.Q<Label>(b.name + "-state");
            if (state == null) return;
            state.style.width = w;
            b.style.paddingRight = w + 16f;
        }

        /// <summary>A choice row: the label stays put, the chip names the choice, green unless it is Off.</summary>
        static void PaintChoice(Button b, string caption, string choice, bool on)
        {
            PaintCaption(b, caption, on);
            var state = b?.Q<Label>(b.name + "-state");
            if (state != null) state.text = choice;
        }

        /// <summary>The short helper line under a Settings row (same look as the Show full designer note).</summary>
        static Label SettingNote(string name, string text)
        {
            var note = new Label(text) { name = name, pickingMode = PickingMode.Ignore };
            note.style.fontSize = 14;
            note.style.whiteSpace = WhiteSpace.Normal;
            note.style.marginLeft = 10; note.style.marginRight = 10; note.style.marginBottom = 6;
            note.style.color = new Color(0.86f, 0.84f, 0.78f, 1f);
            SettingFont(note, "SpaceGrotesk-Medium");
            return note;
        }

        static void PaintCaption(Button b, string caption, bool on)
        {
            if (b == null) return;
            b.text = caption;
            var state = b.Q<Label>(b.name + "-state");
            if (state != null) state.text = on ? "On" : "Off";
            b.style.backgroundColor = on
                ? new Color(0.15f, 0.40f, 0.32f, 1f)
                : new Color(0.10f, 0.14f, 0.22f, 1f);
            b.style.color = new Color(0.96f, 0.93f, 0.86f, 1f);
        }

        static Button SettingButton(string name, string label)
        {
            var b = new Button { name = name, text = label };
            b.AddToClassList("kh-button");
            b.style.minHeight = 44;
            b.style.height = StyleKeyword.Auto;
            b.style.fontSize = 14;
            b.style.whiteSpace = WhiteSpace.NoWrap;
            b.style.overflow = Overflow.Visible;
            b.style.unityTextAlign = TextAnchor.MiddleLeft;
            b.style.alignSelf = Align.Stretch;
            b.style.flexShrink = 0;
            b.style.marginTop = 0;
            b.style.marginBottom = 2;
            b.style.paddingLeft = 10;
            b.style.paddingRight = 56;
            var state = new Label("On") { name = name + "-state", pickingMode = PickingMode.Ignore };
            state.style.position = Position.Absolute;
            state.style.right = 8;
            state.style.top = 8;
            state.style.width = 40;
            state.style.height = 28;
            state.style.fontSize = 14;
            state.style.whiteSpace = WhiteSpace.NoWrap;
            state.style.unityTextAlign = TextAnchor.MiddleCenter;
            state.style.color = Color.white;
            state.style.backgroundColor = new Color(0.04f, 0.06f, 0.10f, 0.55f);
            SettingFont(state, "SpaceGrotesk-Bold");
            b.Add(state);
            SettingFont(b, "SpaceGrotesk-Medium");
            return b;
        }

        static void SettingFont(VisualElement el, string fontName)
        {
            if (el == null) return;
            var font = Resources.Load<Font>(MainMenuFonts.Dir + fontName);
            if (font == null) return;
            el.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromFont(font));
        }

        static void OpenCodexOrSoon(VisualElement full)
        {
            if (OpenCodex != null) OpenCodex();
            else ShowNote(full, UiIds.HomeCodexSoon, "Codex", "Coming soon.");
        }

        static void ShowNote(VisualElement host, string name, string title, string body)
        {
            if (host == null) return;
            var note = host.Q(name);
            if (note != null)
            {
                bool open = note.style.display.value != DisplayStyle.None;
                note.style.display = open ? DisplayStyle.None : DisplayStyle.Flex;
                if (!open) note.BringToFront();
                return;
            }
            note = new VisualElement { name = name };
            note.style.position = Position.Absolute;
            note.style.left = 12;
            note.style.right = 12;
            note.style.top = 64;
            note.style.paddingLeft = 12;
            note.style.paddingRight = 12;
            note.style.paddingTop = 12;
            note.style.paddingBottom = 12;
            note.style.backgroundColor = new Color(0.06f, 0.09f, 0.16f, 0.96f);
            note.style.flexDirection = FlexDirection.Column;
            var head = new Label(title) { pickingMode = PickingMode.Ignore };
            head.style.fontSize = 16;
            head.style.color = new Color(0.96f, 0.93f, 0.86f, 1f);
            head.style.whiteSpace = WhiteSpace.Normal;
            var copy = new Label(body) { name = name + "-body", pickingMode = PickingMode.Ignore };
            copy.style.fontSize = 14;
            copy.style.color = new Color(0.96f, 0.93f, 0.86f, 1f);
            copy.style.whiteSpace = WhiteSpace.Normal;
            copy.style.marginTop = 6;
            var close = new Button { name = name + "-close", text = "Close" };
            close.style.minHeight = 44;
            close.style.fontSize = 14;
            close.style.marginTop = 8;
            close.clicked += () => note.style.display = DisplayStyle.None;
            note.Add(head);
            note.Add(copy);
            note.Add(close);
            host.Add(note);
            note.BringToFront();
        }

        /// <summary>The tiles the phone column sizes: the MISSIONS row, then Test Flight's tile when it was built.</summary>
        static readonly MainMenuCopy.Item[] PhoneTiles = MainMenuCopy.Tiles.Concat(new[] { MainMenuCopy.TestFlight }).ToArray();

        /// <summary>Wide web: Test Flight's tile in its own box (WebHomeLayout), or a row in the scroll list.</summary>
        static void PlaceTestFlight(VisualElement root, VisualElement host, HudBox box, bool scroll, float sx, float sy)
        {
            var e = root.Q(TestFlightId);
            if (e == null) return;
            if (!scroll && !box.Live) { e.style.display = DisplayStyle.None; return; }
            e.style.display = DisplayStyle.Flex;
            PlaceAction(root, host, TestFlightId, box, scroll, sx, sy);
            e.style.paddingLeft = 10f * sx;
            e.style.paddingRight = 10f * sx;
            e.style.paddingTop = 10f * sy;
            e.style.paddingBottom = 10f * sy;
        }

        static Button Tile(MainMenuCopy.Item it, Action pressed)
        {
            bool open = it.Live || pressed != null;
            var b = new Button(open ? pressed : null) { name = "home-" + it.Id, tooltip = it.Spoken };
            b.AddToClassList("kh-button"); b.AddToClassList("kh-mm-tile"); b.AddToClassList("kh-mm-anim");
            if (open) b.AddToClassList("kh-mm-tile--focus"); else b.AddToClassList("kh-mm-tile--soon");
            var head = new VisualElement { pickingMode = PickingMode.Ignore }; head.AddToClassList("kh-mm-tile-head");
            var icon = new HomeGlyph(it.Id == "codex" ? "book" : it.Id == MainMenuCopy.TestFlight.Id ? "flask" : "orbit");
            // The glyph trails the name so "Missions" and "2 of 20 flown" start at the same tile inset (Trevor's zoom).
            // Same row budget as before (TileIcon stays reserved), so no caption gains a line on a 308-wide phone panel.
            icon.style.width = 18; icon.style.height = 18; icon.style.marginLeft = 6; icon.style.marginRight = 0; icon.style.flexShrink = 0;
            var name = new Label(it.Id == "codex" ? "Codex" : it.Id == MainMenuCopy.TestFlight.Id ? it.Label : "Missions") { pickingMode = PickingMode.Ignore }; name.AddToClassList("kh-mm-tile-name");
            name.style.flexGrow = 1; name.style.flexShrink = 1;
            head.Add(name); head.Add(icon);
            if (it.Live)
            {
                var lamp = new VisualElement { name = "lamp", pickingMode = PickingMode.Ignore }; lamp.AddToClassList("kh-mm-lamp"); lamp.AddToClassList("kh-mm-lamp--on"); head.Add(lamp);
            }
            var cap = new Label(it.Caption) { pickingMode = PickingMode.Ignore }; cap.AddToClassList("kh-mm-tile-caption");
            b.Add(head); b.Add(cap);
            b.text = string.Empty;
            b.SetEnabled(open);
            return b;
        }

        /// <summary>Applies MenuTypeScale to every piece of menu type and the heights derived from it. Inline styles,
        /// so they win over the USS defaults (which stay as the pre-layout fallback).</summary>
        public static void ApplyScale(VisualElement root, MenuTypeScale.Sizes z)
        {
            // The wordmark block (eyebrow, KESTREL, HEAVY) is owned by ContainColumn: it writes the design face
            // when the column fits and the cut face when it does not. A sealed TextFit face here would survive a
            // grow, because the label's own box follows that small face and nothing else re-fires the fit.
            void Font(string cls, float size, float trackEm, bool sealed_ = true)
            {
                root.Query(className: cls).ForEach(e =>
                {
                    float use = sealed_ ? TextFit.Cap(e, size) : size;
                    e.style.fontSize = use;
                    e.style.letterSpacing = use * trackEm;
                });
            }
            bool column = !root.ClassListContains("kh-mm-wide");   // the wide frame fits its own wordmark (ApplyWebWide)
            if (column) TextFit.Release(root.Q("mm-title"));
            Font("kh-mm-kestrel", z.Title, .04f, !column);
            Font("kh-mm-heavy", z.Tagline, .5f, !column);
            Font("kh-mm-launch-label", z.LaunchLabel, .10f);
            Font("kh-mm-launch-caption", z.LaunchCaption, 0f);
            Font("kh-mm-tile-caption", z.TileCaption, 0f);
            Font("kh-mm-soon", z.Soon, .15f);
            Font("kh-mm-hint", z.Hint, 0f);
            Font("kh-mm-eyebrow", Mathf.Max(14f, z.Hint), .12f, !column);
            Font("kh-mm-design-label", z.DesignLabel > 1f ? z.DesignLabel : Mathf.Max(14f, z.LaunchLabel * 0.72f), .03f);
            Font("kh-mm-design-caption", Mathf.Max(14f, z.LaunchCaption), 0f);
            var designLabel = root.Q(className: "kh-mm-design-label");
            if (designLabel != null)
            {
                designLabel.style.whiteSpace = WhiteSpace.Normal;
                designLabel.style.textOverflow = TextOverflow.Clip;
            }
            var designCaption = root.Q(className: "kh-mm-design-caption");
            if (designCaption != null)
            {
                designCaption.style.whiteSpace = WhiteSpace.Normal;
                designCaption.style.textOverflow = TextOverflow.Clip;
            }
            Font("kh-mm-thrum-name", Mathf.Max(14f, z.Hint), 0f);
            // Explicit heights (not min-height) so the block is exactly what MenuTypeScale computed; Unity cannot inflate it.
            // The title must not flex-shrink before ContainColumn measures it, or a short column reads height 0 and never caps.
            root.style.paddingTop = MenuTypeScale.TopPadFor(column && HasCreditsBar(root)); root.style.paddingBottom = z.HintBand;
            var title = root.Q("mm-title");
            if (title != null) title.style.flexShrink = 0;
            var stats = root.Q("mm-stats");
            if (stats != null)
            {
                stats.style.height = z.StatsH; stats.style.minHeight = z.StatsH; stats.style.flexShrink = 0;
                stats.style.marginBottom = MenuTypeScale.Gap;
            }
            root.Query(className: "kh-mm-stat").ForEach(e => e.style.fontSize = z.StatFont);
            var launch = root.Q("home-primary");
            if (launch != null)
            {
                launch.style.height = z.LaunchH; launch.style.minHeight = z.LaunchH; launch.style.flexShrink = 0;
                launch.style.marginTop = 0; launch.style.marginBottom = MenuTypeScale.Gap;
                float padH = HomePhoneLayout.LaunchPadH(z.Scale), padV = HomePhoneLayout.LaunchPadV(z.Scale);
                launch.style.paddingLeft = padH; launch.style.paddingRight = padH; launch.style.paddingTop = padV; launch.style.paddingBottom = padV + LipH;
            }
            var design = root.Q("home-design");
            if (design != null)
            {
                design.style.height = z.DesignH; design.style.minHeight = z.DesignH; design.style.flexShrink = 0;
                design.style.marginTop = 0; design.style.marginBottom = MenuTypeScale.Gap;
                design.style.paddingLeft = 12f; design.style.paddingRight = 12f;
                design.style.paddingTop = HomePhoneLayout.DesignPadY; design.style.paddingBottom = HomePhoneLayout.DesignPadY;
            }
            var hintLine = root.Q("mm-hint-line");
            if (hintLine != null)
            {
                hintLine.style.whiteSpace = WhiteSpace.Normal;
                hintLine.style.textOverflow = TextOverflow.Clip;
            }
            foreach (var it in PhoneTiles)
            {
                var b = root.Q("home-" + it.Id); if (b == null) continue;
                b.style.height = z.TileH; b.style.minHeight = z.TileH; b.style.flexShrink = 0;
                b.style.marginTop = 0; b.style.marginBottom = MenuTypeScale.Gap;
                b.style.paddingLeft = z.Pad; b.style.paddingRight = z.Pad; b.style.paddingTop = z.Pad; b.style.paddingBottom = z.Pad;
                var head = b.Q(className: "kh-mm-tile-head");
                if (head != null) head.style.minHeight = Mathf.Max(22f, z.TileName * MenuTypeScale.LineH);
                var cap = b.Q(className: "kh-mm-tile-caption");
                if (cap != null) { cap.style.marginTop = 3f; cap.style.marginLeft = 0; cap.style.marginRight = 0; cap.style.paddingLeft = 0; cap.style.paddingRight = 0; }
                if (head != null) head.style.justifyContent = Justify.FlexStart;
                var name = b.Q(className: "kh-mm-tile-name");
                if (name != null)
                {
                    // The drawn name ("Missions") beside its glyph and lamp, not "MISSIONS" alone: the name sat on the lamp.
                    float n = Mathf.Min(MenuTypeScale.FitName(z, it.Label, !it.Live), MenuTypeScale.FitShownName(z, ((Label)name).text, it.Live));
                    name.style.flexGrow = 1;
                    name.style.fontSize = n; name.style.letterSpacing = n * .03f;
                    // No Label chrome and no shrink: the width was budgeted from the font metrics (with NameSlack).
                    name.style.marginLeft = 0; name.style.marginRight = 0; name.style.paddingLeft = 0; name.style.paddingRight = 0;
                    name.style.flexShrink = 0; name.style.textOverflow = TextOverflow.Clip;
                }
                var soon = b.Q(className: "kh-mm-soon");
                if (soon != null) { soon.style.marginLeft = 4f; soon.style.marginTop = 0; soon.style.marginBottom = 0; soon.style.paddingLeft = 4f; soon.style.paddingRight = 4f; soon.style.paddingTop = 0; soon.style.paddingBottom = 0; }
            }
            if (column) ApplyPhoneBlocks(root, z);
        }

        /// <summary>Undo <see cref="ApplyPhoneBlocks"/> when the frame turns wide, so the landscape row keeps its own look.</summary>
        /// <summary>Line box a Home card label is guaranteed in the phone column: TextCore's glyph block is 1.22 em
        /// (Fraunces) to 1.28 em (Space Grotesk), so 1.3 holds one line and stays under the 1.4 MenuTypeScale budgets.</summary>
        public const float CardTextLine = 1.3f;

        /// <summary>Phone column: the tile names and captions and the DESIGN FIRST label and caption carry no vertical
        /// Label chrome, so the card heights HomePhoneLayout budgets (border + pad + n x 1.4 em lines) are what the
        /// labels really take. The runtime theme's Label padding and margin were not in those budgets: DESIGN FIRST's
        /// column ran ~18 px past its 51 px card (the label's top 3 px above it, SE), and a tile name was squeezed to an
        /// 8 px content box that TextFit then shrank to its 10 px floor (GameCI RealTree, 15 reports). A tile name
        /// also gets a one-line min height, so a tight tile can never crush it below its own glyphs.
        /// <paramref name="phone"/> false puts the stylesheet back (the wide frame sizes these cards itself).</summary>
        static void CardLabelChrome(VisualElement root, bool phone)
        {
            void Zero(VisualElement e, float minH)
            {
                if (e == null) return;
                if (phone)
                {
                    e.style.paddingTop = 0f; e.style.paddingBottom = 0f;
                    e.style.marginBottom = 0f;
                    if (minH > 0f) e.style.minHeight = minH;
                }
                else
                {
                    e.style.paddingTop = StyleKeyword.Null; e.style.paddingBottom = StyleKeyword.Null;
                    e.style.marginBottom = StyleKeyword.Null;
                    if (minH > 0f) e.style.minHeight = StyleKeyword.Null;
                }
            }
            float Face(VisualElement e)
            {
                var set = e.style.fontSize;
                if (set.keyword == StyleKeyword.Undefined && set.value.value > 0f) return set.value.value;
                float r = e.resolvedStyle.fontSize;
                return float.IsNaN(r) ? 0f : r;
            }
            foreach (var it in MainMenuCopy.Tiles)
            {
                var b = root.Q("home-" + it.Id);
                if (b == null) continue;
                var name = b.Q(className: "kh-mm-tile-name");
                if (name != null)
                {
                    Zero(name, Mathf.Ceil(Face(name) * CardTextLine));
                    if (phone) name.style.marginTop = 0f; else name.style.marginTop = StyleKeyword.Null;
                }
                // The caption keeps its 3 px top margin (ApplyScale); only the padding and bottom margin go.
                Zero(b.Q(className: "kh-mm-tile-caption"), 0f);
            }
            // LAUNCH/CONTINUE: the theme's Label padding and margins made the label + caption column 64 px in a 48 px
            // content box (GameCI, 390x844 shell, starter no save: label top 474 over a button at 475). Same as the
            // other cards: no vertical Label chrome, whole-pixel line boxes. LaunchH budgets 1.4 em per line.
            var key = root.Q("home-primary");
            if (key != null)
                foreach (var cls in new[] { "kh-mm-launch-label", "kh-mm-launch-caption" })
                {
                    var l = key.Q(className: cls);
                    if (l == null) continue;
                    Zero(l, Mathf.Ceil(Face(l) * CardTextLine));
                    if (phone) l.style.marginTop = 0f; else l.style.marginTop = StyleKeyword.Null;
                }
            var design = root.Q("home-design");
            if (design != null)
            {
                // The label gets a ceil'd line box (TextCore measures 18 for a 14.4 px face, the layout gave 17) and
                // the caption sits HomePhoneLayout.DesignGap below it; DesignH budgets both. Side padding/margins go
                // too, so the caption has the width DesignChromeX assumed and stays on the lines it was budgeted.
                foreach (var cls in new[] { "kh-mm-design-label", "kh-mm-design-caption" })
                {
                    var l = design.Q(className: cls);
                    bool label = cls == "kh-mm-design-label";
                    if (l == null) continue;
                    Zero(l, label ? Mathf.Ceil(Face(l) * CardTextLine) : 0f);
                    if (phone)
                    {
                        l.style.marginTop = label ? 0f : HomePhoneLayout.DesignGap;
                        l.style.marginLeft = 0f; l.style.marginRight = 0f;
                        l.style.paddingLeft = 0f; l.style.paddingRight = 0f;
                    }
                    else
                    {
                        l.style.marginTop = StyleKeyword.Null;
                        l.style.marginLeft = StyleKeyword.Null; l.style.marginRight = StyleKeyword.Null;
                        l.style.paddingLeft = StyleKeyword.Null; l.style.paddingRight = StyleKeyword.Null;
                    }
                }
            }
        }

        static void ResetPhoneBlocks(VisualElement root)
        {
            CardLabelChrome(root, false);
            var record = root.Q<Label>("mm-record");
            if (record != null && record.userData is string full) record.text = full;
            if (record != null) record.style.whiteSpace = WhiteSpace.Normal;
            var strip = root.Q("home-thrum");
            if (strip == null) return;
            strip.style.paddingLeft = StyleKeyword.Null; strip.style.paddingRight = StyleKeyword.Null;
            strip.style.paddingTop = StyleKeyword.Null; strip.style.paddingBottom = StyleKeyword.Null;
            strip.style.alignItems = StyleKeyword.Null;
            strip.style.justifyContent = StyleKeyword.Null;
            var face = strip.Q("mm-thrum-portrait");
            if (face != null) face.style.marginTop = StyleKeyword.Null;
            foreach (var id in new[] { "mm-thrum-name", "mm-hint-line" })
            {
                var l = strip.Q<Label>(id);
                if (l != null) { l.style.unityTextAlign = StyleKeyword.Null; l.style.minHeight = StyleKeyword.Null; }
            }
        }

        /// <summary>Phone column: the stats card holds its two lines, and Thrum's strip reads left to right with the name
        /// over the words (a Button centres its children's text by default, so "Thrum" floated mid-strip).</summary>
        /// <summary>Backstop for the DESIGN FIRST budget (DesignCaptionLines): if TextCore still wraps the caption to more
        /// lines than MenuTypeScale counted, the card takes its measured content height instead of letting the caption
        /// fall out of the bottom (GameCI, 390x844 shell, no save: caption bottom 448 in a 447 card). A card that
        /// ContainColumn has cut (max-height set) keeps the cut.</summary>
        static void DesignGrowsToItsText(VisualElement root)
        {
            var design = root.Q("home-design");
            var col = design?.Q(className: "kh-mm-col");
            if (col == null || design.ClassListContains("kh-mm-design--grows")) return;
            design.AddToClassList("kh-mm-design--grows");
            void Grow()
            {
                if (design.panel == null || design.resolvedStyle.display == DisplayStyle.None) return;
                var host = design.parent;
                while (host != null && !host.ClassListContains("kh-mm-wide")) host = host.parent;
                if (host != null) return;
                var cut = design.style.maxHeight;
                if (cut.keyword == StyleKeyword.Undefined && cut.value.value > 0f) return;
                var r = design.resolvedStyle;
                float need = Mathf.Ceil(col.layout.height + r.borderTopWidth + r.borderBottomWidth + r.paddingTop + r.paddingBottom);
                if (need <= r.height + 0.5f) return;
                design.style.height = need;
                design.style.minHeight = need;
            }
            // Both: ApplyScale can write the budget back onto the card while the column's own size stays put.
            col.RegisterCallback<GeometryChangedEvent>(_ => Grow());
            design.RegisterCallback<GeometryChangedEvent>(_ => Grow());
        }

        static void ApplyPhoneBlocks(VisualElement root, MenuTypeScale.Sizes z)
        {
            float grid = z.Column > 1f ? z.Column : z.TileW / HomePhoneLayout.TileShare;
            CardLabelChrome(root, true);
            DesignGrowsToItsText(root);
            var stats = root.Q("mm-stats");
            if (stats != null)
            {
                stats.style.overflow = Overflow.Hidden;
                var record = root.Q<Label>("mm-record");
                if (record != null)
                {
                    string full = record.userData as string ?? record.text;
                    float inner = grid - 2f * HomePhoneLayout.StatsBorder - 2f * HomePhoneLayout.StatsPadX;
                    record.text = HomeTypeMetrics.Fits(HomeFace.GroteskMedium, full, z.StatFont, inner) ? full : HomeRecord.Short(full);
                    record.style.whiteSpace = WhiteSpace.NoWrap;
                    record.style.overflow = Overflow.Hidden;
                }
                stats.Query(className: "kh-mm-stat").ForEach(e =>
                {
                    e.style.marginLeft = 0; e.style.marginRight = 0; e.style.marginTop = 0; e.style.marginBottom = 0;
                    e.style.paddingLeft = 0; e.style.paddingRight = 0; e.style.paddingTop = 0; e.style.paddingBottom = 0;
                    e.style.flexShrink = 0;
                    e.style.unityTextAlign = TextAnchor.MiddleLeft;
                });
                var fuel = root.Q("mm-fuel");
                if (fuel != null) fuel.style.marginRight = z.StatFont * 0.5f;
            }
            var strip = root.Q("home-thrum");
            if (strip != null)
            {
                strip.style.marginLeft = 0; strip.style.marginRight = 0; strip.style.marginTop = 0; strip.style.marginBottom = 0;
                strip.style.paddingLeft = HomePhoneLayout.ThrumPadX; strip.style.paddingRight = HomePhoneLayout.ThrumPadX;
                strip.style.paddingTop = HomePhoneLayout.ThrumPadY; strip.style.paddingBottom = HomePhoneLayout.ThrumPadY;
                strip.style.flexDirection = FlexDirection.Row;
                strip.style.alignItems = Align.FlexStart;
                strip.style.justifyContent = Justify.FlexStart;
                var face = strip.Q("mm-thrum-portrait");
                if (face != null) face.style.marginTop = 4f;
                var col = face != null ? face.parent?.Q(className: "kh-mm-col") : null;
                if (col == null) col = strip.Q(className: "kh-mm-col");
                if (col != null)
                {
                    col.style.flexGrow = 1; col.style.flexShrink = 1;
                    col.style.alignItems = Align.Stretch;
                    col.style.justifyContent = Justify.FlexStart;
                }
                foreach (var id in new[] { "mm-thrum-name", "mm-hint-line" })
                {
                    var l = strip.Q<Label>(id);
                    if (l == null) continue;
                    l.style.unityTextAlign = TextAnchor.UpperLeft;
                    l.style.alignSelf = Align.Stretch;
                    l.style.marginLeft = 0; l.style.marginRight = 0; l.style.paddingLeft = 0; l.style.paddingRight = 0;
                    l.style.paddingTop = 0; l.style.paddingBottom = 0; l.style.marginTop = 0; l.style.marginBottom = 0;
                    // Whole-pixel line boxes: the hint line starts where the name ends, and a fractional name height
                    // put that start on a half pixel that Yoga rounded 1 px past the column's bottom.
                    float fs = l.style.fontSize.keyword == StyleKeyword.Undefined && l.style.fontSize.value.value > 0f ? l.style.fontSize.value.value : Mathf.Max(14f, z.Hint);
                    int lines = id == "mm-hint-line" ? Mathf.Max(1, z.ThrumLines) : 1;
                    l.style.minHeight = Mathf.Ceil(lines * fs * CardTextLine);
                }
            }
        }

        /// <summary>The hero lift from where the title block and the LAUNCH bar really ended up (layout rects, no intro translate);
        /// the estimate from MenuTypeScale is used until the first layout and as a floor.</summary>
        static float MeasureLift(VisualElement root, VisualElement safe, VisualElement full, MenuTypeScale.Sizes z, float h, float topInset)
        {
            float controlsTop = z.ControlsTop, titleBottom = z.TitleBottom;
            var stats = root.Q("mm-stats"); var launch = root.Q("home-primary"); var title = root.Q("mm-title");
            float baseY = topInset + root.layout.y;
            var topControl = stats != null && stats.layout.height > 1f ? stats : launch;
            if (topControl != null && topControl.layout.height > 1f) controlsTop = Mathf.Min(controlsTop, baseY + topControl.layout.yMin);
            if (title != null && title.layout.height > 1f) titleBottom = Mathf.Max(titleBottom, baseY + title.layout.yMax);
            return MenuTypeScale.HeroLift(h, titleBottom, controlsTop);
        }

        /// <summary>Intro per motion-spec.md: elements start hidden (kh-mm-anim) and get kh-mm-in on a staggered schedule.
        /// Reduce Motion: shown at once, transitions are zeroed by kh-mm-reduce.</summary>
        public static void PlayIntro(VisualElement root, VisualElement full, bool reduceMotion)
        {
            Action<VisualElement, string> show = (el, id) =>
            {
                if (el == null) return;
                if (reduceMotion) el.AddToClassList("kh-mm-in");
                else el.schedule.Execute(() => el.AddToClassList("kh-mm-in")).StartingIn(MainMenuCopy.IntroDelayMs(id));
            };
            show(root.Q("mm-title"), "title");
            show(root.Q("mm-stats"), "stats");
            show(root.Q("home-primary"), "launch");
            show(root.Q("home-design"), "design");
            foreach (var it in MainMenuCopy.Tiles) show(root.Q("home-" + it.Id), it.Id);
            show(root.Q("home-thrum"), "codex");
            if (full != null) show(full.Q("home-settings"), "gear");
            if (!reduceMotion) Breathe(root.Q("mm-launch-icon"));
        }

        /// <summary>LAUNCH glyph pulses on opacity over 2.4s. Transform-free, and skipped when motion is reduced.</summary>
        static void Breathe(VisualElement icon)
        {
            if (icon == null) return;
            float t0 = Time.realtimeSinceStartup;
            icon.schedule.Execute(() =>
            {
                float phase = ((Time.realtimeSinceStartup - t0) % 2.4f) / 2.4f;
                float s = 0.5f + 0.5f * Mathf.Sin(phase * Mathf.PI * 2f);
                icon.style.opacity = 0.62f + 0.38f * s;
            }).Every(48);
        }

        /// <summary>Film-reel bar: dark band with sprocket holes. Painter2D, static.</summary>
        public sealed class Reel : VisualElement
        {
            public Reel() { pickingMode = PickingMode.Ignore; generateVisualContent += Draw; }
            void Draw(MeshGenerationContext ctx)
            {
                var r = contentRect; if (r.width <= 0 || r.height <= 0) return;
                var p = ctx.painter2D; p.fillColor = new Color32(0x28, 0x24, 0x28, 255);
                float hole = Mathf.Clamp(r.height * 0.16f, 6f, 16f), pitch = hole * 2.6f, y = (r.height - hole) * 0.5f;
                if (r.height < hole * 2f) return;
                y = ClassListContains("kh-mm-bar-top") ? Mathf.Min(y, r.height - hole - 4f) : Mathf.Max(y, 4f);
                for (float x = pitch * 0.5f; x < r.width; x += pitch)
                {
                    p.BeginPath(); p.MoveTo(new Vector2(x, y)); p.LineTo(new Vector2(x + hole, y)); p.LineTo(new Vector2(x + hole, y + hole * 0.8f)); p.LineTo(new Vector2(x, y + hole * 0.8f)); p.ClosePath(); p.Fill();
                }
            }
        }
    }
}
