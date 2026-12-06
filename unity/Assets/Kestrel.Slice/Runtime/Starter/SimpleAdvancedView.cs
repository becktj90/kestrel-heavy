// Simple designer v2, the opt-in Advanced view (mockup 03-advanced): reach by stage, per-stage tuning (fuel load,
// fuel type), strength (wall thickness), boosters and landing where the mission has them, and the flight path with a
// glossary. Every control is a StarterRocket setting, so the meter, the predictor and LAUNCH read the same rocket, and
// each change is undoable from the Simple screen. The flight path is read-only (DECISIONS #97: no pitch-kick lever).
// It replaces the 10-tab full designer as the next step after Simple; those tabs stay behind Settings for one release.
using System;
using System.Collections.Generic;
using System.Globalization;
using Kestrel.Core.Designer;
using Kestrel.Core.Flight;
using Kestrel.Core.Json;
using UnityEngine;
using UnityEngine.UIElements;

namespace Kestrel.Slice
{
    public sealed class SimpleAdvancedView
    {
        public const string RootName = "simple-advanced";
        public VisualElement Root { get; }
        readonly SimpleDesignerPanel panel;
        readonly Button back, simple;
        readonly Label title;
        readonly ScrollView scroll;
        float upp = 1f;
        string glossaryOpen;

        public SimpleAdvancedView(SimpleDesignerPanel panel, VisualElement parent)
        {
            this.panel = panel;
            Root = new VisualElement { name = RootName, pickingMode = PickingMode.Position };
            Root.style.position = Position.Absolute;
            Root.style.left = 0f; Root.style.top = 0f; Root.style.right = 0f; Root.style.bottom = 0f;
            Root.style.backgroundColor = SimpleDesignerPanel.SkyColor;
            back = new Button(() => panel.OpenAdvanced(false)) { name = "simple-advanced-back", text = "<", tooltip = "Back to the simple designer." };
            SimpleDesignerPanel.Style(back, new Color(1f, 1f, 1f, 0.08f), SimpleDesignerPanel.CreamColor, true);
            title = SimpleDesignerPanel.Text("simple-advanced-title", 22f, SimpleDesignerPanel.CreamColor, true, false);
            title.text = "Advanced";
            simple = new Button(() => panel.OpenAdvanced(false)) { name = "simple-advanced-simple", text = "Simple ▸" };
            SimpleDesignerPanel.Style(simple, SimpleDesignerPanel.OptionColor, SimpleDesignerPanel.CreamColor, true);
            scroll = new ScrollView(ScrollViewMode.Vertical) { name = "simple-advanced-scroll" };
            scroll.style.position = Position.Absolute;
            scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            scroll.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            Root.Add(back); Root.Add(title); Root.Add(simple); Root.Add(scroll);
            parent?.Add(Root);
        }

        public void Layout(SimpleDesignerFrame f, float unitsPerPoint, float wPt, float hPt, float safeT, float safeB)
        {
            upp = unitsPerPoint > 0f ? unitsPerPoint : 1f;
            var origin = new Kestrel.Core.Flight.HudBox();
            panel.Pin(back, f.Back, origin); panel.Radius(back, 12f); panel.Font(back, 20f);
            panel.Pin(title, new Kestrel.Core.Flight.HudBox { X = f.Back.Right + 12f, Y = f.Back.Y, W = f.ColumnW - 200f, H = f.Back.H }, origin); panel.Font(title, 22f);
            panel.Pin(simple, new Kestrel.Core.Flight.HudBox { X = f.ColumnX + f.ColumnW - 16f - 92f, Y = f.Back.Y + 4f, W = 92f, H = 36f }, origin); panel.Radius(simple, 12f); panel.Font(simple, 14f);
            float top = f.Back.Bottom + 14f;
            panel.Pin(scroll, new Kestrel.Core.Flight.HudBox { X = f.ColumnX + 16f, Y = top, W = f.ColumnW - 32f, H = hPt - top - Math.Max(8f, safeB) }, origin);
            Refresh();
        }

        string built;

