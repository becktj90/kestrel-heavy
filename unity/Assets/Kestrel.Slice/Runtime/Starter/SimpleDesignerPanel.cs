// Simple designer v2 (Trevor 12-05; mockups /workspace/kh-redesign 01-build, 02-change, 03-advanced). Replaces the
// Starter sheet on the pad: a mission chip and the one bank chip on top, one live "WILL IT MAKE ORBIT?" meter, a big
// drawn rocket that changes the moment a choice does, and a fixed sheet of big cards (stages, main engine, fuel tank,
// payload), Undo / Test flight / LAUNCH, and an opt-in Advanced view. The meter is SimpleDesigner.Read: the launch
// predictor's flight of the exact design LAUNCH flies, so LAUNCH is off while it reads NO. Every element is pinned to a
// Kestrel.Core.Designer.SimpleDesignerLayout box, so the Core size tests check the same rectangles. Help is a popover
// over the sky; it never inserts a row. No animation: state changes are instant (photosensitivity-safe).
using System;
using System.Collections.Generic;
using System.Globalization;
using Kestrel.Core.Designer;
using Kestrel.Core.Flight;
using Kestrel.Core.Ui;
using UnityEngine;
using UnityEngine.UIElements;

namespace Kestrel.Slice
{
    public sealed class SimpleDesignerPanel
    {
        public const string RootName = UiIds.ScreenStarter;

        // base.css palette
        static readonly Color SkyTop = Hex(0x0d1428), SkyMid = Hex(0x1d2550);
        static readonly Color CardBg = new Color(13f / 255f, 20f / 255f, 40f / 255f, 0.86f);
        static readonly Color CardLine = new Color(1f, 1f, 1f, 0.12f);
        static readonly Color SheetBg = Hex(0x0f1730);
        static readonly Color OptionBg = Hex(0x1a2446), OptionOn = Hex(0x2a2a3e);
        static readonly Color Cream = Hex(0xF6EBD2), Muted = Hex(0x9fb0d0), Dim = Hex(0x8c9bbd);
        static readonly Color Ok = Hex(0x66D68C), Warn = Hex(0xF2B33D), Bad = Hex(0xF2543D), Teal = Hex(0x46D9CC);
        static readonly Color Track = Hex(0x23304f), Go = Hex(0xe8452f), GoOff = new Color(0.45f, 0.18f, 0.20f, 1f);
        static readonly Color ChipGood = new Color(0.25f, 0.62f, 0.40f, 0.30f), ChipBad = new Color(0.95f, 0.33f, 0.24f, 0.25f), ChipFlat = new Color(1f, 1f, 1f, 0.10f);
        static readonly Color ProblemBg = new Color(0.95f, 0.33f, 0.24f, 0.14f);

        public event Action LaunchRequested;
        public event Action BackRequested;
        public event Action TestRequested;
        /// <summary>Kept for the host's camera hook; the rocket is drawn by this panel, so it fires only on a relayout.</summary>
        public event Action RocketBoxChanged;

        /// <summary>The career bank in whole Kc (the one currency Home shows). Null hides the chip.</summary>
        public Func<long> BankKc { get; set; }

        public StarterRocket Rocket { get; }
        public VisualElement Root { get; }
        public SimpleDesignerFrame Frame { get; private set; }
        public SimpleMeterReading Meter { get; private set; } = new SimpleMeterReading();
        public SimpleFix Fix { get; private set; }
        public bool LaunchReady => Meter.LaunchOn;
        public SimpleRow LastRow { get; private set; } = SimpleRow.None;
        public SimpleRow HelpOpen { get; private set; } = SimpleRow.None;
        public bool AdvancedOpen { get; private set; }
        public bool Visible => shown && Root.resolvedStyle.display != DisplayStyle.None;
        public int UndoDepth => undo.Count;

        readonly VisualElement sky, rocketBox, meter, bar, fill, starBand, target, chipsRow, problem, sheet, popover;
        readonly SimpleRocketView rocketView;
        readonly Label mission, missionSub, bank, question, verdict, targetLabel, legend, starLine, problemText, popText, payload, advanced, callout;
        readonly Button back, fixButton, undoBtn, testBtn, launch, stagesHelp, engineHelp, tankHelp;
        readonly Label stagesLabel, engineLabel, tankLabel;
        readonly Card[] stageCards = new Card[3], engineCards = new Card[3], tankCards = new Card[4];
        readonly List<Label> partLabels = new List<Label>();
        readonly List<Label> chipLabels = new List<Label>();
        readonly SimpleAdvancedView advancedView;
        int verdictsSeen = -1;
        readonly Stack<StarterChoice> undo = new Stack<StarterChoice>();
        StarterChoice before;
        bool hasBefore, testShown = true, shown = true, laidOut, wasYes;
        float upp = 1f, wPt, hPt, safeT, safeB, safeL, safeR;

        sealed class Card
        {
            public Button Box;
            public Label Title, Small;
            public VisualElement Icon;
        }

