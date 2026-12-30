using Tsukimi;
using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon;
using VRC.Udon.Common.Interfaces;

// The umpire console's commands (docs/development/umpire-console.md): one field per request,
// sent at the press, decided on the Owner, and the pitch counts.
//
// Every request carries the umpire authority generation and the MatchState revision its sender
// saw, and a sequence of the sender. The Owner refuses it when the caller is not the umpire, the
// authority changed since (a command of a former umpire never applies after a hand-over), the
// state changed since (stale), the ball is live (state edits), the value is out of range, or the
// same sequence was decided already. An applied edit is one correction (revision + 1, correction
// history, one send); the answer carries the revision it produced, so the sender's next queued
// request is based on it even when the answer overtakes the state.
public partial class MatchControllerBehaviour
{
    public const int CommandEdit = 9;
    public const int RejectedGeneration = -15;   // the umpire authority changed after the request was sent
    public const int RejectedDuplicate = -16;
    public const int RejectedNoPitcher = -17;    // the team has no registered P
    public const int RejectedNoBatterInRow = -18;  // the order row has no batter
    public const int RejectedBatterOnBase = -19;   // the batter up cannot be a runner
    public const int RejectedNotInOrder = -20;     // a runner must bat for the offense
    public const int RejectedFieldMode = -21;      // not in this field mode (a match starts in match mode only)
    public const int EditUnchanged = 2;          // valid, nothing to change

    public const string EditAnswerEventName = "_OnMatchEditAnswered";
    public const int CorrectionReasonEditBase = 100;   // correction reason of an edit: base + op

    // Pitches per pitcher (PitchCountRules), one table per match.
    private int[] _pitchCounts = new int[PitchCountRules.Length];

    // Owner: the last decided sequence per caller (duplicates).
    private const int MaxEditCallers = 8;
    private readonly int[] _editCallers = new int[MaxEditCallers];
    private readonly int[] _editLastSequence = new int[MaxEditCallers];
    private int _editCallerNext;
    // Requester: the numbering and the last answer.
    private int _editSequence;
    private int _editOp;
    private int _lastEditSequence;
    private int _lastEditResult;
    private int _lastEditRevision;
    // The roster's resolved batters and each team's P as the Owner read them for an edit (tests
    // without a roster pass them in).
    private readonly int[] _editBatters = new int[RosterRules.OrderTableLength];
    private readonly int[] _editPitchers = new int[RosterRules.TeamCount];
    private int _pitchesCounted;
    private bool _ballListening;

    // ---- Queries ----

    public int GetMatchSerial() { return _match[MatchRules.MatchSerial]; }
    // The field mode of the committed state (docs/development/match-state.md#field-mode); practice
    // before a state is known.
    public int GetFieldMode() { return _match[MatchRules.FieldMode]; }
    // AI fielders (docs/development/ai-fielders.md): the Field duty mode of a role (AiActorRules.Field*).
    public int GetAiFieldMode(int team, int role) { return AiActorRules.FieldMode(_match, team, role); }
    // The Field duty word of a team (2 bits per role): one call for a view that draws every role.
    public int GetAiFieldWord(int team) { return RosterRules.ValidTeam(team) ? _match[AiActorRules.DutyIndex(team, AiActorRules.DutyField)] : 0; }
    // Writes the AI actors that field for team now into roles (team * 10 + role), 0 for a role a
    // player fields or nobody does. Nothing is written while the roster is not known: an unknown
    // roster is not an empty one. Returns whether the roster was known.
    public bool FillAiFielders(int[] roles, int team)
    {
        if (roles == null || roles.Length != RosterRules.RoleTableLength || !RosterRules.ValidTeam(team)) return false;
        if (roster == null || !roster.IsRosterReady()) return false;
        for (int role = RosterRules.RoleC; role <= RosterRules.RoleRF; role++)
        {
            int who = AiActorRules.FielderOf(AiActorRules.FieldMode(_match, team, role), team, role, roster.GetPlayerAtRole(team, role));
            roles[RosterRules.RoleSlot(team, role)] = AiActorRules.IsAiActor(who) ? who : 0;
        }
        return true;
    }
    public bool IsPracticeMode() { return IsMatchReady() && _match[MatchRules.FieldMode] == MatchRules.FieldPractice; }
    public bool IsMatchMode() { return IsMatchReady() && _match[MatchRules.FieldMode] == MatchRules.FieldMatch; }
    public int GetWalks(int team) { return RosterRules.ValidTeam(team) ? Effective()[MatchRules.Walks + team] : 0; }
    public int GetPitchCount(int playerId) { return PitchCountRules.Get(_pitchCounts, playerId); }
    public int GetPitchesCounted() { return _pitchesCounted; }
    public int GetAuthorityGeneration() { return operatorAuthority != null ? operatorAuthority.GetAuthorityGeneration() : 0; }
    // The local player's last answered edit: its sequence, result and the revision after it.
    public int GetLastEditSequence() { return _lastEditSequence; }
    public int GetLastEditResult() { return _lastEditResult; }
    public int GetLastEditRevision() { return _lastEditRevision; }
    // The sequence the next SubmitEdit will carry (the console notes it before sending).
    public int GetNextEditSequence() { return _editSequence + 1; }

