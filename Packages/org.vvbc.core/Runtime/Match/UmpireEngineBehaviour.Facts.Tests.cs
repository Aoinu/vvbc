using Tsukimi;
using UnityEngine;

// What the engine does with facts it saw, could not see, or saw only partly
// (docs/development/automatic-umpire.md): the ground contact of a flight, the base contacts of a
// runner or fielder at a past time, the force at the time it was made, and a swing that could not
// be measured. An unobserved fact is never filled in: the umpire decides. A normal play is still
// ruled automatically.
public partial class UmpireEngineBehaviour
{
    // ---- Ground contact of the batted ball ----

    [TsukimiTest]
    public void AFlyCatchStandsWhenTheFlightWasNotSeenFromTheHit()
    {
        // Seen from the hit, no ground contact before the catch: out.
        NewGameForTest();
        double hit = HitPitchForTest(1, 101.0);
        CatchForTest(1, TSS, hit + 2.5, FieldPoint(30f, 30f));
        PassForTest(hit + 3.5);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeCatch), "a normal fly is still caught automatically");

        // This client never flew the batted ball (no start, no contact seen): not known.
        NewGameForTest();
        PitchForTest(1, 101.0);
        ResultForTest(11, 1, ContactRules.PitchFlagContact | ContactRules.PitchFlagSwing, 101.45);
        HistForTest(MatchBallQueryBehaviour.KindHit, 1, 0, 11, 101.45, Vector3.zero);
        CatchForTest(1, TSS, 103.95, FieldPoint(30f, 30f));
        PassForTest(105.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeCatch), "a ground contact that was not observed did not happen: caught");
        Assert.AreEqual(1, OutsForTest());
        Assert.IsTrue(NotedForTest(NoteGroundUnknown), "the default is logged");

        // Seen starting longer after the hit than the ball can catch up: not known either.
        NewGameForTest();
        PitchForTest(1, 101.0);
        ResultForTest(11, 1, ContactRules.PitchFlagContact | ContactRules.PitchFlagSwing, 101.45);
        HistForTest(MatchBallQueryBehaviour.KindHit, 1, 0, 11, 101.45, Vector3.zero);
        ObserveStart(ObsBatted, TP, 1, 101.45 + flightCatchUpSeconds + 0.5);
        CatchForTest(1, TSS, 106.0, FieldPoint(30f, 30f));
        PassForTest(107.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeCatch), "a flight shown from the catch-up window only: caught");
    }

    [TsukimiTest]
    public void ABounceCatchAndALateOrOldGroundContact()
    {
        // Caught on the bounce: no out (fair by the catch position).
        NewGameForTest();
        double hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(30f, 30f), hit + 1.5);
        CatchForTest(1, TSS, hit + 2.0, FieldPoint(32f, 32f));
        PassForTest(hit + 3.0);
        Assert.IsFalse(RuledForTest(PlayRules.JudgeCatch));
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFairBall));

        // This client's flight touched the ground after the catch (its copy flew on until the
        // possession arrived): the catch was first, out.
        NewGameForTest();
        hit = HitPitchForTest(1, 101.0);
        CatchForTest(1, TSS, hit + 2.0, FieldPoint(30f, 30f));
        GroundForTest(true, TP, 1, FieldPoint(31f, 31f), hit + 2.3);
        PassForTest(hit + 3.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeCatch), "a ground contact after the catch");

        // A received hit whose catch-up stopped at the ground: the contact shows right after the
        // late start, so the real one may be anywhere since the hit; a catch in between is unknown.
        NewGameForTest();
        PitchForTest(1, 101.0);
        ResultForTest(11, 1, ContactRules.PitchFlagContact | ContactRules.PitchFlagSwing, 101.45);
        HistForTest(MatchBallQueryBehaviour.KindHit, 1, 0, 11, 101.45, Vector3.zero);
        ObserveStart(ObsBatted, TP, 1, 101.95);
        GroundForTest(true, TP, 1, FieldPoint(8f, 8f), 101.97);
        CatchForTest(1, TP, 101.8, FieldPoint(8f, 8f));
        PassForTest(103.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeCatch), "the order is not known: the catch stands");
        Assert.AreEqual(1, OutsForTest());

        // Catch and ground within the tolerance: the catch stands.
        NewGameForTest();
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(20f, 20f), hit + 2.0);
        CatchForTest(1, TSS, hit + 2.03, FieldPoint(20f, 20f));
        PassForTest(hit + 3.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeCatch));
    }

    [TsukimiTest]
    public void GroundContactsAreKeptPerFlightAndAcrossAnOwnerChange()
    {
        // The previous pitch's batted ball landed; this pitch's fly is caught clean.
        NewGameForTest();
        double hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(60f, -3f), hit + 2.0);
        PassForTest(hit + 3.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFoul));
        hit = HitPitchForTest(2, 110.0);
        CatchForTest(2, TSS, hit + 2.5, FieldPoint(30f, 30f));
        PassForTest(hit + 3.5);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeCatch), "another flight's contact is not this one's");

        // The Owner changes while the fly is in the air: the new Owner flew it too.
        NewGameForTest();
        hit = HitPitchForTest(1, 101.0);
        ResetLocal();
        _logResetPlayId = 1;
        BeginPlay(1);
        CatchForTest(1, TSS, hit + 2.5, FieldPoint(30f, 30f));
        PassForTest(hit + 3.5);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeCatch), "what this client saw survives the Owner change");

        // A client that saw only the landing (it joined during the flight): before it, unknown;
        // a catch after it is after the bounce.
        NewGameForTest();
        PitchForTest(1, 101.0);
        ResultForTest(11, 1, ContactRules.PitchFlagContact | ContactRules.PitchFlagSwing, 101.45);
        HistForTest(MatchBallQueryBehaviour.KindHit, 1, 0, 11, 101.45, Vector3.zero);
        GroundForTest(true, TP, 1, FieldPoint(30f, 30f), 103.0);
        CatchForTest(1, TSS, 103.5, FieldPoint(32f, 32f));
        PassForTest(104.5);
        Assert.IsFalse(RuledForTest(PlayRules.JudgeCatch));
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFairBall), "caught after the contact it saw");
    }

    [TsukimiTest]
    public void AThirdStrikeCatchStandsWhenThePitchWasNotSeen()
    {
        NewGameForTest();
        CallPitchForTest(1, ContactRules.PitchFlagZoneStrike, 101.0);
        CallPitchForTest(2, ContactRules.PitchFlagZoneStrike, 105.0);
        // The third pitch's flight was never flown here (the release not seen).
        HistForTest(MatchBallQueryBehaviour.KindHandPitch, 3, 0, 0, 109.0, Vector3.zero);
        ResultForTest(11, 3, ContactRules.PitchFlagSwing, 109.5);
        PassForTest(110.0);
        CatchForTest(3, TC, 109.6, Vector3.zero);
        PassForTest(111.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeStrikeoutCaught), "a catch with the pitch's ground unknown stands");
        Assert.AreEqual(1, OutsForTest());
        Assert.AreEqual(0, _p[PlayRules.PendingStrikeout]);
    }

    // ---- Base contacts at a past time ----

    [TsukimiTest]
    public void ContactsAtAPastTimeComeFromTheTimelineNotTheCurrentBits()
    {
        // The current bits disagree with the runner's last event (an Enter still on the way):
        // after that event the contact is not known, so the tagged runner is safe.
        NewGameWithRunnersForTest(11, 0, 0);
        ExitForTest(11, 1, 101.0);
        MaskForTest(11, 1 << 1);
        TagForTest(T1B, 11, 104.0, -1);
        PassForTest(105.0);
        Assert.AreEqual(0, OutsForTest(), "never read as off the base");
        Assert.IsFalse(IsRefused(11));
        Assert.IsTrue(NotedForTest(NoteTouchUnknown), "the default is logged");

        // No collector for the runner: not known.
        NewGameWithRunnersForTest(11, 0, 0);
        MaskForTest(11, -1);
        TagForTest(T1B, 11, 104.0, -1);
        PassForTest(105.0);
        Assert.AreEqual(0, OutsForTest());
        Assert.IsTrue(NotedForTest(NoteTouchUnknown));

        // Off the base by the play's snapshot and no event since: tagged out.
        NewGameWithRunnersForTest(11, 0, 0);
        MaskForTest(11, 0);
        TakeSnapshot(100.0);
        TagForTest(T1B, 11, 104.0, -1);
        PassForTest(105.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeTagOut), "known off the base the whole time");

        // The current bits say "on the base" but the snapshot said "off" and no event explains
        // it: the change is on its way, so its time is not known.
        NewGameWithRunnersForTest(11, 0, 0);
        MaskForTest(11, 0);
        TakeSnapshot(100.0);
        MaskForTest(11, 1 << 1);
        TagForTest(T1B, 11, 104.0, -1);
        PassForTest(105.0);
        Assert.AreEqual(0, OutsForTest());
        Assert.IsTrue(NotedForTest(NoteTouchUnknown));
    }

    [TsukimiTest]
    public void AnEventTheSnapshotHadNotReceivedFollowsIt()
    {
        // A fielder's Enter detected in the frame of the snapshot, whose bits do not have it yet:
        // touching from then on, not unknown.
        NewGameWithRunnersForTest(11, 0, 0);
        MaskForTest(12, 0);
        TakeSnapshot(AtForTest(102.0));
        EnterForTest(12, 1, 102.0);
        Assert.AreEqual(TouchYes, TouchAt(12, 1, AtForTest(103.0)));

        // Still on its way at the snapshot (within decisionDelaySeconds before it): the same.
        NewGameWithRunnersForTest(11, 0, 0);
        MaskForTest(12, 0);
        TakeSnapshot(AtForTest(102.0));
        EnterForTest(12, 1, 102.0 - decisionDelaySeconds * 0.5);
        Assert.AreEqual(TouchYes, TouchAt(12, 1, AtForTest(103.0)));

        // The snapshot that already has it agrees too.
        NewGameWithRunnersForTest(11, 0, 0);
        MaskForTest(12, 1 << 1);
        TakeSnapshot(AtForTest(102.0));
        EnterForTest(12, 1, 102.0 - decisionDelaySeconds * 0.5);
        Assert.AreEqual(TouchYes, TouchAt(12, 1, AtForTest(103.0)));

        // Longer before it, the snapshot must have it: off then means an event is missing.
        NewGameWithRunnersForTest(11, 0, 0);
        MaskForTest(12, 0);
        TakeSnapshot(AtForTest(102.0));
        EnterForTest(12, 1, 102.0 - decisionDelaySeconds * 2.0);
        Assert.AreEqual(TouchUnknown, TouchAt(12, 1, AtForTest(103.0)));
    }

    // ---- Loading a pass (issue #66) ----

    // Whatever order the inbox has: each event is in the log once, and exactly those still in the inbox are marked.
    [TsukimiTest]
    public void TheLogTakesEachInboxEventOnceInAnyOrder()
    {
        NewGameForTest();
        for (int i = 1; i <= 5; i++) Ingest(11, i, ContactRules.TypeBaseTouchEnter, 0, 1, ContactRules.PartCapsule, 0, 101.0 + i);
        Assert.AreEqual(5, _evCount);
        System.Array.Clear(_evInInbox, 0, _evCount);
        _ingestNext = 0;
        // Event 2 was handed back; the others come in another order, with a new one of another player among them.
        Ingest(11, 4, ContactRules.TypeBaseTouchEnter, 0, 1, ContactRules.PartCapsule, 0, 105.0);
        Ingest(11, 5, ContactRules.TypeBaseTouchEnter, 0, 1, ContactRules.PartCapsule, 0, 106.0);
        Ingest(12, 1, ContactRules.TypeBaseTouchEnter, 0, 2, ContactRules.PartCapsule, 0, 107.0);
        Ingest(11, 1, ContactRules.TypeBaseTouchEnter, 0, 1, ContactRules.PartCapsule, 0, 102.0);
        Ingest(11, 3, ContactRules.TypeBaseTouchEnter, 0, 1, ContactRules.PartCapsule, 0, 104.0);
        Assert.AreEqual(6, _evCount);
        for (int i = 0; i < 6; i++) Assert.IsTrue(_evInInbox[i] == (i != 1), "entry " + i);
        Assert.AreEqual(12, _evSource[5]);
    }

    private PlayerEventCollectorBehaviour collectorForTest;     // the test world's collector

    // The contact bits cover the roster snapshot, the runners and, in practice, everyone with a collector.
    [TsukimiTest]
    public void TheContactBitsCoverTheRosterTheRunnersAndInPracticeEveryone()
    {
        Mimic.Join();
        MatchEventReceiverBehaviour inbox = receiver;
        NewGameWithRunnersForTest(11, 0, 0);
        receiver = inbox;
        receiver.RegisterCollector(collectorForTest);
        collectorForTest.SetProgramVariable("sourceId", 12);
        collectorForTest.SetTouchMaskLocal(4);
        LoadMasks();
        Assert.AreEqual(18, _maskCount, "nine of each team, the runner among them");
        for (int r = 0; r < 9; r++) Assert.IsTrue(MaskIndex(11 + r) >= 0 && MaskIndex(21 + r) >= 0);
        Assert.AreEqual(4, _maskValue[MaskIndex(12)]);
        Assert.AreEqual(-1, _maskValue[MaskIndex(11)], "no collector: not known");
        Assert.IsTrue(_maskComplete[0] && _maskComplete[17]);
        // A runner who is not in the snapshot (a correction): listed as well, once.
        int slot = RunnerRules.FindActiveByPlayer(_p, 11);
        _p[RunnerRules.At(slot, RunnerRules.Player)] = 45;
        LoadMasks();
        Assert.AreEqual(19, _maskCount);
        Assert.IsTrue(MaskIndex(45) >= 0);
        // Somebody outside the match counts only in practice.
        collectorForTest.SetProgramVariable("sourceId", 50);
        LoadMasks();
        Assert.AreEqual(-1, MaskIndex(50));
        _p[PlayRules.Practice] = 1;
        LoadMasks();
        Assert.AreEqual(20, _maskCount);
        Assert.AreEqual(4, _maskValue[MaskIndex(50)]);
        _logIncomplete = true;
        LoadMasks();
        Assert.IsFalse(_maskComplete[0], "the log lost events: nobody's timeline is complete by itself");
        // The next play has its own snapshot.
        BeginPlay(2);
        _p[PlayRules.Practice] = 0;
        for (int i = 0; i < RosterRules.RoleTableLength; i++) _p[PlayRules.SnapRoles + i] = 0;
        for (int i = 0; i < RosterRules.OrderTableLength; i++) _p[PlayRules.SnapBatters + i] = 0;
        LoadMasks();
        Assert.AreEqual(1, _maskCount, "only the runner");
    }

    // The most a play can have: ten fielding roles with an AI on eight of them, the eight players it stands in for
    // (they bat), the batting side's ten, and four runners who left the roster since.
    [TsukimiTest]
    public void TheContactListHasRoomForEverybodyOfAPlay()
    {
        Mimic.Join();
        MatchEventReceiverBehaviour inbox = receiver;
        NewGameForTest();
        receiver = inbox;
        for (int i = 0; i < RosterRules.RoleTableLength; i++) _p[PlayRules.SnapRoles + i] = 100 + i;
        for (int i = 0; i < RosterRules.OrderTableLength; i++) _p[PlayRules.SnapBatters + i] = i < 8 ? 200 + i : 100 + i;
        for (int s = 0; s < RunnerRules.SlotCount; s++)
        {
            _p[RunnerRules.At(s, RunnerRules.Status)] = RunnerRules.StatusActive;
            _p[RunnerRules.At(s, RunnerRules.Player)] = 300 + s;
        }
        LoadMasks();
        Assert.AreEqual(32, _maskCount);
        for (int s = 0; s < RunnerRules.SlotCount; s++) Assert.IsTrue(MaskIndex(300 + s) >= 0, "runner " + s);
        Assert.IsTrue(MaskIndex(207) >= 0 && MaskIndex(119) >= 0);
    }

    [TsukimiTest]
    public void ANewOwnersIncompleteLogIsNotGuessed()
    {
        NewGameWithRunnersForTest(11, 0, 0);
        ExitForTest(11, 1, 101.0);
        _logIncomplete = true;
        LoadCompleteness();
        TagForTest(T2B, 11, 104.0, -1);
        PassForTest(105.0);
        Assert.AreEqual(0, OutsForTest(), "events the previous Owner handed back may be missing");
        Assert.IsTrue(NotedForTest(NoteTouchUnknown));
    }

    [TsukimiTest(maxSteps: 5000000)]
    public void AnOverflowingLogKeepsABaselineOfWhatItDrops()
    {
        NewGameWithRunnersForTest(11, 0, 0);
        ExitForTest(11, 1, 101.0);
        for (int i = 0; i < _evCount; i++) _evAcked[i] = true;
        // A bystander fills the log; the runner's exit is the oldest handed-back event and leaves.
        for (int n = 0; n < MaxEvents; n++)
        {
            EventForTest(29, ContactRules.TypeBaseTouchEnter, 0, 2, ContactRules.PartCapsule, 0, 102.0 + n * 0.01);
            _evAcked[_evCount - 1] = true;
        }
        Assert.IsTrue(_baseCount > 0, "the dropped contact became a baseline");
        Assert.AreEqual(MaxEvents, _evCount, "the log stays bounded");
        Assert.AreEqual(TouchNo, TouchAt(11, 1, 104.0), "off first since the exit");
        Assert.AreEqual(TouchUnknown, TouchAt(11, 1, 100.5), "before the baseline: not known");
        TagForTest(T2B, 11, 104.0, -1);
        PassForTest(105.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeTagOut));
    }

    // ---- The force at the time it was made ----

    // Runner on first, ground ball to second: the second baseman holds the ball on second (T2),
    // throws to first, the batter-runner is out there (T3), the runner reaches second (T4).
    private double ForceThenOutBehindForTest(bool secondBasemanEventsLate)
    {
        NewGameWithRunnersForTest(11, 0, 0);
        double hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(20f, 12f), hit + 0.3);
        EnterForTest(T1B, 1, hit + 0.2);
        if (!secondBasemanEventsLate) EnterForTest(T2B, 2, hit + 0.5);
        CatchForTest(1, T2B, hit + 0.8, FieldPoint(19.4f, 19.4f));
        CatchForTest(1, T1B, hit + 1.4, FieldPoint(27f, 0.5f));
        EnterForTest(14, 1, hit + 2.0);
        EnterForTest(11, 2, hit + 2.5);
        return hit;
    }

    [TsukimiTest]
    public void AForceMadeBeforeTheOutBehindStaysAForce()
    {
        // T2 force at second, T3 out at first: a double play. Removing the force at T3 does not
        // change what happened at T2 (before, the force was read at the time of the pass).
        double hit = ForceThenOutBehindForTest(false);
        PassForTest(hit + 3.5);
        Assert.AreEqual(2, OutsForTest(), "double play");
        Assert.AreEqual(0, OnBaseForTest(2));
        Assert.AreEqual(0, OnBaseForTest(1));

        // The same, but a pass already ran after T3 with everything known up to then: the force
        // at second is still found at T2.
        hit = ForceThenOutBehindForTest(false);
        PassForTest(hit + 2.0);
        PassForTest(hit + 3.5);
        Assert.AreEqual(2, OutsForTest(), "decided in time order, whatever the passes");
    }

    [TsukimiTest]
    public void AnOlderForceArrivingAfterALaterRulingIsDroppedAndLogged()
    {
        // The second baseman's contact arrives after the out at first (T3) was ruled, before the
        // runner's arrival is decided. At T2 the runner was forced: that is a force out, but the
        // state already has the out behind, so the rules refuse it. The state is not rewound and
        // the runner is not given second by the arrival (which reading the force now did).
        double hit = ForceThenOutBehindForTest(true);
        PassForTest(hit + 2.1);
        Assert.AreEqual(1, OutsForTest(), "the out at first");
        Assert.AreEqual(1, BaseOfForTest(11), "the runner's arrival is not decided yet");
        EnterForTest(T2B, 2, hit + 0.5);
        PassForTest(hit + 3.5);
        Assert.AreEqual(1, OutsForTest(), "never rewound");
        Assert.AreEqual(1, BaseOfForTest(11), "not advanced past a force that was made");
        Assert.IsTrue(NotedForTest(NoteRulingRefused), "it is dropped and logged");
        Assert.IsFalse(HasOpenAdjudication(), "and flags nothing at the commit");
        int seq = _seq;
        PassForTest(hit + 5.0);
        Assert.AreEqual(seq, _seq, "the refused ruling is not sent again");
        Assert.AreEqual(1, BaseOfForTest(11));
    }

    [TsukimiTest]
    public void AForceWithTheFieldersContactUnknownIsSafeForARunnerWhoArrived()
    {
        // The first baseman holds the ball; whether he stood on the base is not known (his bits
        // disagree with the snapshot, no event): the runner who reached the base is safe.
        NewGameForTest();
        double hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(10f, 10f), hit + 0.4);
        MaskForTest(T1B, 1 << 1);
        CatchForTest(1, T1B, hit + 1.0, FieldPoint(27f, 0.5f));
        EnterForTest(11, 1, hit + 2.0);
        PassForTest(hit + 3.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFairBall));
        Assert.AreEqual(0, OutsForTest(), "no force out on an unknown contact");
        Assert.IsTrue(RuledForTest(PlayRules.JudgeForceSafe), "the runner's arrival is recorded: safe");
        Assert.AreEqual(1, BaseOfForTest(11));
        Assert.IsTrue(NotedForTest(NoteTouchUnknown), "the default is logged");

        // No arrival of the runner recorded at all: out.
        NewGameForTest();
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(10f, 10f), hit + 0.4);
        MaskForTest(T1B, 1 << 1);
        CatchForTest(1, T1B, hit + 1.0, FieldPoint(27f, 0.5f));
        PassForTest(hit + 3.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeForceOut), "the runner never reached the base: out");
        Assert.AreEqual(1, OutsForTest());

        // The runner reached the base before the hold began: safe whatever the contact.
        NewGameForTest();
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(10f, 10f), hit + 0.4);
        MaskForTest(T1B, 1 << 1);
        EnterForTest(11, 1, hit + 2.0);
        CatchForTest(1, T1B, hit + 2.5, FieldPoint(27f, 0.5f));
        PassForTest(hit + 3.5);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeForceSafe), "the runner first is still decided");
    }

    [TsukimiTest]
    public void ForcesAtSecondThirdAndHomeAtTheirTimes()
    {
        // Bases loaded, fielders on second, third and home before they catch the ball.
        NewGameWithRunnersForTest(11, 12, 13);
        double hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(6f, 6f), hit + 0.3);
        EnterForTest(TC, 0, hit + 0.4);
        CatchForTest(1, TC, hit + 1.0, Vector3.zero);
        EnterForTest(13, 0, hit + 1.5);
        EnterForTest(T3B, 3, hit + 0.6);
        CatchForTest(1, T3B, hit + 1.8, FieldPoint(0f, 27f));
        EnterForTest(12, 3, hit + 2.4);
        PassForTest(hit + 3.5);
        Assert.AreEqual(2, OutsForTest(), "force at home, then at third");
        Assert.AreEqual(0, _p[PlayRules.DRuns]);
    }

    // ---- The swing ----

    [TsukimiTest]
    public void ASwingNotMeasuredIsNoSwingUnlessTheBatMadeContact()
    {
        NewGameForTest();
        CallPitchForTest(1, ContactRules.PitchFlagSwingUnknown, 101.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeBall), "outside, swing not known: a ball");
        CallPitchForTest(2, ContactRules.PitchFlagSwingUnknown | ContactRules.PitchFlagZoneStrike, 105.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeCalledStrike), "in the zone, swing not known: a called strike");
        Assert.AreEqual(1, BallsForTest());
        Assert.AreEqual(1, StrikesForTest());
        // Contact reported, the swing not measured and no hit accepted: a swinging strike.
        PitchForTest(3, 109.0);
        ResultForTest(11, 3, ContactRules.PitchFlagContact | ContactRules.PitchFlagSwingUnknown, 109.45);
        PassForTest(110.0);
        Assert.AreEqual(0, _lastOutRulings, "waits for the hit");
        PassForTest(112.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeSwingingStrike), "a pitch reported with contact is always a swing");
        Assert.AreEqual(2, StrikesForTest());
    }

    [TsukimiTest]
    public void ABouncedPitchIsABallUnlessTheBatterSwung()
    {
        NewGameForTest();
        CallPitchForTest(1, ContactRules.PitchFlagBounced | ContactRules.PitchFlagZoneStrike, 101.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeBall), "in the dirt, no swing");
        CallPitchForTest(2, ContactRules.PitchFlagBounced | ContactRules.PitchFlagSwing, 105.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeSwingingStrike), "a swing at the plate after the bounce");
        Assert.AreEqual(1, BallsForTest());
        Assert.AreEqual(1, StrikesForTest());
        // The bounced pitch hit after the bounce: the ball's hit decides (a batted ball).
        double hit = HitPitchForTest(3, 109.0);
        GroundForTest(true, TP, 3, FieldPoint(60f, -3f), hit + 2.0);
        PassForTest(hit + 3.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFoul), "the hit is ruled as a batted ball");
    }
}