        public SimpleDesignerPanel(StarterRocket rocket, VisualElement parent, int insertAt = -1)
        {
            Rocket = rocket ?? throw new ArgumentNullException(nameof(rocket));
            Rocket.NeighbourSource = SimpleDesigner.Neighbours;
            Root = new VisualElement { name = RootName, pickingMode = PickingMode.Ignore };
            Root.style.position = Position.Absolute;
            Root.style.left = 0f; Root.style.top = 0f; Root.style.right = 0f; Root.style.bottom = 0f;

            // The sky covers the 3D pad: the rocket is drawn big and off the tower, as the mockup has it.
            sky = new VisualElement { name = "simple-sky", pickingMode = PickingMode.Position };
            sky.style.position = Position.Absolute;
            sky.style.left = 0f; sky.style.top = 0f; sky.style.right = 0f; sky.style.bottom = 0f;
            sky.style.backgroundColor = SkyMid;
            sky.RegisterCallback<PointerDownEvent>(_ => CloseHelp());
            Root.Add(sky);
            var skyTop = new VisualElement { name = "simple-sky-top", pickingMode = PickingMode.Ignore };
            skyTop.style.position = Position.Absolute;
            skyTop.style.left = 0f; skyTop.style.top = 0f; skyTop.style.right = 0f; skyTop.style.height = Length.Percent(40);
            skyTop.style.backgroundColor = SkyTop;
            sky.Add(skyTop);

            rocketBox = new VisualElement { name = UiIds.StarterRocket, pickingMode = PickingMode.Ignore };
            rocketBox.tooltip = "Your rocket. It changes the moment you change a choice.";
            rocketView = new SimpleRocketView { name = "simple-rocket-art" };
            rocketView.style.position = Position.Absolute;
            rocketView.style.left = 0f; rocketView.style.top = 0f; rocketView.style.right = 0f; rocketView.style.bottom = 0f;
            rocketBox.Add(rocketView);
            callout = Text("simple-callout", 12f, Hex(0x1b1406), true, false);
            callout.style.backgroundColor = Warn;
            callout.style.position = Position.Absolute;
            callout.style.paddingLeft = 8f; callout.style.paddingRight = 8f;
            callout.style.display = DisplayStyle.None;
            rocketBox.Add(callout);
            Root.Add(rocketBox);

            // ---- top bar ----
            back = new Button(() => BackRequested?.Invoke()) { name = UiIds.StarterBack, text = "<", tooltip = StarterScreen.BackHint };
            Style(back, new Color(1f, 1f, 1f, 0.08f), Cream, true);
            Root.Add(back);
            var chip = new VisualElement { name = UiIds.StarterTitle + "-chip", pickingMode = PickingMode.Ignore };
            chip.style.backgroundColor = CardBg;
            Border(chip, CardLine, 1f);
            mission = Text(UiIds.StarterTitle, 15f, Cream, true, false);
            missionSub = Text(UiIds.StarterSubtitle, 12f, Muted, false, false);
            chip.Add(mission); chip.Add(missionSub);
            Root.Add(chip);
            missionChip = chip;
            bank = Text(UiIds.StarterSpend, 13f, Teal, true, false);
            bank.style.backgroundColor = new Color(70f / 255f, 217f / 255f, 204f / 255f, 0.15f);
            bank.style.unityTextAlign = TextAnchor.MiddleCenter;
            bank.tooltip = "Your bank, in Kc: the same money Home shows.";
            Root.Add(bank);

            // ---- the meter ----
            meter = new VisualElement { name = "simple-meter", pickingMode = PickingMode.Ignore };
            meter.style.backgroundColor = CardBg;
            Border(meter, new Color(1f, 1f, 1f, 0.10f), 1f);
            Root.Add(meter);
            question = Text("simple-meter-question", 13f, Muted, false, false);
            verdict = Text(UiIds.StarterBadge, 20f, Ok, true, false);
            verdict.style.unityTextAlign = TextAnchor.MiddleRight;
            bar = new VisualElement { name = "simple-meter-bar", pickingMode = PickingMode.Ignore };
            bar.style.backgroundColor = Track;
            starBand = new VisualElement { name = "simple-meter-stars", pickingMode = PickingMode.Ignore };
            starBand.style.position = Position.Absolute;
            starBand.style.backgroundColor = new Color(1f, 0.85f, 0.35f, 0.22f);
            fill = new VisualElement { name = "simple-meter-fill", pickingMode = PickingMode.Ignore };
            fill.style.position = Position.Absolute;
            target = new VisualElement { name = "simple-meter-target", pickingMode = PickingMode.Ignore };
            target.style.position = Position.Absolute;
            target.style.backgroundColor = Cream;
            targetLabel = Text("simple-meter-target-label", 10f, Cream, false, false);
            targetLabel.style.position = Position.Absolute;
            targetLabel.style.unityTextAlign = TextAnchor.UpperCenter;
            bar.Add(starBand); bar.Add(fill); bar.Add(target); bar.Add(targetLabel);
            legend = Text(UiIds.StarterReadiness, 11f, Dim, false, false);
            starLine = Text("simple-meter-starline", 11f, Dim, false, false);
            starLine.style.unityTextAlign = TextAnchor.MiddleRight;
            chipsRow = new VisualElement { name = "simple-chips", pickingMode = PickingMode.Ignore };
            chipsRow.style.flexDirection = FlexDirection.Row;
            chipsRow.style.flexWrap = Wrap.NoWrap;
            problem = new VisualElement { name = "simple-problem", pickingMode = PickingMode.Ignore };
            problem.style.backgroundColor = ProblemBg;
            Border(problem, new Color(0.95f, 0.33f, 0.24f, 0.45f), 1f);
            problemText = Text("simple-problem-text", 14f, Cream, false, true);
            problemText.style.unityTextAlign = TextAnchor.MiddleLeft;
            fixButton = new Button(ApplyFix) { name = "simple-fix", text = "Fix it" };
            Style(fixButton, Warn, Hex(0x1b1406), true);
            Root.Add(question); Root.Add(verdict); Root.Add(bar); Root.Add(legend); Root.Add(starLine);
            Root.Add(chipsRow); Root.Add(problem); Root.Add(problemText); Root.Add(fixButton);

            // ---- the sheet (fixed) ----
            sheet = new VisualElement { name = UiIds.StarterSheet, pickingMode = PickingMode.Position };
            sheet.style.backgroundColor = SheetBg;
            Border(sheet, new Color(1f, 1f, 1f, 0.10f), 0f);
            sheet.style.borderTopWidth = 1f;
            Root.Add(sheet);
            stagesLabel = RowLabel("simple-stages-label");
            engineLabel = RowLabel("simple-engine-label");
            tankLabel = RowLabel("simple-tank-label");
            stagesHelp = HelpButton("simple-stages-help", SimpleRow.Stages);
            engineHelp = HelpButton("simple-engine-help", SimpleRow.Engine);
            tankHelp = HelpButton("simple-tank-help", SimpleRow.Tank);
            for (int k = 0; k < 3; k++)
            {
                int s = SimpleDesigner.StageOrder[k];
                stageCards[k] = MakeCard(UiIds.StarterStagesOption(s), () => Pick(SimpleRow.Stages, Rocket.Choice.WithStages(s)), true);
                AddStageIcon(stageCards[k], s);
            }
            for (int k = 0; k < 3; k++)
            {
                var m = StarterRocket.MainOrder[k];
                engineCards[k] = MakeCard("simple-engine-" + StarterRocket.MainId(m), () => Pick(SimpleRow.Engine, Rocket.Choice.WithMain(m)), false);
            }
            for (int k = 0; k < 4; k++)
            {
                var t = SimpleDesigner.TankOrder[k];
                tankCards[k] = MakeCard("simple-tank-" + SimpleDesigner.TankName(t).ToLowerInvariant(), () => Pick(SimpleRow.Tank, SimpleDesigner.With(Rocket.Choice, t)), false);
            }
            payload = Text("simple-payload", 13f, Cream, false, false);
            payload.style.backgroundColor = OptionBg;
            payload.style.paddingLeft = 12f;
            Root.Add(payload);
            undoBtn = new Button(Undo) { name = "simple-undo", text = SimpleDesigner.UndoText, tooltip = "Undo the last change." };
            Style(undoBtn, OptionBg, Hex(0xcfd7ee), true);
            testBtn = new Button(() => TestRequested?.Invoke()) { name = UiIds.StarterTestIt, text = SimpleDesigner.TestFlightText, tooltip = TestFlightCopy.TestItSpoken };
            Style(testBtn, OptionBg, Hex(0xcfd7ee), true);
            launch = new Button(() => { if (LaunchReady) LaunchRequested?.Invoke(); }) { name = UiIds.StarterLaunch, text = SimpleDesigner.LaunchText };
            Style(launch, Go, Color.white, true);
            Root.Add(undoBtn); Root.Add(testBtn); Root.Add(launch);
            advanced = Text("simple-advanced-link", 13f, Dim, false, false);
            advanced.text = SimpleDesigner.AdvancedLink;
            advanced.style.unityTextAlign = TextAnchor.MiddleCenter;
            advanced.pickingMode = PickingMode.Position;
            advanced.RegisterCallback<PointerUpEvent>(_ => OpenAdvanced(true));
            Root.Add(advanced);

            // ---- help popover (overlay) ----
            popover = new VisualElement { name = "simple-help", pickingMode = PickingMode.Position };
            popover.style.backgroundColor = new Color(14f / 255f, 92f / 255f, 98f / 255f, 0.97f);
            popover.RegisterCallback<PointerUpEvent>(_ => CloseHelp());
            popText = Text("simple-help-text", 14f, Color.white, false, true);
            popover.Add(popText);
            popover.style.display = DisplayStyle.None;
            Root.Add(popover);

            advancedView = new SimpleAdvancedView(this, Root);
            advancedView.Root.style.display = DisplayStyle.None;

            Rocket.Changed += OnRocketChanged;
            if (parent != null)
            {
                if (insertAt >= 0 && insertAt <= parent.childCount) parent.Insert(insertAt, Root);
                else parent.Add(Root);
            }
            Refresh();
        }

