using Tsukimi;

// Calls follow applied rulings only, once per event id, by priority when many come at once, and
// each ruling is called from what it did when it was applied (its logged outcome).
public partial class UmpireCallBehaviour
{
    private const int TestPaWalk = PlayEvents.OutcomePaEnded | (PlayRules.PaWalk << PlayEvents.OutcomePaShift);

    [TsukimiTest]
    public void AppliedRulingsMakeTheirCalls()
    {
        Assert.AreEqual(CallBall, CallFor(PlayRules.JudgeBall, PlayRules.ResultApplied, 0));
        Assert.AreEqual(CallWalk, CallFor(PlayRules.JudgeBall, PlayRules.ResultApplied, TestPaWalk), "ball four");
        Assert.AreEqual(CallStrike, CallFor(PlayRules.JudgeCalledStrike, PlayRules.ResultApplied, 0));
        Assert.AreEqual(CallStrikeThree, CallFor(PlayRules.JudgeSwingingStrike, PlayRules.ResultApplied, PlayEvents.OutcomeStrikeoutPending));
        Assert.AreEqual(CallFoul, CallFor(PlayRules.JudgeFoul, PlayRules.ResultApplied, 0));
        Assert.AreEqual(CallOut, CallFor(PlayRules.JudgeTagOut, PlayRules.ResultApplied, 0));
        Assert.AreEqual(CallOut, CallFor(PlayRules.JudgeForceOut, PlayRules.ResultAppliedFromPending, 0));
        Assert.AreEqual(CallSafe, CallFor(PlayRules.JudgeForceSafe, PlayRules.ResultApplied, 0));
        Assert.AreEqual(CallHitByPitch, CallFor(PlayRules.JudgeHitByPitch, PlayRules.ResultEndsLive, 0));
        Assert.AreEqual(CallNone, CallFor(PlayRules.JudgeTagOut, PlayRules.RejectedContradiction, 0), "a refused ruling is no call");
        Assert.AreEqual(CallNone, CallFor(PlayRules.JudgeTagOut, PlayRules.ResultSuperseded, 0));
        Assert.AreEqual(CallNone, CallFor(PlayRules.JudgeBaseTouch, PlayRules.ResultApplied, 0), "a contact is never a call");
        Assert.AreEqual(CallNone, CallFor(PlayRules.JudgeRunnerAdvance, PlayRules.ResultApplied, 0));
        Assert.AreEqual(CallNone, CallFor(PlayRules.JudgeForceAdvance, PlayRules.ResultAppliedFromPending, 0), "no play on the forced runner: no call");
    }

    // ---- Rulings received together: each is called as it happened ----

    private readonly int[] _tp = new int[PlayRules.Length];
    private readonly double[] _tt = new double[PlayRules.TimesLength];
    private readonly int[] _tm = new int[MatchRules.Length];
    private int _tseq;

    private void NewPlayForTest()
    {
        NewPlayWithRunnerForTest(0);
    }

    private void NewPlayWithRunnerForTest(int runnerOnFirst)
    {
        int[] roles = new int[RosterRules.RoleTableLength];
        int[] batters = new int[RosterRules.OrderTableLength];
        for (int r = 0; r < 9; r++)
        {
            roles[RosterRules.RoleSlot(0, r)] = 11 + r; batters[RosterRules.OrderSlot(0, r)] = 11 + r;
            roles[RosterRules.RoleSlot(1, r)] = 21 + r; batters[RosterRules.OrderSlot(1, r)] = 21 + r;
        }
        int[] m = MatchRules.NewState();
        m[MatchRules.Revision] = 1;
        m[MatchRules.Phase] = MatchRules.PhaseInProgress;
        for (int i = 0; i < MatchRules.Length; i++) _tm[i] = m[i];
        _tm[MatchRules.Runners] = runnerOnFirst;
        PlayRules.TakeRoster(_tp, roles, batters);
        PlayRules.Begin(_tp, _tt, _tm, 1, 100.0, 1, 1, 9);
        _tseq = 0;
    }

