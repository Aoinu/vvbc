using Tsukimi;
using VRC.SDKBase;

public partial class UmpireConsoleBehaviour
{
    private void ResetQueueForTest()
    {
        _sendForTest = true;
        _answerAtOnceForTest = false;
        _qHead = 0;
        _qCount = 0;
        _outstanding = 0;
        _answeredRevision = 0;
        _lastRejection = 0;
    }

    // Fast presses wait in the queue and go one at a time, each on the revision of the last answer.
    [TsukimiTest]
    public void PressesGoOneAtATimeAndNoneIsLost()
    {
        Mimic.Join();
        ResetQueueForTest();
        Assert.IsTrue(Queue(MatchEditRules.OpAddRuns, 0, 1, 1));
        Assert.IsTrue(Queue(MatchEditRules.OpAddRuns, 0, 1, 1));
        Assert.IsTrue(Queue(MatchEditRules.OpAddRuns, 0, 1, 1));
        Assert.AreEqual(1, GetSentCount(), "one request on its way");
        Assert.AreEqual(2, GetQueuedCount(), "the others wait");
        int first = GetOutstandingSequence();
        Assert.IsTrue(first > 0);
        AcceptAnswer(MatchControllerBehaviour.Applied, 7);
        Assert.AreEqual(7, BaseRevision(), "the next is based on the revision the answer produced, before the state arrived");
        Assert.AreEqual(2, GetSentCount());
        Assert.AreNotEqual(first, GetOutstandingSequence());
        AcceptAnswer(MatchControllerBehaviour.RejectedStale, 7);
        Assert.AreEqual(MatchControllerBehaviour.RejectedStale, GetLastRejection(), "a refusal is shown");
        Assert.AreEqual(3, GetSentCount(), "and the queue goes on");
        AcceptAnswer(MatchControllerBehaviour.Applied, 8);
        Assert.AreEqual(0, GetLastRejection());
        Assert.AreEqual(0, GetOutstandingSequence());
        Assert.AreEqual(0, GetQueuedCount());
    }

    // On the Owner's own client the answer comes inside the send: every press still goes through
    // at once, none waits for the timeout.
    [TsukimiTest]
    public void AnswersInsideTheSendDrainTheQueue()
    {
        Mimic.Join();
        ResetQueueForTest();
        _answerAtOnceForTest = true;
        Assert.IsTrue(Queue(MatchEditRules.OpAddRuns, 0, 1, 1));
        Assert.IsTrue(Queue(MatchEditRules.OpAddRuns, 0, 1, 1));
        Assert.IsTrue(Queue(MatchEditRules.OpAddRuns, 0, 1, 1));
        Assert.AreEqual(3, GetSentCount(), "all sent");
        Assert.AreEqual(0, GetOutstandingSequence(), "nothing left waiting for an answer");
        Assert.AreEqual(0, GetQueuedCount());
        Assert.AreEqual(0, GetLastRejection());
    }

    [TsukimiTest]
    public void AFullQueueRefusesMorePresses()
    {
        Mimic.Join();
        ResetQueueForTest();
        for (int i = 0; i < 9; i++) Assert.IsTrue(Queue(MatchEditRules.OpAddStat, 0, 0, 1), "one sent and eight waiting");
        Assert.IsFalse(Queue(MatchEditRules.OpAddStat, 0, 0, 1));
        Assert.AreEqual(8, GetQueuedCount());
    }