        readonly VisualElement missionChip;

        public void Detach()
        {
            Rocket.Changed -= OnRocketChanged;
            Root.RemoveFromHierarchy();
        }

        public void SetVisible(bool on)
        {
            shown = on;
            Root.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
        }

        public void ShowTestIt(bool on) { testShown = on; Relayout(); }

        /// <summary>Not used by this panel (no 3D framing). Kept NaN so the host's sheet-fraction math stays a no-op.</summary>
        public float SheetTopPanel => float.NaN;

        public void Layout(float widthPt, float heightPt, float safeTop, float safeBottom, float safeLeft, float safeRight,
            float unitsPerPoint, bool wideWeb, bool reserveWebExit)
        {
            wPt = widthPt; hPt = heightPt; safeT = safeTop; safeB = safeBottom; safeL = safeLeft; safeR = safeRight;
            upp = unitsPerPoint > 0f ? unitsPerPoint : 1f;
            laidOut = true;
            Relayout();
        }

        // ---- choices ----

        void Pick(SimpleRow row, StarterChoice next)
        {
            CloseHelp();
            var cur = Rocket.Choice;
            if (next.Equals(cur)) { LastRow = row; Refresh(); return; }
            undo.Push(cur);
            if (undo.Count > 40) TrimUndo();
            before = cur; hasBefore = true; LastRow = row;
            Rocket.SetChoice(next);
            Refresh();
        }

        void TrimUndo()
        {
            var keep = undo.ToArray();
            undo.Clear();
            for (int k = Math.Min(keep.Length, 30) - 1; k >= 0; k--) undo.Push(keep[k]);
        }

        public void Undo()
        {
            CloseHelp();
            if (undo.Count == 0) return;
            var prev = undo.Pop();
            before = Rocket.Choice; hasBefore = true;
            LastRow = RowBetween(prev, before);
            Rocket.SetChoice(prev);
            Refresh();
        }

        /// <summary>The one-tap fix ("Use Condor"): an undoable change like any other tap.</summary>
        public void ApplyFix()
        {
            if (Fix == null) return;
            Pick(Fix.Row, Fix.Choice);
        }

        /// <summary>Set the whole setting from the Advanced view (undoable).</summary>
        public void PickAdvanced(StarterChoice next) => Pick(RowBetween(Rocket.Choice, next), next);

        static SimpleRow RowBetween(StarterChoice a, StarterChoice b)
            => a.Main != b.Main ? SimpleRow.Engine : a.FuelNotch != b.FuelNotch ? SimpleRow.Tank : a.Stages != b.Stages ? SimpleRow.Stages : SimpleRow.None;

        public void ToggleHelp(SimpleRow row)
        {
            HelpOpen = HelpOpen == row ? SimpleRow.None : row;
            popText.text = SimpleDesigner.Help(HelpOpen);
            popover.style.display = HelpOpen == SimpleRow.None ? DisplayStyle.None : DisplayStyle.Flex;
            if (HelpOpen != SimpleRow.None) popover.BringToFront();
        }

        public void CloseHelp()
        {
            if (HelpOpen == SimpleRow.None) return;
            HelpOpen = SimpleRow.None;
            popover.style.display = DisplayStyle.None;
        }

        public void OpenAdvanced(bool on)
        {
            CloseHelp();
            AdvancedOpen = on;
            advancedView.Root.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            if (on) { advancedView.Root.BringToFront(); advancedView.Refresh(); }
        }