    // Whether the player was put out in the play committed last (while dead; the umpire
    // console's runner estimate leaves them out).
    public bool WasOutInLastPlay(int playerId)
    {
        if (IsLive() || playerId <= 0 || _play[PlayRules.PlayId] != _match[MatchRules.LastCommittedPlayId]) return false;
        for (int s = 0; s < RunnerRules.SlotCount; s++)
            if (_play[RunnerRules.At(s, RunnerRules.Player)] == playerId && _play[RunnerRules.At(s, RunnerRules.Status)] == RunnerRules.StatusOut) return true;
        return false;
    }

    // Whether playerId, the batter of the plate appearance that ended last, is out: struck out, or
    // out as the batter-runner. Read from the live play, or from the play committed last while dead
    // (the broadcast shows him). Local; the caller knows whose plate appearance ended.
    public bool IsLastBatterOut(int playerId)
    {
        if (!_stateKnown || playerId <= 0) return false;
        if (!IsLive() && _play[PlayRules.PlayId] != _match[MatchRules.LastCommittedPlayId]) return false;
        return PlayRules.LastBatterOut(_play, playerId);
    }

    // The play going on, or the one committed last while dead (the broadcast's record of the day).
    public bool CopyLastPlay(int[] into)
    {
        if (!_stateKnown || into == null || into.Length != PlayRules.Length) return false;
        if (!IsLive() && _play[PlayRules.PlayId] != _match[MatchRules.LastCommittedPlayId]) return false;
        System.Array.Copy(_play, into, PlayRules.Length);
        return true;
    }

    // ---- Requester ----

    // Sends one edit (MatchEditRules.Op*) based on expectedRevision; returns its sequence.
    public int SubmitEdit(int op, int a, int b, int c, int expectedRevision)
    {
        _editSequence++;
        _editOp = op;
        if (MatchEditRules.CorrectsPlay(op)) NoteCorrectionPressed();
        LogRequest(CommandEdit, "\"op\":" + op + ",\"a\":" + a + ",\"b\":" + b + ",\"c\":" + c + ",\"gen\":" + GetAuthorityGeneration() + ",\"seq\":" + _editSequence + ",\"expected\":" + expectedRevision);
        SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(RequestEdit), op, a, b, c, GetAuthorityGeneration(), expectedRevision, _editSequence);
        return _editSequence;
    }

    [NetworkCallable(maxEventsPerSecond: 20)]
#if VVBC_PROFILING
    public void RequestEdit(int op, int a, int b, int c, int generation, int expectedRevision, int sequence)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_RequestEdit(op, a, b, c, generation, expectedRevision, sequence);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_RequestEdit(int op, int a, int b, int c, int generation, int expectedRevision, int sequence)
#else
    public void RequestEdit(int op, int a, int b, int c, int generation, int expectedRevision, int sequence)
