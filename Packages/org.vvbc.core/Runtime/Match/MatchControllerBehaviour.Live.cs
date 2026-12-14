using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

// PlayState: starting live play (roster lock handshake), rulings, Time, dead balls and the
// commit into MatchState. Everything here runs on the Owner, inside one event at a time.
public partial class MatchControllerBehaviour
{
    // The roster snapshot of the live start (also kept for the diagnostic log).
    private readonly int[] _snapRoles = new int[RosterRules.RoleTableLength];
    private readonly int[] _snapBatters = new int[RosterRules.OrderTableLength];
    // The roster lock of the live play (Owner, local): asked for after the start, asked again
    // every lockTimeoutSeconds until it holds.
    private int _lockPlayId;
    private int _lockRequests;
    private double _lockAskedAt;
    private bool _lockCheckScheduled;
    private int _lockSnapRevision;
    // Per runner slot, for the Time conditions.
    private readonly Vector3[] _runnerPositions = new Vector3[RunnerRules.SlotCount];
    private readonly bool[] _runnerKnown = new bool[RunnerRules.SlotCount];
    private readonly Vector3[] _bases = new Vector3[3];
    private readonly bool[] _baseSet = new bool[3];

    // ---- Start of live play ----
    //
    // 1. The Owner hands out a new play id, takes the roster snapshot as it is now, begins the
    //    PlayState and publishes live play at once (one sync instead of three hops).
    // 2. Then it asks the Roster Owner to lock the roster for that play id. The lock need not
    //    follow PLAY at once: the play runs on its snapshot, rulings wait for the lock
    //    (RosterLockHolds; the engine sends a refused one again), and a roster change accepted
    //    before the lock counts from the next play.
    // 3. A lock that does not hold within lockTimeoutSeconds is asked for again, with a warning;
    //    the play is never ended for it (no Time).
    private int DecideStartLive(bool umpire, int expectedRevision, float now)
    {
        int check = CheckDeadCommand(umpire, expectedRevision);
        if (check != Applied) return check;
        if (_match[MatchRules.Phase] != MatchRules.PhaseInProgress) return RejectedPhase;
        if (_match[MatchRules.Attention] != 0) return RejectedAttention;
        if (roster == null || !roster.IsRosterReady()) return RejectedRoster;
        int next = Mathf.Max(Mathf.Max(_issuedPlayId, roster.GetLockHighPlayId()), _match[MatchRules.LastCommittedPlayId]) + 1;
        ReadRosterSnapshot();
        int result = BeginLive(next, roster.GetRevision(), roster.GetLockGeneration(), Networking.GetServerTimeInSeconds());
        if (result != Applied) return result;
        RequestLiveLock(next);
        return Applied;
    }

    // Kept small: every call into the roster saves this method's locals.
    private void ReadRosterSnapshot()
    {
        for (int team = 0; team < RosterRules.TeamCount; team++)
        {
            for (int role = 0; role < RosterRules.RoleCount; role++)
                _snapRoles[RosterRules.RoleSlot(team, role)] = roster.GetPlayerAtRole(team, role);
            for (int row = 0; row < RosterRules.OrderCount; row++)
                _snapBatters[RosterRules.OrderSlot(team, row)] = roster.GetPlayerAtOrder(team, row + RosterRules.FirstOrder);
        }
    }