        void OnRocketChanged(StarterRocket _) => Refresh();

        /// <summary>Advance the launch predictor by one frame budget: the current setting, then the Simple neighbours
        /// (so option notes and the fix button fill in). SliceApp calls this from Update while the designer shows.</summary>
        public void TickPrediction()
        {
            // Refresh only when a verdict lands (the current setting or a neighbour): the meter, the option notes and the
            // cheapest passing fix all read the cache, and an idle predictor never rebuilds the screen.
            try
            {
                bool current = Rocket.StepPrediction(ReferenceAscent.FrameBudgetMs);
                int seen = Rocket.VerdictCount;
                if (current || seen != verdictsSeen) { verdictsSeen = seen; Refresh(); }
            }
            catch (Exception e) { Debug.LogWarning("[Designer] predictor: " + e.Message); }
        }

        /// <summary>Finish the current setting's prediction now (captures and tests settle the meter with this).</summary>
        public void FinishPrediction()
        {
            try { if (!Rocket.Check().Blocked) Rocket.Verdict(); }
            catch (Exception e) { Debug.LogWarning("[Designer] predictor: " + e.Message); }
            Refresh();
        }

        // ---- refresh ----

        public void Refresh()
        {
            var r = Rocket;
            var c = r.Choice;
            Meter = SimpleDesigner.Read(r);
            Fix = SimpleDesigner.Fix(r, Meter);

            mission.text = StarterScreen.Title(r.Mission);
            missionSub.text = StarterScreen.Subtitle(r.Mission);
            long? bk = null;
            try { if (BankKc != null) bk = BankKc(); } catch (Exception) { bk = null; }
            bank.text = bk.HasValue ? HomeRecord.Kc(bk.Value) : "";
            bank.style.display = bk.HasValue ? DisplayStyle.Flex : DisplayStyle.None;

            question.text = Meter.Question;
            verdict.text = Meter.Verdict;
            verdict.style.color = Meter.State == SimpleMeterState.Yes ? Ok : Meter.State == SimpleMeterState.No ? Bad : Warn;
            legend.text = Meter.Legend;
            starLine.text = Meter.StarLine;
            targetLabel.text = Meter.TargetLabel;
            fill.style.backgroundColor = Meter.State == SimpleMeterState.Yes ? Ok : Meter.State == SimpleMeterState.No ? new Color(0.62f, 0.48f, 0.20f, 1f) : Warn;
            verdict.tooltip = Meter.Question + " " + Meter.Verdict + ". " + Meter.Legend;

            // chips (after a change) and the problem line with its one-tap fix
            var chips = hasBefore ? SimpleDesigner.Chips(r, before) : new List<SimpleChip>();
            // The chance that an engine fault ends the flight, where the row has room: never pushes out what the change did.
            var odds = SimpleDesigner.OddsChip(r, Meter);
            if (odds != null)
            {
                if (chips.Count < 2) chips.Add(odds);
                verdict.tooltip += " " + odds.Text + ". That is the chance an engine quits and ends the flight.";
            }
            while (chipLabels.Count < chips.Count)
            {
                var l = Text("simple-chip-" + chipLabels.Count, 12f, Cream, true, false);
                l.style.marginRight = 6f;
                l.style.paddingLeft = 8f; l.style.paddingRight = 8f;
                chipLabels.Add(l);
                chipsRow.Add(l);
            }
            for (int k = 0; k < chipLabels.Count; k++)
            {
                bool on = k < chips.Count;
                chipLabels[k].style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
                if (!on) continue;
                chipLabels[k].text = chips[k].Text;
                chipLabels[k].style.backgroundColor = chips[k].Tone > 0 ? ChipGood : chips[k].Tone < 0 ? ChipBad : ChipFlat;
                chipLabels[k].style.color = chips[k].Tone > 0 ? Ok : chips[k].Tone < 0 ? Hex(0xff8a75) : Cream;
            }
            bool showChips = chips.Count > 0, showProblem = Meter.State == SimpleMeterState.No && !string.IsNullOrEmpty(Meter.Problem);
            chipsRow.style.display = showChips ? DisplayStyle.Flex : DisplayStyle.None;
            problem.style.display = showProblem ? DisplayStyle.Flex : DisplayStyle.None;
            problemText.style.display = problem.style.display;
            problemText.text = Meter.Problem;
            fixButton.style.display = showProblem && Fix != null ? DisplayStyle.Flex : DisplayStyle.None;
            fixButton.text = Fix?.Button ?? "";
            fixButton.tooltip = Fix != null ? Fix.Button + ": the test flight says that one makes it." : "";

            // rows
            stagesLabel.text = SimpleDesigner.StagesLabel + (LastRow == SimpleRow.Stages ? SimpleDesigner.JustChanged : "");
            engineLabel.text = SimpleDesigner.EngineLabel + (LastRow == SimpleRow.Engine ? SimpleDesigner.JustChanged : "");
            bool customTank = !SimpleDesigner.TryTank(c.FuelNotch, out var tankNow);
            tankLabel.text = SimpleDesigner.TankLabel + (customTank ? " · " + SimpleDesigner.CustomTank : LastRow == SimpleRow.Tank ? SimpleDesigner.JustChanged : "");
            stagesLabel.style.color = LastRow == SimpleRow.Stages ? Warn : Dim;
            engineLabel.style.color = LastRow == SimpleRow.Engine ? Warn : Dim;
            tankLabel.style.color = LastRow == SimpleRow.Tank ? Warn : Dim;
            for (int k = 0; k < 3; k++)
            {
                int s = SimpleDesigner.StageOrder[k];
                var opt = c.WithStages(s);
                SetCard(stageCards[k], s.ToString(CultureInfo.InvariantCulture), SimpleDesigner.StageTrait(s), c.Stages == s, r.IsStagesAllowed(s), SimpleDesigner.Note(r, opt, Meter));
            }
            for (int k = 0; k < 3; k++)
            {
                var m = StarterRocket.MainOrder[k];
                var opt = c.WithMain(m);
                SetCard(engineCards[k], SimpleDesigner.EngineName(m), SimpleDesigner.EngineTrait(m), c.Main == m, true, SimpleDesigner.Note(r, opt, Meter));
            }
            for (int k = 0; k < 4; k++)
            {
                var t = SimpleDesigner.TankOrder[k];
                var opt = SimpleDesigner.With(c, t);
                SetCard(tankCards[k], SimpleDesigner.TankName(t), SimpleDesigner.KcShort(SimpleDesigner.Cost(r, opt)), !customTank && tankNow == t, true, SimpleDesigner.Note(r, opt, Meter));
            }
            var mm = r.Mission;
            payload.text = SimpleDesigner.PayloadLabel + "  " + (mm != null ? (string.IsNullOrEmpty(mm.PayloadName) ? "Cargo" : mm.PayloadName) + " · " + Mass(mm.MassKg) : "Cargo") + " · set by the mission";
            undoBtn.SetEnabled(undo.Count > 0);
            undoBtn.style.opacity = undo.Count > 0 ? 1f : 0.45f;
            double cost = SimpleDesigner.Cost(r, c);
            launch.text = SimpleDesigner.LaunchText + (double.IsNaN(cost) ? "" : " · " + SimpleDesigner.KcShort(cost));
            launch.SetEnabled(LaunchReady);
            launch.style.backgroundColor = LaunchReady ? Go : GoOff;
            launch.style.color = LaunchReady ? Color.white : new Color(1f, 1f, 1f, 0.45f);
            launch.tooltip = LaunchReady ? "Launch this rocket." : Meter.State == SimpleMeterState.Checking ? "Test-flying it first." : Meter.Verdict + ". " + Meter.Problem;
            testBtn.style.display = testShown ? DisplayStyle.Flex : DisplayStyle.None;
            if (LaunchReady && !wasYes)
                HangarNative.Play(Haptic.Payoff, HangarFeel.Pattern(Haptic.Payoff, SliceData.Feel));
            wasYes = LaunchReady;

            // the rocket picture
            var parts = SimpleDesigner.Picture(r);
            rocketView.Parts = parts;
            rocketView.Upp = upp;
            rocketView.Changed = LastRow == SimpleRow.Tank ? 0 : LastRow == SimpleRow.Engine ? -2 : -1;
            rocketView.Bad = Meter.State == SimpleMeterState.No;
            rocketView.MarkDirtyRepaint();
            while (partLabels.Count < parts.Count)
            {
                var l = Text("simple-part-" + partLabels.Count, 11f, Cream, false, false);
                l.style.backgroundColor = new Color(13f / 255f, 20f / 255f, 40f / 255f, 0.72f);
                l.style.borderLeftWidth = 3f; l.style.borderLeftColor = Teal;
                l.style.paddingLeft = 6f; l.style.paddingRight = 6f;
                l.style.position = Position.Absolute;
                partLabels.Add(l);
                rocketBox.Add(l);
            }
            for (int k = 0; k < partLabels.Count; k++)
            {
                bool on = k < parts.Count;
                partLabels[k].style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
                if (on) partLabels[k].text = parts[k].Label;
            }
            string co = hasBefore ? SimpleDesigner.Callout(r, before, LastRow) : "";
            if (Meter.CantLiftOff) co = "Engine can't lift this";
            callout.text = co;
            callout.style.display = string.IsNullOrEmpty(co) ? DisplayStyle.None : DisplayStyle.Flex;
            callout.style.backgroundColor = Meter.CantLiftOff ? Bad : Warn;
            callout.style.color = Meter.CantLiftOff ? Color.white : Hex(0x1b1406);
            if (AdvancedOpen) advancedView.Refresh();
            Relayout();
        }