#endif
    {
        int caller = CallerId();
        if (caller <= 0) return;
        BeginManual(caller, CommandEdit, "\"op\":" + op + ",\"a\":" + a + ",\"b\":" + b + ",\"c\":" + c
            + ",\"seq\":" + sequence + ",\"gen\":" + generation + ",\"expected\":" + expectedRevision,
            op == MatchEditRules.OpPitchCount ? TeamPitcher(a) : 0);
        int result = DecideEdit(caller, IsUmpire(caller), op, a, b, c, generation, expectedRevision, sequence,
            Networking.GetServerTimeInSeconds(), Time.time);
        EndManual(CommandEdit, result, MatchEditRules.IsStateEdit(op) || op == MatchEditRules.OpPitchCount,
            op == MatchEditRules.OpSetCount || op == MatchEditRules.OpSetRunner || op == MatchEditRules.OpClearPlayerBases);
        AnswerEdit(caller, sequence, result);
    }

    [NetworkCallable(maxEventsPerSecond: 20)]
#if VVBC_PROFILING
    public void EditAnswered(int requester, int sequence, int result, int revision)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_EditAnswered(requester, sequence, result, revision);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_EditAnswered(int requester, int sequence, int result, int revision)
#else
    public void EditAnswered(int requester, int sequence, int result, int revision)
