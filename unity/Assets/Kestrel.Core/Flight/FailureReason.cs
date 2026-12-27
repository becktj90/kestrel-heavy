// A2 failure readability: one place that knows which failure a FailureEvent really is. The physics files several
// different failures under one kind (structural-maxq is air load, stack load, hot staging, a shared tank wall, and the
// played-only stops: too heavy to lift, short on speed, fell back), and the report used to title, number and repair all
// of them as an air-load breakup. This splits them for the report, the in-flight callout and Fix it.
// It never changes when or whether a flight fails.
using System;

namespace Kestrel.Core.Flight
{
    public static class FailureReason
    {
        public const string AirLoad = "structural-maxq", StackLoad = "stack-load", HotStaging = "hot-staging",
            Bulkhead = "common-bulkhead", TooHeavy = "too-heavy", ShortSpeed = "short-speed", FellBack = "fell-back",
            Crushed = "axial-overload", BaseHeat = "base-heating";

        /// <summary>Causes <see cref="PlayedBreakup"/> writes on its structural-maxq events.</summary>
        public const string LiftoffCause = "liftoff", ShortCause = "short", ImpactCause = "impact";

        /// <summary>The specific failure: the event's own kind unless that kind covers several failures.</summary>
        public static string Of(FailureEvent ev) => ev == null ? "" : Of(ev.kind, ev.cause);

        public static string Of(string kind, string cause)
        {
            if (kind == "structural-maxq")
            {
                switch (cause)
                {
                    case "margin": return StackLoad;
                    case "hot-staging": return HotStaging;
                    case "common-bulkhead": return Bulkhead;
                    case LiftoffCause: return TooHeavy;
                    case ShortCause: return ShortSpeed;
                    case ImpactCause: return FellBack;
                    default: return AirLoad;
                }
            }
            if (kind == "thermal" && cause == "base-heating") return BaseHeat;
            return kind ?? "";
        }

        /// <summary>The card's title where the narration pool's title for the kind would name a different failure; else null.</summary>
        public static string Title(string reason)
        {
            switch (reason)
            {
                case StackLoad: return "Buckled under load";
                case Crushed: return "Crushed by its own weight";
                case HotStaging: return "Staging blast";
                case Bulkhead: return "Shared tank wall failed";
                case TooHeavy: return "Too heavy to lift";
                case ShortSpeed: return "Not enough speed";
                case FellBack: return "Fell back down";
                case BaseHeat: return "Engines overheated the base";
                default: return null;
            }
        }

        /// <summary>The kind whose narrator and guide lines are true of this failure, or the reason itself (which has none).</summary>
        public static string VoiceKind(string reason)
        {
            switch (reason)
            {
                case ShortSpeed: return "prop-depletion";
                case StackLoad: return "structural-maxq";
                default: return reason;
            }
        }

        /// <summary>What Fix it repairs (<see cref="Designer.DesignerRepair.Fix"/> and the report's link).</summary>
        public static string FixKind(FailureEvent ev)
        {
            string reason = Of(ev);
            switch (reason)
            {
                case StackLoad: return "structural-maxq";
                case ShortSpeed: return "dv-margin";
                case TooHeavy:
                case FellBack: return "twr-low";
                case BaseHeat: return "base-heat";
                default: return reason;
            }
        }

        /// <summary>A random fault, not a design fault: the engine roll, the seeded staging jitter, the seeded landing gust.</summary>
        public static bool ByChance(FailureEvent ev) => ev != null && (ev.kind == "engine-out" || ev.jittered || ev.gusted);

        /// <summary>The report's fix line, or "". <paramref name="starterCan"/> non-null means the rocket was built in the
        /// Simple designer: the line then only names a control that screen has and that can still move
        /// (<see cref="Designer.StarterRocket.CanFix"/>), else Reset.</summary>
        public static string FixLine(FailureEvent ev, Func<string, bool> starterCan)
        {
            if (ev == null) return "";
            // The pad rolls chance faults from the design and the mission seed, so an unchanged retry repeats the fault.
            const string redraw = "Bad luck, but the same rocket meets it again. Change the fuel a little first.";
            // A gust that folds the legs has an obvious fix, so the landing card names it: heavier legs take the gust.
            bool gustedLegs = ev.kind == "leg-collapse" && ev.gusted;
            if (ByChance(ev) && !gustedLegs) return redraw;
            string first = FirstFix(ev);
            if (first.Length == 0) return "";
            if (starterCan != null)
            {
                string simple = Designer.StarterReadinessCopy.Current.FirstFix(Designer.StarterVerdict.CauseOf(ev), starterCan);
                if (simple == null) return gustedLegs ? redraw : "Try this first: tap Reset in the designer.";
                first = simple + ".";
            }
            return "Try this first: " + first;
        }

        /// <summary>The one change most likely to fix it, in plain words. "" when the event carries its own (landings).</summary>
        public static string FirstFix(FailureEvent ev)
        {
            switch (Of(ev))
            {
                case AirLoad:
                case StackLoad:
                case Crushed: return "make the rocket stronger.";
                case HotStaging: return "switch that stage to cold separation.";
                case Bulkhead: return "turn off the shared tank wall.";
                case TooHeavy: return "add engine push.";
                case FellBack: return "add engine push.";
                case ShortSpeed:
                case "prop-depletion": return "add fuel.";
                case BaseHeat: return "turn on the heat shield.";
                case "thermal": return "pick a nose that stays cooler.";
                case "overg": return "set a lower g limit.";
                case "tumble": return "add fins.";
                case "engine-overpressure": return "lower the chamber pressure.";
                case "bad-mixture": return "set the fuel mixture back to normal.";
                case "separation-collision": return "use a stronger separation push.";
                case "cryo-material": return "pick a tank material that takes the cold.";
                case "leg-collapse": return "fit heavier legs.";
                default: return "";
            }
        }
    }
}