    private void RuleForTest(int code, double time)
    {
        _tseq++;
        PlayRules.Apply(_tp, _tt, _tm, code, 0, 0, PlayEvents.SourceEngineBase + 1, _tseq, time, false);
    }

    // The calls of the log, oldest first, as FollowPlay reads them (code, result, outcome).
    private int LogCallForTest(int newestFirst)
    {
        int total = _tp[PlayRules.LogTotal];
        int entries = total < PlayEvents.MaxLog ? total : PlayEvents.MaxLog;
        if (newestFirst >= entries) return CallNone;
        int at = (_tp[PlayRules.LogNext] - 1 - newestFirst + PlayEvents.MaxLog * 2) % PlayEvents.MaxLog;
        int b = PlayRules.Log + at * PlayEvents.LogStride;
        return CallFor(_tp[b + PlayEvents.LogCode], _tp[b + PlayEvents.LogResult], _tp[b + PlayEvents.LogOutcome]);
    }

    [TsukimiTest]
    public void FourBallsReceivedTogetherAreBallBallBallBallFour()
    {
        NewPlayForTest();
        for (int i = 0; i < 4; i++) RuleForTest(PlayRules.JudgeBall, 101.0 + i);
        // The state now: a walk ended the plate appearance, the count is back to 0-0. Reading
        // that for every ruling made all four "ball four" before.
        Assert.AreEqual(CallBall, LogCallForTest(3), "first ball");
        Assert.AreEqual(CallBall, LogCallForTest(2));
        Assert.AreEqual(CallBall, LogCallForTest(1));
        Assert.AreEqual(CallWalk, LogCallForTest(0), "the fourth is ball four");
    }

    [TsukimiTest]
    public void ThreeStrikesReceivedTogetherAreStrikeStrikeStrikeThreeThenOut()
    {
        NewPlayForTest();
        RuleForTest(PlayRules.JudgeCalledStrike, 101.0);
        RuleForTest(PlayRules.JudgeSwingingStrike, 102.0);
        RuleForTest(PlayRules.JudgeCalledStrike, 103.0);
        RuleForTest(PlayRules.JudgeStrikeoutCaught, 103.2);
        // Now no third strike is open any more: the old reading called the third one STRIKE.
        Assert.AreEqual(CallStrike, LogCallForTest(3));
        Assert.AreEqual(CallStrike, LogCallForTest(2));
        Assert.AreEqual(CallStrikeThree, LogCallForTest(1), "the third strike as it was applied");
        Assert.AreEqual(CallOut, LogCallForTest(0), "the strikeout's out");
        _queueCount = 0;
        for (int e = 3; e >= 0; e--) Enqueue(LogCallForTest(e));
        Assert.AreEqual(3, GetQueuedCount(), "strike three carries the out of the same strikeout");
        Assert.AreEqual(CallStrike, Dequeue());
        Assert.AreEqual(CallStrike, Dequeue());
        Assert.AreEqual(CallStrikeThree, Dequeue(), "in the order they happened");
    }

    [TsukimiTest]
    public void AFoulThenItsDeadBallIsOneFoulCall()
    {
        NewPlayForTest();
        RuleForTest(PlayRules.JudgeFoul, 101.0);
        Assert.AreEqual(CallFoul, LogCallForTest(0));
        Assert.AreEqual(1, _tp[PlayRules.LogTotal], "the dead ball is a commit, not a logged ruling");
    }

