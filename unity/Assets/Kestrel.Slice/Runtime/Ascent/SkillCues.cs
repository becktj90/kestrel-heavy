// Haptics and VoiceOver for the skill prompts (Dec 2026 fun upgrades): the STAGE ring, the max-Q throttle and the
// departure burn's CUT OFF (its opening line, the move into the cutoff zones, and the grade). One
// announcement per prompt change and one haptic per tap or grade, through the same HangarNative bridge (and its
// kh.hangar.haptics switch) and the FlightVoice announcer #587 added. Reads the director; never changes it.
using Kestrel.Core.Flight;

namespace Kestrel.Slice
{
    public sealed class SkillCues
    {
        AscentDirector seen;
        DepartureBurnShow burnSeen;
        int stageSerial, maxQSerial, cutSerial;
        string lastSpoken;

        /// <summary>Spoken prompts: the skill calls whose <see cref="AscentPrompt.Spoken"/> line is read out.</summary>
        public static bool Speaks(AscentCall c) => c == AscentCall.Staging || c == AscentCall.MaxQ || c == AscentCall.Burn;

        public void Tick(AscentDirector d, AscentPrompt? shown, DepartureBurnShow burn = null)
        {
            if (d == null) return;
            if (!ReferenceEquals(d, seen))
            {
                seen = d;
                stageSerial = d.StageSerial;
                maxQSerial = d.MaxQ.Serial;
                lastSpoken = null;
            }
            if (!ReferenceEquals(burn, burnSeen))
            {
                burnSeen = burn;
                cutSerial = burn != null ? burn.CutSerial : 0;
            }
            if (shown.HasValue && Speaks(shown.Value.Call))
            {
                string line = shown.Value.Spoken;
                if (!string.IsNullOrEmpty(line) && line != lastSpoken)
                {
                    bool opening = lastSpoken == null;
                    lastSpoken = line;
                    FlightVoice.Cue(line);
                    if (opening) Buzz(Haptic.Snap);
                }
            }
            else lastSpoken = null;

            if (d.StageSerial != stageSerial)
            {
                stageSerial = d.StageSerial;
                var g = d.LastStageGrade;
                switch (g)
                {
                    case StageTapGrade.Perfect: Buzz(Haptic.Payoff); FlightVoice.Cue("Perfect staging!"); break;
                    case StageTapGrade.Great: Buzz(Haptic.Snap); FlightVoice.Cue("Great staging."); break;
                    case StageTapGrade.Good: Buzz(Haptic.Snap); FlightVoice.Cue("Good staging."); break;
                    case StageTapGrade.Early: Buzz(Haptic.Warning); FlightVoice.Cue("Staged too early. Fuel wasted."); break;
                    case StageTapGrade.Auto: FlightVoice.Cue("Stage separated on its own."); break;
                }
            }

            var q = d.MaxQ;
            if (q.Serial != maxQSerial)
            {
                maxQSerial = q.Serial;
                if (q.Phase == MaxQPhase.Done)
                {
                    if (q.Hit) { Buzz(Haptic.Payoff); FlightVoice.Cue(q.Grade == MaxQGrade.Perfect ? "Perfect max-Q." : "Good max-Q."); }
                    else if (q.Grade == MaxQGrade.Late || q.Grade == MaxQGrade.Early) FlightVoice.Cue(MaxQCall.Word(q.Grade).Replace("MAX-Q: ", "Max-Q, ").ToLowerInvariant());
                }
                else if (q.Phase == MaxQPhase.Rising && q.Offered && !double.IsNaN(q.DownT)) Buzz(Haptic.Snap);
            }

            if (burn != null && burn.CutSerial != cutSerial)
            {
                cutSerial = burn.CutSerial;
                string said = CutoffSpoken(burn.CutGrade);
                if (said != null) FlightVoice.Cue(said);
                switch (burn.CutGrade)
                {
                    case StageTapGrade.Perfect: Buzz(Haptic.Payoff); break;
                    case StageTapGrade.Great: case StageTapGrade.Good: Buzz(Haptic.Snap); break;
                    case StageTapGrade.Early: Buzz(Haptic.Warning); break;
                }
            }
        }

        /// <summary>The spoken CUT OFF grade, in the same words as staging's; null for no grade.</summary>
        public static string CutoffSpoken(StageTapGrade g)
        {
            switch (g)
            {
                case StageTapGrade.Perfect: return "Perfect cutoff!";
                case StageTapGrade.Great: return "Great cutoff.";
                case StageTapGrade.Good: return "Good cutoff.";
                case StageTapGrade.Early: return "Cut off early. A trim burn adds the rest.";
                case StageTapGrade.Auto: return "Guidance cut off on target.";
                default: return null;
            }
        }

        static void Buzz(Haptic h) => HangarNative.Play(h, HangarFeel.Pattern(h, SliceData.Feel));
    }
}