    // The menu page hidden: nothing is drawn, but the queue and the answers go on as before;
    // showing the page draws once.
    [TsukimiTest]
    public void AHiddenPageDrawsNothingButKeepsSending()
    {
        Mimic.Join();
        ResetQueueForTest();
        _OnPageHidden();
        int draws = GetDrawCount();
        Assert.IsTrue(Queue(MatchEditRules.OpAddRuns, 0, 1, 1));
        Assert.IsTrue(Queue(MatchEditRules.OpAddRuns, 0, 1, 1));
        _OnMatchChanged();
        _OnRosterChanged();
        _OnAuthorityChanged();
        Assert.AreEqual(draws, GetDrawCount(), "hidden: no drawing");
        AcceptAnswer(MatchControllerBehaviour.Applied, 3);
        Assert.AreEqual(2, GetSentCount(), "the queue went on while hidden");
        AcceptAnswer(MatchControllerBehaviour.Applied, 4);
        Assert.AreEqual(0, GetQueuedCount());
        Assert.AreEqual(4, BaseRevision());
        _OnPageShown();
        Assert.IsTrue(IsVisible());
        Assert.AreEqual(draws + 1, GetDrawCount(), "shown: drawn once with the current state");
    }

    // The listeners' changes are drawn together on the next frame; a press draws at once and
    // leaves nothing for that frame.
    [TsukimiTest]
    public void ChangesOfOneFrameAreDrawnOnce()
    {
        Mimic.Join();
        ResetQueueForTest();
        _OnPageShown();
        int draws = GetDrawCount();
        _OnMatchChanged();
        _OnEventLogChanged();
        _OnRosterChanged();
        _OnAuthorityChanged();
        Assert.AreEqual(draws, GetDrawCount(), "nothing is drawn inside the events");
        _Redraw();
        Assert.AreEqual(draws + 1, GetDrawCount(), "one draw for all of them");
        _Redraw();
        Assert.AreEqual(draws + 1, GetDrawCount(), "nothing left to draw");
        // Only the log changed: no full draw.
        _OnEventLogChanged();
        _Redraw();
        Assert.AreEqual(draws + 1, GetDrawCount(), "the log alone is not a full draw");
        // A draw made at once (a press, the page shown) leaves the frame's request nothing.
        _OnMatchChanged();
        _OnPageShown();
        Assert.AreEqual(draws + 2, GetDrawCount());
        _Redraw();
        Assert.AreEqual(draws + 2, GetDrawCount());
    }

    // The end of the match, and a new one, are asked first; the question asks once and goes away
    // when it cannot be answered any more.
    [TsukimiTest]
    public void TheEndOfTheMatchIsAskedFirst()
    {
        Mimic.Join();
        ResetQueueForTest();
        ConfirmMatch();
        Assert.AreEqual(0, GetSentCount(), "nothing was asked");
        Queue(MatchEditRules.OpAddRuns, 0, 1, 1);
        AskMatch(true);
        Assert.AreEqual(0, GetQueuedCount(), "asking sends nothing");
        KeepAsking(true, true);
        Assert.IsTrue(_asking);
        ConfirmMatch();
        Assert.AreEqual(1, GetQueuedCount());
        Assert.AreEqual(MatchEditRules.OpEndMatch, _qOp[_qHead]);
        ConfirmMatch();
        Assert.AreEqual(1, GetQueuedCount(), "answered once");
        AcceptAnswer(MatchControllerBehaviour.Applied, 3);
        AskMatch(false);
        ConfirmMatch();
        Assert.AreEqual(MatchEditRules.OpResetMatch, _qOp[_qHead], "no match in progress: a new one");
        AskMatch(true);
        KeepAsking(true, false);
        Assert.IsFalse(_asking, "the match ended meanwhile");
        AskMatch(true);
        KeepAsking(false, true);
        Assert.IsFalse(_asking, "PLAY, or another umpire");
        AskMatch(true);
        Press(ActCancelMatch, 0);
        Assert.IsFalse(_asking);
        AskMatch(true);
        _OnPageHidden();
        Assert.IsFalse(_asking, "the page left");
    }