    // The entries of the log from the given one on, oldest first, as FollowPlay takes them: the calls
    // they make go to the queue, and how many were taken is returned.
    private int TakeLogForTest(int fromTotal)
    {
        int taken = 0;
        for (int n = fromTotal; n < _tp[PlayRules.LogTotal]; n++)
        {
            int b = PlayRules.Log + (n % PlayEvents.MaxLog) * PlayEvents.LogStride;
            if (!TakeRuling(1, _tp[b + PlayEvents.LogSource], _tp[b + PlayEvents.LogSeq], _tp[b + PlayEvents.LogResult])) continue;
            taken++;
            Enqueue(CallFor(_tp[b + PlayEvents.LogCode], _tp[b + PlayEvents.LogResult], _tp[b + PlayEvents.LogOutcome]));
        }
        return taken;
    }

    private int RunnerForTest(int fromBase)
    {
        return _tp[RunnerRules.At(RunnerRules.FindActiveOnBase(_tp, fromBase), RunnerRules.Id)];
    }

    private int SafeForTest(int runnerId, int target, double time)
    {
        _tseq++;
        return PlayRules.Apply(_tp, _tt, _tm, PlayRules.JudgeForceSafe, runnerId, target, PlayEvents.SourceEngineBase + 1, _tseq, time, false);
    }

    // #116: the batter reaches first before the runner ahead has left it.
    [TsukimiTest]
    public void ARulingThatWaitedIsCalledOnceWhenItIsApplied()
    {
        NewPlayWithRunnerForTest(15);
        RuleForTest(PlayRules.JudgeFairBall, 101.0);
        int batter = RunnerForTest(0);
        int lead = RunnerForTest(1);
        TakeLogForTest(0);
        _queueCount = 0;
        int total = _tp[PlayRules.LogTotal];
        Assert.AreEqual(PlayRules.ResultStashed, SafeForTest(batter, 1, 102.0));
        Assert.AreEqual(0, TakeLogForTest(total), "it waits: nothing is said");
        Assert.AreEqual(0, GetQueuedCount());
        total = _tp[PlayRules.LogTotal];
        Assert.AreEqual(PlayRules.ResultApplied, SafeForTest(lead, 2, 102.0));
        Assert.AreEqual(2, TakeLogForTest(total), "the runner ahead and the one that waited");
        Assert.AreEqual(2, GetQueuedCount());
        Assert.AreEqual(CallSafe, Dequeue());
        Assert.AreEqual(CallSafe, Dequeue());
        Assert.AreEqual(0, TakeLogForTest(0), "read again: each is known, the waiting entry still says nothing");
    }

    [TsukimiTest]
    public void AnEventIsCalledOnceAndAFullQueueKeepsTheImportantCalls()
    {
        Assert.IsFalse(Seen(3, 2000001, 5));
        Remember(3, 2000001, 5);
        Assert.IsTrue(Seen(3, 2000001, 5), "the same event id again");
        Assert.IsFalse(Seen(4, 2000001, 5), "another play");
        _queueCount = 0;
        Enqueue(CallStrikeThree);
        Enqueue(CallOut);
        Assert.AreEqual(1, GetQueuedCount(), "strike three says the strikeout's out");
        Enqueue(CallPlay);
        Enqueue(CallBall);
        Enqueue(CallFoul);
        Assert.AreEqual(4, GetQueuedCount());
        Enqueue(CallSafe);
        Assert.AreEqual(4, GetQueuedCount(), "bounded");
        Assert.AreEqual(CallStrikeThree, Dequeue(), "in order");
        Assert.AreEqual(CallBall, Dequeue(), "the lowest priority (Play) gave way");
        Assert.AreEqual(CallFoul, Dequeue());
        Assert.AreEqual(CallSafe, Dequeue());
        Assert.AreEqual(CallNone, Dequeue());
    }

    // Calls never overlap: the next waits for the spacing and for the clip just played.
    [TsukimiTest]
    public void TheNextCallWaitsForTheClipToEnd()
    {
        callSpacingSeconds = 0.7f;
        _lastCallLength = 0f;
        Assert.AreEqual(0.7f, CallGap(), "no clip: the spacing");
        _lastCallLength = ClipSeconds(1.41f, 1f);
        Assert.AreEqual(1.41f, CallGap(), "a 1.41 s clip is heard to its end");
        Assert.AreEqual(0.705f, ClipSeconds(1.41f, 2f), "a raised pitch plays shorter");
        Assert.AreEqual(0f, ClipSeconds(0f, 1f));
    }

