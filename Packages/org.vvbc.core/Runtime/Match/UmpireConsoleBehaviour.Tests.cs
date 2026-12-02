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

    [TsukimiTest]
    public void LabelsSayWhatAPressDoes()
    {
        Assert.AreEqual("PLAY", PlayTimeLabel(false, false), "dead: the press starts play");
        Assert.AreEqual("TIME", PlayTimeLabel(true, false), "live: the press calls time");
        Assert.AreEqual("CLAIM", AuthorityLabel(true, false, false));
        Assert.AreEqual("CLAIMING…", AuthorityLabel(true, false, true));
        Assert.AreEqual("RELEASE", AuthorityLabel(true, true, false));
        Assert.IsTrue(LampLit(2, 1));
        Assert.IsFalse(LampLit(2, 2));
        Assert.AreEqual("TAG", KindLabel(PlayEventLogSyncBehaviour.KindTag));
        Assert.AreEqual("2B", BaseLabel(2));
        Assert.AreEqual("12.50", TimeLabel(3612.5));
        Assert.AreEqual("", TimeLabel(0.0));
        Assert.AreEqual("no batter: register players in the Roster", RejectionText(MatchControllerBehaviour.RejectedNoBatter), "a refused PLAY says why");
    }
}
