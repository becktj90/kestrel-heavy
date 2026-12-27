// Why-it-failed card (§3): icon, kid line, engineer line, Fix it, then the five plots.
// Child order is the VoiceOver order. Tooltips are the project's VoiceOver stand-in.
using System;
using Kestrel.Core;
using Kestrel.Core.Flight;
using Kestrel.Core.Ui;
using UnityEngine;
using UnityEngine.UIElements;

namespace Kestrel.Slice
{
    public static class ReportView
    {
        /// <summary>The report root: the nav harness screen id UiIds.ScreenReport (was "post-flight"; that USS class stays on it).</summary>
        public const string RootName = UiIds.ScreenReport;
        public static readonly Color PanelInk = ReportCardChrome.Ink;

        // Mini-chart captions (14 pt, one line, plot clips). Measured at 14 pt in the Unity default font
        // (Liberation Sans advances): the five plots share the card width, so at the narrowest tested phone
        // (335 pt, 55 pt plots, caption left 2) a caption has ~53 pt of room. "Dynamic pressure" (113 pt)
        // rendered as "Dynamic p" and "Delta-v losses" (88 pt) as "Delta-v los" on Trevor's m3 debrief.
        // Short forms that fit with margin at 335 pt: "Dyn. q" 40 pt, "Δv loss" 45 pt ("Δv" is already the
        // game's own vocabulary for delta-v). The full names stay in the tooltips and the wrap tooltip.
        static readonly string[] ChannelLabels = { "Altitude", "Speed", "Dyn. q", "g load", "Δv loss" };
        static readonly string[] ChannelFullNames = { "Altitude", "Speed", "Dynamic pressure", "g load", "Delta-v losses" };

