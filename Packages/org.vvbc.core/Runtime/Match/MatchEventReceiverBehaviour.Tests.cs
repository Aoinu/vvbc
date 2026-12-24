using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

// The MatchManager Owner's checks of raw contact events. The live play's context (play, roster
// snapshot, runners, the ball's confirmed hold) is set here, as PrepareContext reads it from the
// controller and the ball query. Accepting is never ruling: the controller is never written.
public partial class MatchEventReceiverBehaviour
{
    private const int Slots = 16;
    private const int AwayRunner = 11;      // away batting (top half): 11..19
    private const int HomePitcher = 21;     // home defending: 21..29, DH 30
    private const int HomeDh = 30;
    private const int AwayBatter = 12;
    private const int Spectator = 50;
    private readonly int[] _testRecords = new int[Slots * ContactRules.Stride];
    private readonly double[] _testTimes = new double[Slots];
    private readonly Vector3[] _testPositions = new Vector3[Slots];

    private void ResetReceiverForTest()
    {
        match = null;
        ballQuery = null;
        tagFeedback = null;
        _ackPlayId = 0;
        ContactEvents.ClearTable(_acks);
        for (int i = 0; i < _log.Length; i++) _log[i] = 0;
        _logNext = 0;
        _logTotal = 0;
        for (int i = 0; i < _resultCounts.Length; i++) _resultCounts[i] = 0;
        _feedbackSent = 0;
        _announceCount = 0;
        _ctxPlayId = 5;
        _ctxPlayStart = 100.0;
        _ctxDefense = RosterRules.TeamHome;
        for (int r = 0; r < 9; r++)
        {
            _ctxRoles[RosterRules.RoleSlot(0, r)] = 11 + r;
            _ctxRoles[RosterRules.RoleSlot(1, r)] = 21 + r;
        }
        _ctxRoles[RosterRules.RoleSlot(0, RosterRules.RoleDH)] = 0;
        _ctxRoles[RosterRules.RoleSlot(1, RosterRules.RoleDH)] = HomeDh;
        for (int s = 0; s < RunnerRules.SlotCount; s++) _ctxRunners[s] = 0;
        _ctxRunners[0] = AwayRunner;
        _ctxBatter = AwayBatter;
        _consumer = null;
        _inboxDropped = 0;
        _inboxExpired = 0;
        _inboxCount = 0;
        holdTimeToleranceSeconds = 0.5f;
        holdVerifyTimeoutSeconds = 5f;
        // The ball's history here: the pitcher's glove catch at 104 (sequence 7, published by them).
        ClearHistoryForTest();
        PushHistoryForTest(7, HomePitcher, true, ContactRules.HoldGlove, HomePitcher, 104.0);
        BeginPlay(5);
        ClearRecords();
    }

    private void ClearHistoryForTest()
    {
        _ctxHasBall = true;
        _ctxHistoryCount = 0;
        _ctxHistoryCapacity = 8;
    }

    // Adds the newest accepted state (entry 0).
    private void PushHistoryForTest(int seq, int publisher, bool possession, int hold, int holder, double time)
    {
        int f = MatchBallQueryBehaviour.HistoryFields;
        int count = _ctxHistoryCount < _ctxHistoryCapacity ? _ctxHistoryCount + 1 : _ctxHistoryCapacity;
        for (int i = count - 1; i > 0; i--)
        {
            for (int k = 0; k < f; k++) _ctxHistory[i * f + k] = _ctxHistory[(i - 1) * f + k];
            _ctxHistoryTimes[i] = _ctxHistoryTimes[i - 1];
        }
        _ctxHistory[MatchBallQueryBehaviour.HistorySequence] = seq;
        _ctxHistory[MatchBallQueryBehaviour.HistoryPublisher] = publisher;
        _ctxHistory[MatchBallQueryBehaviour.HistoryIsPossession] = possession ? 1 : 0;
        _ctxHistory[MatchBallQueryBehaviour.HistoryHold] = hold;
        _ctxHistory[MatchBallQueryBehaviour.HistoryHolder] = holder;
        _ctxHistoryTimes[0] = time;
        _ctxHistoryCount = count;
    }

    private void ClearRecords()
    {
        for (int i = 0; i < _testRecords.Length; i++) _testRecords[i] = 0;
        for (int i = 0; i < Slots; i++) _testTimes[i] = 0.0;
    }

    private void Put(int slot, int play, int seq, int type, int target, int baseIndex, int holdMode, int holdSeq, double time)
    {
        PutWith(slot, play, seq, type, target, baseIndex, holdMode, holdSeq, HomePitcher, time);
    }

    private void PutWith(int slot, int play, int seq, int type, int target, int baseIndex, int holdMode, int holdSeq, int holdPublisher, double time)
    {
        int at = slot * ContactRules.Stride;
        _testRecords[at + ContactRules.RecPlay] = play;
        _testRecords[at + ContactRules.RecSeq] = seq;
        _testRecords[at + ContactRules.RecType] = type;
        _testRecords[at + ContactRules.RecTarget] = target;
        _testRecords[at + ContactRules.RecBase] = baseIndex;
        _testRecords[at + ContactRules.RecParts] = ContactRules.PartLeftFoot;
        _testRecords[at + ContactRules.RecHoldMode] = holdMode;
        _testRecords[at + ContactRules.RecHoldSeq] = holdSeq;
        _testRecords[at + ContactRules.RecFlags] = 0;
        _testRecords[at + ContactRules.RecHoldPublisher] = holdPublisher;
        _testTimes[slot] = time;
        _testPositions[slot] = new Vector3(20f, 0.1f, 20f);
    }

    private void PutTouch(int slot, int seq, double time) { Put(slot, 5, seq, ContactRules.TypeBaseTouchEnter, 0, 1, 0, 0, time); }
    private void PutTag(int slot, int seq, int target, int holdSeq) { Put(slot, 5, seq, ContactRules.TypeTagContactEnter, target, ContactRules.NoBase, ContactRules.HoldGlove, holdSeq, 105.0); }
    private void Read(int source) { ProcessRecords(source, source, _testRecords, _testTimes, _testPositions, 110.0); }