        /// <summary>Rebuild the cards only when what they show changed (the setting, the meter, the open glossary word or
        /// the scale), so a tap's pointer-down target is never swapped out under the finger.</summary>
        public void Refresh()
        {
            var r = panel.Rocket;
            var c = r.Choice;
            var mr = panel.Meter;
            string sig = c.Key + "|" + c.Build + "|" + mr.State + "|" + mr.Verdict + "|" + mr.Reach + "|" + glossaryOpen + "|" + upp;
            if (sig == built) return;
            built = sig;
            scroll.contentContainer.Clear();

            // ---- reach by stage ----
            var reach = SimpleDesigner.StageReach(r);
            var meter = panel.Meter;
            var card = Card("Reach by stage", (double.IsNaN(meter.Reach) ? "" : SimpleDesigner.KmS(meter.Reach, false) + " / " + SimpleDesigner.KmS(meter.Need) + " · " + (meter.LaunchOn ? "✓ " : "✕ ") + SimpleDesigner.TargetLabel(r.Mission).Split(' ')[0]));
            var row = new VisualElement { name = "simple-adv-reach", pickingMode = PickingMode.Ignore };
            row.style.flexDirection = FlexDirection.Row;
            row.style.height = 26f * upp;
            row.style.marginTop = 8f * upp;
            double total = 0;
            foreach (var d in reach) total += Math.Max(0, d);
            double need = double.IsNaN(meter.Need) ? total : meter.Need;
            double span = Math.Max(total, need);
            for (int k = 0; k < reach.Count; k++)
            {
                var seg = SimpleDesignerPanel.Text("simple-adv-reach-" + (k + 1), 12f, k == 0 ? new Color(0.1f, 0.1f, 0.15f) : new Color(0.05f, 0.15f, 0.15f), true, false);
                seg.text = "Stage " + (k + 1) + " · " + SimpleDesigner.KmS(reach[k], false);
                seg.style.unityTextAlign = TextAnchor.MiddleCenter;
                seg.style.backgroundColor = k == 0 ? new Color(0.82f, 0.84f, 0.88f) : k == 1 ? SimpleDesignerPanel.TealColor : new Color(0.55f, 0.75f, 0.95f);
                seg.style.flexGrow = (float)Math.Max(0.05, reach[k] / Math.Max(1, span));
                seg.style.fontSize = 12f * upp;
                row.Add(seg);
            }
            if (total > need && need > 0)
            {
                var spare = SimpleDesignerPanel.Text("simple-adv-reach-spare", 11f, SimpleDesignerPanel.CreamColor, true, false);
                spare.text = "+" + SimpleDesigner.KmS(total - need, false);
                spare.style.unityTextAlign = TextAnchor.MiddleCenter;
                spare.style.backgroundColor = new Color(0.2f, 0.25f, 0.45f);
                spare.style.paddingLeft = 4f * upp; spare.style.paddingRight = 4f * upp;
                spare.style.fontSize = 11f * upp;
                row.Add(spare);
            }
            card.Add(row);
            card.Add(Why("\"Reach\" is delta-v: how much speed the fuel can add. " + (r.Mission != null ? SimpleDesigner.TargetLabel(r.Mission) + " needs about " + SimpleDesigner.KmS(need) + " once air and gravity take their share." : "")));

            // ---- stage 1 ----
            var d0 = r.BuildDesign();
            var stages = d0.Arr("stages");
            string tank = SimpleDesigner.TryTank(c.FuelNotch, out var t) ? SimpleDesigner.TankName(t) + " tank" : "custom tank";
            card = Card("Stage 1", SimpleDesigner.EngineName(c.Main) + " ×" + Count(stages, 0) + " · " + tank);
            card.Add(Small("Fuel load", (100 + StarterRocket.FuelPercentOf(c.FuelNotch)).ToString(CultureInfo.InvariantCulture) + "%"));
            var loads = new List<string>();
            for (int k = 0; k < StarterRocket.FuelNotches; k++) loads.Add((100 + StarterRocket.FuelPercents[k]).ToString(CultureInfo.InvariantCulture) + "%");
            card.Add(Segments("simple-adv-fuel", loads, c.FuelNotch, k => panel.PickAdvanced(c.WithFuelNotch(k))));
            card.Add(Why("Less fuel = lighter and quicker off the pad, but less reach. Every stage scales with it."));
            var chk = r.Check();
            card.Add(Small("Liftoff push", chk.HasNumbers ? chk.LiftoffTwr.ToString("0.00", CultureInfo.InvariantCulture) + "× weight" : "—", chk.HasNumbers && chk.LiftoffTwr >= SimpleDesigner.MinPush ? SimpleDesignerPanel.OkColor : SimpleDesignerPanel.WarnColor));
            card.Add(Why("Needs to be over " + SimpleDesigner.MinPush.ToString("0.0", CultureInfo.InvariantCulture) + "× to clear the tower briskly. The main engine sets it."));
            card.Add(Small("Fuel type", StarterScreen.OptionText(c.Engine)));
            card.Add(Segments("simple-adv-fueltype", new List<string> { StarterScreen.Kerosene, StarterScreen.Methane }, (int)c.Engine, k => panel.PickAdvanced(c.WithEngine((StarterEngine)k))));
            card.Add(Why(StarterScreen.EngineHint + (r.HydrogenUpper ? " The top stage keeps hydrogen." : "")));

            // ---- upper stages (read-only) ----
            for (int i = 1; stages != null && i < stages.Count; i++)
            {
                if (!(stages[i] is JsonObject s)) continue;
                string prop = s.Str("propellant") == "hydrolox" ? "hydrogen" : s.Str("propellant") == "methalox" ? "methane" : "kerosene";
                card = Card("Stage " + (i + 1), "×" + Count(stages, i) + " " + prop + " engine" + (Count(stages, i) == 1 ? "" : "s") + " · " + tank);
                card.Add(Why("Fuel load follows the tank size. " + Math.Round(s.Num("propMass") / 1000.0).ToString("0", CultureInfo.InvariantCulture) + " t of fuel."));
            }

            // ---- strength ----
            var hold = StarterManufacturing.HoldTogether(r.Catalog, d0);
            card = Card("Strength", "Holds " + Math.Round(hold * 100).ToString("0", CultureInfo.InvariantCulture) + "%");
            card.Add(Small("Wall thickness", SimpleDesigner.StrengthName(c.Build)));
            var builds = new List<string>();
            foreach (var b in StarterRocket.BuildOrder) builds.Add(SimpleDesigner.StrengthName(b));
            card.Add(Segments("simple-adv-strength", builds, IndexOf(StarterRocket.BuildOrder, c.Build), k => panel.PickAdvanced(c.WithBuild(StarterRocket.BuildOrder[k]))));
            card.Add(Why(SimpleDesigner.StrengthWhy(c.Build)));

            // ---- boosters and landing (missions that have them) ----
            if (r.BoostersVisible)
            {
                card = Card("Side boosters", r.BoostersLocked ? "Set by the mission" : c.Boosters + " boosters");
                if (!r.BoostersLocked)
                {
                    var bs = new List<string>();
                    foreach (var b in StarterRocket.BoosterValues) bs.Add(StarterScreen.BoosterText(b));
                    card.Add(Segments("simple-adv-boosters", bs, IndexOf(StarterRocket.BoosterValues, c.Boosters), k => panel.PickAdvanced(c.WithBoosters(StarterRocket.BoosterValues[k]))));
                }
                card.Add(Why(r.BoostersLocked ? StarterScreen.BoostersLockedHint : StarterScreen.BoostersHint));
            }
            if (r.LandingVisible)
            {
                card = Card("Booster landing", StarterRocket.LandingLabel(c.Landing));
                var ls = new List<string>();
                foreach (var l in StarterRocket.LandingOrder) ls.Add(StarterRocket.LandingLabel(l));
                card.Add(Segments("simple-adv-landing", ls, IndexOf(StarterRocket.LandingOrder, c.Landing), k => panel.PickAdvanced(c.WithLanding(StarterRocket.LandingOrder[k]))));
                card.Add(Why(StarterScreen.LandingHint));
            }

            // ---- flight path (read-only) + glossary ----
            card = Card("Flight path", SimpleDesigner.FlightPath(r));
            card.Add(Why("Tilt earlier for more speed sideways (orbit), later to stay out of thick air. The flight computer flies the path for you."));
            var gl = new VisualElement { name = "simple-adv-glossary", pickingMode = PickingMode.Ignore };
            gl.style.flexDirection = FlexDirection.Row;
            gl.style.flexWrap = Wrap.Wrap;
            gl.style.marginTop = 8f * upp;
            string open = null;
            foreach (var kv in SimpleDesigner.Glossary)
            {
                string key = kv.Key;
                var chip = new Button(() => { glossaryOpen = glossaryOpen == key ? null : key; Refresh(); }) { name = "simple-adv-glossary-" + key.Replace(" ", "").Replace("/", ""), text = "? " + key };
                SimpleDesignerPanel.Style(chip, SimpleDesignerPanel.OptionColor, SimpleDesignerPanel.CreamColor, false);
                chip.style.height = 32f * upp; chip.style.fontSize = 13f * upp;
                chip.style.paddingLeft = 10f * upp; chip.style.paddingRight = 10f * upp;
                chip.style.marginRight = 6f * upp; chip.style.marginBottom = 6f * upp;
                Round(chip, 10f);
                gl.Add(chip);
                if (glossaryOpen == key) open = kv.Value;
            }
            card.Add(gl);
            var def = Why(open ?? "Tap a word to see what it means.");
            def.name = "simple-adv-glossary-text";
            card.Add(def);

            var foot = Why("The full 10-tab designer stays in Settings for this release.");
            foot.style.marginTop = 4f * upp;
            foot.style.marginBottom = 24f * upp;
            scroll.Add(foot);
        }

