// Build panel polish: the sound cues the panel sends, the warning list's count and tap targets, and Fix all.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Kestrel.Core.Data;
using Kestrel.Core.Designer;
using Kestrel.Core.Hangar;
using Kestrel.Core.Json;
using Kestrel.Slice;
using Kestrel.Slice.DesignerV3;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace Kestrel.Game.Tests
{
    public class DesignerV3PanelPolishTests
    {
        static Catalog catalog; static HangarData data; static string root;
        static string Root => root ??= Catalog.FindRepoRoot(Directory.GetCurrentDirectory());
        static Catalog C => catalog ??= Catalog.LoadFromRepo(Root);
        static HangarData H => data ??= HangarData.LoadFromRepo(Root);
        static JsonObject Template(string id) => HangarEditor.ForkTemplate(H.Template(id));

        /// <summary>A rocket with far too little fuel: several warnings, at least one with a repair.</summary>
        static HangarSession Starved()
        {
            var session = new HangarSession(C, H, Template("workhorse"));
            session.Apply(d => HangarEditor.SetPropMass(d, PartRef.Stage(0), 600));
            return session;
        }

        [Test]
        public void TabPress_PlaysTheTabCue_OnlyWhenTheTabChanges()
        {
            var session = new HangarSession(C, H, Template("workhorse"));
            var panel = new DesignerV3Panel(session, new VisualElement(), 2f);
            var cues = new List<string>();
            panel.Sound += cues.Add;
            try
            {
                panel.SetEngineer(false);
                panel.Show(DesignerV3Tab.Engines);
                Press(panel.Root.Q<Button>("tab-" + DesignerV3Tab.Tanks));
                Assert.AreEqual(1, cues.Count);
                Assert.AreEqual("designer.tab", cues[0]);
                Assert.AreEqual(DesignerV3Tab.Tanks, panel.Tab);
                Press(panel.Root.Q<Button>("tab-" + DesignerV3Tab.Tanks));
                Assert.AreEqual(1, cues.Count, "pressing the open tab is silent");
            }
            finally { panel.Detach(); }
        }

        [Test]
        public void WarningList_CountMatchesThePill_AndEveryFixButtonIsATapTarget()
        {
            var session = Starved();
            var panel = new DesignerV3Panel(session, new VisualElement(), 2f);
            try
            {
                var risks = Readout.Quick(C, session.Design).risks;
                var notices = DesignerNotices.Collect(session.Advisories, risks);
                var rows = DesignerPanelPlan.Rows(notices, risks);
                Assert.Greater(rows.Count, 0, "the starved rocket has warnings");
                var count = panel.Root.Q<Label>("risk-count");
                Assert.IsNotNull(count);
                Assert.AreEqual(DesignerNotices.Chip(notices), count.text, "header count is the pill's count");
                int shown = panel.Root.Query<VisualElement>().Where(e => e.name != null && e.name.StartsWith("risk-text-")).ToList().Count;
                Assert.AreEqual(rows.Count, shown, "one row per counted warning");
                foreach (var fix in panel.Root.Query<Button>().Where(b => b.name != null && b.name.StartsWith("risk-fix-")).ToList())
                    Assert.GreaterOrEqual(fix.style.minHeight.value.value, 44f * 2f - 0.01f, fix.name + " is at least 44 pt tall");
                Assert.AreEqual(DesignerPanelPlan.ShowFixAll(rows), panel.Root.Q<Button>("risk-fix-all") != null, "Fix all only when two or more can be fixed");
            }
            finally { panel.Detach(); }
        }

        [Test]
        public void FixAll_IsOneUndoStep_AndPlaysOneCue()
        {
            var session = Starved();
            var panel = new DesignerV3Panel(session, new VisualElement(), 2f);
            var cues = new List<string>();
            panel.Sound += cues.Add;
            try
            {
                var all = panel.Root.Q<Button>("risk-fix-all");
                if (all == null) Assert.Ignore("this rocket has fewer than two fixable warnings");
                string before = HangarSession.Snapshot(session.Design);
                Press(all);
                var done = new List<string>(cues);
                Assert.AreEqual(1, done.Count, "one cue for the whole batch");
                Assert.IsTrue(done[0] == "designer.fixall" || done[0] == "designer.fix" || done[0] == "designer.denied", done[0]);
                if (HangarSession.Snapshot(session.Design) != before)
                {
                    session.Undo();
                    Assert.AreEqual(before, HangarSession.Snapshot(session.Design), "one Undo puts back everything Fix all changed");
                }
            }
            finally { panel.Detach(); }
        }

        static void Press(Button button)
        {
            Assert.That(button, Is.Not.Null);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            object clickable = typeof(Button).GetProperty("clickable", flags)?.GetValue(button);
            Assert.That(clickable, Is.Not.Null, button.name);
            FieldInfo field = null;
            for (var type = clickable.GetType(); type != null && field == null; type = type.BaseType)
                field = type.GetField("clicked", flags);
            Assert.That(field, Is.Not.Null, "clickable.clicked");
            var act = field.GetValue(clickable) as Action;
            Assert.That(act, Is.Not.Null, button.name);
            act();
        }
    }
}
