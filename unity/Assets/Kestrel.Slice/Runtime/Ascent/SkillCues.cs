// Haptics and VoiceOver for the skill prompts (Dec 2026 fun upgrades): the STAGE ring and the max-Q throttle. One
// announcement per prompt change and one haptic per tap or grade, through the same HangarNative bridge (and its
// kh.hangar.haptics switch) and the FlightVoice announcer #587 added. Reads the director; never changes it.
using Kestrel.Core.Flight;

namespace Kestrel.Slice
{
    public sealed class SkillCues
    {
        AscentDirector seen;
        int stageSerial, maxQSerial;
        string lastSpoken;

        public void Tick(AscentDirector d, AscentPrompt? shown)
        {
            if (d == null) return;
            if (!ReferenceEquals(d, seen))
            {
                seen = d;
                stageSerial = d.StageSerial;
                maxQSerial = d.MaxQ.Serial;
                lastSpoken = null;
            }
            if (shown.HasValue && (shown.Value.Call == AscentCall.Staging || shown.Value.Call == AscentCall.MaxQ))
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
        }

        static void Buzz(Haptic h) => HangarNative.Play(h, HangarFeel.Pattern(h, SliceData.Feel));
    }
}