    [TsukimiTest]
    public void LabelsAndTimes()
    {
        Assert.AreEqual("Syncing…", ClaimLabel(), "no authority yet");
        Assert.AreEqual("Syncing…", UmpireText());
        Assert.IsTrue(LampLit(2, 1));
        Assert.IsFalse(LampLit(2, 2));
        Assert.AreEqual("Tag", KindLabel(PlayEventLogSyncBehaviour.KindTag));
        Assert.AreEqual("Homer", KindLabel(PlayEventLogSyncBehaviour.KindHomeRun));
        Assert.AreEqual("2B", BaseLabel(2));
        Assert.AreEqual("Home", BaseLabel(0));
        Assert.AreEqual("12.50", TimeLabel(3612.5));
        Assert.AreEqual("0.00", TimeLabel(0.0), "zero is a time like any other");
        Assert.AreEqual("", RejectionText(0));
        Assert.AreEqual("No batter. Register players first", RejectionText(MatchControllerBehaviour.RejectedNoBatter), "a refused PLAY says why");
        Assert.AreEqual("Could not change it (-99)", RejectionText(-99));
    }

    // The current inning's column is the wide one; past 12 the last column; not ready the first.
    [TsukimiTest]
    public void CurrentInningColumnIsWideAndTheOthersShareTheRest()
    {
        Assert.AreEqual(0, CurrentColumn(false, 5), "not ready");
        Assert.AreEqual(0, CurrentColumn(true, 0));
        Assert.AreEqual(4, CurrentColumn(true, 5));
        Assert.AreEqual(Innings - 1, CurrentColumn(true, Innings + 3), "past 12");
        Assert.AreEqual(9, ShownColumns(false, 11), "not ready: nine");
        Assert.AreEqual(9, ShownColumns(true, 7), "a shorter game still nine");
        Assert.AreEqual(9, ShownColumns(true, 9));
        Assert.AreEqual(10, ShownColumns(true, 10), "the tenth inning adds a column");
        Assert.AreEqual(Innings, ShownColumns(true, 15), "at most 12");
        Assert.AreEqual(62.25f, NarrowColumnWidth(618f, 120f, 9));
        Assert.AreEqual(498f / 11f, NarrowColumnWidth(618f, 120f, 12));
        Assert.AreEqual(100f + 618f, ColumnLeft(100f, NarrowColumnWidth(618f, 120f, 9), 120f, 8, 3) + NarrowColumnWidth(618f, 120f, 9), "nine shown fill the area");
        Assert.AreEqual(100f, ColumnLeft(100f, 48f, 120f, 0, 3));
        Assert.AreEqual(100f + 3f * 48f, ColumnLeft(100f, 48f, 120f, 3, 3), "the current starts after the narrow ones");
        Assert.AreEqual(100f + 3f * 48f + 120f, ColumnLeft(100f, 48f, 120f, 4, 3), "the next after the wide one");
        Assert.AreEqual(100f + 11f * 48f + 120f, ColumnLeft(100f, 48f, 120f, Innings - 1, 0) + 48f, "the total width does not depend on the inning");
        Assert.AreEqual(100f + 11f * 48f + 120f, ColumnLeft(100f, 48f, 120f, Innings - 1, Innings - 1) + 120f);
    }

    [TsukimiTest]
    public void TheFieldModeIsNotSwitchedWithoutAReadyMatch()
    {
        Mimic.Join();
        ResetQueueForTest();
        Assert.IsFalse(CanSetFieldMode(MatchRules.FieldMatch), "no umpire on a match that is not ready");
        Assert.IsFalse(RequestFieldMode(MatchRules.FieldPractice));
        Assert.IsFalse(CanSetFieldMode(7), "an unknown mode");
        Assert.AreEqual(0, GetQueuedCount(), "nothing is queued");
        Assert.AreEqual(0, GetSentCount(), "nothing is sent");
    }