    // Practice: a strikeout is STRIKE THREE, then OUT (the official call folds the OUT into it).
    [TsukimiTest]
    public void APracticeStrikeoutCallsStrikeThreeThenOut()
    {
        while (Dequeue() != CallNone) { }
        Enqueue(CallStrikeThree);
        Enqueue(CallOut);
        Assert.AreEqual(1, GetQueuedCount(), "official: one call says it");
        EnqueueOutAfterStrikeThree();
        Assert.AreEqual(CallStrikeThree, Dequeue());
        Assert.AreEqual(CallOut, Dequeue(), "then OUT");
    }

    // ---- Following the controller: a log is read only when it holds something new (issue #66) ----

    private readonly int[] _th = new int[MatchControllerBehaviour.MaxHistoryPlays * MatchControllerBehaviour.HistoryStride];
    private readonly double[] _thTimes = new double[MatchControllerBehaviour.MaxHistoryPlays * PlayEvents.MaxLog];

    private PracticeGameStateBehaviour testPractice;

    // The controller after a notice: the play _tp live or not, the committed play of _th and the context fields
    // (MatchControllerBehaviour.RefreshContext), of the match or of practice. The calls stay in the queue, to be
    // read there.
    private void NoticeForTest(bool live) { NoticeForTest(false, live); }

    private void NoticeForTest(bool practicePlay, bool live)
    {
        crowd = null;
        movies = null;
        callEffect = null;
        presentation = null;
        _playing = true;
        _tm[MatchRules.FieldMode] = practicePlay ? MatchRules.FieldPractice : MatchRules.FieldMatch;
        match.SetProgramVariable("_match", _tm);
        match.SetProgramVariable("_baseMatch", _tm);
        match.SetProgramVariable("_stateKnown", true);
        match.SetProgramVariable("_recovering", false);
        match.SetProgramVariable("_playConsistent", live && !practicePlay);
        if (practicePlay)
        {
            _tp[PlayRules.Practice] = 1;
            _tp[PlayRules.Live] = live ? 1 : 0;
            match.practice = testPractice;
            testPractice.match = match;
            testPractice.SetProgramVariable("_play", _tp);
            testPractice.SetProgramVariable("_playTimes", _tt);
            testPractice.SetProgramVariable("_previous", _th);
            testPractice.SetProgramVariable("_previousTimes", _thTimes);
        }
        else
        {
            match.SetProgramVariable("_play", _tp);
            match.SetProgramVariable("_playTimes", _tt);
            match.SetProgramVariable("_history", _th);
            match.SetProgramVariable("_historyTimes", _thTimes);
            match.SetProgramVariable("_historyCount", _th[MatchControllerBehaviour.HistoryPlayId] > 0 ? 1 : 0);
        }
        match.adjReady = true;
        match.adjPractice = practicePlay;
        match.adjLive = live;
        match.adjPlayId = live ? _tp[PlayRules.PlayId] : 0;
        match.adjPlayStart = live ? _tt[PlayRules.TimeStart] : 0.0;
        match.adjLastPlayId = _th[MatchControllerBehaviour.HistoryPlayId];
        match.adjLogTotal = live ? _tp[PlayRules.LogTotal] : 0;
        match.adjLogNewest = PlayEvents.NewestKey(_tp, PlayRules.Log, _tp[PlayRules.LogNext], match.adjLogTotal);
        match.adjLastLogTotal = _th[MatchControllerBehaviour.HistoryLogTotal];
        match.adjLastLogNewest = PlayEvents.NewestKey(_th, MatchControllerBehaviour.HistoryHeader, _th[MatchControllerBehaviour.HistoryLogNext], match.adjLastLogTotal);
    }

