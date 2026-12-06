// Simple designer v2 layout (mockups /workspace/kh-redesign 01-03), in points. Pure, so the size tests and the panel
// read the same boxes. The sheet (stages, main engine, fuel tank, payload, Undo / Test flight / LAUNCH, Advanced) is
// pinned to the bottom and never moves: nothing the meter shows (chips, the problem line, the fix button) and no help
// popover changes a row's box. The meter card grows down over the sky above the rocket, never into the sheet.
using System;
using Kestrel.Core.Flight;

namespace Kestrel.Core.Designer
{
    public sealed class SimpleDesignerInput
    {
        public float Width = 430, Height = 932, SafeTop = 59, SafeBottom = 34, SafeLeft, SafeRight;
        /// <summary>The meter shows its change chips row.</summary>
        public bool Chips;
        /// <summary>The meter shows the problem line with the fix button.</summary>
        public bool Problem;
    }

    public sealed class SimpleDesignerFrame
    {
        public HudBox Back, Mission, Bank;
        public HudBox Meter, MeterQuestion, MeterVerdict, Bar, Legend, StarLine, ChipsRow, ProblemRow, ProblemText, FixButton;
        public HudBox Rocket;
        public HudBox Sheet;
        public HudBox StagesLabel, EngineLabel, TankLabel, PayloadLabel;
        public HudBox StagesHelp, EngineHelp, TankHelp;
        public HudBox[] Stages = new HudBox[3], Engines = new HudBox[3], Tanks = new HudBox[4];
        public HudBox Payload, Undo, Test, Launch, Advanced, Popover;
        /// <summary>Short screen (iPhone SE class): smaller rows and type.</summary>
        public bool Compact;
        /// <summary>The column is centred on wide screens (landscape web): the sheet keeps phone width.</summary>
        public float ColumnX, ColumnW;
    }

    public static class SimpleDesignerLayout
    {
        public const float Margin = 16f, Gap = 8f, TopBar = 44f, MinTarget = 44f, MaxColumn = 480f;

