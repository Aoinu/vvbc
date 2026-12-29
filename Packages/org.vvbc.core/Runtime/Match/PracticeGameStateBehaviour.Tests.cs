using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

// The practice umpire (docs/development/practice-umpire.md): practice plays with PlayRules'
// practice profile, one play per pitch, the practice count and bases, the umpire's corrections.
// Players: batter 12 (B), runners 11 (A), 13; fielders 21.. Times: the pitch at 100.
public partial class PracticeGameStateBehaviour
{
    private int _seqForTest;

    private void ResetForTest()
    {
        match = null;
        ballQuery = null;
        _activeForTest = true;
        _counts = new int[3];
        _bases = new int[3];
        _play = PlayRules.NewPlay();
        _playTimes = PlayRules.NewTimes();
        _previous = new int[MatchControllerBehaviour.HistoryStride];
        _issued = 0;
        _startedPitcher = 0;
        _startedNumber = 0;
        _startedKnock = 0.0;
        _knockStarted = false;
        _seqForTest = 0;
        _batter = 0;
    }

    private int RuleForTest(int code, int runnerId, int arg, double time)
    {
        _seqForTest++;
        return ApplyRulingAt(GetPlayId(), 7, _seqForTest, time, code, runnerId, arg, false, time + 0.5);
    }

    private int RuleForTest(int code, double time) { return RuleForTest(code, 0, 0, time); }

    private int RunnerIdOf(int player)
    {
        int slot = RunnerRules.FindActiveByPlayer(_play, player);
        return slot < 0 ? 0 : _play[RunnerRules.At(slot, RunnerRules.Id)];
    }

    // ---- Mode ----

    [TsukimiTest]
    public void AFailedSendIsRetriedByTheAuthorityOneAtATime()
    {
        Mimic.Join();
        VRC.Udon.Common.SerializationResult failed = new VRC.Udon.Common.SerializationResult();
        // The test runner cannot build a successful result (success is read-only there).
        OnPostSerialization(failed);
        Assert.AreEqual(1, GetSerializationFailureStreak());
        Assert.IsTrue(IsRetryScheduled(), "the authority sends again");
        OnPostSerialization(failed);
        Assert.AreEqual(2, GetSerializationFailureStreak(), "one retry at a time");
        _RetrySerialization();
        Assert.IsFalse(IsRetryScheduled(), "the retry sent; the next result decides whether another follows");
    }

    [TsukimiTest]
    public void PracticeRunsOnlyOutsideAMatchInProgress()
    {
        Assert.IsTrue(PracticePhase(true, MatchRules.FieldPractice), "practice mode: practice umpire");
        Assert.IsFalse(PracticePhase(true, MatchRules.FieldMatch), "match mode (before, during and after the match): official umpire");
        Assert.IsFalse(PracticePhase(false, MatchRules.FieldPractice), "state unknown or recovering: nothing is decided as practice");
    }

    // ---- The play as fields (issue #66) ----

    // What the controller reads instead of asking says what the queries say.
    private bool PlayFieldsAgreeForTest()
    {
        if (playLive != IsLive() || livePlayId != GetPlayId() || livePlayStart != GetPlayStartServerTime() || lastPlayId != GetLastPlayId()) return false;
        if (IsLive() && GetBatterId() != PlayRules.PaBatter(_play, Base())) return false;
        int last = IsLive() ? 1 : 0;
        if (liveLogTotal != (IsLive() ? GetHistoryPlayField(0, MatchControllerBehaviour.HistoryLogTotal) : 0) || liveLogNewest != NewestForTest(0, liveLogTotal)) return false;
        if (lastLogTotal != GetHistoryPlayField(last, MatchControllerBehaviour.HistoryLogTotal) || lastLogNewest != NewestForTest(last, lastLogTotal)) return false;
        if (!CopiedEntriesAgreeForTest(0) || !CopiedEntriesAgreeForTest(1)) return false;
        int[] p = PlayRules.NewPlay();
        double[] t = PlayRules.NewTimes();
        int[] m = new int[MatchRules.Length];
        if (!IsLive()) return !CopyPlayContext(p, t, m);
        int[] p2 = PlayRules.NewPlay();
        double[] t2 = PlayRules.NewTimes();
        int[] m2 = new int[MatchRules.Length];
        if (!CopyPlayContext(p, t, m) || !CopyPlayState(p2, t2) || !CopyBaseMatchState(m2)) return false;
        for (int i = 0; i < p.Length; i++) if (p[i] != p2[i] || p[i] != GetPlayTable()[i]) return false;
        for (int i = 0; i < t.Length; i++) if (t[i] != t2[i]) return false;
        return MatchRules.SameState(m, m2);
    }