        void SetCard(Card card, string title, string trait, bool on, bool allowed, string note)
        {
            card.Title.text = title;
            bool fixes = note != null && note.StartsWith("✓", StringComparison.Ordinal);
            bool weak = note != null && note.StartsWith("✕", StringComparison.Ordinal);
            card.Small.text = note ?? trait;
            card.Small.style.color = fixes ? Ok : weak ? Hex(0xff8a75) : Muted;
            card.Box.style.backgroundColor = on ? OptionOn : OptionBg;
            Border(card.Box, on ? Warn : fixes ? Ok : new Color(0, 0, 0, 0), 2f);
            card.Box.SetEnabled(allowed);
            card.Box.style.opacity = allowed ? 1f : 0.4f;
            card.Box.tooltip = title + ". " + (note ?? trait) + (on ? ". Selected." : "");
        }

        // ---- layout ----

        void Relayout()
        {
            if (!laidOut) return;
            bool chips = chipsRow.style.display.value == DisplayStyle.Flex;
            bool prob = problem.style.display.value == DisplayStyle.Flex;
            var f = SimpleDesignerLayout.Place(new SimpleDesignerInput
            {
                Width = wPt, Height = hPt, SafeTop = safeT, SafeBottom = safeB, SafeLeft = safeL, SafeRight = safeR, Chips = chips, Problem = prob,
            });
            bool rocketMoved = Frame == null || Frame.Rocket.Y != f.Rocket.Y || Frame.Rocket.H != f.Rocket.H || Frame.Rocket.W != f.Rocket.W;
            Frame = f;
            var origin = new HudBox();
            Pin(back, f.Back, origin); Radius(back, 12f); Font(back, 20f);
            Pin(missionChip, f.Mission, origin); Radius(missionChip, 14f);
            var inChip = new HudBox { X = f.Mission.X, Y = f.Mission.Y };
            Pin(mission, new HudBox { X = f.Mission.X + 12f, Y = f.Mission.Y + 6f, W = f.Mission.W - 24f, H = 20f }, inChip); Font(mission, f.Compact ? 14f : 15f);
            Pin(missionSub, new HudBox { X = f.Mission.X + 12f, Y = f.Mission.Y + 27f, W = f.Mission.W - 24f, H = 18f }, inChip); Font(missionSub, 12f);
            Pin(bank, f.Bank, origin); Radius(bank, 10f); Font(bank, 13f);

            Pin(meter, f.Meter, origin); Radius(meter, 16f);
            Pin(question, f.MeterQuestion, origin); Font(question, 13f);
            Pin(verdict, f.MeterVerdict, origin); Font(verdict, f.Compact ? 18f : 20f);
            Pin(bar, f.Bar, origin); Radius(bar, 8f);
            float bw = f.Bar.W;
            PinIn(fill, 0, 0, bw * (float)Meter.Fill, f.Bar.H); Radius(fill, 8f);
            PinIn(starBand, bw * (float)Meter.StarLo, 0, bw * (float)(Meter.StarHi - Meter.StarLo), f.Bar.H);
            PinIn(target, bw * (float)Meter.Target - 1.5f, -6f, 3f, f.Bar.H + 12f);
            PinIn(targetLabel, bw * (float)Meter.Target - 60f, f.Bar.H + 4f, 120f, 14f); Font(targetLabel, 10f);
            Pin(legend, f.Legend, origin); Font(legend, 11f);
            Pin(starLine, f.StarLine, origin); Font(starLine, 11f);
            Pin(chipsRow, f.ChipsRow, origin);
            foreach (var l in chipLabels) { Font(l, 12f); l.style.height = 24f * upp; Radius(l, 8f); }
            Pin(problem, f.ProblemRow, origin); Radius(problem, 12f);
            Pin(problemText, f.ProblemText, origin); Font(problemText, f.Compact ? 13f : 14f);
            Pin(fixButton, f.FixButton, origin); Radius(fixButton, 10f); Font(fixButton, 14f);

            Pin(rocketBox, f.Rocket, origin);
            rocketView.Upp = upp;
            rocketView.MarkDirtyRepaint();
            LayoutRocket(f);

            Pin(sheet, f.Sheet, origin);
            sheet.style.borderTopLeftRadius = 24f * upp; sheet.style.borderTopRightRadius = 24f * upp;
            Pin(stagesLabel, f.StagesLabel, origin); Font(stagesLabel, 12f);
            Pin(engineLabel, f.EngineLabel, origin); Font(engineLabel, 12f);
            Pin(tankLabel, f.TankLabel, origin); Font(tankLabel, 12f);
            Pin(stagesHelp, f.StagesHelp, origin); Pin(engineHelp, f.EngineHelp, origin); Pin(tankHelp, f.TankHelp, origin);
            foreach (var hb in new[] { stagesHelp, engineHelp, tankHelp }) { Radius(hb, 14f); Font(hb, 14f); }
            for (int k = 0; k < 3; k++) PlaceCard(stageCards[k], f.Stages[k], f.Compact);
            for (int k = 0; k < 3; k++) PlaceCard(engineCards[k], f.Engines[k], f.Compact);
            for (int k = 0; k < 4; k++) PlaceCard(tankCards[k], f.Tanks[k], f.Compact);
            Pin(payload, f.Payload, origin); Radius(payload, 12f); Font(payload, 13f);
            var undoBox = f.Undo; var testBox = f.Test;
            if (!testShown) { testBox = new HudBox(); undoBox.W = f.Test.Right - f.Undo.X; }
            Pin(undoBtn, undoBox, origin); Radius(undoBtn, 16f); Font(undoBtn, 15f);
            Pin(testBtn, testBox, origin); Radius(testBtn, 16f); Font(testBtn, 15f);
            Pin(launch, f.Launch, origin); Radius(launch, 16f); Font(launch, f.Compact ? 16f : 18f);
            Pin(advanced, f.Advanced, origin); Font(advanced, 13f);
            Pin(popover, f.Popover, origin); Radius(popover, 14f);
            PinIn(popText, 14f, 12f, f.Popover.W - 28f, f.Popover.H - 24f); Font(popText, 14f);
            advancedView.Layout(f, upp, wPt, hPt, safeT, safeB);
            if (rocketMoved) RocketBoxChanged?.Invoke();
        }