        public static SimpleDesignerFrame Place(SimpleDesignerInput i)
        {
            var f = new SimpleDesignerFrame();
            float w = Math.Max(320f, i.Width), h = Math.Max(480f, i.Height);
            f.Compact = h - i.SafeTop - i.SafeBottom < 760f;
            float colW = Math.Min(MaxColumn, w - i.SafeLeft - i.SafeRight);
            float colX = i.SafeLeft + (w - i.SafeLeft - i.SafeRight - colW) / 2f;
            f.ColumnX = colX; f.ColumnW = colW;
            float x0 = colX + Margin, inner = colW - 2 * Margin;

            // ---- top bar: back, mission chip, bank chip ----
            float top = i.SafeTop + 6f;
            f.Back = Box(x0, top, TopBar, TopBar);
            float bankW = 92f;
            f.Bank = Box(x0 + inner - bankW, top + 6f, bankW, TopBar - 12f);
            f.Mission = Box(f.Back.Right + 10f, top - 4f, f.Bank.X - 10f - (f.Back.Right + 10f), TopBar + 8f);

            // ---- bottom sheet, from the bottom up (fixed) ----
            float rowH = f.Compact ? 52f : 62f, label = f.Compact ? 20f : 26f, btnH = f.Compact ? 50f : 56f;
            float bottom = h - Math.Max(i.SafeBottom, 8f) - 4f;
            float advH = 28f;
            f.Advanced = Box(x0, bottom - advH, inner, advH);
            float btnY = f.Advanced.Y - 6f - btnH;
            float undoW = 76f, testW = 112f;
            f.Undo = Box(x0, btnY, undoW, btnH);
            f.Test = Box(f.Undo.Right + Gap, btnY, testW, btnH);
            f.Launch = Box(f.Test.Right + Gap, btnY, x0 + inner - (f.Test.Right + Gap), btnH);
            float payH = f.Compact ? 40f : 44f;
            f.Payload = Box(x0, btnY - 10f - payH, inner, payH);
            f.PayloadLabel = Box(x0, f.Payload.Y, 0, 0);
            float y = f.Payload.Y - 10f - rowH;
            Row(f.Tanks, x0, y, inner, rowH);
            f.TankLabel = Box(x0 + 2f, y - label, inner - 40f, label);
            f.TankHelp = Box(x0 + inner - 32f, y - label - 2f + (label - 28f) / 2f, 32f, 28f);
            y = f.TankLabel.Y - 4f - rowH;
            Row(f.Engines, x0, y, inner, rowH);
            f.EngineLabel = Box(x0 + 2f, y - label, inner - 40f, label);
            f.EngineHelp = Box(x0 + inner - 32f, y - label - 2f + (label - 28f) / 2f, 32f, 28f);
            y = f.EngineLabel.Y - 4f - rowH;
            Row(f.Stages, x0, y, inner, rowH);
            f.StagesLabel = Box(x0 + 2f, y - label, inner - 40f, label);
            f.StagesHelp = Box(x0 + inner - 32f, y - label - 2f + (label - 28f) / 2f, 32f, 28f);
            float sheetTop = f.StagesLabel.Y - 10f;
            f.Sheet = Box(0, sheetTop, w, h - sheetTop);

            // ---- the meter card: grows down over the sky, never into the sheet ----
            float my = f.Mission.Bottom + 8f;
            float pad = 12f;
            float qH = 26f, barH = 16f, legH = 18f, chipH = 26f, probH = 44f;
            float cy = my + 8f;
            f.MeterQuestion = Box(x0 + pad, cy, inner * 0.46f, qH);
            f.MeterVerdict = Box(f.MeterQuestion.Right, cy - 2f, inner - 2 * pad - f.MeterQuestion.W, qH + 4f);
            cy += qH + 6f;
            f.Bar = Box(x0 + pad, cy, inner - 2 * pad, barH);
            cy += barH + 16f;
            f.Legend = Box(x0 + pad, cy, (inner - 2 * pad) * 0.6f, legH);
            f.StarLine = Box(f.Legend.Right, cy, inner - 2 * pad - f.Legend.W, legH);
            cy += legH + 6f;
            if (i.Chips) { f.ChipsRow = Box(x0 + pad, cy, inner - 2 * pad, chipH); cy += chipH + 6f; }
            if (i.Problem)
            {
                f.ProblemRow = Box(x0 + pad, cy, inner - 2 * pad, probH);
                float fixW = 120f;
                f.FixButton = Box(f.ProblemRow.Right - fixW - 6f, cy + (probH - MinTarget) / 2f, fixW, MinTarget);
                f.ProblemText = Box(f.ProblemRow.X + 10f, cy, f.FixButton.X - 8f - (f.ProblemRow.X + 10f), probH);
                cy += probH + 6f;
            }
            float maxBottom = sheetTop - 8f;
            f.Meter = Box(x0, my, inner, Math.Min(maxBottom, cy + 4f) - my);

            // ---- the rocket: between the closed meter and the sheet (an open meter draws over the sky above it) ----
            float closed = my + 8f + qH + 6f + barH + 16f + legH + 10f;
            float ry = closed + 8f;
            f.Rocket = Box(colX, ry, colW, Math.Max(60f, sheetTop - 6f - ry));

            // ---- help popover: over the sky, above the sheet (an overlay, never a row) ----
            float popH = 112f;
            f.Popover = Box(x0, Math.Max(f.Mission.Bottom + 8f, sheetTop - 8f - popH), inner, popH);
            return f;
        }

        static void Row(HudBox[] boxes, float x0, float y, float inner, float h)
        {
            int n = boxes.Length;
            float cw = (inner - Gap * (n - 1)) / n;
            for (int k = 0; k < n; k++) boxes[k] = Box(x0 + k * (cw + Gap), y, cw, h);
        }

        static HudBox Box(float x, float y, float w, float h) => new HudBox { X = x, Y = y, W = Math.Max(0, w), H = Math.Max(0, h) };
    }
}