    private int NewestForTest(int index, int total)
    {
        return total <= 0 ? 0 : PlayEvents.EventKey(GetHistoryEntry(index, 0, PlayEvents.LogSource), GetHistoryEntry(index, 0, PlayEvents.LogSeq));
    }

    // The entries copied in one call are those of the single queries.
    private bool CopiedEntriesAgreeForTest(int index)
    {
        int[] fields = new int[PlayEvents.MaxLog * PlayEvents.LogStride];
        double[] times = new double[PlayEvents.MaxLog];
        int count = CopyHistoryEntries(index, fields, times);
        if (count != GetHistoryEntryCount(index)) return false;
        for (int e = 0; e < count; e++)
        {
            if (times[e] != GetHistoryEntryTime(index, e)) return false;
            for (int f = 0; f < PlayEvents.LogStride; f++) if (fields[e * PlayEvents.LogStride + f] != GetHistoryEntry(index, e, f)) return false;
        }
        return true;
    }

    [TsukimiTest]
    public void ThePlayFieldsSayWhatTheQueriesSay()
    {
        Mimic.Join();
        ResetForTest();
        Publish();
        Assert.IsFalse(playLive);
        Assert.IsTrue(PlayFieldsAgreeForTest(), "before the first pitch");
        _bases[0] = 11;
        StartForPitch(5, 1, 100.0, 12);
        Publish();
        Assert.IsTrue(playLive);
        Assert.AreEqual(PlayIdBase + 1, livePlayId);
        Assert.IsTrue(livePlayStart == 100.0);
        Assert.AreEqual(12, GetBatterId());
        Assert.IsTrue(PlayFieldsAgreeForTest(), "a pitch's play with a runner on first");
        // The plate appearance ended and the next batter is not known in practice.
        PlayRules.Apply(_play, _playTimes, Base(), PlayRules.JudgeCalledStrike, 0, 0, 7, 1, 100.5, false);
        PlayRules.Apply(_play, _playTimes, Base(), PlayRules.JudgeCatch, 0, 0, 7, 2, 101.0, false);
        Publish();
        Assert.AreEqual(2, liveLogTotal);
        Assert.IsTrue(PlayFieldsAgreeForTest(), "after the batter is out");
        StartForPitch(5, 2, 110.0, 0);
        Publish();
        Assert.AreEqual(PlayIdBase + 1, lastPlayId);
        Assert.AreEqual(0, liveLogTotal);
        Assert.AreEqual(2, lastLogTotal, "the log of the play before");
        Assert.AreEqual(0, GetBatterId(), "nobody in the box");
        Assert.IsTrue(PlayFieldsAgreeForTest(), "the next pitch");
        StartForPitch(5, 3, 120.0, 12);
        StartForKnock(130.0);
        Publish();
        Assert.AreEqual(0, GetBatterId(), "a knock has no batter");
        Assert.IsTrue(PlayFieldsAgreeForTest(), "a knock");
    }

    // ---- Count ----

    [TsukimiTest]
    public void BallsAndStrikesCountAndAThirdStrikeIsAnOutWithoutCountingIt()
    {
        Mimic.Join();
        ResetForTest();
        _counts[CountOuts] = 1;
        StartForPitch(5, 1, 100.0, 12);
        Assert.IsTrue(IsLive());
        Assert.AreEqual(12, GetBatterId(), "the batter in the box");
        RuleForTest(PlayRules.JudgeBall, 101.0);
        Assert.AreEqual(1, GetShownBalls());
        StartForPitch(5, 2, 102.0, 12);
        Assert.AreEqual(1, GetCount(CountBalls), "the play before was committed into the count");
        RuleForTest(PlayRules.JudgeCalledStrike, 103.0);
        StartForPitch(5, 3, 104.0, 12);
        RuleForTest(PlayRules.JudgeFoul, 105.0);
        Assert.AreEqual(2, GetShownStrikes(), "a foul adds a strike below two");
        StartForPitch(5, 4, 106.0, 12);
        RuleForTest(PlayRules.JudgeFoul, 107.0);
        Assert.AreEqual(2, GetShownStrikes(), "a foul with two strikes adds nothing");
        Assert.AreEqual(PlayRules.ResultApplied, RuleForTest(PlayRules.JudgeSwingingStrike, 107.5));
        Assert.AreEqual(PlayRules.PaStrikeout, GetLastPlateAppearanceResult(), "the third strike is the out at once (no catch, no uncaught third strike)");
        Assert.AreEqual(0, GetShownBalls() + GetShownStrikes(), "B / S reset");
        Assert.AreEqual(1, GetShownOuts(), "O is never counted");
        Assert.AreEqual(PlayEvents.OutcomePaEnded | (PlayRules.PaStrikeout << PlayEvents.OutcomePaShift),
            GetHistoryEntry(0, 0, PlayEvents.LogOutcome), "the call reads STRIKE THREE then OUT from this outcome");
    }

