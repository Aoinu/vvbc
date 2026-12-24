using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon.Common;

// The controller on the Owner and across clients. The roster, the umpire authority and the
// ball are other Behaviours: these tests pass their answers in (umpire flags, the roster
// snapshot, the confirmed holder), as the network wrappers do with the real ones.
public partial class MatchControllerBehaviour
{
    private int _rseq;

    // An Owner holding a match in progress (match mode) with nine batters on each team.
    private void ResetControllerForTest()
    {
        // The test world places a RosterManager of its own (not ready, unlocked); these tests
        // pass the roster's answers in instead (RulingsWaitForTheRosterLock keeps it).
        roster = null;
        _match = MatchRules.NewState();
        _match[MatchRules.Revision] = 1;
        _match[MatchRules.FieldMode] = MatchRules.FieldMatch;
        _match[MatchRules.Phase] = MatchRules.PhaseInProgress;
        _play = PlayRules.NewPlay();
        _playTimes = PlayRules.NewTimes();
        _stateKnown = true;
        _recovering = false;
        _lockPlayId = 0;
        _playConsistent = false;
        _issuedPlayId = 0;
        _rseq = 0;
        for (int i = 0; i < RosterRules.RoleTableLength; i++) _snapRoles[i] = 0;
        for (int i = 0; i < RosterRules.OrderTableLength; i++) _snapBatters[i] = 0;
        for (int r = 0; r < 9; r++)
        {
            _snapRoles[RosterRules.RoleSlot(0, r)] = 11 + r;
            _snapBatters[RosterRules.OrderSlot(0, r)] = 11 + r;
            _snapRoles[RosterRules.RoleSlot(1, r)] = 21 + r;
            _snapBatters[RosterRules.OrderSlot(1, r)] = 21 + r;
        }
    }

    // The live start with the roster snapshot in _snapRoles / _snapBatters (the lock follows).
    private int StartLiveForTest()
    {
        return BeginLive(_issuedPlayId + 1, 1, 1, 100.0);
    }

    private int RulingForTest(int code, int runnerId, int arg)
    {
        _rseq++;
        return ApplyRulingAt(GetPlayId(), 5, _rseq, 100.0 + _rseq, code, runnerId, arg, true, 100.0 + _rseq);
    }

    private int RulingForTest(int code) { return RulingForTest(code, 0, 0); }

    private void SetTimeConditionsForTest()
    {
        for (int b = 0; b < 3; b++) _baseSet[b] = true;
        _bases[0] = new Vector3(20f, 0f, 20f);
        _bases[1] = new Vector3(0f, 0f, 40f);
        _bases[2] = new Vector3(-20f, 0f, 20f);
        for (int s = 0; s < RunnerRules.SlotCount; s++)
        {
            _runnerKnown[s] = RunnerRules.IsActive(_play, s);
            int baseIndex = _play[RunnerRules.At(s, RunnerRules.Base)];
            _runnerPositions[s] = baseIndex >= 1 && baseIndex <= 3 ? _bases[baseIndex - 1] + new Vector3(1f, 0f, 1f) : new Vector3(0f, 0f, 0f);
        }
    }


    // The back-screen displays subscribe to the controller and draw each live change before commit.
    private CountDisplayBehaviour countDisplay;
    private BaseRunnerDisplayBehaviour baseRunnerDisplay;

    [TsukimiTest]
    public void BackScreenFollowsLiveRulingsAndClearsAtTheHalf()
    {
        Mimic.Join();
        ResetControllerForTest();
        AddChangeListener((VRC.Udon.UdonBehaviour)(Component)countDisplay);
        AddChangeListener((VRC.Udon.UdonBehaviour)(Component)baseRunnerDisplay);
        _match[MatchRules.Runners] = 15;

        StartLiveForTest();
        Assert.AreEqual(1, baseRunnerDisplay.GetShownMask(), "live start draws the awarded runner");
        RulingForTest(PlayRules.JudgeBall);
        RulingForTest(PlayRules.JudgeCalledStrike);
        Assert.AreEqual(1, countDisplay.GetShownBalls());
        Assert.AreEqual(1, countDisplay.GetShownStrikes());
        Assert.AreEqual(0, _match[MatchRules.Balls], "the lamp follows the live delta before commit");

        RulingForTest(PlayRules.RulingAwardBase, GetRunnerIdOnBase(1), 2);
        Assert.AreEqual(2, baseRunnerDisplay.GetShownMask(), "the live award moves the illuminated base");
        RulingForTest(PlayRules.JudgeCatch);
        RulingForTest(PlayRules.JudgeCatch);
        RulingForTest(PlayRules.JudgeCatch);
        Assert.AreEqual(2, countDisplay.GetShownOuts());
        Assert.AreEqual(TimeRules.Accepted, DecideForceTime(true, GetPlayId(), 150.0));
        Assert.AreEqual(0, baseRunnerDisplay.GetShownMask(), "the half-inning change clears the bases");
        Assert.AreEqual(0, countDisplay.GetShownOuts());
    }

    // No listener is dropped: one that registers after many others (a screen whose Start runs
    // last) still hears every change. A 16-slot limit left a device's count lamps unchanged.
    [TsukimiTest]
    public void ListenerRegisteredAfterManyOthersStillHearsChanges()
    {
        Mimic.Join();
        ResetControllerForTest();
        _runtimeListeners = new VRC.Udon.UdonBehaviour[24];
        AddChangeListener((VRC.Udon.UdonBehaviour)(Component)countDisplay);
        AddChangeListener((VRC.Udon.UdonBehaviour)(Component)countDisplay);
        Assert.AreEqual(25, _runtimeListeners.Length, "registered once, after the earlier 24");

        _match[MatchRules.Balls] = 2;
        _match[MatchRules.Strikes] = 1;
        NotifyChanged();
        Assert.AreEqual(2, countDisplay.GetShownBalls(), "the last listener hears the change");
        Assert.AreEqual(1, countDisplay.GetShownStrikes());
    }

    // Display listeners hear a change in a later frame, once, with the latest state. Each
    // _NotifyDeferred below is the frame the controller queued it for.
    [TsukimiTest]
    public void DeferredListenerHearsTheLatestChangeInTheNextFrame()
    {
        Mimic.Join();
        ResetControllerForTest();
        AddDeferredChangeListener((VRC.Udon.UdonBehaviour)(Component)countDisplay, false);
        AddDeferredChangeListener((VRC.Udon.UdonBehaviour)(Component)countDisplay, false);
        Assert.AreEqual(1, _nextFrameListeners.Length, "registered once");
        _match[MatchRules.Balls] = 2;
        NotifyChanged();
        _match[MatchRules.Balls] = 3;
        NotifyChanged();
        Assert.IsTrue(countDisplay.GetShownBalls() != 3, "not in the frame of the change");
        Assert.IsTrue(_deferredQueued);
        _NotifyDeferred();
        Assert.AreEqual(3, countDisplay.GetShownBalls());
        Assert.IsFalse(_deferredQueued, "the round is over");
    }

    [TsukimiTest]
    public void SpreadListenerHearsAChangeAfterTheNextFrameListeners()
    {
        Mimic.Join();
        ResetControllerForTest();
        AddDeferredChangeListener((VRC.Udon.UdonBehaviour)(Component)countDisplay, true);
        _match[MatchRules.Balls] = 2;
        NotifyChanged();
        _NotifyDeferred();
        Assert.IsTrue(countDisplay.GetShownBalls() != 2, "the next frame belongs to the other group");
        Assert.IsTrue(_deferredQueued);
        // A change during the round starts it over.
        _match[MatchRules.Balls] = 3;
        NotifyChanged();
        _NotifyDeferred();
        Assert.IsTrue(countDisplay.GetShownBalls() != 3);
        _NotifyDeferred();
        Assert.AreEqual(3, countDisplay.GetShownBalls());
        Assert.IsFalse(_deferredQueued, "the round is over");
    }

