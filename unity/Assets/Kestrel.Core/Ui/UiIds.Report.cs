// Nav-harness ids for the post-flight report. Same convention as UiIds.Flight.cs: controls are
// <screen>-<control>[-<option>], kebab-case, set as the UI Toolkit element name.
// Not repeated here (one declaration per constant across the UiIds partials):
// - the screen root "screen-report" is UiIds.ScreenReport in UiIds.cs (#300); ReportView.RootName uses it;
// - the engine-out prompt buttons are UiIds.FlightPrimary / FlightAlternate and the pause menu is UiIds.Pause*
//   (UiIds.Flight.cs).
namespace Kestrel.Core.Ui
{
    public static partial class UiIds
    {
        // ---- screen-report ---------------------------------------------------------------------
        public const string ReportRetry = "report-retry";
        public const string ReportNext = "report-next";
        public const string ReportHome = "report-home";
        public const string ReportMissions = "report-missions";

        /// <summary>"Back to designer" (#311, NAV-04 / F4). NextMission.DesignerId carries the same literal.</summary>
        public const string ReportDesigner = "report-designer";

        /// <summary>Fix it: the footer's primary (full-width) exit. Legacy name kept for the deep-link tests.</summary>
        public const string ReportFix = "failure-fix";

        /// <summary>Containers: the body (lines and plots) and the exits grid.</summary>
        public const string ReportBody = "report-scroll";
        public const string ReportFoot = "report-actions";

        /// <summary>#416 item 3, pass card only: the "MISSION COMPLETE" hero, its drawn star row, and the "+2.0M Kc" line.
        /// The card root carries <see cref="ReportPassClass"/>; Next mission leads the footer and Fix it is not built.</summary>
        public const string ReportHero = "report-hero";
        public const string ReportStarRow = "report-star-row";
        public const string ReportKcHeadline = "report-kc-headline";
        public const string ReportPassClass = "report-pass";
        /// <summary>H3 gap-to-goal sentence on the report card.</summary>
        public const string ReportGap = "report-gap";
        /// <summary>New personal-best line on a pass that improved a metric.</summary>
        public const string ReportPb = "report-pb";
        /// <summary>The briefing's optional goals, hit or missed (FlightDebrief.BonusLine).</summary>
        public const string ReportBonus = "report-bonus";

        /// <summary>The six exits that must be on screen, tap targets, without scrolling at every size.</summary>
        public static readonly string[] ReportExits = { ReportFix, ReportNext, ReportRetry, ReportDesigner, ReportMissions, ReportHome };
    }
}