        /// <summary>Solid sheet behind every line, in front of the designer stats.</summary>
        public static void Seal(VisualElement root)
        {
            if (root == null) return;
            root.style.backgroundColor = PanelInk;
            root.style.opacity = 1f;
            var plate = root.Q("report-plate");
            if (plate == null)
            {
                plate = new VisualElement { name = "report-plate", pickingMode = PickingMode.Ignore };
                plate.style.position = Position.Absolute;
                plate.style.left = 0;
                plate.style.right = 0;
                plate.style.top = 0;
                plate.style.bottom = 0;
                root.Insert(0, plate);
            }
            plate.style.backgroundColor = PanelInk;
            root.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                if (root.parent != null) root.BringToFront();
            });
        }

        public static VisualElement Build(FailureEvent failure, TelemetryLog log, ReportFrame frame, bool reduceMotion, Action onFix, FlightDebrief debrief = null, ReportActions actions = null, TestCardActions test = null)
        {
            // DECISIONS #102: a test flight shows its own card (nothing was scored, so there is no rewards card).
            if (debrief != null && debrief.TestCard != null)
                return TestFlightCardView.Build(debrief.TestCard, frame, reduceMotion, test ?? new TestCardActions { Retry = actions?.Designer, Home = actions?.Home });
            if (debrief != null)
                return RewardsCard.Build(failure, log, frame, reduceMotion, onFix, debrief, actions);
            var link = failure != null ? FixField.For(failure) : FixField.For("");
            var root = new VisualElement { name = RootName, pickingMode = PickingMode.Position };
            root.AddToClassList("post-flight");
            if (reduceMotion) root.AddToClassList("reduce-motion");
            root.tooltip = "Why it failed.";
            Place(root, frame.Card);
            Seal(root);
            root.style.borderTopLeftRadius = 16;
            root.style.borderTopRightRadius = 16;
            root.style.borderBottomLeftRadius = 16;
            root.style.borderBottomRightRadius = 16;

            string mode = failure != null ? failure.kind : "break";
            var icon = Icon(mode);
            Place(icon, frame.Icon);
            icon.tooltip = "Failure. " + (failure != null ? FlightDebrief.TitleOf(failure) : "unknown") + ".";
            root.Add(icon);

            var kid = new Label(PlayerText.ForPlayer(failure != null ? failure.kid : "")) { name = "failure-kid" };
            Place(kid, frame.Kid);
            kid.style.color = Color.white;
            kid.style.whiteSpace = WhiteSpace.Normal;
            kid.style.fontSize = 16;
            kid.tooltip = kid.text;
            root.Add(kid);

            var engineer = new Label(PlayerText.ForPlayer(failure != null ? failure.engineer : "")) { name = "failure-engineer" };
            Place(engineer, frame.Engineer);
            engineer.style.color = new Color(0.75f, 0.82f, 0.9f);
            engineer.style.whiteSpace = WhiteSpace.Normal;
            engineer.style.fontSize = 16;
            engineer.tooltip = engineer.text;
            root.Add(engineer);

            var plots = Plots(log, frame.Plots);
            root.Add(plots);

            // NAV-05: no debrief (PostFlightSource.Publish threw) still gets every exit, not only Fix it.
            // Same footer as RewardsCard, so ReportCardChrome.Dress lays the exits out the same way.
            float tap = (float)Math.Max(ReportCardChrome.HitPt, frame.Fix.H);
            var foot = new VisualElement { name = UiIds.ReportFoot, pickingMode = PickingMode.Position };
            foot.style.flexShrink = 0;
            foot.style.backgroundColor = PanelInk;
            var fix = new Button(() =>
            {
                if (actions != null && actions.Fix != null) actions.Fix();
                else onFix?.Invoke();
            })
            { name = UiIds.ReportFix, text = "Fix it" };
            ReportCardChrome.PaintButton(fix, tap, "fix");
            fix.style.whiteSpace = WhiteSpace.Normal;
            fix.tooltip = link.VoiceOver;
            fix.userData = link.Uri;
            foot.Add(fix);
            NextMission.AddRoutes(foot, actions, tap);
            root.Add(foot);
            ReportCardChrome.Escape = actions != null ? actions.Home : null;
            Kestrel.Game.Shell.TextFit.Apply(root);
            root.RegisterCallback<GeometryChangedEvent>(_ => Kestrel.Game.Shell.TextFit.Apply(root));
            return root;
        }

        public static VisualElement Icon(string kind)
        {
            var icon = new VisualElement { name = "failure-icon" };
            icon.AddToClassList("failure-icon");
            icon.AddToClassList("icon-" + (string.IsNullOrEmpty(kind) ? "break" : kind));
            // Two or more shapes, so the mark is not a colour alone.
            Color ink = Ink(kind);
            icon.style.backgroundColor = new Color(0.12f, 0.14f, 0.18f);
            icon.style.borderTopLeftRadius = 8;
            icon.style.borderTopRightRadius = 8;
            icon.style.borderBottomLeftRadius = 8;
            icon.style.borderBottomRightRadius = 8;
            int shapes = Shapes(kind);
            for (int i = 0; i < shapes; i++)
            {
                var bar = new VisualElement { name = "shape-" + i };
                bar.style.position = Position.Absolute;
                bar.style.backgroundColor = ink;
                bar.style.width = 8;
                bar.style.height = i == shapes - 1 ? 18 : 10;
                bar.style.left = 6 + i * 9;
                bar.style.top = 6 + (i % 2) * 14;
                bar.style.width = i % 2 == 0 ? 14 : 6;
                icon.Add(bar);
            }
            return icon;
        }

        public static int Shapes(string kind)
        {
            switch (kind)
            {
                case "tumble":
                case "separation-collision": return 3;
                case "bad-mixture":
                case "engine-out": return 3;
                case "thermal":
                case "cryo-material": return 4;
                default: return 2;
            }
        }

        static Color Ink(string kind)
        {
            switch (kind)
            {
                case "bad-mixture": return new Color(0.45f, 0.85f, 0.35f);
                case "cryo-material": return new Color(0.7f, 0.88f, 1f);
                case "prop-depletion": return new Color(0.85f, 0.75f, 0.4f);
                case "engine-overpressure":
                case "engine-out": return new Color(1f, 0.85f, 0.45f);
                default: return new Color(1f, 0.55f, 0.28f);
            }
        }

        /// <summary>The plot's drawing area, under its caption row.</summary>
        public const string PlotAreaName = "plot-area";

        public static VisualElement Plots(TelemetryLog log, ReportRect rect, bool flow = false)
        {
            var wrap = new VisualElement { name = "failure-plots" };
            if (flow)
            {
                wrap.style.position = Position.Relative;
                wrap.style.height = 96;
                wrap.style.marginLeft = 12;
                wrap.style.marginRight = 12;
                wrap.style.marginBottom = 8;
            }
            else Place(wrap, rect);
            wrap.style.flexDirection = FlexDirection.Row;
            var built = ReportPlot.Build(log);
            for (int i = 0; i < built.Length; i++)
            {
                var plot = new VisualElement { name = "plot-" + built[i].Channel };
                plot.style.flexGrow = 1;
                plot.style.marginRight = 4;
                plot.style.backgroundColor = new Color(0.14f, 0.17f, 0.22f);
                plot.style.overflow = Overflow.Hidden;
                string label = i < ChannelLabels.Length ? ChannelLabels[i] : built[i].Channel;
                string full = i < ChannelFullNames.Length ? ChannelFullNames[i] : label;
                // Playthrough 2026-11-11: the caption sat on top of the bars and markers (KH-7 card). It now takes its own
                // row, and the bars and markers draw in the plot area under it.
                plot.style.flexDirection = FlexDirection.Column;
                var caption = new Label(label) { name = "plot-label" };
                caption.style.fontSize = 14;
                caption.style.color = new Color(0.8f, 0.86f, 0.92f);
                caption.style.position = Position.Relative;
                caption.style.flexShrink = 0;
                caption.style.whiteSpace = WhiteSpace.NoWrap;
                caption.style.marginLeft = 2;
                caption.style.marginTop = 0;
                caption.style.marginBottom = 0;
                caption.style.paddingTop = 0;
                caption.style.paddingBottom = 0;
                plot.Add(caption);
                var area = new VisualElement { name = PlotAreaName };
                area.style.position = Position.Relative;
                area.style.flexGrow = 1;
                area.style.overflow = Overflow.Hidden;
                plot.Add(area);
                int bars = Math.Min(24, built[i].X.Length);
                for (int b = 0; b < bars; b++)
                {
                    int src = built[i].X.Length <= 24 ? b : b * (built[i].X.Length - 1) / (bars - 1);
                    var bar = new VisualElement { name = "bar" };
                    bar.style.position = Position.Absolute;
                    bar.style.bottom = 2;
                    bar.style.width = 2;
                    bar.style.left = Length.Percent(built[i].X[src] * 100f);
                    bar.style.height = Length.Percent(Mathf.Clamp(built[i].Y[src], 0.05f, 1f) * 92f);
                    bar.style.backgroundColor = new Color(0.65f, 0.82f, 1f);
                    area.Add(bar);
                }
                for (int m = 0; m < built[i].MarkerX.Length; m++)
                {
                    var mark = new VisualElement { name = "marker" };
                    mark.style.position = Position.Absolute;
                    mark.style.bottom = 0;
                    mark.style.top = 0;
                    mark.style.width = 2;
                    mark.style.left = Length.Percent(built[i].MarkerX[m] * 100f);
                    mark.style.backgroundColor = new Color(1f, 0.85f, 0.4f, 0.85f);
                    area.Add(mark);
                }
                if (built[i].FailureX >= 0f)
                {
                    var fail = new VisualElement { name = "failure-marker" };
                    fail.style.position = Position.Absolute;
                    fail.style.bottom = 0;
                    fail.style.top = 0;
                    fail.style.width = 4;
                    fail.style.left = Length.Percent(built[i].FailureX * 100f);
                    fail.style.backgroundColor = new Color(1f, 0.35f, 0.25f);
                    area.Add(fail);
                    plot.tooltip = full + ". Failure marked.";
                }
                else plot.tooltip = full + ".";
                wrap.Add(plot);
            }
            wrap.tooltip = "Altitude, speed, dynamic pressure, g load and delta-v losses.";
            return wrap;
        }

        public static void Place(VisualElement el, ReportRect r)
        {
            el.style.position = Position.Absolute;
            el.style.left = (float)r.X;
            el.style.top = (float)r.Y;
            el.style.width = (float)r.W;
            el.style.height = (float)r.H;
        }
    }
}