    [TsukimiTest]
    public void FourBallsWalkTheBatterAndResetTheCount()
    {
        Mimic.Join();
        ResetForTest();
        _counts[CountBalls] = 3;
        _counts[CountStrikes] = 1;
        _batter = 12;   // the same batter's count goes on
        _bases[0] = 11;
        StartForPitch(5, 1, 100.0, 12);
        RuleForTest(PlayRules.JudgeBall, 101.0);
        StartForPitch(5, 2, 102.0, 12);
        Assert.AreEqual(0, GetCount(CountBalls) + GetCount(CountStrikes), "BALL FOUR resets B / S");
        Assert.AreEqual(12, GetBase(1), "the batter on first");
        Assert.AreEqual(11, GetBase(2), "the forced runner on second");
    }

    // Practice has no next batter: the award still names the batter who hit the ball.
    [TsukimiTest]
    public void APracticeHomeRunNamesItsBatter()
    {
        Mimic.Join();
        ResetForTest();
        StartForPitch(5, 1, 100.0, 12);
        RuleForTest(PlayRules.JudgeFairBall, 101.0);
        Assert.AreEqual(PlayRules.ResultEndsLive, RuleForTest(PlayRules.JudgeOutOfPlayAward, 0, RunnerRules.Scored, 104.0));
        Assert.AreEqual(PlayRules.JudgeOutOfPlayAward, GetHistoryEntry(0, 0, PlayEvents.LogCode));
        Assert.AreEqual(12, GetHistoryEntry(0, 0, PlayEvents.LogPlayer));
    }

    // ---- Knock shots ----

    // A knock shot begins its own play: the play before is committed, the knock play takes only a
    // caught fly, a foul and a home run, and leaves the count and the bases as they were.
    [TsukimiTest]
    public void AKnockPlayCallsOnlyAndChangesNothing()
    {
        Mimic.Join();
        ResetForTest();
        _counts[CountStrikes] = 1;
        _batter = 12;
        _bases[0] = 11;
        StartForPitch(5, 1, 100.0, 12);
        RuleForTest(PlayRules.JudgeBall, 101.0);
        Assert.IsTrue(StartForKnock(110.0));
        Assert.AreEqual(1, GetCount(CountBalls), "the pitch's play was committed");
        Assert.IsTrue(IsLive());
        Assert.AreEqual(1, _play[PlayRules.Knock]);
        Assert.AreEqual(11, GetShownRunner(1), "the practice bases are shown as they are");
        Assert.AreEqual(PlayRules.ResultApplied, RuleForTest(PlayRules.JudgeFoul, 111.0));
        Assert.AreEqual(PlayRules.ResultApplied, RuleForTest(PlayRules.JudgeCatch, 112.0));
        Assert.AreEqual(PlayRules.RejectedNotAccepting, RuleForTest(PlayRules.JudgeBall, 112.5), "no pitch calls");
        Assert.AreEqual(PlayRules.RejectedNotAccepting, RuleForTest(PlayRules.JudgeOutOfPlayAward, 0, 2, 113.0), "no two-base award");
        Assert.AreEqual(PlayRules.ResultEndsLive, RuleForTest(PlayRules.JudgeOutOfPlayAward, 0, RunnerRules.Scored, 114.0), "a home run");
        Assert.IsTrue(PlayRules.IsHomeRunAward(PlayRules.JudgeOutOfPlayAward, PlayRules.ResultEndsLive, RunnerRules.Scored));
        Assert.IsFalse(PlayRules.IsHomeRunAward(PlayRules.JudgeOutOfPlayAward, PlayRules.RejectedNotAccepting, RunnerRules.Scored), "a refused award is none");
        Assert.IsFalse(StartForKnock(110.0), "the same shot again changes nothing");
        StartForPitch(5, 2, 120.0, 12);
        Assert.AreEqual(1, GetCount(CountBalls), "the knock play left the count");
        Assert.AreEqual(1, GetCount(CountStrikes), "a knock foul is no strike");
        Assert.AreEqual(0, GetCount(CountOuts));
        Assert.AreEqual(11, GetBase(1), "the knock play left the bases");
    }