#endif
    {
        if (!CallerIsOwner()) return;
        ReceiveEditAnswer(requester, sequence, result, revision);
    }

    private void ReceiveEditAnswer(int requester, int sequence, int result, int revision)
    {
        if (requester != LocalId()) return;
        _lastEditSequence = sequence;
        _lastEditResult = result;
        _lastEditRevision = revision;
        NotifyChanged();
        if (sequence == _editSequence && IsAppliedCorrection(CommandEdit, _editOp, result)) NotifyCorrection();
    }

    private void AnswerEdit(int requester, int sequence, int result)
    {
        _lastResult = result;
        LogResult(requester, CommandEdit, result, "\"seq\":" + sequence + ",\"gen\":" + GetAuthorityGeneration());
        int revision = _match[MatchRules.Revision];
        if (requester == LocalId()) ReceiveEditAnswer(requester, sequence, result, revision);
        else SendCustomNetworkEvent(NetworkEventTarget.Others, nameof(EditAnswered), requester, sequence, result, revision);
    }

    // ---- Owner ----

    private bool SeenEdit(int caller, int sequence)
    {
        for (int i = 0; i < MaxEditCallers; i++)
            if (_editCallers[i] == caller) return sequence <= _editLastSequence[i];
        return false;
    }

    private void RememberEdit(int caller, int sequence)
    {
        for (int i = 0; i < MaxEditCallers; i++)
        {
            if (_editCallers[i] != caller) continue;
            if (sequence > _editLastSequence[i]) _editLastSequence[i] = sequence;
            return;
        }
        _editCallers[_editCallerNext] = caller;
        _editLastSequence[_editCallerNext] = sequence;
        _editCallerNext = (_editCallerNext + 1) % MaxEditCallers;
    }

    private int DecideEdit(int caller, bool umpire, int op, int a, int b, int c, int generation, int expectedRevision, int sequence,
        double serverNow, float now)
    {
        if (!CanCommit()) return RejectedNotReady;
        if (!umpire) return RejectedDenied;
        if (generation != GetAuthorityGeneration()) return RejectedGeneration;
        if (op < 1 || op > MatchEditRules.OpMax) return RejectedInvalid;
        if (SeenEdit(caller, sequence)) return RejectedDuplicate;
        RememberEdit(caller, sequence);
        // Practice (no official match in progress): count and bases go to the practice state, at any time.
        if (IsPracticeActive() && (op == MatchEditRules.OpSetCount || op == MatchEditRules.OpSetRunner || op == MatchEditRules.OpClearPlayerBases))
            return DecidePracticeEdit(op, a, b);
        if (op == MatchEditRules.OpTime)
        {
            int time = DecideForceTime(true, GetPlayId(), serverNow);
            return time == TimeRules.Accepted ? Applied : time == TimeRules.RejectedNotLive ? RejectedNotLive : RejectedInvalid;
        }
        if (IsLive()) return RejectedLive;
        if (expectedRevision != _match[MatchRules.Revision]) return RejectedStale;
        if (op == MatchEditRules.OpStartLive) return DecideConsoleStartLive(a == 1, now);
        if (op == MatchEditRules.OpPitchCount) return DecidePitchCountEdit(a, b);
        if (op == MatchEditRules.OpBallToPitcher) return DecideBallToPitcher(a);
        // Not a correction: the crowd, the back screen and the broadcast present this end like any other.
        if (op == MatchEditRules.OpEndMatch) return DecideEndMatch(umpire, GameFlowRules.ResultNow(_match), expectedRevision);
        return DecideStateEdit(caller, op, a, b, c, serverNow);
    }

    private int DecideStateEdit(int caller, int op, int a, int b, int c, double serverNow)
    {
        if (!MatchEditRules.IsStateEdit(op)) return RejectedInvalid;
        ReadEditBatters();
        int[] next = new int[MatchRules.Length];
        MatchRules.Copy(_match, next);
        int edit = MatchEditRules.Apply(next, op, a, b, c, _editBatters);
        if (edit == MatchEditRules.Unchanged) return EditUnchanged;
        if (edit == MatchEditRules.NoBatter) return RejectedNoBatterInRow;
        if (edit == MatchEditRules.BatterOnBase) return RejectedBatterOnBase;
        if (edit == MatchEditRules.NotInOrder) return RejectedNotInOrder;
        if (edit != MatchEditRules.Applied) return RejectedInvalid;
        int violation = MatchRules.FindViolation(next);
        if (violation != 0) return RejectedInvalid * 100 - violation;
        next[MatchRules.CorrectionRevision] = _match[MatchRules.CorrectionRevision] + 1;
        if (op == MatchEditRules.OpResetMatch) PitchCountRules.Clear(_pitchCounts);
        ApplyCorrection(caller, next, CorrectionReasonEditBase + op, serverNow);
        return Applied;
    }

    // The resolved batters of the roster now (the ball is dead, so the roster is the current one).
    private void ReadEditBatters()
    {
        if (roster == null) return;
        for (int i = 0; i < RosterRules.OrderTableLength; i++) _editBatters[i] = 0;
        if (!roster.IsRosterReady()) return;
        for (int team = 0; team < RosterRules.TeamCount; team++)
            for (int row = 0; row < RosterRules.OrderCount; row++)
                _editBatters[RosterRules.OrderSlot(team, row)] = roster.GetPlayerAtOrder(team, row + RosterRules.FirstOrder);
    }

    // PLAY from the console: the umpire's press also confirms what the state flags (attention is
    // cleared when acknowledged) and starts a match that has not started yet.
    private int DecideConsoleStartLive(bool acknowledge, float now)
    {
        if (_match[MatchRules.Phase] == MatchRules.PhaseEnded) return RejectedPhase;
        if (_match[MatchRules.FieldMode] != MatchRules.FieldMatch) return RejectedFieldMode;
        bool changed = false;
        if (acknowledge && _match[MatchRules.Attention] != 0)
        {
            _match[MatchRules.Attention] = 0;
            changed = true;
        }
        if (_match[MatchRules.Phase] == MatchRules.PhaseNotStarted)
        {
            _match[MatchRules.Phase] = MatchRules.PhaseInProgress;
            changed = true;
        }
        if (changed) PublishMatch();
        return DecideStartLive(true, _match[MatchRules.Revision], now);
    }

    private int TeamPitcher(int team)
    {
        if (!RosterRules.ValidTeam(team)) return 0;
        if (roster == null) return _editPitchers[team];
        return roster.IsRosterReady() ? roster.GetPlayerAtRole(team, RosterRules.RoleP) : 0;
    }

    // Only the team's registered P has a count shown and corrected.
    private int DecidePitchCountEdit(int team, int delta)
    {
        int pitcher = TeamPitcher(team);
        if (pitcher <= 0) return RejectedNoPitcher;
        if (!PitchCountRules.Adjust(_pitchCounts, pitcher, delta)) return RejectedInvalid;
        Publish();
        return Applied;
    }

    // The ball goes into the glove of the team's registered P, on the P's own client (as a recall
    // does), from where the P takes it into the throwing hand. VRChat cannot put a pickup into a
    // remote player's hand, so the glove is the closest the ball can be handed.
    private int DecideBallToPitcher(int team)
    {
        int pitcher = TeamPitcher(team);
        if (pitcher <= 0) return RejectedNoPitcher;
        SendCustomNetworkEvent(NetworkEventTarget.All, nameof(BallToPitcher), pitcher, _match[MatchRules.Revision]);
        return Applied;
    }

    [NetworkCallable(maxEventsPerSecond: 5)]