    // The live play is over: its log moves into the history (MatchControllerBehaviour.ArchivePlay).
    private void CommitForTest(int reason)
    {
        _th[MatchControllerBehaviour.HistoryPlayId] = _tp[PlayRules.PlayId];
        _th[MatchControllerBehaviour.HistoryEndReason] = reason;
        _th[MatchControllerBehaviour.HistoryLogTotal] = _tp[PlayRules.LogTotal];
        _th[MatchControllerBehaviour.HistoryLogNext] = _tp[PlayRules.LogNext];
        for (int i = 0; i < PlayEvents.MaxLog * PlayEvents.LogStride; i++) _th[MatchControllerBehaviour.HistoryHeader + i] = _tp[PlayRules.Log + i];
        for (int i = 0; i < PlayEvents.MaxLog; i++) _thTimes[i] = _tt[PlayRules.TimeLog + i];
        _tm[MatchRules.LastCommittedPlayId] = _tp[PlayRules.PlayId];
    }

    // The play after the committed one.
    private void NextPlayForTest(int playId, double start)
    {
        int[] roles = new int[RosterRules.RoleTableLength];
        int[] batters = new int[RosterRules.OrderTableLength];
        for (int i = 0; i < roles.Length; i++) roles[i] = _tp[PlayRules.SnapRoles + i];
        for (int i = 0; i < batters.Length; i++) batters[i] = _tp[PlayRules.SnapBatters + i];
        PlayRules.TakeRoster(_tp, roles, batters);
        PlayRules.Begin(_tp, _tt, _tm, playId, start, 1, 1, 9);
    }

    [TsukimiTest(maxSteps: 4000000)]
    public void EachRulingOfALivePlayIsCalledOnceAsItComes()
    {
        NewPlayForTest();
        RuleForTest(PlayRules.JudgeBall, 101.0);
        NoticeForTest(true);
        Follow(101.5);
        Assert.AreEqual(CallNone, Dequeue(), "the first look only remembers what is there");
        RuleForTest(PlayRules.JudgeCalledStrike, 102.0);
        NoticeForTest(true);
        Follow(102.5);
        Assert.AreEqual(CallStrike, Dequeue());
        Assert.AreEqual(CallNone, Dequeue(), "the ball before it is not called again");
        RuleForTest(PlayRules.JudgeBall, 103.0);
        RuleForTest(PlayRules.JudgeFoul, 103.1);
        NoticeForTest(true);
        Follow(103.5);
        Assert.AreEqual(CallBall, Dequeue(), "two at once, in their order");
        Assert.AreEqual(CallFoul, Dequeue());
        Assert.AreEqual(CallNone, Dequeue());
        Assert.AreEqual(4, _seenNext, "every ruling was read once");
    }

    [TsukimiTest(maxSteps: 4000000)]
    public void ANoticeWithoutARulingReadsNoLog()
    {
        NewPlayForTest();
        RuleForTest(PlayRules.JudgeBall, 101.0);
        NoticeForTest(true);
        Follow(101.5);
        Assert.AreEqual(1, _seenNext);
        // A ruling the context does not know of yet (its own notice has not come): the log is not opened for it.
        RuleForTest(PlayRules.JudgeCalledStrike, 102.0);
        Follow(102.1);
        Assert.AreEqual(1, _seenNext, "not read");
        Assert.AreEqual(CallNone, Dequeue());
        NoticeForTest(true);
        Follow(102.2);
        Assert.AreEqual(2, _seenNext);
        Assert.AreEqual(CallStrike, Dequeue(), "its notice calls it");
    }