    // Real instances report negative server times, and they wrap (int32 milliseconds:
    // 2147483.647 s, then -2147483.648 s): a knock shot then starts its play like any other.
    [TsukimiTest]
    public void KnocksStartAtNegativeServerTimesAndAcrossZero()
    {
        Mimic.Join();
        ResetForTest();
        Assert.IsTrue(StartForKnock(-2137381.0), "the first knock, at a negative time");
        Assert.IsTrue(IsLive());
        Assert.IsFalse(StartForKnock(-2137381.0), "the same shot again");
        Assert.IsTrue(StartForKnock(-0.5), "a later shot");
        Assert.IsTrue(StartForKnock(0.5), "past zero");
        Assert.IsFalse(StartForKnock(0.2), "an earlier shot");
    }

    [TsukimiTest]
    public void KnocksStartAcrossTheServerTimeWrap()
    {
        Mimic.Join();
        ResetForTest();
        Assert.IsTrue(StartForKnock(2147483.0));
        Assert.IsTrue(StartForKnock(-2147483.148), "1.148 s later, past the wrap");
        Assert.IsFalse(StartForKnock(2147483.2), "before the wrap: earlier");
        Assert.IsTrue(StartForPitch(5, 1, -2147482.0, 12), "a pitch after the wrapped knock");
        Assert.IsFalse(StartForPitch(5, 2, 2147483.3, 12), "a pitch before it");
    }

    // ---- Fielding ----

    [TsukimiTest]
    public void AFlyOutTakesTheBatterOffAndKeepsO()
    {
        Mimic.Join();
        ResetForTest();
        StartForPitch(5, 1, 100.0, 12);
        Assert.AreEqual(PlayRules.ResultApplied, RuleForTest(PlayRules.JudgeCatch, 101.0));
        StartForPitch(5, 2, 103.0, 12);
        Assert.AreEqual(0, GetBase(1) + GetBase(2) + GetBase(3));
        Assert.AreEqual(0, GetCount(CountOuts), "O unchanged");
    }

    // The required double play: A on first, B bats a ground ball, A forced out at second, B forced
    // out at first: bases empty, O still 0, and the next pitch is taken.
    [TsukimiTest]
    public void ADoublePlayClearsTheBasesAndLeavesOAtZero()
    {
        Mimic.Join();
        ResetForTest();
        _bases[0] = 11;
        StartForPitch(5, 1, 100.0, 12);
        Assert.AreEqual(PlayRules.ResultApplied, RuleForTest(PlayRules.JudgeFairBall, 101.0));
        int a = RunnerIdOf(11);
        int b = RunnerIdOf(12);
        Assert.IsTrue(RunnerRules.IsForced(_play, RunnerRules.FindById(_play, a)), "A is forced to second");
        Assert.AreEqual(PlayRules.ResultApplied, RuleForTest(PlayRules.JudgeForceOut, a, 2, 103.0), "OUT at second");
        Assert.AreEqual(PlayRules.ResultApplied, RuleForTest(PlayRules.JudgeForceOut, b, 1, 104.0), "OUT at first");
        Assert.AreEqual(0, GetShownRunner(1) + GetShownRunner(2) + GetShownRunner(3), "nobody on");
        Assert.AreEqual(0, PlayRules.Outs(_play, Base()), "the practice play counted no out (nothing ends at three)");
        Assert.IsTrue(StartForPitch(5, 2, 106.0, 14), "the next pitch is taken");
        Assert.AreEqual(0, GetBase(1) + GetBase(2) + GetBase(3));
        Assert.AreEqual(0, GetCount(CountOuts), "O stays 0");
    }

    [TsukimiTest]
    public void SafeAtSecondAndFirstMoveBothRunners()
    {
        Mimic.Join();
        ResetForTest();
        _bases[0] = 11;
        StartForPitch(5, 1, 100.0, 12);
        RuleForTest(PlayRules.JudgeFairBall, 101.0);
        int a = RunnerIdOf(11);
        int b = RunnerIdOf(12);
        Assert.AreEqual(PlayRules.ResultApplied, RuleForTest(PlayRules.JudgeForceSafe, a, 2, 103.0));
        Assert.AreEqual(PlayRules.ResultApplied, RuleForTest(PlayRules.JudgeForceSafe, b, 1, 104.0));
        StartForPitch(5, 2, 106.0, 14);
        Assert.AreEqual(12, GetBase(1));
        Assert.AreEqual(11, GetBase(2));
    }