#if VVBC_PROFILING
    public void BallToPitcher(int pitcher, int matchRevision)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_BallToPitcher(pitcher, matchRevision);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_BallToPitcher(int pitcher, int matchRevision)
#else
    public void BallToPitcher(int pitcher, int matchRevision)
#endif
    {
        VRCPlayerApi caller = NetworkCalling.CallingPlayer;
        if (!Utilities.IsValid(caller) || !Networking.IsOwner(caller, gameObject)) return;
        if (pitcher != LocalId() || ballQuery == null) return;
        // A request for an older state (a correction or a live play since) is not carried out.
        if (_stateKnown && matchRevision < _match[MatchRules.Revision]) return;
        ballQuery.RecallBallToLocalGlove();
    }

    // One correction of the committed state, recorded like a whole-state correction.
    private void ApplyCorrection(int requester, int[] next, int reason, double serverTime)
    {
        next[MatchRules.Revision] = _match[MatchRules.Revision];
        next[MatchRules.LastCommittedPlayId] = _match[MatchRules.LastCommittedPlayId];
        MatchRules.Copy(_match, _correctionBefore);
        MatchRules.Copy(next, _match);
        int before = _match[MatchRules.Revision];
        PublishMatch();
        MatchRules.Copy(_match, _correctionAfter);
        AuditFields();
        _hasCorrectionRecord = true;
        int at = _correctionNext * CorrectionStride;
        _corrections[at] = requester;
        _corrections[at + 1] = before;
        _corrections[at + 2] = _match[MatchRules.Revision];
        _corrections[at + 3] = reason;
        _correctionTimes[_correctionNext] = serverTime;
        _correctionNext = (_correctionNext + 1) % MaxCorrections;
    }

    // ---- Pitch counts (Owner) ----

    private void ListenToBall()
    {
        if (_ballListening || ballQuery == null) return;
        _ballListening = true;
        ballQuery.RegisterBallListener((UdonBehaviour)(Component)this);
    }

    // The ball released a manual pitch (every client is told; the Owner counts).
#if VVBC_PROFILING
    public void _OnBallPitchReleased()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnBallPitchReleased();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnBallPitchReleased()
#else
    public void _OnBallPitchReleased()
#endif
    {
        if (!CanCommit() || !IsLive() || ballQuery == null) return;
        int revision = ballQuery.HoldHistoryRevision();
        if (revision != _ballHistoryRevision)
        {
            _ballHistoryRevision = revision;
            _ballHistoryCount = ballQuery.CopyHoldHistory(_ballHistory, _ballHistoryTimes, null);
        }
        bool changed = false;
        double start = _playTimes[PlayRules.TimeStart];
        int f = MatchBallQueryBehaviour.HistoryFields;
        for (int i = 0; i < _ballHistoryCount; i++)
        {
            if (_ballHistory[i * f + MatchBallQueryBehaviour.HistoryKind] != MatchBallQueryBehaviour.KindHandPitch) continue;
            if (ServerTimeRules.Before(_ballHistoryTimes[i], start)) break;
            if (CountPitch(_ballHistory[i * f + MatchBallQueryBehaviour.HistoryPitcher],
                _ballHistory[i * f + MatchBallQueryBehaviour.HistoryPitchNumber], _ballHistoryTimes[i])) changed = true;
        }
        if (changed) Publish();
    }

    // The ball's history, copied again only when it changed.
    private const int BallHistoryCapacity = 16;
    private readonly int[] _ballHistory = new int[BallHistoryCapacity * MatchBallQueryBehaviour.HistoryFields];
    private readonly double[] _ballHistoryTimes = new double[BallHistoryCapacity];
    private int _ballHistoryCount;
    private int _ballHistoryRevision = -1;

    // A manual pitch released at releaseTime is counted once when it was released during the live
    // play: never during Time, never twice (PitchCountRules).
    public bool CountPitch(int pitcher, int number, double releaseTime)
    {
        if (!IsLive() || ServerTimeRules.Before(releaseTime, _playTimes[PlayRules.TimeStart])) return false;
        if (!PitchCountRules.Record(_pitchCounts, pitcher, number)) return false;
        _pitchesCounted++;
        return true;
    }
}