        void LayoutRocket(SimpleDesignerFrame f)
        {
            var parts = rocketView.Parts;
            var geo = SimpleRocketView.Geometry(parts, f.Rocket.W, f.Rocket.H);
            for (int k = 0; k < partLabels.Count && k < geo.Count; k++)
            {
                var g = geo[k];
                PinIn(partLabels[k], g.LabelX, g.LabelY - 10f, Math.Max(80f, f.Rocket.W - g.LabelX - 8f), 20f);
                Font(partLabels[k], 11f);
                partLabels[k].style.width = StyleKeyword.Auto;
                partLabels[k].style.maxWidth = (f.Rocket.W - g.LabelX - 8f) * upp;
            }
            if (callout.style.display.value == DisplayStyle.Flex && geo.Count > 0)
            {
                int idx = LastRow == SimpleRow.Stages ? Math.Max(0, geo.Count - 2) : 0;
                var g = geo[Math.Min(idx, geo.Count - 1)];
                float cx = Meter.CantLiftOff ? 12f : g.LabelX;
                float cy = Meter.CantLiftOff ? g.BottomY - 30f : g.LabelY + 14f;
                PinIn(callout, cx, cy, 10f, 26f);
                callout.style.width = StyleKeyword.Auto;
                Font(callout, 12f); Radius(callout, 10f);
            }
        }

        void PlaceCard(Card c, HudBox b, bool compact)
        {
            Pin(c.Box, b, new HudBox());
            Radius(c.Box, 14f);
            bool icon = c.Icon != null;
            float iconH = icon && !compact ? 18f : 0f;
            if (icon) { c.Icon.style.display = compact ? DisplayStyle.None : DisplayStyle.Flex; PinIn(c.Icon, 0, 6f, b.W, iconH); }
            float titleY = compact ? 6f : (icon ? 6f + iconH : 8f);
            PinIn(c.Title, 0, titleY, b.W, compact ? 20f : 22f); Font(c.Title, compact ? 15f : 16f);
            PinIn(c.Small, 4f, titleY + (compact ? 21f : 23f), b.W - 8f, 16f); Font(c.Small, 11f);
        }

        // ---- builders ----

        Label RowLabel(string name)
        {
            var l = Text(name, 12f, Dim, true, false);
            Root.Add(l);
            return l;
        }