    // Begins and publishes play playId with the roster snapshot in _snapRoles / _snapBatters.
    // The play id is used up either way (published, so a new Owner never hands it out again).
    private int BeginLive(int playId, int rosterRevision, int lockGeneration, double serverNow)
    {
        _issuedPlayId = playId;
        _lastStartRejection = 0;
        int[] next = PlayRules.NewPlay();
        double[] times = PlayRules.NewTimes();
        // The effective lineup: the defense's fielding roles hold who fields them (a player or an AI actor).
        AiActorRules.ResolveFielders(_match, _snapRoles, MatchRules.DefenseTeam(_match));
        PlayRules.TakeRoster(next, _snapRoles, _snapBatters);
        int blocked = PlayRules.Begin(next, times, _match, playId, serverNow, rosterRevision, lockGeneration, regulationInnings);
        if (blocked != 0)
        {
            _lastStartRejection = blocked == MatchRules.AttentionNoBatter ? RejectedNoBatter
                : blocked == MatchRules.AttentionBatterChanged ? RejectedBatterChanged : RejectedRunnerConflict;
            LogStartCancelled(playId, _lastStartRejection);
            Publish();
            return _lastStartRejection;
        }
        _play = next;
        _playTimes = times;
        MatchRules.Copy(_match, _baseMatch);
        _playConsistent = true;
        _lockSnapRevision = rosterRevision;
        Publish();
        LogStartLive();
        return Applied;
    }

    private void RequestLiveLock(int playId)
    {
        _lockPlayId = playId;
        _lockRequests = 1;
        _lockAskedAt = Networking.GetServerTimeInSeconds();
        if (roster != null) roster.SubmitLiveLock(playId);
        LogLock("requested");
        ScheduleLockCheck();
    }

    private void ScheduleLockCheck()
    {
        if (_lockCheckScheduled || _lockPlayId <= 0) return;
        _lockCheckScheduled = true;
        SendCustomEventDelayedSeconds(nameof(_LockCheck), Mathf.Max(0.5f, lockTimeoutSeconds));
    }

#if VVBC_PROFILING
    public void _LockCheck()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_LockCheck();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_LockCheck()
#else
    public void _LockCheck()
#endif
    {
        _lockCheckScheduled = false;
        if (!CanCommit() || !IsLive() || _lockPlayId != _play[PlayRules.PlayId]) { _lockPlayId = 0; return; }
        if (RosterLockHolds()) { LockConfirmed(); return; }
        // Not locked yet: ask again and warn (the play goes on; its rulings wait for the lock).
        _lockRequests++;
        if (roster != null) roster.SubmitLiveLock(_lockPlayId);
        LogLock("retry");
        NotifyChanged();
        ScheduleLockCheck();
    }

    // The live play's lock held for the first time.
    private void LockConfirmed()
    {
        if (_lockPlayId <= 0) return;
        LogLock("confirmed");
        _lockPlayId = 0;
        _lockRequests = 0;
        NotifyChanged();
    }

    // How many times the live play's roster lock has been asked for and not held yet (0: held,
    // or no live play). The console warns from 2 on (asked again).
    public int GetPendingLockRequests() { return _lockPlayId > 0 ? _lockRequests : 0; }

#if VVBC_PROFILING
    public void _OnRosterChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnRosterChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnRosterChanged()
#else
    public void _OnRosterChanged()
#endif
    {
        if (!CanCommit() || roster == null || !roster.IsRosterReady()) return;
        if (_lockPlayId > 0 && IsLive() && RosterLockHolds()) LockConfirmed();
        ReconcileRosterLock(roster.GetLockPlayId());
    }

    // The roster lock follows the play: locked for the live play id, otherwise open. A lock left
    // by a lost unlock is released; a live play whose lock was lost (for example the Roster Owner
    // recovered an older roster) asks for it again.
    private void ReconcileRosterLock(int lockPlayId)
    {
        if (roster == null) return;
        if (IsLive())
        {
            if (lockPlayId != _play[PlayRules.PlayId]) roster.SubmitLiveLock(_play[PlayRules.PlayId]);
            return;
        }
        if (lockPlayId != 0) roster.SubmitLiveUnlock(lockPlayId);
    }

    // ---- Rulings ----