    [TsukimiTest]
    public void AnEventIsAcceptedOnceAndCopiesAreDuplicates()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetReceiverForTest();
        PutTouch(0, 1, 101.0);
        Read(AwayRunner);
        Assert.AreEqual(ResultAccepted, GetLastResult());
        Assert.IsTrue(IsSettled(5, AwayRunner, 1));
        Assert.AreEqual(1, GetLogTotal());
        Assert.AreEqual(ContactRules.TypeBaseTouchEnter, GetLogEntry(0, LogType));
        Assert.AreEqual(101.0, GetLogTime(0), "the detection time is kept");
        for (int i = 0; i < 3; i++) Read(AwayRunner);
        Assert.AreEqual(3, GetResultCount(ResultDuplicate));
        Assert.AreEqual(1, GetLogTotal(), "a resend is never logged or accepted twice");
    }

    // The play's time window holds across zero and across the server-time wrap (2147483.647 s,
    // then -2147483.648 s; docs/development/server-time.md).
    [TsukimiTest]
    public void TheTimeWindowHoldsAcrossZeroAndTheWrap()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetReceiverForTest();
        _ctxPlayStart = -0.5;
        PutTouch(0, 1, 0.5);
        ProcessRecords(AwayRunner, AwayRunner, _testRecords, _testTimes, _testPositions, 1.0);
        Assert.AreEqual(ResultAccepted, GetLastResult(), "started before zero, touched after it");
        _ctxPlayStart = 2147483.0;
        PutTouch(0, 2, -2147483.148);
        ProcessRecords(AwayRunner, AwayRunner, _testRecords, _testTimes, _testPositions, -2147482.648);
        Assert.AreEqual(ResultAccepted, GetLastResult(), "started before the wrap, touched after it");
        PutTouch(0, 3, 2147470.0);
        ProcessRecords(AwayRunner, AwayRunner, _testRecords, _testTimes, _testPositions, -2147482.648);
        Assert.AreEqual(RejectedTime, GetLastResult(), "more than the skew before the start");
        PutTouch(0, 4, -2147400.0);
        ProcessRecords(AwayRunner, AwayRunner, _testRecords, _testTimes, _testPositions, -2147482.648);
        Assert.AreEqual(RejectedTime, GetLastResult(), "more than the skew after now");
    }

    [TsukimiTest]
    public void APitchResultComesFromTheBatterAboutTheDefensesPitcher()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetReceiverForTest();
        Put(0, 5, 1, ContactRules.TypePitchResult, HomePitcher, ContactRules.NoBase, 0, 0, 101.5);
        _testRecords[ContactRules.RecParts] = ContactRules.PitchFlagZoneStrike | ContactRules.PitchFlagSwing;
        _testRecords[ContactRules.RecArg] = 7;
        Read(AwayBatter);
        Assert.AreEqual(ResultAccepted, GetLastResult());
        Assert.AreEqual(1, GetInboxCount());
        Assert.AreEqual(ContactRules.TypePitchResult, GetInboxField(0, LogType));
        Assert.AreEqual(7, GetInboxField(0, InboxArg), "the pitch number reaches the engine");
        Assert.AreEqual(ContactRules.PitchFlagZoneStrike | ContactRules.PitchFlagSwing, GetInboxField(0, LogParts));

        // A runner is not the batter; a pitcher who is not the defense's P is not the pitch's.
        ClearRecords();
        Put(0, 5, 1, ContactRules.TypePitchResult, HomePitcher, ContactRules.NoBase, 0, 0, 101.5);
        _testRecords[ContactRules.RecArg] = 8;
        Read(AwayRunner);
        Assert.AreEqual(RejectedNotBatter, GetLastResult());
        ClearRecords();
        Put(0, 5, 2, ContactRules.TypePitchResult, HomePitcher + 1, ContactRules.NoBase, 0, 0, 102.5);
        _testRecords[ContactRules.RecArg] = 8;
        Read(AwayBatter);
        Assert.AreEqual(RejectedNotBatter, GetLastResult());
        // No pitch number, or flags out of range: malformed.
        ClearRecords();
        Put(0, 5, 3, ContactRules.TypePitchResult, HomePitcher, ContactRules.NoBase, 0, 0, 103.5);
        Read(AwayBatter);
        Assert.AreEqual(RejectedInvalid, GetLastResult());
        Assert.AreEqual(1, GetInboxCount(), "only the batter's own result is queued");
    }

    [TsukimiTest]
    public void SequencesMaySettleInAnyOrder()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetReceiverForTest();
        PutTouch(0, 3, 103.0);
        Read(AwayRunner);
        Assert.AreEqual(0, GetWatermark(5, AwayRunner), "1 and 2 have not arrived: a hole, not settled");
        Assert.IsFalse(IsSettled(5, AwayRunner, 1));
        ClearRecords();
        PutTouch(0, 1, 101.0);
        PutTouch(1, 2, 102.0);
        Read(AwayRunner);
        Assert.AreEqual(3, GetWatermark(5, AwayRunner));
        Assert.AreEqual(3, GetLogTotal());
    }

    [TsukimiTest]
    public void TheSourceMustBeThePlayerObjectOwner()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetReceiverForTest();
        PutTouch(0, 1, 101.0);
        ProcessRecords(AwayRunner, 12, _testRecords, _testTimes, _testPositions, 110.0);
        Assert.AreEqual(RejectedSource, GetLastResult());
        Assert.AreEqual(0, GetSourceCount(), "nothing read from it");
        ProcessRecords(PlayEvents.SourceManualBase + 3, PlayEvents.SourceManualBase + 3, _testRecords, _testTimes, _testPositions, 110.0);
        Assert.AreEqual(RejectedSource, GetLastResult(), "never a ruling source id");
        ProcessRecords(0, 0, _testRecords, _testTimes, _testPositions, 110.0);
        Assert.AreEqual(0, GetLogTotal());
    }

    [TsukimiTest]
    public void OtherPlaysAndWithdrawnEventsAreNotSettled()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetReceiverForTest();
        Put(0, 4, 1, ContactRules.TypeBaseTouchEnter, 0, 1, 0, 0, 90.0);
        PutTouch(1, 1, 101.0);
        _testRecords[1 * ContactRules.Stride + ContactRules.RecFlags] = ContactRules.FlagInvalid;
        Read(AwayRunner);
        Assert.AreEqual(1, GetResultCount(PendingWrongPlay), "an old play's event changes nothing in this one");
        Assert.AreEqual(0, GetLogTotal());
        Assert.IsFalse(IsSettled(4, AwayRunner, 1));
    }

    [TsukimiTest]
    public void BaseTouchesComeFromPlayersOfTheSnapshot()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetReceiverForTest();
        PutTouch(0, 1, 101.0);
        Read(Spectator);
        Assert.AreEqual(RejectedNotParticipant, GetLastResult());
        Assert.IsTrue(IsSettled(5, Spectator, 1), "settled: the sender stops resending");
        Read(HomePitcher);
        Assert.AreEqual(ResultAccepted, GetLastResult(), "any player of the snapshot, either team");
        ClearRecords();
        Put(0, 5, 2, ContactRules.TypeBaseTouchEnter, 0, 7, 0, 0, 101.0);
        Read(HomePitcher);
        Assert.AreEqual(RejectedInvalid, GetLastResult(), "no base 7");
        ClearRecords();
        PutTouch(0, 3, 80.0);
        Read(HomePitcher);
        Assert.AreEqual(RejectedTime, GetLastResult(), "before the play started");
    }

    [TsukimiTest]
    public void ATagNeedsADefenseFielderAnActiveRunnerAndTheHold()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetReceiverForTest();
        PutTag(0, 1, AwayRunner, 7);
        Read(HomePitcher);
        Assert.AreEqual(ResultAccepted, GetLastResult());
        Assert.AreEqual(1, GetPendingAnnouncementCount(), "announced to everyone");
        Assert.AreEqual(AwayRunner, GetLogEntry(0, LogTarget));
        ClearRecords();
        PutTag(0, 1, HomePitcher, 7);
        Read(12);
        Assert.AreEqual(RejectedNotFielder, GetLastResult(), "an offense player");
        Read(HomeDh);
        Assert.AreEqual(RejectedNotFielder, GetLastResult(), "the DH");
        Read(Spectator);
        Assert.AreEqual(RejectedNotParticipant, GetLastResult(), "a spectator");
        ClearRecords();
        PutTag(0, 2, 12, 7);
        Read(HomePitcher);
        Assert.AreEqual(RejectedTarget, GetLastResult(), "not an active runner");
        ClearRecords();
        Put(0, 5, 3, ContactRules.TypeTagContactEnter, AwayRunner, ContactRules.NoBase, ContactRules.HoldFree, 7, 105.0);
        Read(HomePitcher);
        Assert.AreEqual(RejectedHold, GetLastResult(), "no hold");
        ClearRecords();
        PutWith(0, 5, 1, ContactRules.TypeTagContactEnter, AwayRunner, ContactRules.NoBase, ContactRules.HoldGlove, 7, HomePitcher, 105.0);
        Read(22);
        Assert.AreEqual(RejectedHold, GetLastResult(), "that hold was the pitcher's, not the catcher's");
        Assert.AreEqual(1, GetPendingAnnouncementCount(), "only the accepted tag was announced");
    }

    [TsukimiTest]
    public void NoRoomIsRefusedOpenlyAndNeverSettled()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetReceiverForTest();
        PutTouch(0, ContactEvents.Window + 1, 101.0);
        Read(AwayRunner);
        Assert.AreEqual(PendingFull, GetLastResult(), "beyond the window of a new source");
        ClearRecords();
        PutTouch(0, 1, 101.0);
        for (int p = 1; p <= ContactEvents.MaxSources; p++)
        {
            _ctxRoles[0] = p;                        // each one a player of the snapshot
            ProcessRecords(p, p, _testRecords, _testTimes, _testPositions, 110.0);
        }
        Assert.AreEqual(ContactEvents.MaxSources, GetSourceCount(), "32 sources");
        _ctxRoles[0] = 900;
        ProcessRecords(900, 900, _testRecords, _testTimes, _testPositions, 110.0);
        Assert.AreEqual(PendingFull, GetLastResult(), "a 33rd source is refused, not dropped");
        Assert.IsFalse(IsSettled(5, 900, 1));
    }

    [TsukimiTest]
    public void ANewPlayStartsANewTable()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetReceiverForTest();
        PutTouch(0, 1, 101.0);
        Read(AwayRunner);
        BeginPlay(6);
        _ctxPlayId = 6;
        Assert.AreEqual(6, GetAckPlayId());
        Assert.IsFalse(IsSettled(5, AwayRunner, 1), "the old play's table is gone");
        Assert.AreEqual(0, GetSourceCount());
        Read(AwayRunner);
        Assert.AreEqual(1, GetResultCount(PendingWrongPlay), "play 5's event is never taken into play 6");
    }

    [TsukimiTest]
    public void SettledEventsReachTheSendersAndANewOwner()
    {
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        ResetReceiverForTest();
        PutTouch(0, 1, 101.0);
        PutTag(1, 2, AwayRunner, 7);
        Read(HomePitcher);
        RequestSerialization();
        Mimic.Deliver();
        Mimic.Become(other);
        Assert.IsTrue(IsSettled(5, HomePitcher, 1));
        Assert.IsTrue(IsSettled(5, HomePitcher, 2));
        Assert.AreEqual(2, GetLogTotal(), "the log travels with the table");
        // The other client becomes the MatchManager Owner and reads the same collector again.
        Networking.SetOwner(other, gameObject);
        ResetContextOnlyForTest();
        int before = GetLogTotal();
        Read(HomePitcher);
        Assert.AreEqual(before, GetLogTotal(), "nothing is accepted twice after the Owner change");
        Assert.AreEqual(0, GetPendingAnnouncementCount(), "and the tag is not announced again by the new Owner");
        VRCPlayerApi late = Mimic.Join();
        RequestSerialization();
        Mimic.Deliver();
        Mimic.Become(late);
        Assert.AreEqual(2, GetLogTotal(), "a late joiner sees the checked events");
    }

    // The context of play 5 on a client that never prepared it (a new Owner), keeping its table.
    private void ResetContextOnlyForTest()
    {
        match = null;
        _feedbackSent = 0;
        _announceCount = 0;
        _ctxPlayId = 5;
        _ctxPlayStart = 100.0;
        _ctxDefense = RosterRules.TeamHome;
        for (int r = 0; r < 9; r++)
        {
            _ctxRoles[RosterRules.RoleSlot(0, r)] = 11 + r;
            _ctxRoles[RosterRules.RoleSlot(1, r)] = 21 + r;
        }
        _ctxRunners[0] = AwayRunner;
    }

    [TsukimiTest]
    public void NothingIsReadWhileTheMatchIsNotReady()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetReceiverForTest();
        _scanPending = false;
        // No controller answer (as while it recovers): nothing can be checked yet.
        ScanAll(110.0);
        Assert.IsTrue(_scanPending, "read everything again once the match is ready");
        Assert.AreEqual(0, GetScanCount());
    }

    // ---- When the collectors are read (issue #71) ----

    private PlayerEventCollectorBehaviour collectorForTest;     // the test world's collector

    // The controller says play 8 is live; the collector of one player stands in the first count slots (the
    // receiver counts every slot it reads). The table is still play 5's.
    private void CollectorsForTest(MatchControllerBehaviour controller, int source, int count)
    {
        ResetReceiverForTest();
        match = controller;
        controller.adjReady = true;
        controller.adjLive = true;
        controller.adjPractice = false;
        controller.adjPlayId = 8;
        controller.adjPlayStart = 100.0;
        collectorForTest.SetProgramVariable("sourceId", source);
        for (int i = 0; i < count; i++) _collectors[i] = collectorForTest;
        _collectorCount = count;
        _scanPending = false;
        _newPlayScanId = 0;
        _newPlayScanWanted = false;
        _newPlayScanQueued = false;
    }

    [TsukimiTest]
    public void ANewPlaysCollectorsAreReadInLaterFramesAFewAtATime()
    {
        VRCPlayerApi owner = Mimic.Join();
        CollectorsForTest(match, owner.playerId, 5);
        _collectors[2] = null;      // a player who left
        _OnMatchChanged();
        Assert.IsTrue(_newPlayScanQueued, "a later frame reads them");
        Assert.AreEqual(0, GetReadCount(), "none in the frame the play goes live");
        Assert.AreEqual(8, GetAckPlayId(), "the table is the play's own at once");
        ScanNewPlayAt(110.0);
        Assert.AreEqual(NewPlayScanPerFrame, GetReadCount());
        Assert.IsTrue(_newPlayScanWanted, "the rest in the next frames");
        ScanNewPlayAt(110.0);
        Assert.AreEqual(4, GetReadCount(), "the empty slot is passed over");
        Assert.IsFalse(_newPlayScanWanted, "every collector was read once");
        Assert.AreEqual(1, GetScanCount(), "one scan, however many frames");
        _OnMatchChanged();
        Assert.IsFalse(_newPlayScanWanted, "once per play");
    }

    // An event that arrives before the scan starts the play's table and is read at once; the scan finds it settled.
    [TsukimiTest]
    public void AnEventBeforeTheScanIsReadAtOnce()
    {
        VRCPlayerApi owner = Mimic.Join();
        CollectorsForTest(match, owner.playerId, 1);
        int[] records = collectorForTest.GetRecords();
        records[ContactRules.RecPlay] = 8;
        records[ContactRules.RecSeq] = 1;
        records[ContactRules.RecType] = ContactRules.TypeBaseTouchEnter;
        records[ContactRules.RecBase] = 1;
        collectorForTest.GetRecordTimes()[0] = 101.0;
        _OnMatchChanged();
        // CollectorChanged, with the time passed in.
        Assert.IsTrue(PrepareContext());
        ReadCollector(collectorForTest, 102.0);
        Assert.IsTrue(IsSettled(8, owner.playerId, 1));
        Assert.AreEqual(0, GetResultCount(ResultDuplicate));
        ScanNewPlayAt(103.0);
        Assert.AreEqual(1, GetResultCount(ResultDuplicate), "the scan reads it again and settles nothing twice");
        Assert.AreEqual(1, GetSourceCount());
    }

    // A collector's change may reach the receiver before its own notice of the new play: the others are read as well.
    [TsukimiTest]
    public void AnEventBeforeTheNoticeKeepsTheTableAndTheScan()
    {
        VRCPlayerApi owner = Mimic.Join();
        CollectorsForTest(match, owner.playerId, 1);
        int[] records = collectorForTest.GetRecords();
        records[ContactRules.RecPlay] = 8;
        records[ContactRules.RecSeq] = 1;
        records[ContactRules.RecType] = ContactRules.TypeBaseTouchEnter;
        records[ContactRules.RecBase] = 1;
        collectorForTest.GetRecordTimes()[0] = 101.0;
        Assert.IsTrue(PrepareContext());
        ReadCollector(collectorForTest, 102.0);
        _OnMatchChanged();
        Assert.IsTrue(IsSettled(8, owner.playerId, 1), "the notice does not start the table again");
        Assert.IsTrue(_newPlayScanWanted, "the scan is still to come");
    }

    // An event of play 5 was settled just before play 8 begins: its send, due any moment, waits like the new play's.
    [TsukimiTest]
    public void ASendDueFromThePlayBeforeDoesNotGoOutWithTheLiveStart()
    {
        VRCPlayerApi owner = Mimic.Join();
        CollectorsForTest(match, owner.playerId, 1);
        ResetSendForTest();
        _sendPending = true;
        _sendScheduled = true;
        _OnMatchChanged();
        Assert.AreEqual(0, GetReadCount(), "before the scan");
        Assert.IsFalse(SendPendingAt(12f, false), "the live start goes out alone");
        Assert.IsTrue(IsSendPending());
        Assert.IsFalse(SendPendingAt(12.9f, false));
        Assert.IsTrue(SendPendingAt(13f, false), "a second after the live start");
    }

    [TsukimiTest]
    public void ANewerPlayTakesTheScanOverAndAnEndedOneDropsIt()
    {
        VRCPlayerApi owner = Mimic.Join();
        CollectorsForTest(match, owner.playerId, 5);
        _OnMatchChanged();
        ScanNewPlayAt(110.0);
        Assert.AreEqual(2, GetReadCount());
        match.adjPlayId = 9;
        _OnMatchChanged();
        ScanNewPlayAt(110.0);
        ScanNewPlayAt(110.0);
        ScanNewPlayAt(110.0);
        Assert.AreEqual(7, GetReadCount(), "all five again, for play 9");
        Assert.IsFalse(_newPlayScanWanted);
        match.adjPlayId = 10;
        _OnMatchChanged();
        Assert.IsTrue(_newPlayScanWanted);
        match.adjLive = false;
        ScanNewPlayAt(110.0);
        Assert.AreEqual(7, GetReadCount(), "the play ended first: nothing to read for it");
        Assert.IsFalse(_newPlayScanWanted);
        Assert.IsFalse(_scanPending, "the next play has its own scan");
    }

    // A new Owner and the end of a recovery read every collector at once, whatever the play's scan had left.
    [TsukimiTest]
    public void ARecoveryScanReadsEverythingAtOnce()
    {
        VRCPlayerApi owner = Mimic.Join();
        CollectorsForTest(match, owner.playerId, 5);
        _OnMatchChanged();
        _scanPending = true;
        ScanAll(110.0);
        Assert.AreEqual(5, GetReadCount());
        Assert.IsFalse(_scanPending);
        Assert.IsFalse(_newPlayScanWanted, "nothing is left for the play's scan");
    }

    // Between plays players keep stepping on bases: that asks for no full scan. A controller that is not ready does.
    [TsukimiTest]
    public void OnlyAControllerThatIsNotReadyMakesAFullScanDue()
    {
        VRCPlayerApi owner = Mimic.Join();
        CollectorsForTest(match, owner.playerId, 1);
        match.adjLive = false;
        CollectorChanged(collectorForTest);
        Assert.IsFalse(_scanPending, "the next play reads every collector itself");
        match.adjReady = false;
        CollectorChanged(collectorForTest);
        Assert.IsTrue(_scanPending, "everything is read again when it is ready");
        Assert.AreEqual(2, GetResultCount(PendingNotReady));
        Assert.AreEqual(0, GetReadCount());
    }

    // ---- Bulk reads (the umpire engine's pass and the event log): what the single queries say ----

    [TsukimiTest]
    public void TheContactBitsOfManyPlayersComeInOneCall()
    {
        VRCPlayerApi owner = Mimic.Join();
        CollectorsForTest(match, 12, 3);
        _collectors[0] = null;
        collectorForTest.SetTouchMaskLocal(5);
        int[] players = new int[4];
        int[] masks = new int[4];
        players[0] = 11;
        players[1] = 12;
        Assert.AreEqual(2, CopyTouchMasks(players, masks, 2, false));
        for (int i = 0; i < 2; i++) Assert.AreEqual(GetPlayerTouchMask(players[i]), masks[i]);
        Assert.AreEqual(5, masks[1]);
        Assert.AreEqual(-1, masks[0], "no collector: not known");
        // Practice: players with a collector who are not listed are added, each once, while there is room.
        players[1] = 13;
        Assert.AreEqual(2, CopyTouchMasks(players, masks, 2, false));
        Assert.AreEqual(3, CopyTouchMasks(players, masks, 2, true));
        Assert.AreEqual(12, players[2]);
        Assert.AreEqual(5, masks[2]);
        // What an earlier call left behind the count is not listed.
        Assert.AreEqual(2, CopyTouchMasks(players, masks, 2, false));
        Assert.AreEqual(3, CopyTouchMasks(players, masks, 2, true), "added again, once");
        players[2] = 14;
        players[3] = 15;
        Assert.AreEqual(4, CopyTouchMasks(players, masks, 4, true), "no room");
        Assert.AreEqual(15, players[3]);
    }

    [TsukimiTest]
    public void TheInboxAndALogEntryComeInOneCall()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetReceiverForTest();
        PutTouch(0, 1, 101.0);
        PutTag(1, 2, AwayRunner, 7);
        Put(2, 5, 3, ContactRules.TypeBaseTouchExit, 0, 1, 0, 0, 106.0);
        Read(HomePitcher);
        int[] fields = new int[MaxInbox * InboxStride];
        double[] times = new double[MaxInbox];
        Assert.AreEqual(3, GetInboxCount());
        Assert.AreEqual(3, CopyInbox(fields, times));
        for (int i = 0; i < 3; i++)
        {
            for (int f = 0; f < InboxStride; f++) Assert.AreEqual(GetInboxField(i, f), fields[i * InboxStride + f]);
            Assert.AreEqual(GetInboxTime(i), times[i]);
        }
        int[] entry = new int[LogStride];
        for (int e = 0; e < 3; e++)
        {
            Assert.IsTrue(CopyLogEntry(e, entry));
            for (int f = 0; f < LogStride; f++) Assert.AreEqual(GetLogEntry(e, f), entry[f]);
        }
        Assert.IsFalse(CopyLogEntry(3, entry), "no such entry");
        Assert.IsFalse(CopyLogEntry(-1, entry));
        while (GetInboxCount() > 0) RemoveInboxAt(0);
        Assert.AreEqual(0, CopyInbox(fields, times));
    }

    [TsukimiTest]
    public void AcceptingContactsNeverRules()
    {
        VRCPlayerApi owner = Mimic.Join();
        MatchControllerBehaviour controller = match;     // the test world's controller
        int revision = controller.GetMatchRevision();
        int outs = controller.GetOuts();
        int runs = controller.GetRuns(RosterRules.TeamAway);
        int onFirst = controller.GetRunnerOnBase(1);
        ResetReceiverForTest();
        PutTouch(0, 1, 101.0);
        PutTag(1, 2, AwayRunner, 7);
        Put(2, 5, 3, ContactRules.TypeBaseTouchEnter, 0, 0, 0, 0, 106.0);   // home plate
        Read(HomePitcher);
        Assert.AreEqual(3, GetResultCount(ResultAccepted));
        // The context (and the controller it came from) is only read: runners, roles and the
        // hold are unchanged, and the receiver has no path to MatchState or PlayState.
        Assert.AreEqual(AwayRunner, _ctxRunners[0], "the tagged runner is still active");
        Assert.AreEqual(revision, controller.GetMatchRevision(), "no MatchState change");
        Assert.AreEqual(outs, controller.GetOuts(), "a tag is not an out");
        Assert.AreEqual(runs, controller.GetRuns(RosterRules.TeamAway), "touching home is not a run");
        Assert.AreEqual(onFirst, controller.GetRunnerOnBase(1), "touching a base awards nothing");
    }

    // ---- Tag hold verification against the ball's history ----

    [TsukimiTest]
    public void TheCurrentHoldVerifiesOnlyTheSamePlayerAndMode()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetReceiverForTest();
        PutTag(0, 1, AwayRunner, 7);
        Read(HomePitcher);
        Assert.AreEqual(ResultAccepted, GetLastResult());
        ClearRecords();
        Put(0, 5, 2, ContactRules.TypeTagContactEnter, AwayRunner, ContactRules.NoBase, ContactRules.HoldHand, 7, 105.5);
        Read(HomePitcher);
        Assert.AreEqual(RejectedHold, GetLastResult(), "held in the glove, not the hand");
        ClearRecords();
        PutWith(0, 5, 1, ContactRules.TypeTagContactEnter, AwayRunner, ContactRules.NoBase, ContactRules.HoldGlove, 7, HomePitcher, 105.0);
        Read(22);
        Assert.AreEqual(RejectedHold, GetLastResult(), "another player claims the pitcher's hold");
    }

    [TsukimiTest]
    public void AnOlderHoldIsVerifiedFromTheHistory()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetReceiverForTest();
        // Since the catch at 104 the pitcher threw at 106 and the catcher (22) caught at 107.
        PushHistoryForTest(8, HomePitcher, false, ContactRules.HoldFree, 0, 106.0);
        PushHistoryForTest(9, 22, true, ContactRules.HoldGlove, 22, 107.0);
        PutTag(0, 1, AwayRunner, 7);       // the pitcher's tag at 105 with hold 7
        Read(HomePitcher);
        Assert.AreEqual(ResultAccepted, GetLastResult(), "hold 7 was the pitcher's at 105");
        Assert.AreEqual(1, GetPendingAnnouncementCount());
        ClearRecords();
        Put(0, 5, 2, ContactRules.TypeTagContactEnter, AwayRunner, ContactRules.NoBase, ContactRules.HoldGlove, 7, 106.8);
        Read(HomePitcher);
        Assert.AreEqual(RejectedHoldTime, GetLastResult(), "after the throw the pitcher no longer held it");
        ClearRecords();
        Put(0, 5, 3, ContactRules.TypeTagContactEnter, AwayRunner, ContactRules.NoBase, ContactRules.HoldGlove, 7, 103.0);
        Read(HomePitcher);
        Assert.AreEqual(RejectedHoldTime, GetLastResult(), "before the catch");
        ClearRecords();
        PutWith(0, 5, 4, ContactRules.TypeTagContactEnter, AwayRunner, ContactRules.NoBase, ContactRules.HoldGlove, 9, 22, 107.5);
        Read(HomePitcher);
        Assert.AreEqual(RejectedHold, GetLastResult(), "hold 9 is the catcher's, not the pitcher's");
        Read(22);
        Assert.AreEqual(ResultAccepted, GetLastResult(), "the catcher's own tag with it");
    }

    [TsukimiTest]
    public void AHoldRepublishedByANewBallOwnerContinues()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetReceiverForTest();
        // The same possession republished at a new sequence by another publisher (ownership moved).
        PushHistoryForTest(12, 30, true, ContactRules.HoldGlove, HomePitcher, 104.0);
        PutTag(0, 1, AwayRunner, 7);
        _testTimes[0] = 108.0;
        Read(HomePitcher);
        Assert.AreEqual(ResultAccepted, GetLastResult(), "the pitcher still held it at 108");
    }

    [TsukimiTest]
    public void AHoldThatNeverReachedHereIsUnverifiable()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetReceiverForTest();
        // This client received the pitcher's states 7 and 9 but never 8.
        PushHistoryForTest(9, HomePitcher, false, ContactRules.HoldFree, 0, 106.0);
        PutTag(0, 1, AwayRunner, 8);
        Read(HomePitcher);
        Assert.AreEqual(RejectedHoldUnverifiable, GetLastResult(), "never guessed from neighbouring states");
        Assert.IsTrue(IsSettled(5, HomePitcher, 1), "settled, so the sender stops resending");
        Assert.AreEqual(0, GetPendingAnnouncementCount(), "nothing confirmed to the others");
        Assert.AreEqual(0, GetInboxCount());
    }

    [TsukimiTest]
    public void AHoldNotReceivedYetWaitsThenTimesOut()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetReceiverForTest();
        PutTag(0, 1, AwayRunner, 8);       // hold 8 is newer than anything received here
        ProcessRecords(HomePitcher, HomePitcher, _testRecords, _testTimes, _testPositions, 106.0);
        Assert.AreEqual(PendingBallBehind, GetLastResult());
        Assert.IsFalse(IsSettled(5, HomePitcher, 1));
        PushHistoryForTest(8, HomePitcher, true, ContactRules.HoldGlove, HomePitcher, 104.5);
        ProcessRecords(HomePitcher, HomePitcher, _testRecords, _testTimes, _testPositions, 107.0);
        Assert.AreEqual(ResultAccepted, GetLastResult(), "taken once the hold arrived");
        ClearRecords();
        PutTag(0, 2, AwayRunner, 20);
        ProcessRecords(HomePitcher, HomePitcher, _testRecords, _testTimes, _testPositions, 111.0);
        Assert.AreEqual(RejectedHoldUnverifiable, GetLastResult(), "still unknown 6 s after the tag");
    }

    [TsukimiTest]
    public void ANewOwnerWithoutTheHistoryDoesNotConfirm()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetReceiverForTest();
        // A new MatchManager Owner that joined after the catch: an empty or later history.
        ClearHistoryForTest();
        for (int i = 0; i < 8; i++) PushHistoryForTest(20 + i, 40, false, ContactRules.HoldFree, 0, 110.0 + i);
        PutTag(0, 1, AwayRunner, 7);
        Read(HomePitcher);
        Assert.AreEqual(RejectedHoldUnverifiable, GetLastResult(), "the full history starts after the tag");
        _ctxHasBall = false;
        ClearRecords();
        PutTag(0, 2, AwayRunner, 7);
        Read(HomePitcher);
        Assert.AreEqual(RejectedHoldUnverifiable, GetLastResult(), "no ball query at all");
    }

    // ---- Inbox for the consumer (UmpireEngine), apart from the display log ----

    [TsukimiTest]
    public void AcceptedEventsWaitInTheInboxBeyondTheLog()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetReceiverForTest();
        for (int seq = 1; seq <= 12; seq++)
        {
            ClearRecords();
            PutTouch(0, seq, 100.0 + seq);
            Read(AwayRunner);
        }
        Assert.AreEqual(12, GetLogTotal());
        Assert.AreEqual(MaxLog, GetLogCount(), "the display log keeps only the last 8");
        Assert.AreEqual(12, GetInboxCount(), "the inbox lost nothing to the log");
        Assert.AreEqual(1, GetInboxField(0, LogSeq), "oldest first");
        Assert.AreEqual(101.0, GetInboxTime(0));
        Assert.IsTrue(RemoveInbox(5, AwayRunner, 1));
        Assert.IsFalse(RemoveInbox(5, AwayRunner, 1), "acknowledged once");
        Assert.AreEqual(11, GetInboxCount());
        Assert.AreEqual(2, GetInboxField(0, LogSeq));
        ClearRecords();
        PutTouch(0, 13, 80.0);
        Read(AwayRunner);
        Assert.AreEqual(RejectedTime, GetLastResult());
        Assert.AreEqual(11, GetInboxCount(), "rejected events are logged, never queued");
    }

    [TsukimiTest]
    public void AFullInboxHoldsBackEventsWhileAConsumerIsAttached()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetReceiverForTest();
        _consumer = (VRC.Udon.UdonBehaviour)GetComponent(typeof(VRC.Udon.UdonBehaviour));
        for (int seq = 1; seq <= MaxInbox; seq++)
        {
            ClearRecords();
            PutTouch(0, seq, 100.0 + seq * 0.1);
            Read(AwayRunner);
        }
        Assert.AreEqual(MaxInbox, GetInboxCount());
        ClearRecords();
        PutTouch(0, MaxInbox + 1, 103.0);
        Read(AwayRunner);
        Assert.AreEqual(PendingInboxFull, GetLastResult());
        Assert.IsFalse(IsSettled(5, AwayRunner, MaxInbox + 1), "not settled: the sender keeps it");
        RemoveInbox(5, AwayRunner, 1);
        Read(AwayRunner);
        Assert.AreEqual(ResultAccepted, GetLastResult(), "taken on the resend once there is room");
        Assert.AreEqual(0, GetInboxDroppedWithoutConsumerCount());
    }

    [TsukimiTest]
    public void WithoutAConsumerTheOldestGivesWayAndIsCounted()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetReceiverForTest();
        for (int seq = 1; seq <= MaxInbox + 2; seq++)
        {
            ClearRecords();
            PutTouch(0, seq, 100.0 + seq * 0.1);
            Read(AwayRunner);
        }
        Assert.AreEqual(ResultAccepted, GetLastResult(), "the collector is never blocked by a missing consumer");
        Assert.AreEqual(MaxInbox, GetInboxCount());
        Assert.AreEqual(2, GetInboxDroppedWithoutConsumerCount(), "dropped openly, not silently");
        Assert.AreEqual(3, GetInboxField(0, LogSeq));
        BeginPlay(6);
        Assert.AreEqual(0, GetInboxCount(), "a new play releases the previous play's inbox");
        Assert.AreEqual(MaxInbox, GetInboxExpiredCount());
    }

    [TsukimiTest]
    public void TheInboxReachesANewOwner()
    {
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        ResetReceiverForTest();
        PutTouch(0, 1, 101.0);
        PutTag(1, 2, AwayRunner, 7);
        Read(HomePitcher);
        RequestSerialization();
        Mimic.Deliver();
        Mimic.Become(other);
        Assert.AreEqual(2, GetInboxCount(), "a new Owner's consumer finds what was not taken yet");
        Assert.AreEqual(ContactRules.TypeTagContactEnter, GetInboxField(1, LogType));
    }

    private void ResetSendForTest()
    {
        _sendPending = false;
        _sendScheduled = false;
        _holdForLiveStart = false;
        _lastSendTime = -100f;
        _liveStartTime = -100f;
        _cloggedSince = -1f;
    }

    [TsukimiTest]
    public void TableSendsAreDeferredAndNotWithTheLiveStart()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetReceiverForTest();
        ResetSendForTest();
        PutTouch(0, 1, 101.0);
        Read(HomePitcher);
        Flush();
        Assert.IsTrue(IsSettled(5, HomePitcher, 1), "settled here at once (the local sender and listeners)");
        Assert.IsTrue(IsSendPending(), "the send waits for the deferred send");
        Assert.IsTrue(SendPendingAt(10f, false));
        Assert.IsFalse(IsSendPending());
        // Play 6 begins: the inbox and table of play 5 are released, sent no sooner than a second later.
        BeginPlay(6);
        _dirty = false;
        _sendPending = true;
        Assert.IsFalse(SendPendingAt(12f, false), "the live start goes out alone");
        Assert.IsFalse(SendPendingAt(12.9f, false));
        Assert.IsTrue(SendPendingAt(13f, false), "a second after the live start");
        _sendPending = true;
        Assert.IsFalse(SendPendingAt(13.5f, false), "at most one send per second");
        Assert.IsTrue(SendPendingAt(14f, false));
    }

    [TsukimiTest]
    public void ADueTableSendWaitsWhileTheNetworkIsClogged()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetReceiverForTest();
        ResetSendForTest();
        _sendPending = true;
        Assert.IsFalse(SendPendingAt(10f, true), "clogged: held back");
        Assert.AreEqual(10f, _cloggedSince);
        Assert.IsFalse(SendPendingAt(10.25f, true));
        Assert.IsTrue(SendPendingAt(10.5f, false), "sent once the network clears");
        Assert.AreEqual(-1f, _cloggedSince);
    }

    [TsukimiTest]
    public void OnlyTheOwnerOfBothObjectsSends()
    {
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        ResetReceiverForTest();
        ResetSendForTest();
        Networking.SetOwner(other, gameObject);
        _sendPending = true;
        Assert.IsFalse(SendPendingAt(10f, false), "not the Owner of the receiver: nothing is sent");
    }

    // ---- Tags by AI actors (docs/development/ai-fielders.md#tags) ----

    [TsukimiTest]
    public void AnAiFieldersTagIsCheckedAndSettledAsAPlayers()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetReceiverForTest();
        int actor = AiActorRules.ActorId(RosterRules.TeamHome, RosterRules.Role2B);
        _ctxRoles[RosterRules.RoleSlot(RosterRules.TeamHome, RosterRules.Role2B)] = actor;
        // The AI second baseman holds the ball since 106 (sequence 9, published by the host).
        PushHistoryForTest(8, HomePitcher, false, ContactRules.HoldFree, 0, 105.0);
        PushHistoryForTest(9, owner.playerId, true, ContactRules.HoldGlove, actor, 106.0);
        Vector3 at = new Vector3(1f, 1f, 38f);
        Assert.AreEqual(ResultAccepted, AcceptAiTag(actor, AwayRunner, 120, at, 107.0, ContactRules.HoldGlove, 9, owner.playerId));
        Assert.AreEqual(actor, GetLogEntry(0, LogSource), "the actor is the source");
        Assert.AreEqual(AwayRunner, GetLogEntry(0, LogTarget));
        Assert.AreEqual(1, GetInboxCount(), "handed to the engine");
        Assert.AreEqual(actor, GetInboxField(0, LogSource));
        Assert.AreEqual(ContactRules.TypeTagContactEnter, GetInboxField(0, LogType));
        Assert.AreEqual(120, GetInboxField(0, InboxArg), "with the runner's display delay");
        Assert.AreEqual(1, GetWatermark(5, actor), "its first event of the play");
        Assert.AreEqual(1, GetPendingAnnouncementCount(), "announced to everyone");
        // A second contact is the next event of that source, not a duplicate.
        Assert.AreEqual(ResultAccepted, AcceptAiTag(actor, AwayRunner, -1, at, 107.6, ContactRules.HoldGlove, 9, owner.playerId));
        Assert.AreEqual(2, GetWatermark(5, actor));
        Assert.AreEqual(2, GetInboxCount());
        // The same checks as for a player: the target, the hold, the role.
        Assert.AreEqual(RejectedTarget, AcceptAiTag(actor, AwayBatter, -1, at, 107.7, ContactRules.HoldGlove, 9, owner.playerId), "not a runner");
        Assert.AreEqual(RejectedHold, AcceptAiTag(actor, AwayRunner, -1, at, 107.8, ContactRules.HoldGlove, 7, HomePitcher), "that hold was the pitcher's");
        int other = AiActorRules.ActorId(RosterRules.TeamAway, RosterRules.Role2B);
        Assert.AreEqual(RejectedNotParticipant, AcceptAiTag(other, AwayRunner, -1, at, 107.9, ContactRules.HoldGlove, 9, owner.playerId), "an actor that fields nothing");
        // Only an AI actor comes in this way, and only with a ball query.
        Assert.AreEqual(RejectedSource, SubmitAiTag(HomePitcher, AwayRunner, -1, at, 108.0));
        Assert.AreEqual(PendingNotReady, SubmitAiTag(actor, AwayRunner, -1, at, 108.0), "no live play is known");
    }

    // ---- Packed sync (issue #40) ----

    // What one send of this Behaviour weighs by the simulation's estimate
    // (docs/development/clientsim-simulation.md: 4 B per Behaviour, each synced variable by its
    // type's width, an array 2 B and its elements), before the 1.1 factor.
    private int SentBytesForTest()
    {
        return 4 + 5 * 4 + 8 + (2 + _wireAt.Length * 2) + (2 + _wireShort.Length * 2) + (2 + _wireWideAt.Length * 2) + (2 + _wireWide.Length * 4)
            + (2 + _wireTimeAt.Length * 2) + (2 + _wireTime.Length * 4) + (2 + _wireFarAt.Length * 2) + (2 + _wireFar.Length * 8)
            + (2 + _wireVectorAt.Length * 2) + (2 + _wireVector.Length * 12);
    }

    // Three accepted events of two sources (a usual table during a play): the size of one send.
    [TsukimiTest]
    public void AUsualTableIsSentWithoutItsZerosAndFreeSlots()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetReceiverForTest();
        PutTouch(0, 1, 101.0);
        PutTag(1, 2, AwayRunner, 7);
        Read(HomePitcher);
        ClearRecords();
        PutTouch(0, 1, 102.0);
        Read(AwayRunner);
        Assert.AreEqual(3, GetInboxCount());
        RequestSerialization();
        Mimic.Deliver();
        Assert.AreEqual(2090, 4 + 5 * 4 + 7 * 2 + PackIntCapacity * 4 + PackTimeCapacity * 8 + PackVectorCapacity * 12, "the tables sent whole, as before");
        Assert.AreEqual(356, SentBytesForTest(), "bytes of one send (a change here is a change of the sync size)");
    }

    // A copy of every table, kept in arrays the test holds (a field would be the acting client's own).
    private void KeepTablesForTest(int[] _wireCopyInts, double[] _wireCopyTimes, Vector3[] _wireCopyVectors)
    {
        System.Array.Copy(_acks, 0, _wireCopyInts, 0, _acks.Length);
        System.Array.Copy(_log, 0, _wireCopyInts, WireLog, _log.Length);
        System.Array.Copy(_inbox, 0, _wireCopyInts, WireInbox, _inbox.Length);
        System.Array.Copy(_logTimes, 0, _wireCopyTimes, 0, MaxLog);
        System.Array.Copy(_inboxTimes, 0, _wireCopyTimes, MaxLog, MaxInbox);
        System.Array.Copy(_logPositions, 0, _wireCopyVectors, 0, MaxLog);
        System.Array.Copy(_inboxPositions, 0, _wireCopyVectors, MaxLog, MaxInbox);
    }

    // How many elements differ from the kept ones: ints and positions exactly, times by more
    // than tolerance seconds.
    private int TableDifferencesForTest(int[] _wireCopyInts, double[] _wireCopyTimes, Vector3[] _wireCopyVectors, double tolerance)
    {
        int differences = 0;
        for (int i = 0; i < _acks.Length; i++) if (_wireCopyInts[i] != _acks[i]) differences++;
        for (int i = 0; i < _log.Length; i++) if (_wireCopyInts[WireLog + i] != _log[i]) differences++;
        for (int i = 0; i < _inbox.Length; i++) if (_wireCopyInts[WireInbox + i] != _inbox[i]) differences++;
        for (int i = 0; i < MaxLog; i++)
        {
            if (!(System.Math.Abs(_wireCopyTimes[i] - _logTimes[i]) <= tolerance)) differences++;
            if (_wireCopyVectors[i] != _logPositions[i]) differences++;
        }
        for (int i = 0; i < MaxInbox; i++)
        {
            if (!(System.Math.Abs(_wireCopyTimes[MaxLog + i] - _inboxTimes[i]) <= tolerance)) differences++;
            if (_wireCopyVectors[MaxLog + i] != _inboxPositions[i]) differences++;
        }
        return differences;
    }

    private void ScrambleTablesForTest()
    {
        for (int i = 0; i < _acks.Length; i++) _acks[i] = 77;
        for (int i = 0; i < _log.Length; i++) _log[i] = 77;
        for (int i = 0; i < _inbox.Length; i++) _inbox[i] = 77;
        for (int i = 0; i < MaxLog; i++) { _logTimes[i] = 7.0; _logPositions[i] = Vector3.one; }
        for (int i = 0; i < MaxInbox; i++) { _inboxTimes[i] = 7.0; _inboxPositions[i] = Vector3.one; }
    }

    // Packing loses nothing: values of any size and sign, every position of a full table, and an
    // empty table, come back as they were (times within 0.1 ms, or exactly when far from the base).
    [TsukimiTest(maxSteps: 4000000)]
    public void PackedTablesComeBackAsTheyWere()
    {
        int[] keptInts = new int[PackIntCapacity];
        double[] keptTimes = new double[PackTimeCapacity];
        Vector3[] keptVectors = new Vector3[PackVectorCapacity];
        // Empty.
        PackWire();
        Assert.AreEqual(0, _wireAt.Length + _wireWideAt.Length + _wireTimeAt.Length + _wireFarAt.Length + _wireVectorAt.Length, "nothing is sent for empty tables");
        KeepTablesForTest(keptInts, keptTimes, keptVectors);
        ScrambleTablesForTest();
        Assert.IsTrue(UnpackWire());
        Assert.AreEqual(0, TableDifferencesForTest(keptInts, keptTimes, keptVectors, 0.0), "empty");
        // Small, negative, the 16-bit edges and beyond them, player and play ids that do not fit 16 bits.
        _acks[0] = ContactEvents.MaxSources;
        _logTotal = MaxLog;
        _inboxCount = MaxInbox;
        _acks[1] = 1073741923;
        _acks[3] = -2147483648;
        _acks[4] = 32767;
        _acks[5] = 32768;
        _acks[6] = -32768;
        _acks[7] = -32769;
        _acks[ContactEvents.TableLength - 1] = -1;
        _log[0] = 2147483647;
        _log[MaxLog * LogStride - 1] = 65536;
        _inbox[0] = -5;
        _inbox[MaxInbox * InboxStride - 1] = 40000;
        // Times: near the base on both sides (negative server times, across zero), exactly 1000 s
        // away and beyond (sent as they are), and across the wrap.
        _logTimes[0] = -2137381.25;
        _logTimes[1] = -2137381.2499;
        _logTimes[2] = -2137380.123456;
        _logTimes[3] = -2136381.25;
        _logTimes[4] = -2138381.2501;
        _logTimes[5] = 2147483.647;
        _logTimes[7] = -2137381.25 + 999.99987;
        _inboxTimes[0] = -2137381.25 - 999.99987;
        _inboxTimes[MaxInbox - 1] = 0.001;
        _logPositions[0] = new Vector3(0.001f, -12.3456f, 98.7654f);
        _logPositions[MaxLog - 1] = new Vector3(0f, 0f, -0.0001f);
        _inboxPositions[MaxInbox - 1] = new Vector3(1e6f, 2e-6f, -3f);
        PackWire();
        Assert.AreEqual(5, _wireAt.Length, "values that fit 16 bits");
        Assert.AreEqual(7, _wireWideAt.Length, "values that do not");
        Assert.AreEqual(5, _wireTimeAt.Length, "times within 1000 s of the first");
        Assert.AreEqual(4, _wireFarAt.Length, "times sent as they are");
        Assert.AreEqual(3, _wireVectorAt.Length);
        KeepTablesForTest(keptInts, keptTimes, keptVectors);
        ScrambleTablesForTest();
        Assert.IsTrue(UnpackWire());
        Assert.AreEqual(0, TableDifferencesForTest(keptInts, keptTimes, keptVectors, 0.0001), "mixed");
        Assert.AreEqual(-2137381.25, _logTimes[0], "the base itself is exact");
        Assert.AreEqual(-2136381.25, _logTimes[3], "1000 s away: exact");
        Assert.AreEqual(-2138381.2501, _logTimes[4]);
        Assert.AreEqual(2147483.647, _logTimes[5], "across the wrap: exact");
        Assert.AreEqual(0.001, _inboxTimes[MaxInbox - 1]);
        Assert.IsTrue(System.Math.Abs(_logTimes[2] - -2137380.123456) < 0.00001, "near the base: well within 0.1 ms");
        // Packing what was received again sends the same values (a new Owner sends what it holds).
        KeepTablesForTest(keptInts, keptTimes, keptVectors);
        PackWire();
        ScrambleTablesForTest();
        Assert.IsTrue(UnpackWire());
        Assert.AreEqual(0, TableDifferencesForTest(keptInts, keptTimes, keptVectors, 0.0), "sent again by a new Owner: unchanged");
        // Full: every element set.
        for (int i = 1; i < _acks.Length; i++) _acks[i] = i % 3 == 0 ? 100000 + i : -i - 1;
        for (int i = 0; i < _log.Length; i++) _log[i] = i + 1;
        for (int i = 0; i < _inbox.Length; i++) _inbox[i] = i % 5 == 0 ? -70000 - i : i + 1;
        for (int i = 0; i < MaxLog; i++) { _logTimes[i] = 500.0 + i * 0.37; _logPositions[i] = new Vector3(i + 1f, 0.5f, -i); }
        for (int i = 0; i < MaxInbox; i++) { _inboxTimes[i] = 400.0 + i * 1.01; _inboxPositions[i] = new Vector3(-i - 1f, 0.25f, i); }
        PackWire();
        Assert.AreEqual(PackIntCapacity, _wireAt.Length + _wireWideAt.Length, "every int is sent");
        // Only the part in use is read: what lies beyond the counts is not sent.
        _acks[0] = 1;
        _logTotal = 2;
        _inboxCount = 3;
        PackWire();
        Assert.AreEqual(1 + ContactEvents.SourceStride + 2 * LogStride + 3 * InboxStride, _wireAt.Length + _wireWideAt.Length);
        Assert.AreEqual(5, _wireTimeAt.Length + _wireFarAt.Length);
        Assert.AreEqual(5, _wireVectorAt.Length);
        _acks[0] = ContactEvents.MaxSources;
        _logTotal = MaxLog;
        _inboxCount = MaxInbox;
        PackWire();
        Assert.AreEqual(PackTimeCapacity, _wireTimeAt.Length);
        Assert.AreEqual(PackVectorCapacity, _wireVectorAt.Length);
        KeepTablesForTest(keptInts, keptTimes, keptVectors);
        ScrambleTablesForTest();
        Assert.IsTrue(UnpackWire());
        Assert.AreEqual(0, TableDifferencesForTest(keptInts, keptTimes, keptVectors, 0.0001), "full");
    }

    // Received lists that do not fit the tables are refused whole, never read past a table.
    [TsukimiTest]
    public void PackedListsThatDoNotFitAreInvalid()
    {
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        ResetReceiverForTest();
        PutTouch(0, 1, 101.0);
        Read(AwayRunner);
        RequestSerialization();
        Mimic.Deliver();
        Mimic.Become(other);
        Assert.AreEqual(1, GetInboxCount());
        Assert.AreEqual(0, GetInvalidReceivedCount());
        // A position beyond the last table.
        _wireAt[_wireAt.Length - 1] = (ushort)PackIntCapacity;
        OnDeserialization();
        Assert.AreEqual(1, GetInvalidReceivedCount(), "position outside the tables");
        Assert.AreEqual(0, GetInboxCount());
        Assert.AreEqual(0, GetAckPlayId());
        // Positions out of order (an earlier table after a later one).
        _wireAt = new ushort[2];
        _wireShort = new short[2];
        _wireAt[0] = (ushort)WireInbox;
        _wireAt[1] = 3;
        _wireShort[0] = 1;
        _wireShort[1] = 1;
        OnDeserialization();
        Assert.AreEqual(2, GetInvalidReceivedCount(), "positions out of order");
        // Lists of a pair with different lengths.
        _wireAt = new ushort[0];
        _wireShort = new short[1];
        OnDeserialization();
        Assert.AreEqual(3, GetInvalidReceivedCount(), "positions and values differ in number");
        _wireShort = new short[0];
        _wireVectorAt = new ushort[1];
        _wireVectorAt[0] = (ushort)PackVectorCapacity;
        _wireVector = new Vector3[1];
        OnDeserialization();
        Assert.AreEqual(4, GetInvalidReceivedCount(), "a position (Vector3) outside the tables");
    }

    // Owner packs, the other client unpacks: the same state. Then a late joiner, then the other
    // client as the new Owner sends what it received and the first Owner reads the same.
    [TsukimiTest(maxSteps: 4000000)]
    public void ThePackedStateReachesOthersLateJoinersAndComesBackFromANewOwner()
    {
        int[] keptInts = new int[PackIntCapacity];
        double[] keptTimes = new double[PackTimeCapacity];
        Vector3[] keptVectors = new Vector3[PackVectorCapacity];
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        ResetReceiverForTest();
        PutTouch(0, 1, 101.0);
        PutTag(1, 2, AwayRunner, 7);
        Read(HomePitcher);
        ClearRecords();
        PutTouch(0, 1, 102.5);
        PutTouch(1, 2, 80.0);
        Read(AwayRunner);
        Assert.AreEqual(RejectedTime, GetLastResult());
        KeepTablesForTest(keptInts, keptTimes, keptVectors);
        RequestSerialization();
        Mimic.Deliver();
        Mimic.Become(other);
        Assert.AreEqual(0, TableDifferencesForTest(keptInts, keptTimes, keptVectors, 0.0001), "another client");
        Assert.AreEqual(5, GetAckPlayId());
        Assert.AreEqual(3, GetInboxCount());
        Assert.AreEqual(4, GetLogTotal());
        Assert.AreEqual(RejectedTime, GetLogEntry(0, LogResult));
        Assert.IsTrue(IsSettled(5, HomePitcher, 2));
        Assert.IsTrue(IsSettled(5, AwayRunner, 2), "a rejected event is settled too");
        Assert.IsTrue(System.Math.Abs(GetInboxTime(2) - 102.5) < 0.0001);
        Assert.IsTrue(GetInboxPosition(2) == new Vector3(20f, 0.1f, 20f));
        VRCPlayerApi late = Mimic.Join();
        Mimic.Become(late);
        Assert.AreEqual(0, TableDifferencesForTest(keptInts, keptTimes, keptVectors, 0.0001), "a late joiner");
        Assert.AreEqual(3, GetInboxCount());
        Assert.AreEqual(0, GetInvalidReceivedCount());
        // The other client becomes the Owner and sends what it holds.
        Mimic.Become(other);
        KeepTablesForTest(keptInts, keptTimes, keptVectors);
        Networking.SetOwner(other, gameObject);
        _revision++;
        RequestSerialization();
        Mimic.Deliver();
        Mimic.Become(owner);
        Assert.AreEqual(0, TableDifferencesForTest(keptInts, keptTimes, keptVectors, 0.0), "from the new Owner: exactly what it held");
        Assert.AreEqual(3, GetInboxCount());
        Assert.AreEqual(0, GetInvalidReceivedCount());
    }

    private void UsualTableForTest()
    {
        _ackPlayId = 5;
        _acks[0] = 2;
        for (int i = 1; i <= 6; i++) _acks[i] = 10 + i;
        for (int i = 0; i < 4 * LogStride; i++) _log[i] = i + 1;
        for (int i = 0; i < 4 * InboxStride; i++) _inbox[i] = i + 1;
        for (int i = 0; i < 4; i++)
        {
            _logTimes[i] = 100.5 + i;
            _inboxTimes[i] = 100.5 + i;
            _logPositions[i] = Vector3.one;
            _inboxPositions[i] = Vector3.one;
        }
        _logNext = 4;
        _logTotal = 4;
        _inboxCount = 4;
    }

    // Packing and unpacking stay far below 0.5 ms (issue #40): a usual table (four log entries,
    // four waiting events; the limits include building it, about 0.07 ms) and a full one.
    [CostLimit(milliseconds: 0.5)]
    [TsukimiTest]
    public void PackingAUsualTableIsCheap()
    {
        UsualTableForTest();
        PackWire();
    }

    [CostLimit(milliseconds: 0.5)]
    [TsukimiTest]
    public void PackingAndUnpackingAUsualTableIsCheap()
    {
        UsualTableForTest();
        PackWire();
        Assert.IsTrue(UnpackWire());
    }

    private void FullTableForTest()
    {
        _acks[0] = ContactEvents.MaxSources;
        for (int i = 1; i < _acks.Length; i++) _acks[i] = i;
        for (int i = 0; i < _log.Length; i++) _log[i] = i + 1;
        for (int i = 0; i < _inbox.Length; i++) _inbox[i] = i + 1;
        for (int i = 0; i < MaxLog; i++) { _logTimes[i] = 500.0 + i; _logPositions[i] = Vector3.one; }
        for (int i = 0; i < MaxInbox; i++) { _inboxTimes[i] = 400.0 + i; _inboxPositions[i] = Vector3.one; }
        _logTotal = MaxLog;
        _inboxCount = MaxInbox;
    }

    // The worst case (every source, log entry and inbox slot in use; building it is 0.15 ms of the limit).
    [CostLimit(milliseconds: 1.3)]
    [TsukimiTest]
    public void PackingAndUnpackingAFullTable()
    {
        FullTableForTest();
        PackWire();
        Assert.IsTrue(UnpackWire());
    }
}