        Button HelpButton(string name, SimpleRow row)
        {
            var b = new Button(() => ToggleHelp(row)) { name = name, text = "?", tooltip = "What does this do?" };
            Style(b, new Color(1f, 1f, 1f, 0.10f), Cream, true);
            Root.Add(b);
            return b;
        }

        Card MakeCard(string name, Action onTap, bool withIcon)
        {
            var c = new Card { Box = new Button(onTap) { name = name, text = "" } };
            Style(c.Box, OptionBg, Cream, true);
            c.Title = Text(name + "-title", 16f, Cream, true, false);
            c.Title.style.unityTextAlign = TextAnchor.MiddleCenter;
            c.Small = Text(name + "-small", 11f, Muted, false, false);
            c.Small.style.unityTextAlign = TextAnchor.MiddleCenter;
            if (withIcon)
            {
                c.Icon = new VisualElement { name = name + "-icon", pickingMode = PickingMode.Ignore };
                c.Icon.style.position = Position.Absolute;
                c.Icon.style.flexDirection = FlexDirection.Row;
                c.Icon.style.justifyContent = Justify.Center;
                c.Icon.style.alignItems = Align.FlexEnd;
                c.Box.Add(c.Icon);
            }
            c.Box.Add(c.Title);
            c.Box.Add(c.Small);
            Root.Add(c.Box);
            return c;
        }

        static void AddStageIcon(Card c, int stages)
        {
            for (int k = 0; k < stages; k++)
            {
                var bit = new VisualElement { pickingMode = PickingMode.Ignore };
                bit.style.width = 7f;
                bit.style.height = stages == 1 ? 16f : 8f + 5f * k;
                bit.style.marginLeft = 1.5f; bit.style.marginRight = 1.5f;
                bit.style.backgroundColor = Hex(0xcfd3dc);
                bit.style.borderTopLeftRadius = 2f; bit.style.borderTopRightRadius = 2f; bit.style.borderBottomLeftRadius = 2f; bit.style.borderBottomRightRadius = 2f;
                c.Icon.Add(bit);
            }
        }

        static string Mass(double kg)
        {
            var ci = CultureInfo.InvariantCulture;
            if (kg >= 1000) return (kg / 1000.0).ToString(kg >= 10000 ? "0" : "0.#", ci) + " t";
            return Math.Round(kg).ToString("0", ci) + " kg";
        }

        internal static Label Text(string name, float pt, Color color, bool bold, bool wraps)
        {
            var l = new Label { name = name, pickingMode = PickingMode.Ignore };
            l.style.color = color;
            l.style.fontSize = pt;
            l.style.unityFontStyleAndWeight = bold ? FontStyle.Bold : FontStyle.Normal;
            l.style.whiteSpace = wraps ? WhiteSpace.Normal : WhiteSpace.NoWrap;
            l.style.marginLeft = 0f; l.style.marginRight = 0f; l.style.marginTop = 0f; l.style.marginBottom = 0f;
            l.style.paddingLeft = 0f; l.style.paddingRight = 0f; l.style.paddingTop = 0f; l.style.paddingBottom = 0f;
            l.style.unityTextAlign = wraps ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft;
            l.style.overflow = Overflow.Hidden;
            l.style.textOverflow = TextOverflow.Ellipsis;
            return l;
        }

        internal static void Style(Button b, Color bg, Color ink, bool bold)
        {
            b.style.backgroundColor = bg;
            b.style.color = ink;
            b.style.unityFontStyleAndWeight = bold ? FontStyle.Bold : FontStyle.Normal;
            b.style.whiteSpace = WhiteSpace.NoWrap;
            b.style.unityTextAlign = TextAnchor.MiddleCenter;
            b.style.borderLeftWidth = 0f; b.style.borderRightWidth = 0f; b.style.borderTopWidth = 0f; b.style.borderBottomWidth = 0f;
            b.style.marginLeft = 0f; b.style.marginRight = 0f; b.style.marginTop = 0f; b.style.marginBottom = 0f;
            b.style.paddingTop = 0f; b.style.paddingBottom = 0f; b.style.paddingLeft = 0f; b.style.paddingRight = 0f;
        }

        internal static void Border(VisualElement e, Color c, float w)
        {
            e.style.borderLeftWidth = w; e.style.borderRightWidth = w; e.style.borderTopWidth = w; e.style.borderBottomWidth = w;
            e.style.borderLeftColor = c; e.style.borderRightColor = c; e.style.borderTopColor = c; e.style.borderBottomColor = c;
        }

        internal void Radius(VisualElement e, float pt)
        {
            float r = pt * upp;
            e.style.borderTopLeftRadius = r; e.style.borderTopRightRadius = r; e.style.borderBottomLeftRadius = r; e.style.borderBottomRightRadius = r;
        }

        internal void Font(VisualElement e, float pt) => e.style.fontSize = pt * upp;

        /// <summary>Absolute box in points, relative to its parent's box, scaled to panel units.</summary>
        internal void Pin(VisualElement e, HudBox b, HudBox parentBox)
        {
            if (e == null) return;
            e.style.position = Position.Absolute;
            e.style.left = (b.X - parentBox.X) * upp;
            e.style.top = (b.Y - parentBox.Y) * upp;
            e.style.width = Mathf.Max(0f, b.W) * upp;
            e.style.height = Mathf.Max(0f, b.H) * upp;
            e.style.right = StyleKeyword.Auto;
            e.style.bottom = StyleKeyword.Auto;
            e.style.flexShrink = 0f;
            e.style.visibility = b.Live ? StyleKeyword.Null : Visibility.Hidden;
        }

        internal void PinIn(VisualElement e, float x, float y, float w, float h) => Pin(e, new HudBox { X = x, Y = y, W = w, H = h }, new HudBox());

        internal static Color Hex(int rgb) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1f);