        static int Count(List<object> stages, int i) => stages != null && i < stages.Count && stages[i] is JsonObject s ? Math.Max(1, (int)s.Num("engineCount")) : 1;

        static int IndexOf<T>(IReadOnlyList<T> list, T v)
        {
            for (int k = 0; k < list.Count; k++) if (EqualityComparer<T>.Default.Equals(list[k], v)) return k;
            return -1;
        }

        VisualElement Card(string head, string right)
        {
            var card = new VisualElement { pickingMode = PickingMode.Ignore };
            card.style.backgroundColor = SimpleDesignerPanel.CardColor;
            SimpleDesignerPanel.Border(card, new Color(1f, 1f, 1f, 0.10f), 1f);
            Round(card, 16f);
            card.style.paddingLeft = 16f * upp; card.style.paddingRight = 16f * upp; card.style.paddingTop = 12f * upp; card.style.paddingBottom = 12f * upp;
            card.style.marginBottom = 14f * upp;
            var top = new VisualElement { pickingMode = PickingMode.Ignore };
            top.style.flexDirection = FlexDirection.Row;
            top.style.justifyContent = Justify.SpaceBetween;
            var h = SimpleDesignerPanel.Text("simple-adv-head", 17f, SimpleDesignerPanel.CreamColor, true, false);
            h.text = head; h.style.fontSize = 17f * upp;
            var rt = SimpleDesignerPanel.Text("simple-adv-right", 12f, SimpleDesignerPanel.MutedColor, false, false);
            rt.text = right ?? ""; rt.style.fontSize = 12f * upp;
            rt.style.unityTextAlign = TextAnchor.MiddleRight;
            rt.style.flexShrink = 1f;
            top.Add(h); top.Add(rt);
            card.Add(top);
            scroll.Add(card);
            return card;
        }