    [TsukimiTest(maxSteps: 4000000)]
    public void TheLastRulingsOfAPlayAreCalledAfterItsCommitThenTime()
    {
        NewPlayForTest();
        RuleForTest(PlayRules.JudgeBall, 101.0);
        NoticeForTest(true);
        Follow(101.5);
        // The last ruling and the commit reach this client together.
        RuleForTest(PlayRules.JudgeCatch, 102.0);
        CommitForTest(PlayRules.DeadTime);
        NoticeForTest(false);
        Follow(102.2);
        Assert.AreEqual(CallOut, Dequeue());
        Assert.AreEqual(CallTime, Dequeue());
        Assert.AreEqual(CallNone, Dequeue(), "the ball was called while the play was live");
        NextPlayForTest(2, 110.0);
        NoticeForTest(true);
        Follow(110.1);
        Assert.AreEqual(CallPlay, Dequeue(), "the next play");
        Assert.AreEqual(CallNone, Dequeue(), "nothing of the play before");
    }

    // The first play of a match is PLAY BALL, the ones after a Time are PLAY; the next match starts again.
    [TsukimiTest(maxSteps: 4000000)]
    public void TheFirstPlayOfAMatchIsPlayBall()
    {
        NewPlayForTest();
        _tm[MatchRules.Phase] = MatchRules.PhaseNotStarted;
        NoticeForTest(false);
        match.adjMatchSerial = 3;
        Follow(99.0);
        Assert.AreEqual(CallNone, Dequeue(), "before the match");
        _tm[MatchRules.Phase] = MatchRules.PhaseInProgress;
        NoticeForTest(true);
        Follow(100.1);
        Assert.AreEqual(CallPlayBall, Dequeue());
        Assert.AreEqual(CallNone, Dequeue(), "not PLAY as well");
        CommitForTest(PlayRules.DeadTime);
        NoticeForTest(false);
        Follow(105.0);
        Assert.AreEqual(CallTime, Dequeue());
        NextPlayForTest(2, 110.0);
        NoticeForTest(true);
        Follow(110.1);
        Assert.AreEqual(CallPlay, Dequeue(), "play resumes");
        CommitForTest(PlayRules.DeadTime);
        NoticeForTest(false);
        Follow(115.0);
        Assert.AreEqual(CallTime, Dequeue());
        match.adjMatchSerial = 4;
        NextPlayForTest(3, 120.0);
        NoticeForTest(true);
        Follow(120.1);
        Assert.AreEqual(CallPlayBall, Dequeue(), "the next match");
    }

    // Practice: the same through the practice state; its plays begin without a PLAY call.
    [TsukimiTest(maxSteps: 4000000)]
    public void APracticePlayIsFollowedThroughThePracticeState()
    {
        NewPlayForTest();
        RuleForTest(PlayRules.JudgeCalledStrike, 101.0);
        NoticeForTest(true, true);
        Follow(101.5);
        Assert.AreEqual(1, _seenNext, "the first look remembers the strike");
        RuleForTest(PlayRules.JudgeSwingingStrike, 102.0);
        NoticeForTest(true, true);
        Follow(102.1);
        Assert.AreEqual(CallStrike, Dequeue());
        Assert.AreEqual(CallNone, Dequeue());
        // The next pitch: the ball ruled at the end of the play before comes with it.
        RuleForTest(PlayRules.JudgeBall, 103.0);
        CommitForTest(PlayRules.DeadNone);
        NextPlayForTest(2, 110.0);
        NoticeForTest(true, true);
        Follow(103.5);
        Assert.AreEqual(CallBall, Dequeue(), "from the play before");
        Assert.AreEqual(CallNone, Dequeue(), "no PLAY call in practice");
        Follow(103.6);
        Assert.AreEqual(CallNone, Dequeue());
        Assert.AreEqual(3, _seenNext, "every ruling was read once");
    }