    [TsukimiTest]
    public void ATagOutTakesTheRunnerOffAndATagSafeKeepsHim()
    {
        Mimic.Join();
        ResetForTest();
        _bases[0] = 11;
        _bases[1] = 13;
        StartForPitch(5, 1, 100.0, 12);
        RuleForTest(PlayRules.JudgeBall, 101.0);
        Assert.AreEqual(PlayRules.ResultApplied, RuleForTest(PlayRules.JudgeTagOut, RunnerIdOf(11), 0, 102.0), "a pickoff tag out");
        Assert.AreEqual(PlayRules.ResultApplied, RuleForTest(PlayRules.JudgeTagSafe, RunnerIdOf(13), 2, 102.5), "back to second, safe");
        StartForPitch(5, 2, 104.0, 12);
        Assert.AreEqual(0, GetBase(1), "the runner tagged out is off");
        Assert.AreEqual(13, GetBase(2));
        Assert.AreEqual(1, GetCount(CountBalls), "the count goes on");
        Assert.AreEqual(0, GetCount(CountOuts));
    }

    // ---- Virtual runners ----

    [TsukimiTest]
    public void AVirtualRunnerOnlyMakesTheForce()
    {
        Mimic.Join();
        ResetForTest();
        _bases[0] = MatchRules.VirtualRunner;
        _bases[1] = 13;
        StartForPitch(5, 1, 100.0, 12);
        RuleForTest(PlayRules.JudgeFairBall, 101.0);
        int c = RunnerIdOf(13);
        Assert.IsTrue(RunnerRules.IsForced(_play, RunnerRules.FindById(_play, c)), "13 on second is forced by the virtual runner on first");
        int b = RunnerIdOf(12);
        Assert.AreEqual(PlayRules.ResultApplied, RuleForTest(PlayRules.JudgeForceSafe, b, 1, 103.0), "the batter takes first: the virtual runner does not hold it");
        Assert.AreEqual(12, GetShownRunner(1), "a real runner on the base wins over the virtual one");
        Assert.AreEqual(PlayRules.ResultApplied, RuleForTest(PlayRules.JudgeForceOut, c, 3, 104.0), "a force out at third");
        Assert.AreEqual(0, PlayRules.FindViolation(_play, _playTimes, Base()), "a valid practice play");
        StartForPitch(5, 2, 106.0, 14);
        Assert.AreEqual(12, GetBase(1));
        Assert.AreEqual(0, GetBase(2));
    }

    [TsukimiTest]
    public void AVirtualRunnerStaysWhereItWasAndNeverAdvances()
    {
        Mimic.Join();
        ResetForTest();
        _bases[1] = MatchRules.VirtualRunner;
        StartForPitch(5, 1, 100.0, 12);
        RuleForTest(PlayRules.JudgeFairBall, 101.0);
        RuleForTest(PlayRules.JudgeForceSafe, RunnerIdOf(12), 1, 103.0);
        StartForPitch(5, 2, 106.0, 14);
        Assert.AreEqual(12, GetBase(1));
        Assert.AreEqual(MatchRules.VirtualRunner, GetBase(2), "the virtual runner was not moved");
    }

    // ---- The next pitch is never held back ----

    [TsukimiTest]
    public void TheNextPitchIsTakenWhileThePlayIsOpenAndItsLateEventsAreRefused()
    {
        Mimic.Join();
        ResetForTest();
        _bases[0] = 11;
        StartForPitch(5, 1, 100.0, 12);
        RuleForTest(PlayRules.JudgeFairBall, 101.0);
        int oldPlay = GetPlayId();
        int a = RunnerIdOf(11);
        // Nothing decided yet (the ball still in the field): the next pitch comes.
        Assert.IsTrue(StartForPitch(5, 2, 104.0, 14), "taken while the force plays are open");
        Assert.AreNotEqual(oldPlay, GetPlayId(), "its own play");
        Assert.AreEqual(11, GetBase(1), "the runner stays where the rules last put him; the open batter-runner is dropped");
        _seqForTest++;
        Assert.AreEqual(PlayRules.RejectedWrongPlay, ApplyRulingAt(oldPlay, 7, _seqForTest, 103.0, PlayRules.JudgeForceOut, a, 2, false, 104.5),
            "a late ruling of the earlier play never reaches the new one");
        Assert.AreEqual(11, GetBase(1));
        Assert.IsFalse(StartForPitch(5, 2, 104.0, 14), "the same pitch again starts nothing");
        Assert.IsFalse(StartForPitch(5, 1, 100.0, 12), "nor an older one");
        Assert.IsFalse(StartForPitch(0, 3, 108.0, 14), "a pitch without a lineage cannot be told apart");
    }