        VisualElement Small(string left, string right, Color? rightColor = null)
        {
            var row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.style.flexDirection = FlexDirection.Row;
            row.style.justifyContent = Justify.SpaceBetween;
            row.style.marginTop = 10f * upp;
            var l = SimpleDesignerPanel.Text("simple-adv-label", 14f, SimpleDesignerPanel.CreamColor, false, false);
            l.text = left; l.style.fontSize = 14f * upp;
            var r = SimpleDesignerPanel.Text("simple-adv-value", 14f, rightColor ?? SimpleDesignerPanel.CreamColor, true, false);
            r.text = right; r.style.fontSize = 14f * upp;
            row.Add(l); row.Add(r);
            return row;
        }

        Label Why(string text)
        {
            var l = SimpleDesignerPanel.Text("simple-adv-why", 12f, SimpleDesignerPanel.MutedColor, false, true);
            l.text = text; l.style.fontSize = 12f * upp;
            l.style.marginTop = 6f * upp;
            return l;
        }

        VisualElement Segments(string name, List<string> labels, int on, Action<int> pick)
        {
            var row = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            row.style.flexDirection = FlexDirection.Row;
            row.style.marginTop = 6f * upp;
            for (int k = 0; k < labels.Count; k++)
            {
                int idx = k;
                var b = new Button(() => pick(idx)) { name = name + "-" + k, text = labels[k] };
                bool sel = k == on;
                SimpleDesignerPanel.Style(b, sel ? SimpleDesignerPanel.OptionOnColor : SimpleDesignerPanel.OptionColor, SimpleDesignerPanel.CreamColor, sel);
                SimpleDesignerPanel.Border(b, sel ? SimpleDesignerPanel.WarnColor : new Color(0, 0, 0, 0), 2f);
                b.style.flexGrow = 1f; b.style.flexBasis = 0f;
                b.style.height = 44f * upp; b.style.fontSize = 14f * upp;
                b.style.marginRight = k < labels.Count - 1 ? 6f * upp : 0f;
                Round(b, 10f);
                b.tooltip = labels[k] + (sel ? ". Selected." : "");
                row.Add(b);
            }
            return row;
        }

        void Round(VisualElement e, float pt)
        {
            float r = pt * upp;
            e.style.borderTopLeftRadius = r; e.style.borderTopRightRadius = r; e.style.borderBottomLeftRadius = r; e.style.borderBottomRightRadius = r;
        }
    }
}
