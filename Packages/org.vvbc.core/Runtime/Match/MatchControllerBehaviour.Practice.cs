using Tsukimi;
using UnityEngine;

// The adjudication context (docs/development/practice-umpire.md): which play the event
// collectors, the receiver, the umpire engine and the calls work on. While the official match is
// in progress (MatchRules.Phase) it is the official live play; while it has not started or has
// ended, it is the practice play of PracticeGameStateBehaviour (main field only). While the match
// state is not known or an Owner recovers, there is neither (nothing is decided as practice).
// The official queries (IsLive, GetPlayId, ...) keep their meaning for panels and boards.
public partial class MatchControllerBehaviour
{
    [Header("Practice")]
    [Tooltip("The main field's practice umpire state (on this object). Unset = no practice umpire.")]
    public PracticeGameStateBehaviour practice;

    // The mode the practice state asks this controller for (PracticeGameStateBehaviour.PracticePhase).
    public bool IsPracticeActive()
    {
        return practice != null && _stateKnown && !_recovering && _match[MatchRules.FieldMode] == MatchRules.FieldPractice;
    }

    // The practice state changed: everyone listening to the match hears it.
    public void _PracticeChanged() { NotifyChanged(); }

    // ---- The context as fields ----
    //
    // What the collectors, the receiver, the umpire engine and the event log need at every notice, every contact
    // and every pass, as plain public fields: reading a field of another Behaviour costs about a tenth of a call
    // and never makes the caller save its locals (docs/development/tsharp-performance.md). Each always equals the
    // query named beside it. Only RefreshContext writes them, at the start of every notice and wherever the state
    // changes without one; everyone else only reads them.
    [HideInInspector] public bool adjReady;         // AdjReady()
    [HideInInspector] public bool adjPractice;      // IsPracticeActive()
    [HideInInspector] public bool adjLive;          // AdjLive()
    [HideInInspector] public int adjPlayId;         // AdjPlayId()
    [HideInInspector] public double adjPlayStart;   // AdjPlayStartServerTime()
    [HideInInspector] public int adjLastPlayId;     // AdjLastCommittedPlayId()
    [HideInInspector] public int adjMatchSerial;    // GetMatchSerial()
    // The rulings logged in the live play and in the last committed one: how many so far, and the newest
    // (PlayEvents.NewestKey). Unchanged = the logs hold nothing a reader has not seen.
    [HideInInspector] public int adjLogTotal;
    [HideInInspector] public int adjLogNewest;
    [HideInInspector] public int adjLastLogTotal;
    [HideInInspector] public int adjLastLogNewest;

    private void RefreshContext()
    {
        adjReady = _stateKnown && !_recovering;
        adjMatchSerial = _match[MatchRules.MatchSerial];
        bool practicing = IsPracticeActive();
        adjPractice = practicing;
        if (practicing)
        {
            adjLive = practice.playLive;
            adjPlayId = practice.livePlayId;
            adjPlayStart = practice.livePlayStart;
            adjLastPlayId = practice.lastPlayId;
            adjLogTotal = practice.liveLogTotal;
            adjLogNewest = practice.liveLogNewest;
            adjLastLogTotal = practice.lastLogTotal;
            adjLastLogNewest = practice.lastLogNewest;
            return;
        }
        bool live = _stateKnown && _playConsistent;
        adjLive = live;
        adjPlayId = live ? _play[PlayRules.PlayId] : 0;
        adjPlayStart = live ? _playTimes[PlayRules.TimeStart] : 0.0;
        adjLastPlayId = _match[MatchRules.LastCommittedPlayId];
        adjLogTotal = live ? _play[PlayRules.LogTotal] : 0;
        adjLogNewest = PlayEvents.NewestKey(_play, PlayRules.Log, _play[PlayRules.LogNext], adjLogTotal);
        int archived = ((_historyNext + MaxHistoryPlays - 1) % MaxHistoryPlays) * HistoryStride;
        adjLastLogTotal = _historyCount > 0 ? _history[archived + HistoryLogTotal] : 0;
        adjLastLogNewest = PlayEvents.NewestKey(_history, archived + HistoryHeader, _history[archived + HistoryLogNext], adjLastLogTotal);
    }