    // The entry for the automatic umpire on the Owner (and, through RequestRuling, the umpire).
    // source/sequence identify the event, serverTime places it; a ruling for a committed play is
    // recorded as late and never applied. HitByPitch, DeadBall and an out-of-play award end the
    // live period (PlayRules.EndCause).
    public int ApplyRuling(int playId, int source, int sequence, double serverTime, int code, int runnerId, int arg, bool umpire)
    {
        return ApplyRulingAt(playId, source, sequence, serverTime, code, runnerId, arg, umpire, Networking.GetServerTimeInSeconds());
    }

    // Keep the time the physical event happened separate from the time the Owner ruled.
    private int ApplyRulingAt(int playId, int source, int sequence, double serverTime, int code, int runnerId, int arg,
        bool umpire, double ruledAt)
    {
        if (!CanCommit()) return PlayRules.RejectedNotReady;
        if (!IsLive() || playId != _play[PlayRules.PlayId])
        {
            if (playId > 0 && playId <= _match[MatchRules.LastCommittedPlayId]) RecordLateEvent(playId);
            int notLive = IsLive() ? PlayRules.RejectedWrongPlay : PlayRules.RejectedNotLive;
            LogRulingRefused(playId, code, source, notLive);
            return notLive;
        }
        // The roster must still be locked for this play (it can be lost to a roster recovery);
        // until the lock is back, rulings are refused rather than applied on an unlocked roster.
        if (!RosterLockHolds()) { LogRulingRefused(playId, code, source, PlayRules.RejectedNotReady); return PlayRules.RejectedNotReady; }
        int revision = _play[PlayRules.Revision];
        int logged = _play[PlayRules.LogTotal];
        int result = PlayRules.Apply(_play, _playTimes, _baseMatch, code, runnerId, arg, source, sequence, serverTime, umpire);
        LogRulingRefused(playId, code, source, result);
        PlayEvents.StampRuled(_play, _playTimes, logged, ruledAt);
        if (result == PlayRules.ResultEndsLive)
        {
            EndLive(PlayRules.EndCause(code, arg), serverTime);
            return result;
        }
        if (_play[PlayRules.Revision] != revision) Publish();
        return result;
    }

    // True without a roster (nothing to lock) or when the roster holds the live play's lock.
    public bool RosterLockHolds()
    {
        if (roster == null || !IsLive()) return true;
        return roster.IsRosterReady() && roster.GetLockPlayId() == _play[PlayRules.PlayId];
    }

    private void RecordLateEvent(int playId)
    {
        _lateEventCount++;
        _lastLateEventPlayId = playId;
        Debug.Log("[VVBC Match] ruling for committed play " + playId + " ignored (late event)");
    }

    // ---- Time ----

    private int DecideTime(int requester, int playId)
    {
        if (!CanCommit()) return TimeRules.RejectedNotReady;
        if (!IsLive()) return TimeRules.RejectedNotLive;
        if (playId != _play[PlayRules.PlayId]) return TimeRules.RejectedWrongPlay;
        ReadTimeConditions();
        bool confirmed = ballQuery != null && ballQuery.HasConfirmedHold();
        int holder = ballQuery != null ? ballQuery.ConfirmedHolderId() : 0;
        return DecideTimeWith(confirmed, holder, Networking.GetServerTimeInSeconds());
    }

    // With the conditions read (ReadTimeConditions) and the ball's confirmed possession.
    private int DecideTimeWith(bool holdConfirmed, int holderId, double serverNow)
    {
        int result = CheckTime(holdConfirmed, holderId);
        if (result == TimeRules.Accepted) EndLive(PlayRules.DeadTime, serverNow);
        return result;
    }

    // Runner and base positions as the Owner sees them now.
    private void ReadTimeConditions()
    {
        for (int b = 0; b < 3; b++)
        {
            Transform point = b < basePoints.Length ? basePoints[b] : null;
            _baseSet[b] = point != null;
            if (point != null) _bases[b] = point.position;
        }
        for (int s = 0; s < RunnerRules.SlotCount; s++)
        {
            _runnerKnown[s] = false;
            if (!RunnerRules.IsActive(_play, s)) continue;
            VRCPlayerApi player = VRCPlayerApi.GetPlayerById(_play[RunnerRules.At(s, RunnerRules.Player)]);
            if (!Utilities.IsValid(player)) continue;
            _runnerKnown[s] = true;
            _runnerPositions[s] = player.GetPosition();
        }
    }