    // ---- Live start ----

    [TsukimiTest]
    public void LiveStartTakesTheSnapshotAndGoesLive()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetControllerForTest();
        Assert.AreEqual(Applied, StartLiveForTest());
        Assert.IsTrue(IsLive());
        Assert.AreEqual(1, GetPlayId());
        Assert.AreEqual(GetMatchRevision(), GetPlayBaseRevision(), "the play is based on the committed state");
        Assert.AreEqual(11, GetBatterId());
        Assert.AreEqual(RosterRules.RoleSlot(1, RosterRules.RoleP), GetSnapshotRoleSlot(21));
        _snapRoles[RosterRules.RoleSlot(1, RosterRules.RoleP)] = 99;
        Assert.AreEqual(RosterRules.RoleSlot(1, RosterRules.RoleP), GetSnapshotRoleSlot(21), "a later roster change does not reach the play");
    }

    [TsukimiTest]
    public void LiveStartChecksTheCommittedState()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetControllerForTest();
        Assert.AreEqual(RejectedDenied, DecideStartLive(false, GetMatchRevision(), 0f), "only the umpire starts live play");
        Assert.AreEqual(RejectedStale, DecideStartLive(true, GetMatchRevision() - 1, 0f));
        _match[MatchRules.Attention] = MatchRules.AttentionUnresolvedRuling;
        Assert.AreEqual(RejectedAttention, DecideStartLive(true, GetMatchRevision(), 0f), "a known issue waits for a correction");
        _match[MatchRules.Attention] = 0;
        Assert.AreEqual(RejectedRoster, DecideStartLive(true, GetMatchRevision(), 0f), "no roster to lock");
        _match[MatchRules.Phase] = MatchRules.PhaseNotStarted;
        Assert.AreEqual(RejectedPhase, DecideStartLive(true, GetMatchRevision(), 0f));
        _match[MatchRules.Phase] = MatchRules.PhaseInProgress;
        StartLiveForTest();
        Assert.AreEqual(RejectedLive, DecideStartLive(true, GetMatchRevision(), 0f), "already live");
    }

    [TsukimiTest]
    public void BatterOnBaseStartsWithAVirtualRunner()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetControllerForTest();
        _match[MatchRules.Runners] = 11;
        Assert.AreEqual(Applied, StartLiveForTest());
        Assert.IsTrue(IsLive());
        Assert.AreEqual(11, GetBatterId(), "the next batter bats");
        Assert.AreEqual(MatchRules.VirtualRunner, GetRunnerOnBase(1), "the runner stays on 1B as a virtual runner");
        EndLive(PlayRules.DeadForcedTime, 1000.5);
        for (int r = 0; r < 9; r++) _snapBatters[RosterRules.OrderSlot(0, r)] = 0;
        _match[MatchRules.Runners] = 0;
        Assert.AreEqual(RejectedNoBatter, StartLiveForTest());
    }

    [TsukimiTest]
    public void PlayIdsAreNeverReused()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetControllerForTest();
        for (int r = 0; r < 9; r++) _snapBatters[RosterRules.OrderSlot(0, r)] = 0;
        Assert.AreEqual(RejectedNoBatter, StartLiveForTest());
        Assert.AreEqual(RejectedNoBatter, GetLastStartRejection());
        for (int r = 0; r < 9; r++) _snapBatters[RosterRules.OrderSlot(0, r)] = 11 + r;
        StartLiveForTest();
        Assert.AreEqual(2, GetPlayId(), "a refused start used play id 1");
    }

    // ---- Rulings and commit ----

    [TsukimiTest]
    public void PitchesAccumulateWithoutCommitting()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetControllerForTest();
        StartLiveForTest();
        int revision = GetMatchRevision();
        RulingForTest(PlayRules.JudgeBall);
        RulingForTest(PlayRules.JudgeCalledStrike);
        RulingForTest(PlayRules.JudgeBall);
        Assert.AreEqual(revision, GetMatchRevision(), "pitch results do not commit");
        Assert.AreEqual(2, GetBalls(), "the effective state shows them");
        Assert.AreEqual(1, GetStrikes());
        Assert.AreEqual(0, _match[MatchRules.Balls], "the committed state does not");
        Assert.AreEqual(4, GetPlayRevision());
    }

    [TsukimiTest]
    public void TimeCommitsAtOnceAndOnlyOnce()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetControllerForTest();
        StartLiveForTest();
        int playId = GetPlayId();
        int revision = GetMatchRevision();
        RulingForTest(PlayRules.JudgeBall);
        RulingForTest(PlayRules.JudgeBall);
        Assert.AreEqual(TimeRules.Accepted, DecideForceTime(true, playId, 150.0));
        Assert.IsFalse(IsLive());
        Assert.AreEqual(revision + 1, GetMatchRevision());
        Assert.AreEqual(playId, GetLastCommittedPlayId());
        Assert.AreEqual(2, _match[MatchRules.Balls], "the count is committed");
        Assert.AreEqual(TimeRules.RejectedNotLive, DecideForceTime(true, playId, 151.0), "a second Time commits nothing");
        Assert.AreEqual(revision + 1, GetMatchRevision());
        Assert.AreEqual(TimeRules.RejectedDenied, DecideForceTime(false, playId, 151.0), "only the umpire forces Time");
    }

    [TsukimiTest]
    public void CommitDoesNotWaitForOpenRulings()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetControllerForTest();
        _match[MatchRules.Runners] = 15;
        StartLiveForTest();
        RulingForTest(PlayRules.JudgeFairBall);
        int batter = GetRunnerIdOnBase(0);
        Assert.AreEqual(PlayRules.ResultStashed, RulingForTest(PlayRules.JudgeForceSafe, batter, 1), "waits for the lead runner");
        Assert.AreEqual(TimeRules.Accepted, DecideForceTime(true, GetPlayId(), 150.0));
        Assert.IsFalse(IsLive(), "committed at once");
        Assert.IsTrue((_match[MatchRules.Attention] & MatchRules.AttentionUnresolvedRuling) != 0, "and flagged for the umpire");
        Assert.AreEqual(15, _match[MatchRules.Runners], "only what the rules awarded is on base");
        Assert.AreEqual(0, MatchRules.FindViolation(_match));
    }

    [TsukimiTest]
    public void RulingsWaitForTheRosterLock()
    {
        VRCPlayerApi owner = Mimic.Join();
        RosterManagerBehaviour placed = roster;
        ResetControllerForTest();
        StartLiveForTest();
        roster = placed;
        Assert.IsNotNull(roster, "the test world places a roster");
        Assert.IsFalse(RosterLockHolds(), "that roster does not hold this play's lock");
        Assert.AreEqual(PlayRules.RejectedNotReady, RulingForTest(PlayRules.JudgeBall), "no automatic update on an unlocked roster");
        Assert.AreEqual(0, GetBalls());
        Assert.AreEqual(TimeRules.Accepted, DecideForceTime(true, GetPlayId(), 150.0), "the umpire's Time still ends the play");
        Assert.IsTrue(RosterLockHolds(), "dead: nothing to hold");
    }

    // PLAY starts live at once; a lock that has not held is asked for again, never ended by Time.
    [TsukimiTest]
    public void ALockNotHeldIsAskedAgainAndThePlayGoesOn()
    {
        VRCPlayerApi owner = Mimic.Join();
        RosterManagerBehaviour placed = roster;
        ResetControllerForTest();
        StartLiveForTest();
        Assert.IsTrue(IsLive(), "live before any lock");
        roster = placed;
        _lockPlayId = GetPlayId();
        _lockRequests = 1;
        _LockCheck();
        Assert.IsTrue(IsLive(), "the play goes on");
        Assert.IsTrue(RosterLockHolds() || GetPendingLockRequests() == 2, "asked again unless it holds now");
        EndLive(PlayRules.DeadForcedTime, 150.0);
        _LockCheck();
        Assert.AreEqual(0, GetPendingLockRequests(), "nothing to lock once dead");
    }

    [TsukimiTest]
    public void LateRulingsNeverChangeTheCommittedState()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetControllerForTest();
        StartLiveForTest();
        int playId = GetPlayId();
        DecideForceTime(true, playId, 150.0);
        int[] committed = MatchRules.NewState();
        CopyMatchState(committed);
        Assert.AreEqual(PlayRules.RejectedNotLive, ApplyRulingAt(playId, 5, 99, 140.0, PlayRules.JudgeBall, 0, 0, true, 140.0));
        Assert.AreEqual(1, GetLateEventCount(), "recorded for diagnostics");
        Assert.AreEqual(playId, GetLastLateEventPlayId());
        Assert.IsTrue(MatchRules.SameState(committed, _match), "never applied to the committed state");
        StartLiveForTest();
        Assert.AreEqual(PlayRules.RejectedWrongPlay, ApplyRulingAt(playId, 5, 100, 160.0, PlayRules.JudgeBall, 0, 0, true, 160.0), "nor to the next play");
        Assert.AreEqual(0, GetBalls());
    }

    [TsukimiTest]
    public void HitByPitchEndsTheLivePeriodWithTheAward()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetControllerForTest();
        _match[MatchRules.Runners] = 15;
        StartLiveForTest();
        Assert.AreEqual(PlayRules.ResultEndsLive, RulingForTest(PlayRules.JudgeHitByPitch));
        Assert.IsFalse(IsLive());
        Assert.AreEqual(11, _match[MatchRules.Runners]);
        Assert.AreEqual(15, _match[MatchRules.Runners + 1]);
        Assert.AreEqual(12, _match[MatchRules.PaBatter]);
        Assert.AreEqual(0, MatchRules.FindViolation(_match));
    }

    [TsukimiTest]
    public void ThreeOutsThenTimeChangeSides()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetControllerForTest();
        StartLiveForTest();
        RulingForTest(PlayRules.JudgeCatch);
        RulingForTest(PlayRules.JudgeCatch);
        RulingForTest(PlayRules.JudgeCatch);
        Assert.IsTrue(IsHalfEndPending());
        Assert.IsFalse(IsAcceptingPitch());
        Assert.IsTrue(IsLive(), "the third out waits for Time");
        DecideForceTime(true, GetPlayId(), 150.0);
        Assert.AreEqual(MatchRules.HalfBottom, GetHalf());
        Assert.AreEqual(RosterRules.TeamHome, GetOffenseTeam());
        Assert.AreEqual(0, GetOuts());
        Assert.AreEqual(3, GetCursor(RosterRules.TeamAway), "Away's next batter is the 4th");
        StartLiveForTest();
        Assert.AreEqual(21, GetBatterId(), "Home's first batter");
    }

    [TsukimiTest]
    public void PlayerTimeFollowsTheConditions()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetControllerForTest();
        _match[MatchRules.Runners] = 15;
        StartLiveForTest();
        SetTimeConditionsForTest();
        Assert.AreEqual(TimeRules.RejectedNoConfirmedHold, DecideTimeWith(false, 21, 150.0));
        Assert.AreEqual(TimeRules.RejectedHolderNotFielder, DecideTimeWith(true, 12, 150.0), "an offensive player holds it");
        _runnerPositions[RunnerRules.FindActiveOnBase(_play, 1)] = new Vector3(25f, 0f, 20f);
        Assert.AreEqual(TimeRules.RejectedRunnerAway, DecideTimeWith(true, 21, 150.0));
        Assert.IsTrue(IsLive());
        SetTimeConditionsForTest();
        Assert.AreEqual(TimeRules.Accepted, DecideTimeWith(true, 23, 150.0), "the 1B holds it, the runner is at 1B");
        Assert.IsFalse(IsLive());
        Assert.AreEqual(TimeRules.RejectedNotLive, DecideTime(owner.playerId, GetLastCommittedPlayId()), "a repeated request commits nothing");
    }

    // ---- Manual correction ----

    private int[] ProposalForTest()
    {
        int[] proposed = MatchRules.NewState();
        CopyMatchState(proposed);
        return proposed;
    }

    [TsukimiTest]
    public void UmpireCorrectsTheDeadState()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetControllerForTest();
        int[] proposed = ProposalForTest();
        proposed[MatchRules.Inning] = 3;
        proposed[MatchRules.Half] = MatchRules.HalfBottom;
        proposed[MatchRules.InningRunsIndex(0, 2)] = 2;
        proposed[MatchRules.Hits + 1] = 4;
        proposed[MatchRules.Errors] = 1;
        proposed[MatchRules.Runners + 1] = 25;
        proposed[MatchRules.Revision] = 999;
        int revision = GetMatchRevision();
        Assert.AreEqual(Applied, DecideCorrection(owner.playerId, true, proposed, 7, revision, 300.0));
        Assert.AreEqual(revision + 1, GetMatchRevision(), "the controller keeps its own revision");
        Assert.AreEqual(1, GetCorrectionRevision());
        Assert.AreEqual(3, GetInning());
        Assert.AreEqual(2, GetRuns(0));
        Assert.AreEqual(25, GetRunnerOnBase(2));
        Assert.AreEqual(owner.playerId, GetCorrectionEntry(0, 0), "the operator is recorded");
        Assert.AreEqual(revision, GetCorrectionEntry(0, 1));
        Assert.AreEqual(revision + 1, GetCorrectionEntry(0, 2));
        Assert.AreEqual(7, GetCorrectionEntry(0, 3));
        int[] before = MatchRules.NewState();
        int[] after = MatchRules.NewState();
        Assert.IsTrue(CopyLastCorrection(before, after));
        Assert.AreEqual(1, before[MatchRules.Inning]);
        Assert.AreEqual(3, after[MatchRules.Inning]);
        StartLiveForTest();
        Assert.AreEqual(GetMatchRevision(), GetPlayBaseRevision(), "the next play starts from the corrected state");
        Assert.AreEqual(25, GetRunnerOnBase(2));
    }

    [TsukimiTest]
    public void InvalidOrUnauthorizedCorrectionsChangeNothing()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetControllerForTest();
        int revision = GetMatchRevision();
        int[] proposed = ProposalForTest();
        proposed[MatchRules.Outs] = 3;
        Assert.AreEqual(RejectedInvalid * 100 - 4, DecideCorrection(owner.playerId, true, proposed, 0, revision, 0.0), "the violation is named");
        proposed[MatchRules.Outs] = 1;
        Assert.AreEqual(RejectedDenied, DecideCorrection(owner.playerId, false, proposed, 0, revision, 0.0), "only the umpire");
        Assert.AreEqual(RejectedStale, DecideCorrection(owner.playerId, true, proposed, 0, revision - 1, 0.0), "edited on an older state");
        Assert.AreEqual(revision, GetMatchRevision());
        Assert.AreEqual(0, GetOuts());
        StartLiveForTest();
        Assert.AreEqual(RejectedLive, DecideCorrection(owner.playerId, true, proposed, 0, revision, 0.0), "never while live");
        DecideForceTime(true, GetPlayId(), 150.0);
        proposed = ProposalForTest();
        proposed[MatchRules.Attention] = 0;
        Assert.AreEqual(Applied, DecideCorrection(owner.playerId, true, proposed, 0, GetMatchRevision(), 0.0), "after Time it can be edited");
    }

    [TsukimiTest]
    public void MatchCommandsFollowThePhase()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetControllerForTest();
        Assert.AreEqual(Applied, DecideInitialize(true, GetMatchRevision()));
        Assert.AreEqual(MatchRules.PhaseNotStarted, GetPhase());
        Assert.AreEqual(1, GetInning());
        Assert.AreEqual(RejectedPhase, DecideEndMatch(true, MatchRules.ResultTie, GetMatchRevision()));
        Assert.AreEqual(MatchRules.FieldMatch, GetFieldMode(), "a reset keeps the field mode");
        _match[MatchRules.FieldMode] = MatchRules.FieldPractice;
        Assert.AreEqual(RejectedFieldMode, DecideStartMatch(true, GetMatchRevision()), "no match starts in practice mode");
        _match[MatchRules.FieldMode] = MatchRules.FieldMatch;
        Assert.AreEqual(Applied, DecideStartMatch(true, GetMatchRevision()));
        Assert.AreEqual(RejectedPhase, DecideStartMatch(true, GetMatchRevision()));
        Assert.AreEqual(RejectedDenied, DecideEndMatch(false, MatchRules.ResultTie, GetMatchRevision()), "the Owner is not the umpire");
        Assert.AreEqual(Applied, DecideEndMatch(true, MatchRules.ResultAwayWin, GetMatchRevision()));
        Assert.AreEqual(MatchRules.PhaseEnded, GetPhase());
        Assert.AreEqual(MatchRules.ResultAwayWin, GetResult());
    }

    // ---- Sync, recovery, late join ----

    [TsukimiTest]
    public void LivePlayReachesOtherClientsAsOneSet()
    {
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        ResetControllerForTest();
        StartLiveForTest();
        RulingForTest(PlayRules.JudgeBall);
        Mimic.Deliver();
        Mimic.Become(other);
        Assert.IsTrue(IsMatchReady());
        Assert.IsTrue(IsLive());
        Assert.AreEqual(1, GetBalls());
        Assert.AreEqual(11, GetBatterId());
        Assert.AreEqual(GetMatchRevision(), GetPlayBaseRevision());
    }

    // Real instances report a negative server time (int32 milliseconds wrapped; 2026-12-10:
    // -2137381 s). A play begun then is live on the other clients, as any other (received as
    // in APlayOfAnotherMatchStateIsNotLive: the Owner's path reads the server time).
    [TsukimiTest]
    public void LivePlayAtNegativeServerTimeIsLiveOnOtherClients()
    {
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        Mimic.Become(other);
        ResetControllerForTest();
        _match[MatchRules.Revision] = 4;
        PlayRules.TakeRoster(_play, _snapRoles, _snapBatters);
        PlayRules.Begin(_play, _playTimes, _match, 3, -2137381.0, 1, 1, 9);
        ReceiveOwnTablesForTest();
        Assert.IsTrue(IsStateKnown());
        Assert.IsTrue(IsLive(), "begun at a negative server time");
    }

    // A play begun before the server time passes zero, ruled after it, is live on the other clients.
    [TsukimiTest]
    public void LivePlayAcrossZeroServerTimeIsLiveOnOtherClients()
    {
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        Mimic.Become(other);
        ReceiveLivePlayWithBallForTest(-0.5, 0.5);
        Assert.IsTrue(IsLive(), "begun before zero, a pitch after it");
        Assert.AreEqual(1, GetBalls());
    }

    // A play begun before the server time wraps (2147483.647 s, then -2147483.648 s), ruled
    // after it, is live on the other clients.
    [TsukimiTest]
    public void LivePlayAcrossServerTimeWrapIsLiveOnOtherClients()
    {
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        Mimic.Become(other);
        ReceiveLivePlayWithBallForTest(2147483.0, -2147483.148);
        Assert.IsTrue(IsLive(), "begun before the wrap, a pitch after it");
        Assert.AreEqual(1, GetBalls());
    }

    // Another client receives a live play begun at start with one ball ruled at ballTime.
    private void ReceiveLivePlayWithBallForTest(double start, double ballTime)
    {
        ResetControllerForTest();
        _match[MatchRules.Revision] = 4;
        PlayRules.TakeRoster(_play, _snapRoles, _snapBatters);
        PlayRules.Begin(_play, _playTimes, _match, 3, start, 1, 1, 9);
        PlayRules.Apply(_play, _playTimes, _match, PlayRules.JudgeBall, 0, 0, 5, 1, ballTime, true);
        ReceiveOwnTablesForTest();
    }

    [TsukimiTest]
    public void CommittedPlayIsNotShownAgain()
    {
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        ResetControllerForTest();
        StartLiveForTest();
        RulingForTest(PlayRules.JudgeBall);
        Mimic.Deliver();
        Mimic.Become(owner);
        DecideForceTime(true, GetPlayId(), 150.0);
        Mimic.Deliver();
        Mimic.Become(other);
        Assert.IsFalse(IsLive(), "the committed play stays committed");
        Assert.AreEqual(1, GetBalls(), "its result is in the MatchState");
        Assert.AreEqual(1, GetLastCommittedPlayId());
    }

    [TsukimiTest]
    public void LateJoinerSeesTheLivePlay()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetControllerForTest();
        StartLiveForTest();
        RulingForTest(PlayRules.JudgeCalledStrike);
        Mimic.Deliver();
        VRCPlayerApi late = Mimic.Join();
        Mimic.Become(late);
        Assert.IsTrue(IsLive());
        Assert.AreEqual(1, GetStrikes());
    }

    // ---- The context as fields (issue #66, MatchControllerBehaviour.Practice) ----

    // The plain fields the collectors, the receiver, the engine and the event log read say what the queries say.
    private bool ContextAgreesForTest()
    {
        return adjReady == AdjReady() && adjPractice == IsPracticeActive() && adjLive == AdjLive() && adjPlayId == AdjPlayId()
            && adjPlayStart == AdjPlayStartServerTime() && adjLastPlayId == AdjLastCommittedPlayId() && adjMatchSerial == GetMatchSerial()
            && LogFieldsAgreeForTest();
    }

    // How many rulings the live and the last committed play have, and which is the newest, as the history says.
    private bool LogFieldsAgreeForTest()
    {
        int last = AdjLive() ? 1 : 0;
        return adjLogTotal == (AdjLive() ? AdjHistoryPlayField(0, HistoryLogTotal) : 0) && adjLogNewest == NewestForTest(0, adjLogTotal)
            && adjLastLogTotal == AdjHistoryPlayField(last, HistoryLogTotal) && adjLastLogNewest == NewestForTest(last, adjLastLogTotal);
    }

    private int NewestForTest(int index, int total)
    {
        return total <= 0 ? 0 : PlayEvents.EventKey(AdjHistoryEntry(index, 0, PlayEvents.LogSource), AdjHistoryEntry(index, 0, PlayEvents.LogSeq));
    }

    // The play read in one call is the one the single queries describe.
    private bool PlayContextAgreesForTest()
    {
        int[] roles = new int[RosterRules.RoleTableLength];
        int[] runners = new int[RunnerRules.SlotCount];
        int[] p = PlayRules.NewPlay();
        double[] t = PlayRules.NewTimes();
        int[] m = new int[MatchRules.Length];
        if (!AdjReady() || !AdjLive()) return !ReadPlayContext(roles, runners) && !CopyPlayContext(p, t, m);
        if (!ReadPlayContext(roles, runners) || adjDefense != AdjDefenseTeam() || adjBatter != AdjBatterId()) return false;
        for (int i = 0; i < roles.Length; i++) if (roles[i] != AdjSnapshotRolePlayer(i)) return false;
        for (int s = 0; s < runners.Length; s++)
            if (runners[s] != (AdjRunnerStatus(s) == RunnerRules.StatusActive ? AdjRunnerPlayer(s) : 0)) return false;
        int[] p2 = PlayRules.NewPlay();
        double[] t2 = PlayRules.NewTimes();
        int[] m2 = new int[MatchRules.Length];
        if (!CopyPlayContext(p, t, m) || !AdjCopyPlayState(p2, t2) || !AdjCopyBaseMatchState(m2)) return false;
        for (int i = 0; i < p.Length; i++) if (p[i] != p2[i]) return false;
        for (int i = 0; i < t.Length; i++) if (t[i] != t2[i]) return false;
        return MatchRules.SameState(m, m2);
    }

    [TsukimiTest]
    public void TheContextFieldsSayWhatTheQueriesSay()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetControllerForTest();
        _match[MatchRules.Runners] = 15;
        _match[MatchRules.MatchSerial] = 7;
        NotifyChanged();
        Assert.IsTrue(adjReady);
        Assert.IsFalse(adjLive);
        Assert.IsTrue(ContextAgreesForTest() && PlayContextAgreesForTest(), "between plays");
        StartLiveForTest();
        Assert.IsTrue(adjLive);
        Assert.AreEqual(1, adjPlayId);
        Assert.IsTrue(adjPlayStart == 100.0);
        Assert.AreEqual(7, adjMatchSerial);
        Assert.IsTrue(ContextAgreesForTest() && PlayContextAgreesForTest(), "a live play with a runner on first");
        RulingForTest(PlayRules.RulingAwardBase, GetRunnerIdOnBase(1), 2);
        RulingForTest(PlayRules.JudgeCatch);
        Assert.AreEqual(2, adjLogTotal);
        Assert.IsTrue(adjLogNewest > 0);
        Assert.IsTrue(ContextAgreesForTest() && PlayContextAgreesForTest(), "after rulings");
        DecideForceTime(true, GetPlayId(), 150.0);
        Assert.IsFalse(adjLive);
        Assert.AreEqual(0, adjLogTotal, "no live play");
        Assert.AreEqual(2, adjLastLogTotal, "its log went with it");
        Assert.AreEqual(0, adjPlayId);
        Assert.AreEqual(1, adjLastPlayId);
        Assert.IsTrue(ContextAgreesForTest() && PlayContextAgreesForTest(), "committed");
        // While the state recovers there is nothing to adjudicate, whatever the tables still hold.
        StartLiveForTest();
        _recovering = true;
        NotifyChanged();
        Assert.IsFalse(adjReady);
        Assert.IsTrue(ContextAgreesForTest() && PlayContextAgreesForTest(), "recovering");
    }

    // The same on a client that only receives, also where a received state cannot be used (no notice is sent there).
    [TsukimiTest]
    public void TheContextFieldsFollowEveryReceivedState()
    {
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        ResetControllerForTest();
        StartLiveForTest();
        Mimic.Deliver();
        Mimic.Become(other);
        Assert.IsTrue(adjLive);
        Assert.IsTrue(ContextAgreesForTest() && PlayContextAgreesForTest(), "received live");
        _wireAt[_wireAt.Length - 1] = (ushort)PackIntCapacity;
        OnDeserialization();
        Assert.IsFalse(adjReady, "lists that do not fit the tables");
        Assert.IsTrue(ContextAgreesForTest() && PlayContextAgreesForTest());
        Mimic.Become(owner);
        RulingForTest(PlayRules.JudgeBall);
        Mimic.Deliver();
        Mimic.Become(other);
        Assert.IsTrue(adjLive, "the next valid state");
        _match[MatchRules.Revision] = 0;
        ReceiveOwnTablesForTest();
        Assert.IsTrue(ContextAgreesForTest() && PlayContextAgreesForTest(), "a state never published");
    }

    // In practice they describe the practice play, whose own fields (RefreshPlay, tested there) stand in here.
    [TsukimiTest]
    public void TheContextFieldsFollowThePracticePlay()
    {
        Mimic.Join();
        ResetControllerForTest();
        _match[MatchRules.FieldMode] = MatchRules.FieldPractice;
        _match[MatchRules.Phase] = MatchRules.PhaseNotStarted;
        practice.match = this;
        NotifyChanged();
        Assert.IsTrue(adjPractice);
        Assert.IsTrue(ContextAgreesForTest() && PlayContextAgreesForTest(), "practice before the first pitch");
        Assert.IsTrue(practice.StartForPitch(5, 1, 100.0, 12));
        practice.playLive = true;
        practice.livePlayId = practice.GetPlayId();
        practice.livePlayStart = 100.0;
        _PracticeChanged();
        Assert.IsTrue(adjLive);
        Assert.AreEqual(PracticeGameStateBehaviour.PlayIdBase + 1, adjPlayId);
        Assert.IsTrue(ContextAgreesForTest() && PlayContextAgreesForTest(), "the pitch's own play");
        Assert.AreEqual(12, adjBatter);
        // Match mode again: the practice play is nothing the engine may work on.
        _match[MatchRules.FieldMode] = MatchRules.FieldMatch;
        NotifyChanged();
        Assert.IsFalse(adjPractice);
        Assert.IsFalse(adjLive);
        Assert.IsTrue(ContextAgreesForTest() && PlayContextAgreesForTest());
    }

    [TsukimiTest]
    public void NothingIsShownBeforeAStateArrives()
    {
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi late = Mimic.Join();
        Mimic.Become(late);
        _stateKnown = false;
        _match = MatchRules.NewState();
        ReceiveOwnTablesForTest();
        Assert.IsFalse(IsMatchReady(), "revision 0 is not a match");
        Assert.IsFalse(CopyEffectiveState(MatchRules.NewState()));
    }

    [TsukimiTest]
    public void APlayOfAnotherMatchStateIsNotLive()
    {
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        Mimic.Become(other);
        ResetControllerForTest();
        // A valid live play (the validator checks the whole PlayState now), then its pairing.
        _match[MatchRules.Revision] = 4;
        PlayRules.TakeRoster(_play, _snapRoles, _snapBatters);
        PlayRules.Begin(_play, _playTimes, _match, 3, 100.0, 1, 1, 9);
        _match[MatchRules.Revision] = 5;
        ReceiveOwnTablesForTest();
        Assert.IsTrue(IsStateKnown());
        Assert.IsFalse(IsLive(), "based on revision 4, paired with 5");
        _play[PlayRules.BaseMatchRevision] = 5;
        ReceiveOwnTablesForTest();
        Assert.IsTrue(IsLive());
        _match[MatchRules.LastCommittedPlayId] = 3;
        ReceiveOwnTablesForTest();
        Assert.IsFalse(IsLive(), "a play already committed");
    }

    private double[] _snapshotTimesForTest;

    // A recovery candidate built the way the Owner builds it: a live play begun on a MatchState
    // of baseRevision, `balls` balls ruled, paired with a MatchState of matchRevision.
    private int[] SnapshotForTest(int matchRevision, bool live, int baseRevision, int balls)
    {
        int[] m = MatchRules.NewState();
        m[MatchRules.Revision] = live ? baseRevision : matchRevision;
        m[MatchRules.Phase] = MatchRules.PhaseInProgress;
        int[] p = PlayRules.NewPlay();
        double[] t = PlayRules.NewTimes();
        if (live)
        {
            PlayRules.TakeRoster(p, _snapRoles, _snapBatters);
            PlayRules.Begin(p, t, m, 9, 100.0, 1, 1, 9);
            for (int i = 0; i < balls; i++) PlayRules.Apply(p, t, m, PlayRules.JudgeBall, 0, 0, 5, i + 1, 101.0 + i, true);
        }
        m[MatchRules.Revision] = matchRevision;
        int[] snapshot = new int[SnapshotLength];
        for (int i = 0; i < MatchRules.Length; i++) snapshot[i] = m[i];
        for (int i = 0; i < PlayRules.Length; i++) snapshot[SnapshotPlay + i] = p[i];
        snapshot[SnapshotIssued] = 9;
        _snapshotTimesForTest = new double[SnapshotTimesLength];
        for (int i = 0; i < PlayRules.TimesLength; i++) _snapshotTimesForTest[i] = t[i];
        return snapshot;
    }

    private bool ConsiderForTest(int[] snapshot) { return ConsiderSnapshot(snapshot, _snapshotTimesForTest); }

    [TsukimiTest]
    public void RecoveryTakesTheNewestConsistentSetAndResumes()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetControllerForTest();
        _stateKnown = false;
        _recovering = true;
        _hasBest = false;
        _bestMatchRevision = -1;
        _bestPlayRevision = -1;
        _noStateCount = 0;
        Assert.IsTrue(ConsiderForTest(SnapshotForTest(3, true, 3, 1)));
        Assert.IsTrue(ConsiderForTest(SnapshotForTest(3, true, 3, 3)), "same MatchState, newer play");
        Assert.IsFalse(ConsiderForTest(SnapshotForTest(4, true, 3, 2)), "a play not based on its MatchState is never mixed in");
        Assert.IsFalse(ConsiderForTest(SnapshotForTest(2, false, 0, 0)), "older");
        Assert.AreEqual(1, GetInconsistentSnapshotCount());
        Assert.IsTrue(ConcludeRecoveryRound(3));
        Assert.IsTrue(IsMatchReady());
        Assert.IsTrue(ContextAgreesForTest() && PlayContextAgreesForTest());
        Assert.IsTrue(IsLive(), "live play resumes");
        Assert.AreEqual(4, GetPlayRevision(), "begun at 1, three rulings");
        Assert.AreEqual(3, GetBalls());
        Assert.AreEqual(3, GetMatchRevision(), "republished as it was");
        StartLiveForTest();
        Assert.IsTrue(IsLive());
    }

    [TsukimiTest]
    public void RecoveryWaitsUnlessNobodyHasAState()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetControllerForTest();
        _stateKnown = false;
        _recovering = true;
        _hasBest = false;
        _noStateCount = 0;
        Assert.AreEqual(PlayRules.RejectedNotReady, ApplyRulingAt(1, 5, 1, 1.0, PlayRules.JudgeBall, 0, 0, true, 1.0), "nothing is decided while recovering");
        Assert.AreEqual(RejectedNotReady, DecideStartLive(true, 1, 0f));
        RecordNoState(2);
        Assert.IsFalse(ConcludeRecoveryRound(3), "one player has not answered: stay not ready");
        Assert.IsFalse(IsMatchReady());
        RecordNoState(3);
        Assert.IsTrue(ConcludeRecoveryRound(3));
        Assert.IsTrue(IsMatchReady());
        Assert.AreEqual(1, GetMatchRevision(), "a new match");
        Assert.AreEqual(MatchRules.PhaseNotStarted, GetPhase());
    }

    // The roster answers a leaving player with a delayed sweep, which the runner refuses inside another
    // Behaviour (Tsukimi 0.11.0). With a sweep already scheduled on this client it sends none.
    private void HoldRosterSweepForTest()
    {
        roster.SetProgramVariable("_sweepScheduled", true);
    }

    [TsukimiTest]
    public void OwnerLeavingDuringLivePlayResumesOnTheNewOwner()
    {
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        ResetControllerForTest();
        StartLiveForTest();
        RulingForTest(PlayRules.JudgeBall);
        RulingForTest(PlayRules.JudgeBall);
        Mimic.Deliver();
        Mimic.Become(other);
        HoldRosterSweepForTest();
        roster = null;   // fields are per client
        int playId = GetPlayId();
        Mimic.Leave(owner);
        Assert.IsTrue(Networking.IsOwner(gameObject));
        Assert.IsTrue(IsMatchReady(), "alone: recovered from its own copy");
        Assert.IsTrue(ContextAgreesForTest() && PlayContextAgreesForTest());
        Assert.IsTrue(IsLive());
        Assert.AreEqual(playId, GetPlayId());
        Assert.AreEqual(2, GetBalls());
        Assert.AreEqual(PlayRules.ResultApplied, ApplyRulingAt(playId, 5, 3, 200.0, PlayRules.JudgeBall, 0, 0, true, 200.0), "rulings are taken again");
        Assert.AreEqual(3, GetBalls());
    }

    [TsukimiTest]
    public void FailedSendIsRetriedWhileOwned()
    {
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        ResetControllerForTest();
        StartLiveForTest();
        SerializationResult failure = new SerializationResult();
        OnPreSerialization();
        OnPostSerialization(failure);
        Assert.AreEqual(1, GetSerializationFailureStreak());
        Assert.IsTrue(_retryScheduled);
        Assert.IsTrue(RetryNeeded());
        RulingForTest(PlayRules.JudgeBall);
        _RetrySerialization();
        Mimic.Deliver();
        Assert.AreEqual(0, GetSerializationFailureStreak(), "the newest state got through");
        Assert.IsFalse(RetryNeeded());
        Mimic.Become(other);
        Assert.AreEqual(1, GetBalls(), "the retry carried the change made meanwhile");
        OnPostSerialization(failure);
        Assert.IsFalse(_retryScheduled, "a client that does not own the object does not resend");
    }

    // ---- Packed sync (issue #40, docs/development/match-state.md#packed-sync) ----

    // The tables this client holds arrive here as another client would receive them: packed as
    // the Owner sends them, then unpacked and checked by OnDeserialization.
    private void ReceiveOwnTablesForTest()
    {
        PackWire();
        OnDeserialization();
    }

    // What one send of this Behaviour weighs by the simulation's estimate
    // (docs/development/clientsim-simulation.md: 4 B per Behaviour, each synced variable by its
    // type's width, an array 2 B and its elements), before the 1.1 factor.
    private int SentBytesForTest()
    {
        return 4 + 4 * 4 + 8 + (2 + _wireAt.Length * 2) + (2 + _wireShort.Length * 2) + (2 + _wireWideAt.Length * 2) + (2 + _wireWide.Length * 4)
            + (2 + _wireTimeAt.Length * 2) + (2 + _wireTime.Length * 4) + (2 + _wireFarAt.Length * 2) + (2 + _wireFar.Length * 8);
    }

    // The same estimate for the tables sent whole, as before issue #40.
    private int UnpackedBytesForTest()
    {
        return 4 + 4 * 4 + 8 * 2 + PackIntCapacity * 4 + PackTimeCapacity * 8;
    }

    private void KeepTablesForTest(int[] ints, double[] times)
    {
        System.Array.Copy(_match, 0, ints, 0, _match.Length);
        System.Array.Copy(_play, 0, ints, WirePlay, _play.Length);
        System.Array.Copy(_history, 0, ints, WireHistory, _history.Length);
        System.Array.Copy(_corrections, 0, ints, WireCorrections, _corrections.Length);
        System.Array.Copy(_pitchCounts, 0, ints, WirePitchCounts, _pitchCounts.Length);
        System.Array.Copy(_playTimes, 0, times, 0, _playTimes.Length);
        System.Array.Copy(_historyTimes, 0, times, WireHistoryTimes, _historyTimes.Length);
        System.Array.Copy(_correctionTimes, 0, times, WireCorrectionTimes, _correctionTimes.Length);
    }

    // How many elements differ from the kept ones: ints exactly, times by more than tolerance seconds.
    private int TableDifferencesForTest(int[] ints, double[] times, double tolerance)
    {
        int differences = 0;
        for (int i = 0; i < _match.Length; i++) if (ints[i] != _match[i]) differences++;
        for (int i = 0; i < _play.Length; i++) if (ints[WirePlay + i] != _play[i]) differences++;
        for (int i = 0; i < _history.Length; i++) if (ints[WireHistory + i] != _history[i]) differences++;
        for (int i = 0; i < _corrections.Length; i++) if (ints[WireCorrections + i] != _corrections[i]) differences++;
        for (int i = 0; i < _pitchCounts.Length; i++) if (ints[WirePitchCounts + i] != _pitchCounts[i]) differences++;
        for (int i = 0; i < _playTimes.Length; i++) if (!(System.Math.Abs(times[i] - _playTimes[i]) <= tolerance)) differences++;
        for (int i = 0; i < _historyTimes.Length; i++) if (!(System.Math.Abs(times[WireHistoryTimes + i] - _historyTimes[i]) <= tolerance)) differences++;
        for (int i = 0; i < _correctionTimes.Length; i++) if (!(System.Math.Abs(times[WireCorrectionTimes + i] - _correctionTimes[i]) <= tolerance)) differences++;
        return differences;
    }

    private void ScrambleTablesForTest()
    {
        for (int i = 0; i < _match.Length; i++) _match[i] = 77;
        for (int i = 0; i < _play.Length; i++) _play[i] = 77;
        for (int i = 0; i < _history.Length; i++) _history[i] = 77;
        for (int i = 0; i < _corrections.Length; i++) _corrections[i] = 77;
        for (int i = 0; i < _pitchCounts.Length; i++) _pitchCounts[i] = 77;
        for (int i = 0; i < _playTimes.Length; i++) _playTimes[i] = 7.0;
        for (int i = 0; i < _historyTimes.Length; i++) _historyTimes[i] = 7.0;
        for (int i = 0; i < _correctionTimes.Length; i++) _correctionTimes[i] = 7.0;
    }

    // A play in the history and a second play live with a ball and a strike, written as the
    // Owner's rules write them (the Owner's own path reads the server time, which a test cannot).
    private void UsualMatchForTest(double start)
    {
        ResetControllerForTest();
        _match[MatchRules.Revision] = 4;
        _match[MatchRules.LastCommittedPlayId] = 1;
        PlayRules.TakeRoster(_play, _snapRoles, _snapBatters);
        PlayRules.Begin(_play, _playTimes, _match, 2, start + 20.125, 1, 1, 9);
        PlayRules.Apply(_play, _playTimes, _match, PlayRules.JudgeBall, 0, 0, 5, 1, start + 25.5, true);
        PlayRules.Apply(_play, _playTimes, _match, PlayRules.JudgeCalledStrike, 0, 0, 5, 2, start + 31.75, true);
        _issuedPlayId = 2;
        _history[HistoryPlayId] = 1;
        _history[HistoryEndReason] = 1;
        _history[HistoryLogTotal] = 2;
        _history[HistoryLogNext] = 2;
        _history[HistoryPitches] = 1;
        for (int i = 0; i < 2 * PlayEvents.LogStride; i++) _history[HistoryHeader + i] = i % PlayEvents.LogStride + 1;
        _historyTimes[0] = start + 4.25;
        _historyTimes[1] = start + 9.5;
        _historyCount = 1;
    }

    // The Owner sends the tables without their zeros: well under half of the whole tables.
    [TsukimiTest]
    public void AUsualMatchStateIsSentWithoutItsZeros()
    {
        VRCPlayerApi owner = Mimic.Join();
        UsualMatchForTest(-2137381.0);
        RequestSerialization();
        Mimic.Deliver();
        Assert.AreEqual(2580, UnpackedBytesForTest(), "the tables sent whole, as before");
        Assert.AreEqual(464, SentBytesForTest(), "bytes of one send (a change here is a change of the sync size)");
    }

    // Owner packs, another client unpacks: the same MatchState, PlayState, history, corrections
    // and pitch counts (times within 0.1 ms), live there; a late joiner the same; and what a
    // client received goes out again unchanged when it sends it as the new Owner.
    [TsukimiTest(maxSteps: 4000000)]
    public void ThePackedStateReachesOthersAndLateJoinersAndIsSentAgainUnchanged()
    {
        int[] keptInts = new int[PackIntCapacity];
        double[] keptTimes = new double[PackTimeCapacity];
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        UsualMatchForTest(-2137381.0);
        _corrections[0] = 1073741900;
        _corrections[1] = 3;
        _corrections[2] = 4;
        _corrections[3] = CorrectionReasonEditBase + 2;
        _correctionTimes[0] = -2137390.5;
        _correctionNext = 1;
        _pitchCounts[PitchCountRules.Player] = 1073741901;
        _pitchCounts[PitchCountRules.Count] = 37;
        _pitchCounts[PitchCountRules.LastNumber] = 2;
        KeepTablesForTest(keptInts, keptTimes);
        RequestSerialization();
        Mimic.Deliver();
        Mimic.Become(other);
        Assert.AreEqual(0, TableDifferencesForTest(keptInts, keptTimes, 0.0001), "another client");
        Assert.IsTrue(IsStateKnown());
        Assert.IsTrue(IsLive(), "the play is live on the other client");
        Assert.AreEqual(2, GetPlayId());
        Assert.AreEqual(1, GetBalls());
        Assert.AreEqual(1, GetStrikes());
        Assert.AreEqual(0, GetInvalidReceivedCount());
        Assert.AreEqual(-2137381.0 + 20.125, _playTimes[PlayRules.TimeStart], "the play's start is the base: exact");
        Assert.AreEqual(1073741900, _corrections[0], "an id that does not fit 16 bits");
        Assert.AreEqual(-2137390.5, _correctionTimes[0]);
        VRCPlayerApi late = Mimic.Join();
        Mimic.Become(late);
        Assert.AreEqual(0, TableDifferencesForTest(keptInts, keptTimes, 0.0001), "a late joiner");
        Assert.IsTrue(IsLive());
        Assert.AreEqual(1, GetStrikes());
        // What was received is packed again to the same values (a new Owner publishes what it holds).
        Mimic.Become(other);
        KeepTablesForTest(keptInts, keptTimes);
        PackWire();
        ScrambleTablesForTest();
        Assert.IsTrue(UnpackWire());
        Assert.AreEqual(0, TableDifferencesForTest(keptInts, keptTimes, 0.0), "sent again: exactly what it held");
    }

    // A play far from its start (over 1000 s) and one across the server-time wrap keep their times.
    [TsukimiTest(maxSteps: 4000000)]
    public void PackedTimesFarFromTheStartAndAcrossTheWrapAreExact()
    {
        int[] keptInts = new int[PackIntCapacity];
        double[] keptTimes = new double[PackTimeCapacity];
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        ResetControllerForTest();
        _match[MatchRules.Revision] = 4;
        PlayRules.TakeRoster(_play, _snapRoles, _snapBatters);
        PlayRules.Begin(_play, _playTimes, _match, 3, 2147483.0, 1, 1, 9);
        PlayRules.Apply(_play, _playTimes, _match, PlayRules.JudgeBall, 0, 0, 5, 1, 2147483.5, true);
        PlayRules.Apply(_play, _playTimes, _match, PlayRules.JudgeBall, 0, 0, 5, 2, -2147483.148, true);
        PlayRules.Apply(_play, _playTimes, _match, PlayRules.JudgeCalledStrike, 0, 0, 5, 3, -2146000.25, true);
        KeepTablesForTest(keptInts, keptTimes);
        RequestSerialization();
        Mimic.Deliver();
        Mimic.Become(other);
        Assert.AreEqual(0, TableDifferencesForTest(keptInts, keptTimes, 0.0001));
        Assert.IsTrue(IsLive(), "live across the wrap");
        Assert.AreEqual(2, GetBalls());
        Assert.AreEqual(1, GetStrikes());
        Assert.AreEqual(-2147483.148, _playTimes[PlayRules.TimeLog + 1], "after the wrap: sent as it is");
        Assert.AreEqual(-2146000.25, _playTimes[PlayRules.TimeLastPitch], "far from the start: sent as it is");
    }

    // A play late in a match: every role and batter taken, runners on, six sources, a full ruling
    // log (engine and collector sources) and a full log of the committed play, four pitchers.
    private void BusyMatchForTest(double start)
    {
        UsualMatchForTest(start);
        for (int i = 0; i < 20; i++) _play[PlayRules.SnapRoles + i] = i % 10 == 0 ? 0 : 3 + i;
        for (int i = 0; i < 18; i++) _play[PlayRules.SnapBatters + i] = 4 + i;
        for (int i = 0; i < 24; i++) _play[PlayRules.RunnerSlots + i] = i % 4 == 3 ? 0 : 1 + i % 7;
        for (int i = 0; i < 6; i++)
        {
            _play[PlayRules.Sources + i * PlayEvents.SourceStride] = i < 2 ? PlayEvents.SourceEngineBase + i : 3 + i;
            _play[PlayRules.Sources + i * PlayEvents.SourceStride + 1] = i;
            _play[PlayRules.Sources + i * PlayEvents.SourceStride + 2] = 0x3FF0FFF >> i;
        }
        _play[PlayRules.SourceCount] = 6;
        for (int e = 0; e < PlayEvents.MaxLog; e++)
        {
            int at = e * PlayEvents.LogStride;
            for (int copy = 0; copy < 2; copy++)
            {
                int[] log = copy == 0 ? _play : _history;
                int origin = (copy == 0 ? PlayRules.Log : HistoryHeader) + at;
                log[origin + PlayEvents.LogCode] = PlayRules.JudgeForceOut + e % 5;
                log[origin + PlayEvents.LogSource] = e % 2 == 0 ? PlayEvents.SourceEngineBase + 1 : 4 + e;
                log[origin + PlayEvents.LogSeq] = 1 + e;
                log[origin + PlayEvents.LogRunner] = e % 3;
                log[origin + PlayEvents.LogArg] = e % 4;
                log[origin + PlayEvents.LogResult] = PlayRules.ResultApplied;
                log[origin + PlayEvents.LogPitch] = 1 + e / 6;
                log[origin + PlayEvents.LogOutcome] = e % 2 * 2;
                log[origin + PlayEvents.LogPlayer] = 5 + e;
            }
            _playTimes[PlayRules.TimeLog + e] = start + 33.0 + e * 0.75;
            _historyTimes[e] = start + 4.25 + e * 0.5;
        }
        _play[PlayRules.LogNext] = 0;
        _play[PlayRules.LogTotal] = 14;
        _history[HistoryLogTotal] = PlayEvents.MaxLog;
        _history[HistoryLogNext] = 0;
        for (int i = 0; i < 4; i++) _playTimes[PlayRules.TimeRunner + i] = start + 30.0 + i;
        for (int i = 0; i < 4; i++)
        {
            _pitchCounts[i * PitchCountRules.Stride + PitchCountRules.Player] = 3 + i;
            _pitchCounts[i * PitchCountRules.Stride + PitchCountRules.Count] = 20 + i;
            _pitchCounts[i * PitchCountRules.Stride + PitchCountRules.LastNumber] = 70 + i;
        }
        for (int i = 0; i < 6; i++) _match[MatchRules.InningRuns + i] = i % 3;
        _match[MatchRules.Inning] = 3;
    }

    // The size of one send late in a match (the 2026-12-12 Ballpark runs had the controller near
    // 1.4 KB per send: full logs are dense, and every element is a position and a value), and the
    // same tables back.
    [TsukimiTest]
    public void ABusyMatchStateIsSentWithoutItsZerosAndComesBack()
    {
        int[] keptInts = new int[PackIntCapacity];
        double[] keptTimes = new double[PackTimeCapacity];
        VRCPlayerApi owner = Mimic.Join();
        BusyMatchForTest(-2137381.0);
        KeepTablesForTest(keptInts, keptTimes);
        PackWire();
        Assert.AreEqual(1476, SentBytesForTest(), "bytes of one send (a change here is a change of the sync size)");
        ScrambleTablesForTest();
        Assert.IsTrue(UnpackWire());
        Assert.AreEqual(0, TableDifferencesForTest(keptInts, keptTimes, 0.0001));
    }

    // Lists that do not fit the tables are refused whole: nothing is shown.
    [TsukimiTest]
    public void PackedListsThatDoNotFitAreNotShown()
    {
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        UsualMatchForTest(100.0);
        RequestSerialization();
        Mimic.Deliver();
        Mimic.Become(other);
        Assert.IsTrue(IsLive());
        _wireAt[_wireAt.Length - 1] = (ushort)PackIntCapacity;
        OnDeserialization();
        Assert.IsFalse(IsStateKnown(), "a position outside the tables");
        Assert.IsFalse(IsLive());
        _wireAt = new ushort[1];
        _wireShort = new short[0];
        OnDeserialization();
        Assert.IsFalse(IsStateKnown(), "positions and values differ in number");
        _wireAt = new ushort[0];
        _wireFarAt = new ushort[1];
        _wireFarAt[0] = (ushort)PackTimeCapacity;
        _wireFar = new double[1];
        OnDeserialization();
        Assert.IsFalse(IsStateKnown(), "a time outside the tables");
        // The next valid state is shown again.
        Mimic.Become(owner);
        PlayRules.Apply(_play, _playTimes, _match, PlayRules.JudgeBall, 0, 0, 5, 3, 140.0, true);
        RequestSerialization();
        Mimic.Deliver();
        Mimic.Become(other);
        Assert.IsTrue(IsLive());
        Assert.AreEqual(2, GetBalls());
    }

    // Packing (the Owner, once per send) and unpacking (every other client, once per receive)
    // each stay below 0.5 ms (issue #40). Building the state is 0.30 ms of each limit.
    [CostLimit(milliseconds: 0.8)]
    [TsukimiTest]
    public void PackingAUsualMatchStateIsCheap()
    {
        VRCPlayerApi owner = Mimic.Join();
        UsualMatchForTest(-2137381.0);
        PackWire();
    }

    [CostLimit(milliseconds: 1.3)]
    [TsukimiTest]
    public void PackingAndUnpackingAUsualMatchStateIsCheap()
    {
        VRCPlayerApi owner = Mimic.Join();
        UsualMatchForTest(-2137381.0);
        PackWire();
        Assert.IsTrue(UnpackWire());
    }

    [TsukimiTest]
    public void RulingHistoryUsesTheDecisionTime()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetControllerForTest();
        StartLiveForTest();
        Assert.AreEqual(PlayRules.ResultApplied, ApplyRulingAt(GetPlayId(), 7, 1, 101.0,
            PlayRules.JudgeSwingingStrike, 0, 0, false, 101.5));
        Assert.IsTrue(GetHistoryEntryTime(0, 0) == 101.5);
        Assert.IsTrue(_playTimes[PlayRules.TimeLastPitch] == 101.0);
    }

    [TsukimiTest]
    public void OnlyAppliedRulingsCountAsChanges()
    {
        Assert.IsTrue(RulingApplied(PlayRules.ResultApplied));
        Assert.IsTrue(RulingApplied(PlayRules.ResultEndsLive));
        Assert.IsFalse(RulingApplied(PlayRules.ResultStashed));
        Assert.IsFalse(RulingApplied(PlayRules.ResultDuplicate));
        Assert.IsFalse(RulingApplied(PlayRules.ResultSuperseded));
        Assert.IsFalse(RulingApplied(PlayRules.RejectedNotReady));
        Assert.IsTrue(ResultName(CommandEdit, EditUnchanged) == "Unchanged");
        Assert.IsTrue(ResultName(CommandRuling, PlayRules.ResultDuplicate) == "Duplicate");
    }
}