    // The play a contact is checked against, in one call (the receiver, before every batch): the players in the
    // role slots of its snapshot, the player of each active runner slot (0 = none) and, in the two fields, the
    // defense and the batter up. False, with nothing written, when there is no play to adjudicate.
    [HideInInspector] public int adjDefense;        // AdjDefenseTeam(), as of the last ReadPlayContext
    [HideInInspector] public int adjBatter;         // AdjBatterId(), as of the last ReadPlayContext
    public bool ReadPlayContext(int[] roles, int[] runners)
    {
        if (!adjReady || !adjLive) return false;
        int[] p = adjPractice ? practice.GetPlayTable() : _play;
        System.Array.Copy(p, PlayRules.SnapRoles, roles, 0, RosterRules.RoleTableLength);
        for (int s = 0; s < RunnerRules.SlotCount; s++)
            runners[s] = p[RunnerRules.At(s, RunnerRules.Status)] == RunnerRules.StatusActive ? p[RunnerRules.At(s, RunnerRules.Player)] : 0;
        adjDefense = adjPractice ? RosterRules.TeamHome : GetDefenseTeam();
        adjBatter = adjPractice ? practice.GetBatterId() : GetBatterId();
        return true;
    }

    // The live play, its times and the MatchState it started from, in one call (the umpire engine, every pass).
    // False, with nothing written, when there is no play to adjudicate.
    public bool CopyPlayContext(int[] play, double[] times, int[] start)
    {
        if (!adjReady || !adjLive) return false;
        if (adjPractice) return practice.CopyPlayContext(play, times, start);
        System.Array.Copy(_play, play, PlayRules.Length);
        System.Array.Copy(_playTimes, times, PlayRules.TimesLength);
        MatchRules.Copy(_baseMatch, start);
        return true;
    }

    public bool AdjReady() { return IsMatchReady(); }
    public bool AdjLive() { return IsPracticeActive() ? practice.IsLive() : IsLive(); }
    public int AdjPlayId() { return IsPracticeActive() ? practice.GetPlayId() : GetPlayId(); }
    public double AdjPlayStartServerTime() { return IsPracticeActive() ? practice.GetPlayStartServerTime() : GetPlayStartServerTime(); }
    public int AdjLastCommittedPlayId() { return IsPracticeActive() ? practice.GetLastPlayId() : GetLastCommittedPlayId(); }
    public int AdjBatterId() { return IsPracticeActive() ? practice.GetBatterId() : (IsLive() ? GetBatterId() : 0); }
    public int AdjDefenseTeam() { return IsPracticeActive() ? RosterRules.TeamHome : GetDefenseTeam(); }
    public int AdjSnapshotRolePlayer(int roleSlot) { return IsPracticeActive() ? practice.GetSnapshotRolePlayer(roleSlot) : GetSnapshotRolePlayer(roleSlot); }
    public int AdjRunnerStatus(int slot) { return IsPracticeActive() ? practice.GetRunnerField(slot, RunnerRules.Status) : GetRunnerStatus(slot); }
    public int AdjRunnerPlayer(int slot) { return IsPracticeActive() ? practice.GetRunnerField(slot, RunnerRules.Player) : GetRunnerPlayer(slot); }
    public int AdjPhysicalPitchStage(int pitcher, int number) { return IsPracticeActive() ? practice.GetPhysicalPitchStage(pitcher, number) : GetPhysicalPitchStage(pitcher, number); }
    public int AdjLastPlateAppearanceResult() { return IsPracticeActive() ? practice.GetLastPlateAppearanceResult() : GetLastPlateAppearanceResult(); }

    // A fielder of the defense in the play: official, P..RF of the defense in the roster snapshot;
    // practice, anyone who is neither the batter nor a runner (no roster).
    public bool AdjIsFielder(int playerId)
    {
        if (IsPracticeActive()) return practice.IsFielder(playerId);
        int slot = GetSnapshotRoleSlot(playerId);
        return slot >= 0 && slot / RosterRules.RoleCount == GetDefenseTeam() && slot % RosterRules.RoleCount != RosterRules.RoleDH;
    }