    private int CheckTime(bool holdConfirmed, int holderId)
    {
        return TimeRules.Check(_play, _baseMatch, holdConfirmed, holderId, _runnerPositions, _runnerKnown, _bases, _baseSet, timeRunnerBaseDistance);
    }

    // The umpire's Time: no conditions (recovery from a misjudgement, a lost ball, a runner
    // conflict, a network problem). It still needs a live play to end.
    private int DecideForceTime(bool umpire, int playId, double serverNow)
    {
        if (!_stateKnown || _recovering || !Networking.IsOwner(gameObject)) return TimeRules.RejectedNotReady;
        if (!umpire) return TimeRules.RejectedDenied;
        if (!IsLive()) return TimeRules.RejectedNotLive;
        if (playId != _play[PlayRules.PlayId]) return TimeRules.RejectedWrongPlay;
        EndLive(PlayRules.DeadForcedTime, serverNow);
        return TimeRules.Accepted;
    }

    // An automatic dead ball (umpire engine on the Owner).
    public bool ReportDeadBall(int playId, int cause, double serverTime)
    {
        if (!CanCommit() || !IsLive() || playId != _play[PlayRules.PlayId]) return false;
        if (cause <= PlayRules.DeadNone || cause > PlayRules.DeadMax) return false;
        return EndLive(cause, serverTime);
    }

    // ---- Commit ----
    //
    // EndLive(reason), all inside this one Owner event:
    //  1. the end of the live period is decided here; 2. Live = 0, so no ruling is taken after
    //  this; 3. the rules of the cause are applied to the Delta (hit by pitch awards); 4-5.
    //  BaseSnapshot + Delta are combined into the next MatchState, which replaces it at once;
    //  6. LastCommittedPlayId; 7. MatchRevision; 8. one send; 9. the roster unlock; 10. dead.
    // Nothing waits for rulings still on the way: they arrive late and are only recorded.
    // Returns false when there was no live play (a repeated Time commits once).
    private bool EngineHasOpenAdjudication()
    {
        return _engine != null && _engine.HasOpenAdjudication();
    }

    private bool EndLive(int cause, double serverTime)
    {
        if (!IsLive()) return false;
        // Runners the engine holds after a caught fly (no appeal came) are ruled before the
        // commit; a dead ball that engine pass reports commits on its own.
        if (_engine != null)
        {
            _engine._SettleHeldRunners();
            if (!IsLive()) return true;
        }
        int playId = _play[PlayRules.PlayId];
        if (PlayRules.ApplyDeadBallCause(_play, _playTimes, _baseMatch, cause, serverTime) != PlayRules.ResultApplied)
        {
            // The cause's award does not fit the play (no batter up): committed as it is, flagged.
            _play[PlayRules.DAttention] |= MatchRules.AttentionUnresolvedRuling;
        }
        // Physical events the umpire engine could not decide yet are never dropped silently.
        if (EngineHasOpenAdjudication()) _play[PlayRules.DAttention] |= MatchRules.AttentionUnresolvedRuling;
        _play[PlayRules.Live] = 0;
        _play[PlayRules.Revision]++;
        int[] next = new int[MatchRules.Length];
        PlayRules.Commit(_baseMatch, _play, next, Mathf.Clamp(maxInnings, 1, MatchRules.MaxInnings), allowTie);
        ArchivePlay(next[MatchRules.Attention] | _play[PlayRules.DAttention]);
        _match = next;
        _playConsistent = false;
        Publish();
        LogCommit(playId, cause);
        if (roster != null) roster.SubmitLiveUnlock(playId);
        return true;
    }
}