    // The mode changes between two plays: the other mode's plays are looked at like new ones.
    [TsukimiTest(maxSteps: 4000000)]
    public void AModeChangeStartsTheLookOver()
    {
        NewPlayForTest();
        RuleForTest(PlayRules.JudgeBall, 101.0);
        NoticeForTest(true, true);
        Follow(101.5);
        Assert.AreEqual(1, _seenNext);
        // A match play that happens to look the same from outside: its ruling was never seen.
        _tp[PlayRules.Practice] = 0;
        _tp[PlayRules.Log + PlayEvents.LogSeq] = 1 + 512;
        NoticeForTest(true);
        Follow(101.6);
        Assert.AreEqual(CallBall, Dequeue(), "called for the match play");
        Assert.AreEqual(2, _seenNext);
    }

    // The Owner left and another one goes on from an older state: as many rulings, but not the same ones.
    [TsukimiTest(maxSteps: 4000000)]
    public void AnotherOwnersLogOfTheSameLengthIsReadAgain()
    {
        NewPlayForTest();
        RuleForTest(PlayRules.JudgeBall, 101.0);
        NoticeForTest(true);
        Follow(101.5);
        RuleForTest(PlayRules.JudgeBall, 102.0);
        NoticeForTest(true);
        Follow(102.1);
        Assert.AreEqual(CallBall, Dequeue());
        int newest = PlayRules.Log + PlayEvents.LogStride;
        _tp[newest + PlayEvents.LogSource] = PlayEvents.SourceEngineBase + 2;
        _tp[newest + PlayEvents.LogCode] = PlayRules.JudgeCalledStrike;
        _tt[PlayRules.TimeLog + 1] = 103.0;
        NoticeForTest(true);
        Follow(103.1);
        Assert.AreEqual(CallStrike, Dequeue(), "the other Owner's ruling");
        Assert.AreEqual(CallNone, Dequeue(), "the first ball both have is not called again");
    }

    [TsukimiTest]
    public void OnlyTheEntriesSinceTheLastLookAreFresh()
    {
        int[] entries = new int[PlayEvents.MaxLog * PlayEvents.LogStride];
        for (int e = 0; e < PlayEvents.MaxLog; e++)
        {
            entries[e * PlayEvents.LogStride + PlayEvents.LogSource] = PlayEvents.SourceEngineBase + 1;
            entries[e * PlayEvents.LogStride + PlayEvents.LogSeq] = 40 - e;
        }
        int seen = PlayEvents.EventKey(PlayEvents.SourceEngineBase + 1, 38);
        Assert.AreEqual(2, FreshEntries(entries, 12, 40, 38, seen), "two since the last look");
        Assert.AreEqual(12, FreshEntries(entries, 12, 40, 0, 0), "never looked at: all that are kept");
        Assert.AreEqual(12, FreshEntries(entries, 12, 40, 38, seen + 1), "not the log that was read: all of it again");
        Assert.AreEqual(12, FreshEntries(entries, 12, 40, 41, seen), "shorter than before: another log");
        Assert.AreEqual(12, FreshEntries(entries, 12, 40, 20, seen), "more came than are kept");
        Assert.AreEqual(3, FreshEntries(entries, 3, 3, 0, 0));
        Assert.IsTrue(PlayEvents.EventKey(PlayEvents.SourceMax - 1, 511) > 0, "the largest source still fits");
    }

    // ---- Call effects: which calls, and over whom ----

    [TsukimiTest]
    public void OutsAndSafesHaveTheirEffect()
    {
        int paStrikeout = PlayEvents.OutcomePaEnded | (PlayRules.PaStrikeout << PlayEvents.OutcomePaShift);
        Assert.AreEqual(UmpireCallEffectBehaviour.KindOut, EffectFor(CallOut, 0));
        Assert.AreEqual(UmpireCallEffectBehaviour.KindSafe, EffectFor(CallSafe, 0));
        Assert.AreEqual(UmpireCallEffectBehaviour.KindOut, EffectFor(CallStrikeThree, paStrikeout), "a strikeout that ended the plate appearance is the batter's out");
        Assert.AreEqual(UmpireCallEffectBehaviour.KindNone, EffectFor(CallStrikeThree, PlayEvents.OutcomeStrikeoutPending), "an open third strike is no out yet");
        Assert.AreEqual(UmpireCallEffectBehaviour.KindNone, EffectFor(CallStrike, 0));
        Assert.AreEqual(UmpireCallEffectBehaviour.KindNone, EffectFor(CallWalk, 0));
        Assert.AreEqual(UmpireCallEffectBehaviour.KindNone, EffectFor(CallFoul, 0));
    }