    [TsukimiTest]
    public void ACorrectionIsNeverUndoneByALateRuling()
    {
        Mimic.Join();
        ResetForTest();
        _bases[0] = 11;
        StartForPitch(5, 1, 100.0, 12);
        RuleForTest(PlayRules.JudgeFairBall, 101.0);
        int oldPlay = GetPlayId();
        int a = RunnerIdOf(11);
        Assert.AreEqual(Applied, ApplyEdit(MatchEditRules.OpSetRunner, 3, 11), "the umpire puts A on third");
        Assert.AreEqual(Applied, ApplyEdit(MatchEditRules.OpSetCount, MatchEditRules.CountOuts, 2));
        Assert.IsFalse(IsLive(), "the open play was closed by the correction");
        _seqForTest++;
        Assert.AreNotEqual(PlayRules.ResultApplied, ApplyRulingAt(oldPlay, 7, _seqForTest, 103.0, PlayRules.JudgeForceOut, a, 2, false, 104.5));
        Assert.AreEqual(11, GetBase(3), "the correction stands");
        Assert.AreEqual(0, GetBase(1), "one player on one base");
        Assert.AreEqual(2, GetShownOuts());
        Assert.AreEqual(Applied, ApplyEdit(MatchEditRules.OpSetRunner, 1, MatchRules.VirtualRunner));
        Assert.AreEqual(Applied, ApplyEdit(MatchEditRules.OpSetRunner, 2, MatchRules.VirtualRunner), "several virtual runners");
        Assert.AreEqual(RejectedInvalid, ApplyEdit(MatchEditRules.OpSetCount, MatchEditRules.CountBalls, 4));
    }