    // The event log merges its sources by server time; a row of the same time keeps the order it
    // was added in (a touch before the ruling it made).
    [TsukimiTest]
    public void EventLogRowsMergeByTime()
    {
        _rowCount = 0;
        AddRow(10.0, "PLAY", playColor, "", "");
        AddRow(12.0, "TOUCH", touchColor, "A", "1B");
        AddRow(11.0, "CATCH", catchColor, "B", "BALL");
        AddRow(12.0, "SAFE", rulingColor, "A", "1B");
        Assert.AreEqual(4, _rowCount);
        Assert.AreEqual("PLAY", _rowLabels[0]);
        Assert.AreEqual("CATCH", _rowLabels[1], "an older row moves up");
        Assert.AreEqual("TOUCH", _rowLabels[2]);
        Assert.AreEqual("SAFE", _rowLabels[3], "the same time keeps its order");
        Assert.AreEqual("1B", _rowTargets[3]);
    }

    // Negative and wrapping server times (docs/development/server-time.md) are shown like any other.
    [TsukimiTest]
    public void NegativeAndWrappedTimesAreShown()
    {
        Assert.AreEqual("3599.50", TimeLabel(-0.5));
        Assert.AreEqual("1019.00", TimeLabel(-2137381.0));
        Assert.AreEqual("1883.00", TimeLabel(2147483.0));
        Assert.AreEqual("1717.35", TimeLabel(2147484.648), "an unfolded value is folded first");
        Assert.AreEqual("", TimeLabel(1e13), "not a time");
        _rowCount = 0;
        AddRow(2147483.0, "PLAY", playColor, "", "");
        AddRow(-2147483.148, "TOUCH", touchColor, "A", "1B");
        AddRow(2147483.5, "CATCH", catchColor, "B", "BALL");
        Assert.AreEqual("PLAY", _rowLabels[0]);
        Assert.AreEqual("CATCH", _rowLabels[1], "before the wrap");
        Assert.AreEqual("TOUCH", _rowLabels[2], "past the wrap: the newest");
        Assert.IsTrue(_rowTimed[2]);
    }

    [TsukimiTest]
    public void RulingsAreLabelledAndOnlyAppliedOnesShown()
    {
        Assert.AreEqual("Out", RulingLabel(PlayRules.JudgeTagOut));
        Assert.AreEqual("Run", RulingLabel(PlayRules.JudgeRunScored));
        Assert.AreEqual("Home", RulingTarget(PlayRules.JudgeRunScored, 0));
        Assert.AreEqual("2B", RulingTarget(PlayRules.JudgeRunnerAdvance, 2));
        Assert.AreEqual("", RulingLabel(PlayRules.JudgeBaseTouch), "touches are the TOUCH rows");
        Assert.IsTrue(RulingShown(PlayRules.ResultApplied));
        Assert.IsTrue(RulingShown(PlayRules.ResultAppliedFromPending));
        Assert.IsFalse(RulingShown(PlayRules.ResultStashed), "shown when it is applied");
        Assert.IsFalse(RulingShown(PlayRules.ResultDuplicate));
        Assert.AreEqual("Three outs", EndLabel(PlayRules.DeadThreeOuts));
    }

    // The AI field duty of a slot steps through its three modes; without an umpire on a ready
    // match a press sends nothing.
    [TsukimiTest]
    public void AnAiFieldPressStepsTheDutyAndNeedsTheUmpire()
    {
        Assert.AreEqual(AiActorRules.FieldAlways, NextAiFieldMode(AiActorRules.FieldIfEmpty));
        Assert.AreEqual(AiActorRules.FieldOff, NextAiFieldMode(AiActorRules.FieldAlways));
        Assert.AreEqual(AiActorRules.FieldIfEmpty, NextAiFieldMode(AiActorRules.FieldOff));
        Assert.AreEqual(AiActorRules.FieldIfEmpty, NextAiFieldMode(3), "an unknown mode goes back to the default");
        Mimic.Join();
        ResetQueueForTest();
        Assert.IsFalse(CanSetAiField(), "no umpire on a match that is not ready");
        Press(ActAiField, RosterRules.TeamHome * RosterRules.RoleCount + RosterRules.RoleSS);
        Assert.AreEqual(0, GetQueuedCount(), "nothing is queued");
        Assert.AreEqual(0, GetSentCount(), "nothing is sent");
    }
}