        internal static Color CardColor => CardBg;
        internal static Color CreamColor => Cream;
        internal static Color MutedColor => Muted;
        internal static Color TealColor => Teal;
        internal static Color WarnColor => Warn;
        internal static Color OkColor => Ok;
        internal static Color OptionColor => OptionBg;
        internal static Color OptionOnColor => OptionOn;
        internal static Color SkyColor => SkyTop;
    }

    /// <summary>The big drawn rocket: tanks bottom-up in proportion to their fuel, interstages, a nose over the payload,
    /// engine bells and the pad. Painter2D, static (no animation). The changed tank gets an amber outline.</summary>
    public sealed class SimpleRocketView : VisualElement
    {
        public List<SimpleDesigner.RocketPart> Parts = new List<SimpleDesigner.RocketPart>();
        /// <summary>Which part to outline: 0 = stage 1 (tank), -2 = engine, -1 none.</summary>
        public int Changed = -1;
        public bool Bad;

        public struct PartGeo { public float X, Y, W, H, LabelX, LabelY, BottomY; }

        public SimpleRocketView()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        /// <summary>Points: each part's rectangle and its label anchor, bottom (stage 1) first, then the payload.</summary>
        public static List<PartGeo> Geometry(List<SimpleDesigner.RocketPart> parts, float w, float h)
        {
            var list = new List<PartGeo>();
            if (parts == null || parts.Count == 0 || w < 10f || h < 10f) return list;
            float padH = 10f, bell = 18f, nose = 48f, gap = 6f;
            float sum = 0f;
            foreach (var p in parts) sum += (float)p.Height;
            float avail = Mathf.Max(40f, h - padH - bell - nose - gap * parts.Count - 8f);
            float scale = Mathf.Min(avail / Mathf.Max(0.1f, sum), 160f);
            float bodyW = Mathf.Clamp(w * 0.13f, 40f, 60f);
            float x = w * 0.5f - bodyW * 0.5f;
            float y = h - padH - bell;
            for (int k = 0; k < parts.Count; k++)
            {
                float ph = Mathf.Max(18f, (float)parts[k].Height * scale);
                var g = new PartGeo { X = x, W = bodyW, H = ph, Y = y - ph, BottomY = y };
                g.LabelX = x + bodyW + 16f;
                g.LabelY = g.Y + ph * 0.5f;
                list.Add(g);
                y = g.Y - gap;
            }
            return list;
        }

        /// <summary>Panel units per point (the host's scale), so the drawing and the pinned labels agree.</summary>
        public float Upp = 1f;

        void Draw(MeshGenerationContext ctx)
        {
            var r = contentRect;
            if (r.width < 10f || r.height < 10f || Parts == null) return;
            var p = ctx.painter2D;
            float u = Upp > 0f ? Upp : 1f;
            float w = r.width / u, h = r.height / u;
            var geo = Geometry(Parts, w, h);
            Fill(p, u, new Color(0.17f, 0.17f, 0.22f), w * 0.21f, h - 10f, w * 0.79f, h);
            for (int k = 0; k < geo.Count; k++)
            {
                var g = geo[k];
                bool payload = Parts[k].Payload;
                if (k == 0)
                {
                    p.fillColor = new Color(0.16f, 0.16f, 0.19f);
                    p.BeginPath();
                    p.MoveTo(V(u, g.X + g.W * 0.22f, g.BottomY));
                    p.LineTo(V(u, g.X + g.W * 0.78f, g.BottomY));
                    p.LineTo(V(u, g.X + g.W * 0.92f, g.BottomY + 18f));
                    p.LineTo(V(u, g.X + g.W * 0.08f, g.BottomY + 18f));
                    p.ClosePath();
                    p.Fill();
                }
                else Fill(p, u, new Color(0.17f, 0.20f, 0.30f), g.X + g.W * 0.2f, g.BottomY, g.X + g.W * 0.8f, g.BottomY + 6f);
                var body = payload ? new Color(0.91f, 0.91f, 0.94f) : k == 0 ? new Color(0.88f, 0.89f, 0.92f) : new Color(0.86f, 0.90f, 0.95f);
                Fill(p, u, body, g.X, g.Y, g.X + g.W, g.BottomY);
                Fill(p, u, new Color(1f, 1f, 1f, 0.55f), g.X + g.W * 0.32f, g.Y, g.X + g.W * 0.48f, g.BottomY);
                Fill(p, u, new Color(0.70f, 0.73f, 0.80f), g.X + g.W * 0.82f, g.Y, g.X + g.W, g.BottomY);
                if (!payload) Fill(p, u, new Color(0.17f, 0.23f, 0.40f), g.X, g.Y, g.X + g.W, g.Y + 3f);
                if (k == 0 && (Changed == 0 || Changed == -2))
                {
                    p.strokeColor = Bad ? new Color(0.95f, 0.33f, 0.24f) : new Color(0.95f, 0.70f, 0.24f);
                    p.lineWidth = 3f * u;
                    p.BeginPath();
                    p.MoveTo(V(u, g.X - 2f, g.Y - 2f)); p.LineTo(V(u, g.X + g.W + 2f, g.Y - 2f));
                    p.LineTo(V(u, g.X + g.W + 2f, g.BottomY + 2f)); p.LineTo(V(u, g.X - 2f, g.BottomY + 2f));
                    p.ClosePath(); p.Stroke();
                }
                if (payload)
                {
                    p.fillColor = new Color(0.95f, 0.95f, 0.96f);
                    p.BeginPath();
                    p.MoveTo(V(u, g.X, g.Y));
                    p.LineTo(V(u, g.X + g.W * 0.5f, g.Y - 46f));
                    p.LineTo(V(u, g.X + g.W, g.Y));
                    p.ClosePath();
                    p.Fill();
                }
                p.strokeColor = new Color(70f / 255f, 217f / 255f, 204f / 255f, 0.8f);
                p.lineWidth = 1.5f * u;
                p.BeginPath();
                p.MoveTo(V(u, g.X + g.W + 3f, g.LabelY));
                p.LineTo(V(u, g.LabelX - 2f, g.LabelY));
                p.Stroke();
            }
        }

        static Vector2 V(float u, float x, float y) => new Vector2(x * u, y * u);

        static void Fill(Painter2D p, float u, Color c, float x0, float y0, float x1, float y1)
        {
            p.fillColor = c;
            p.BeginPath();
            p.MoveTo(V(u, x0, y0));
            p.LineTo(V(u, x1, y0));
            p.LineTo(V(u, x1, y1));
            p.LineTo(V(u, x0, y1));
            p.ClosePath();
            p.Fill();
        }
    }
}