    [TsukimiTest]
    public void PracticeIsSyncedToEveryone()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetForTest();
        _bases[0] = 11;
        StartForPitch(5, 1, 100.0, 12);
        RuleForTest(PlayRules.JudgeBall, 101.0);
        Mimic.Deliver();
        VRCPlayerApi other = Mimic.Join();
        Mimic.Become(other);
        _activeForTest = true;
        Assert.IsTrue(IsLive(), "a late joiner sees the practice play");
        Assert.AreEqual(1, GetShownBalls());
        Assert.AreEqual(11, GetShownRunner(1));
        Assert.AreEqual(PlayIdBase + 1, GetPlayId(), "practice play ids never meet official ones");
    }

    // The practice profile is the play's own flag: an official play keeps every official rule.
    [TsukimiTest]
    public void OfficialPlaysKeepTheirRules()
    {
        int[] m = new int[MatchRules.Length];
        int[] counts = new int[3];
        int[] bases = new int[3];
        counts[CountStrikes] = 2;
        bases[0] = MatchRules.VirtualRunner;
        int[] p = PlayRules.NewPlay();
        double[] t = PlayRules.NewTimes();
        BeginPlay(p, t, m, counts, bases, 1, 12, 100.0);
        p[PlayRules.Practice] = 0;
        Assert.AreEqual(PlayRules.ResultApplied, PlayRules.Apply(p, t, m, PlayRules.JudgeCalledStrike, 0, 0, 7, 1, 101.0, false));
        Assert.AreEqual(1, p[PlayRules.PendingStrikeout], "official: the third strike waits for caught / not caught");
        Assert.AreEqual(PlayRules.ResultApplied, PlayRules.Apply(p, t, m, PlayRules.JudgeStrikeoutCaught, 0, 0, 7, 2, 102.0, false));
        Assert.AreEqual(1, PlayRules.Outs(p, m), "official: the out is counted");
        p[PlayRules.Practice] = 1;
        Assert.AreEqual(1, PlayRules.Outs(p, m), "the flag changes no value already counted");
    }

    [TsukimiTest]
    public void APracticePlayCarriesOnlyTheAiFieldersOfTheHomeTeam()
    {
        ResetForTest();
        int ss = RosterRules.RoleSlot(RosterRules.TeamHome, RosterRules.RoleSS);
        int cf = RosterRules.RoleSlot(RosterRules.TeamHome, RosterRules.RoleCF);
        _aiRoles[ss] = 3000000 + ss;
        _aiRoles[RosterRules.RoleSlot(RosterRules.TeamHome, RosterRules.RoleP)] = 77;
        _aiRoles[RosterRules.RoleSlot(RosterRules.TeamAway, RosterRules.RoleSS)] = 78;
        Assert.IsTrue(StartForPitch(21, 1, 100.0, 12));
        Assert.AreEqual(0, _play[PlayRules.SnapRoles + ss], "without a match nothing is written");
        WriteAiFielders(_play);
        Assert.AreEqual(3000000 + ss, _play[PlayRules.SnapRoles + ss]);
        Assert.AreEqual(0, _play[PlayRules.SnapRoles + cf], "a role a player fields stays empty in practice");
        Assert.AreEqual(0, _play[PlayRules.SnapRoles + RosterRules.RoleSlot(RosterRules.TeamHome, RosterRules.RoleP)], "never the P");
        Assert.AreEqual(0, _play[PlayRules.SnapRoles + RosterRules.RoleSlot(RosterRules.TeamAway, RosterRules.RoleSS)], "never the other team");
        Assert.AreEqual(0, PlayRules.FindViolation(_play, _playTimes, _m), "the play stays valid");
        Assert.IsTrue(PlayRules.IsDefensiveFielder(_play, _m, 3000000 + ss), "the AI actor fields");
        Assert.IsTrue(PlayRules.IsDefensiveFielder(_play, _m, 21), "and so does every player who neither bats nor runs");
        for (int i = 0; i < _aiRoles.Length; i++) _aiRoles[i] = 0;
    }

    // ---- Packed sync (issue #40, docs/development/match-state.md#packed-sync) ----

    // What one send of this Behaviour weighs by the simulation's estimate
    // (docs/development/clientsim-simulation.md: 4 B per Behaviour, each synced variable by its
    // type's width, an array 2 B and its elements), before the 1.1 factor.
    private int SentBytesForTest()
    {
        return 4 + 5 * 4 + 8 + 1 + 8 + (2 + _wireAt.Length * 2) + (2 + _wireShort.Length * 2) + (2 + _wireWideAt.Length * 2) + (2 + _wireWide.Length * 4)
            + (2 + _wireTimeAt.Length * 2) + (2 + _wireTime.Length * 4) + (2 + _wireFarAt.Length * 2) + (2 + _wireFar.Length * 8);
    }

    // The same estimate for the tables sent whole, as before issue #40.
    private int UnpackedBytesForTest()
    {
        return 4 + 5 * 4 + 8 + 1 + 6 * 2 + PackIntCapacity * 4 + PackTimeCapacity * 8;
    }

    private void KeepTablesForTest(int[] ints, double[] times)
    {
        System.Array.Copy(_counts, 0, ints, 0, 3);
        System.Array.Copy(_bases, 0, ints, WireBases, 3);
        System.Array.Copy(_play, 0, ints, WirePlay, _play.Length);
        System.Array.Copy(_previous, 0, ints, WirePrevious, _previous.Length);
        System.Array.Copy(_playTimes, 0, times, 0, _playTimes.Length);
        System.Array.Copy(_previousTimes, 0, times, PlayRules.TimesLength, _previousTimes.Length);
    }

    // How many elements differ from the kept ones: ints exactly, times by more than tolerance seconds.
    private int TableDifferencesForTest(int[] ints, double[] times, double tolerance)
    {
        int differences = 0;
        for (int i = 0; i < 3; i++) if (ints[i] != _counts[i]) differences++;
        for (int i = 0; i < 3; i++) if (ints[WireBases + i] != _bases[i]) differences++;
        for (int i = 0; i < _play.Length; i++) if (ints[WirePlay + i] != _play[i]) differences++;
        for (int i = 0; i < _previous.Length; i++) if (ints[WirePrevious + i] != _previous[i]) differences++;
        for (int i = 0; i < _playTimes.Length; i++) if (!(System.Math.Abs(times[i] - _playTimes[i]) <= tolerance)) differences++;
        for (int i = 0; i < _previousTimes.Length; i++) if (!(System.Math.Abs(times[PlayRules.TimesLength + i] - _previousTimes[i]) <= tolerance)) differences++;
        return differences;
    }

    // A practice count, a runner, the previous play's log and a live play with one ball, on a
    // real instance's negative server time.
    private void UsualPracticeForTest(double start)
    {
        ResetForTest();
        _counts[CountStrikes] = 1;
        _bases[0] = 1073741911;
        // The rulings go through the rules directly: only the tables are looked at, not the notices.
        StartForPitch(5, 1, start, 12);
        PlayRules.Apply(_play, _playTimes, Base(), PlayRules.JudgeCalledStrike, 0, 0, 7, 1, start + 1.25, false);
        StartForPitch(5, 2, start + 12.5, 12);
        PlayRules.Apply(_play, _playTimes, Base(), PlayRules.JudgeBall, 0, 0, 7, 1, start + 13.75, false);
        _revision++;
        RequestSerialization();
    }

    [TsukimiTest]
    public void AUsualPracticeStateIsSentWithoutItsZeros()
    {
        VRCPlayerApi owner = Mimic.Join();
        UsualPracticeForTest(-2137381.0);
        Mimic.Deliver();
        Assert.IsTrue(IsLive());
        Assert.AreEqual(1949, UnpackedBytesForTest(), "the tables sent whole, as before");
        Assert.AreEqual(259, SentBytesForTest(), "bytes of one send (a change here is a change of the sync size)");
    }

    // Owner packs, another client unpacks: the same count, bases, play and previous play (times
    // within 0.1 ms); a late joiner the same; what was received is sent again unchanged.
    [TsukimiTest(maxSteps: 4000000)]
    public void ThePackedStateReachesOthersAndLateJoinersAndIsSentAgainUnchanged()
    {
        int[] keptInts = new int[PackIntCapacity];
        double[] keptTimes = new double[PackTimeCapacity];
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        UsualPracticeForTest(-2137381.0);
        KeepTablesForTest(keptInts, keptTimes);
        Mimic.Deliver();
        Mimic.Become(other);
        _activeForTest = true;
        Assert.AreEqual(0, TableDifferencesForTest(keptInts, keptTimes, 0.0001), "another client");
        Assert.IsTrue(IsLive(), "the practice play is live on the other client");
        Assert.AreEqual(1, GetShownBalls());
        Assert.AreEqual(1073741911, GetShownRunner(1), "an id that does not fit 16 bits");
        Assert.AreEqual(-2137381.0 + 12.5, _playTimes[PlayRules.TimeStart], "the play's start is the base: exact");
        Assert.AreEqual(0, GetInvalidReceivedCount());
        VRCPlayerApi late = Mimic.Join();
        Mimic.Become(late);
        _activeForTest = true;
        Assert.AreEqual(0, TableDifferencesForTest(keptInts, keptTimes, 0.0001), "a late joiner");
        Assert.IsTrue(IsLive());
        Mimic.Become(other);
        KeepTablesForTest(keptInts, keptTimes);
        PackWire();
        for (int i = 0; i < _play.Length; i++) _play[i] = 77;
        for (int i = 0; i < _playTimes.Length; i++) _playTimes[i] = 7.0;
        for (int i = 0; i < _previous.Length; i++) _previous[i] = 77;
        for (int i = 0; i < _previousTimes.Length; i++) _previousTimes[i] = 7.0;
        Assert.IsTrue(UnpackWire());
        Assert.AreEqual(0, TableDifferencesForTest(keptInts, keptTimes, 0.0), "sent again: exactly what it held");
        // Lists that do not fit the tables: nothing of them is used.
        _wireAt[_wireAt.Length - 1] = (ushort)PackIntCapacity;
        OnDeserialization();
        Assert.AreEqual(1, GetInvalidReceivedCount());
        Assert.IsFalse(IsLive());
        Assert.AreEqual(0, GetShownRunner(1));
    }

    // Packing (the Owner, once per send) and unpacking (every other client, once per receive)
    // each stay below 0.5 ms (issue #40). Building the state is 0.72 ms of each limit.
    [CostLimit(milliseconds: 1.22)]
    [TsukimiTest]
    public void PackingAUsualPracticeStateIsCheap()
    {
        Mimic.Join();
        UsualPracticeForTest(-2137381.0);
        PackWire();
    }

    [CostLimit(milliseconds: 1.72)]
    [TsukimiTest]
    public void PackingAndUnpackingAUsualPracticeStateIsCheap()
    {
        Mimic.Join();
        UsualPracticeForTest(-2137381.0);
        PackWire();
        Assert.IsTrue(UnpackWire());
    }
}