    // A player who takes part in the play (events from others are refused): official, anyone in
    // the roster snapshot; practice, anyone present.
    public bool AdjIsParticipant(int playerId)
    {
        if (playerId <= 0) return false;
        if (IsPracticeActive()) return practice.IsLive();
        return GetSnapshotRoleSlot(playerId) >= 0;
    }

    public bool AdjCopyPlayState(int[] into, double[] times) { return IsPracticeActive() ? practice.CopyPlayState(into, times) : CopyPlayState(into, times); }
    public bool AdjCopyBaseMatchState(int[] into) { return IsPracticeActive() ? practice.CopyBaseMatchState(into) : CopyBaseMatchState(into); }

    public int AdjApplyRuling(int playId, int source, int sequence, double serverTime, int code, int runnerId, int arg, bool umpire)
    {
        if (IsPracticeActive()) return CanCommit() ? practice.ApplyRuling(playId, source, sequence, serverTime, code, runnerId, arg, umpire) : PlayRules.RejectedNotReady;
        return ApplyRuling(playId, source, sequence, serverTime, code, runnerId, arg, umpire);
    }

    public bool AdjMarkPhysicalPitch(int playId, int pitcher, int number, int stage)
    {
        if (IsPracticeActive()) return CanCommit() && practice.MarkPhysicalPitch(playId, pitcher, number, stage);
        return MarkPhysicalPitch(playId, pitcher, number, stage);
    }

    public bool AdjReportDeadBall(int playId, int cause, double serverTime)
    {
        if (IsPracticeActive()) return CanCommit() && practice.ReportDeadBall(playId, cause, serverTime);
        return ReportDeadBall(playId, cause, serverTime);
    }

    // History for the calls (index 0 the live play, then earlier ones).
    public int AdjHistoryPlayCount() { return IsPracticeActive() ? practice.GetHistoryPlayCount() : GetHistoryPlayCount(); }
    public int AdjHistoryPlayField(int index, int field) { return IsPracticeActive() ? practice.GetHistoryPlayField(index, field) : GetHistoryPlayField(index, field); }
    public int AdjHistoryEntryCount(int index) { return IsPracticeActive() ? practice.GetHistoryEntryCount(index) : GetHistoryEntryCount(index); }
    public int AdjHistoryEntry(int index, int entry, int field) { return IsPracticeActive() ? practice.GetHistoryEntry(index, entry, field) : GetHistoryEntry(index, entry, field); }
    public double AdjHistoryEntryTime(int index, int entry) { return IsPracticeActive() ? practice.GetHistoryEntryTime(index, entry) : GetHistoryEntryTime(index, entry); }
    // Every entry of play index with its time in one call (CopyHistoryEntries). Returns the count copied.
    public int AdjCopyHistoryEntries(int index, int[] fields, double[] times) { return IsPracticeActive() ? practice.CopyHistoryEntries(index, fields, times) : CopyHistoryEntries(index, fields, times); }

    // ---- What the count and base displays show ----

    public int GetShownBalls() { return IsPracticeActive() ? practice.GetShownBalls() : GetBalls(); }
    public int GetShownStrikes() { return IsPracticeActive() ? practice.GetShownStrikes() : GetStrikes(); }
    public int GetShownOuts() { return IsPracticeActive() ? practice.GetShownOuts() : GetOuts(); }
    public int GetShownRunnerOnBase(int baseIndex) { return IsPracticeActive() ? practice.GetShownRunner(baseIndex) : GetRunnerOnBase(baseIndex); }

    // ---- The umpire's practice corrections (Owner; the console's checks already passed) ----

    // Count and bases go to the practice state while practice is active (any time: practice has no
    // Time); other edits are refused there. Returns a controller answer.
    private int DecidePracticeEdit(int op, int a, int b)
    {
        if (op != MatchEditRules.OpSetCount && op != MatchEditRules.OpSetRunner && op != MatchEditRules.OpClearPlayerBases) return RejectedPhase;
        int result = practice.ApplyEdit(op, a, b);
        return result == PracticeGameStateBehaviour.Applied ? Applied : RejectedInvalid;
    }
}
