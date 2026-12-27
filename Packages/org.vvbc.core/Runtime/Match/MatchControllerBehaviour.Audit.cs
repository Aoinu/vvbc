using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// Local evidence only. Neither the candidate pitch nor any of these snapshots is synced.
public partial class MatchControllerBehaviour
{
    private int _candidatePitcher, _candidatePitch, _candidateMatch, _candidatePlay, _candidateBatter;
    private int _candidateGeneration, _autoCode, _autoPlay, _autoPitcher, _autoPitch;
    private double _candidateTime, _autoTime;
    private bool _candidatePractice, _conflictingPitch;
    private string _manualContext, _manualBefore, _manualDiff, _practiceBefore;
    private int _manualRevision, _manualPlayRevision, _manualPitcher, _manualOrdinal;

    // The play record (docs/development/play-record.md): on the umpire's client, told when a
    // correction made there was applied, with the time its button was pressed (server clock).
    [HideInInspector] public UdonBehaviour correctionListener;
    [HideInInspector] public double correctionPressedAt;

    // op: the edit of a CommandEdit.
    public static bool IsAppliedCorrection(int command, int op, int result)
    {
        if (command == CommandRuling) return RulingApplied(result);
        return result == Applied && (command == CommandCorrection || (command == CommandEdit && MatchEditRules.CorrectsPlay(op)));
    }

    private void NoteCorrectionPressed()
    {
        if (correctionListener != null) correctionPressedAt = Networking.GetServerTimeInSeconds();
    }

    private void NotifyCorrection()
    {
        if (correctionListener != null) correctionListener.SendCustomEvent("_OnCorrectionApplied");
    }

    // The console and the owner each keep the pitch visible on that client.
    public void NotePitchCandidate(int pitcher, int number)
    {
        if (!_evtOn || pitcher <= 0 || number <= 0) return;
        _candidatePitcher = pitcher;
        _candidatePitch = number;
        _candidateTime = Networking.GetServerTimeInSeconds();
        _candidateMatch = GetMatchSerial();
        _candidatePlay = AdjPlayId();
        _candidateBatter = AdjBatterId();
        _candidateGeneration = GetAuthorityGeneration();
        _candidatePractice = IsPracticeActive();
        _conflictingPitch = false;
        _autoCode = _autoPlay = _autoPitcher = _autoPitch = 0;
        _autoTime = 0;
    }

    private string PitchLink()
    {
        bool available = _candidatePitch > 0 && _candidateMatch == GetMatchSerial() && _candidatePractice == IsPracticeActive();
        int batter = AdjBatterId();
        bool change = _candidateBatter > 0 && batter > 0 && _candidateBatter != batter;
        bool generation = _candidateGeneration != GetAuthorityGeneration();
        string link = !available ? "unlinked" : change || generation || _conflictingPitch ? "ambiguous" : "inferred";
        string fields = ",\"link\":\"" + link + "\",\"match\":" + GetMatchSerial() + ",\"practice\":" + (IsPracticeActive() ? 1 : 0)
            + ",\"adjPlay\":" + AdjPlayId() + ",\"batter\":" + batter + ",\"generation\":" + GetAuthorityGeneration();
        if (!available) return fields;
        return fields + ",\"candidatePitcher\":" + _candidatePitcher + ",\"candidatePitch\":" + _candidatePitch
            + ",\"candidatePlay\":" + _candidatePlay + ",\"candidateBatter\":" + _candidateBatter
            + ",\"candidateGen\":" + _candidateGeneration + ",\"candidateSt\":" + EvtFixed(_candidateTime)
            + ",\"age\":" + EvtFixed(ServerTimeRules.Delta(_candidateTime, Networking.GetServerTimeInSeconds()))
            + ",\"autoPitcher\":" + _autoPitcher + ",\"autoPitch\":" + _autoPitch + ",\"autoPlay\":" + _autoPlay
            + ",\"autoCode\":" + _autoCode + ",\"autoSt\":" + EvtFixed(_autoTime);
    }

    public string AuditCounts()
    {
        return "[" + GetShownBalls() + "," + GetShownStrikes() + "," + GetShownOuts() + "]";
    }

    public static bool RulingApplied(int result)
    {
        return result == PlayRules.ResultApplied || result == PlayRules.ResultEndsLive || result == PlayRules.ResultAppliedFromPending;
    }