    private int LogFieldForTest(int newestFirst, int field)
    {
        int at = (_tp[PlayRules.LogNext] - 1 - newestFirst + PlayEvents.MaxLog * 2) % PlayEvents.MaxLog;
        return _tp[PlayRules.Log + at * PlayEvents.LogStride + field];
    }

    [TsukimiTest]
    public void AStrikeoutIsLoggedOverTheBatterWhoStruckOut()
    {
        NewPlayForTest();
        int batter = PlayRules.PaBatter(_tp, _tm);
        Assert.IsTrue(batter > 0, "a batter is up");
        for (int i = 0; i < 3; i++) RuleForTest(PlayRules.JudgeSwingingStrike, 101.0 + i);
        RuleForTest(PlayRules.JudgeStrikeoutCaught, 104.0);
        Assert.AreEqual(CallOut, LogCallForTest(0), "the caught third strike is the out");
        Assert.AreEqual(batter, LogFieldForTest(0, PlayEvents.LogPlayer), "logged over the batter who struck out");
        Assert.AreNotEqual(batter, PlayRules.PaBatter(_tp, _tm), "the next batter is already up: reading the batter now would show it over them");
        Assert.AreEqual(batter, LogFieldForTest(1, PlayEvents.LogPlayer), "pitches are about the batter too");
    }

    // The FAIR a home run rules first ends the plate appearance: the award is still about who hit it.
    [TsukimiTest]
    public void AHomeRunIsLoggedOverTheBatterWhoHitIt()
    {
        NewPlayForTest();
        int batter = PlayRules.PaBatter(_tp, _tm);
        Assert.IsTrue(batter > 0, "a batter is up");
        RuleForTest(PlayRules.JudgeFairBall, 101.0);
        Assert.AreNotEqual(batter, PlayRules.PaBatter(_tp, _tm), "the next batter is already up");
        _tseq++;
        Assert.AreEqual(PlayRules.ResultEndsLive, PlayRules.Apply(_tp, _tt, _tm, PlayRules.JudgeOutOfPlayAward, 0, RunnerRules.Scored, PlayEvents.SourceEngineBase + 1, _tseq, 105.0, false));
        Assert.AreEqual(PlayRules.JudgeOutOfPlayAward, LogFieldForTest(0, PlayEvents.LogCode));
        Assert.AreEqual(batter, LogFieldForTest(0, PlayEvents.LogPlayer), "the award is about the batter who hit it");
        Assert.AreEqual(batter, LogFieldForTest(1, PlayEvents.LogPlayer), "and so is its FAIR");
    }

    [TsukimiTest]
    public void ARunnerRulingNamesTheRunnersPlayer()
    {
        NewPlayForTest();
        int slot = RunnerRules.Add(_tp, 42, 0, 1);
        int runnerId = _tp[RunnerRules.At(slot, RunnerRules.Id)];
        Assert.AreEqual(42, PlayRules.RulingPlayer(_tp, _tm, runnerId));
        int virtualSlot = RunnerRules.Add(_tp, -1, 0, 2);
        Assert.AreEqual(0, PlayRules.RulingPlayer(_tp, _tm, _tp[RunnerRules.At(virtualSlot, RunnerRules.Id)]), "a virtual runner is no player");
        Assert.AreEqual(0, PlayRules.RulingPlayer(_tp, _tm, 999), "an unknown runner is no player");
    }
}