    // Called only with the controller's actual return value, never a simulated Rule result.
    public void AuditAutomatic(int pitcher, int number, int playId, int code, int result, string before, string detail)
    {
        if (!_evtOn) return;
        bool applied = RulingApplied(result);
        if (applied && number > 0 && code >= PlayRules.JudgeBall && code <= PlayRules.JudgeThirdStrikeUncaught)
        {
            _conflictingPitch = _candidatePitcher != pitcher || _candidatePitch != number;
            _autoPitcher = pitcher;
            _autoPitch = number;
            _autoCode = code;
            _autoPlay = playId;
            _autoTime = Networking.GetServerTimeInSeconds();
        }
        Evt("umpire", "ruling", "\"pitcher\":" + pitcher + ",\"pitch\":" + number + ",\"play\":" + playId
            + ",\"match\":" + GetMatchSerial() + ",\"practice\":" + (IsPracticeActive() ? 1 : 0)
            + ",\"code\":" + code + ",\"result\":" + result + ",\"status\":\"" + RulingResultName(result)
            + "\",\"applied\":" + (applied ? 1 : 0) + ",\"before\":" + before + ",\"after\":" + AuditCounts() + detail);
    }

    private string ShownState()
    {
        return "{\"bso\":" + AuditCounts() + ",\"bases\":[" + GetShownRunnerOnBase(1) + "," + GetShownRunnerOnBase(2)
            + "," + GetShownRunnerOnBase(3) + "],\"batter\":" + AdjBatterId() + ",\"runs\":[" + GetRuns(0) + "," + GetRuns(1)
            + "],\"cursor\":[" + GetCursor(0) + "," + GetCursor(1) + "],\"pitchCount\":" + (_manualPitcher > 0 ? GetPitchCount(_manualPitcher) : 0) + "}";
    }

    // Practice commits the live play before editing. Clamp its count exactly as
    // PracticeGameState.Commit does and compare only the editable counts and bases.
    private string PracticeValues()
    {
        return "[" + GetShownBalls() + "," + Mathf.Clamp(GetShownStrikes(), 0, 2) + "," + GetShownOuts()
            + "," + GetShownRunnerOnBase(1) + "," + GetShownRunnerOnBase(2) + "," + GetShownRunnerOnBase(3) + "]";
    }

    private void BeginManual(int caller, int command, string input, int pitcher)
    {
        if (!_evtOn) return;
        _manualPitcher = pitcher;
        _manualRevision = GetMatchRevision();
        _manualPlayRevision = GetPlayRevision();
        _manualBefore = ShownState();
        _practiceBefore = IsPracticeActive() ? PracticeValues() : "";
        _manualDiff = "";
        _manualContext = "\"cmd\":\"" + CommandName(command) + "\",\"by\":" + caller + ",\"ordinal\":" + (++_manualOrdinal)
            + ",\"rev\":" + _manualRevision + ",\"playRev\":" + GetPlayRevision() + ",\"live\":" + (AdjLive() ? 1 : 0)
            + ",\"pitchCountPlayer\":" + pitcher + "," + input + PitchLink();
    }

    // The official correction snapshots include fields outside the score display.
    private void AuditFields()
    {
        if (!_evtOn) return;
        for (int i = 0; i < MatchRules.Length; i++)
        {
            if (i == MatchRules.Revision || i == MatchRules.CorrectionRevision || _correctionBefore[i] == _correctionAfter[i]) continue;
            if (_manualDiff.Length > 0) _manualDiff += ",";
            _manualDiff += "[" + i + "," + _correctionBefore[i] + "," + _correctionAfter[i] + "]";
        }
    }

    private void EndManual(int command, int result, bool correction, bool practiceEdit)
    {
        if (!_evtOn) return;
        bool applied = command == CommandRuling ? RulingApplied(result) : result == Applied;
        string after = ShownState();
        bool changed = correction && applied && (_manualBefore != after || _manualDiff.Length > 0 ||
            (command == CommandRuling && GetPlayRevision() != _manualPlayRevision));
        if (_practiceBefore.Length > 0 && command == CommandEdit && practiceEdit && applied)
            changed = _practiceBefore != PracticeValues();
        string status = changed ? "Changed" : correction && applied ? "Unchanged" : ResultName(command, result);
        string facts = _manualContext + ",\"result\":\"" + status + "\",\"code\":" + result + ",\"afterRev\":" + GetMatchRevision()
            + ",\"afterPlayRev\":" + GetPlayRevision() + ",\"afterPlay\":" + AdjPlayId();
        if (practiceEdit && _practiceBefore.Length > 0) facts += ",\"committedBefore\":" + _practiceBefore;
        Evt("match", "result", facts + ",\"attention\":" + _match[MatchRules.Attention]);
        if (changed) Evt("match", "correction", facts + ",\"before\":" + _manualBefore + ",\"after\":" + after + ",\"fields\":[" + _manualDiff + "]");
    }
}
