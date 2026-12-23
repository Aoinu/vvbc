using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

// Issue #19: the batter's Hit when the catcher won the ownership race. The views of the owner are
// then split: nothing the batter serializes arrives anywhere, which a test writes by not letting
// it arrive. The runner delivers no network event and has no server clock, so the Hit event, its
// answer and the time of a reception are handed to the entry points below. Arrivals use a batter
// id of -1 so that applying them does not read the clock.
public partial class BallBehaviour
{
    // ---- The network entry points ----

    private const int AnswerSplit = HitAnswerSplit;
    private const int AnswerRefused = HitAnswerRefused;

    // The batter's Hit event (contact at the server time contact) arrives at the server time now.
    private bool HitEventArrives(int by, double now, double contact, int pitcher, int number, int sequence)
    {
        return ReceiveHitEvent(by, -1, true, now, new Vector3(0f, 1f, 0f), new Vector3(0f, 10f, 30f), Vector3.right, contact, 0.8f,
            pitcher, number, sequence);
    }

    // The snapshots that arrive next are received at the server time now.
    private void ReceptionsAt(double now)
    {
        _receiveNowKnown = true;
        _receiveNow = now;
    }

    // HitOwnerCheckSeconds after the Hit event: whether this client answers its batter.
    private bool OwnerAnswersTheHitEvent() { return PrepareHitAnswer(); }
    private int HitAnswerVerdict() { return _hitEventVerdict; }

    private void HitAnswerArrives(VRCPlayerApi by, int batter, int pitcher, int number, int verdict)
    {
        ReceiveHitAnswer(by, batter, pitcher, number, verdict);
    }

    // The sequence the Hit event of the Hit just queued carries (0: no event).
    private int AnnouncedHitSequence() { return HitEventSequence(); }

    // ---- Scenes ----

    // On a client that only watches: the catcher took the ball and its catch of pitch 7 is shown.
    private void TheCatchWonForTest(VRCPlayerApi pitcher, VRCPlayerApi catcher)
    {
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        pitchCatchHitWaitSeconds = 0f;
        AcceptedPitchForTest(pitcher.playerId, pitcher.playerId, 7);
        Networking.SetOwner(catcher, gameObject);
        ArriveOfPitch(2, PossessionState, HoldGlove, catcher.playerId, catcher.playerId, 10.05, pitcher.playerId, 7, true);
    }

    // On the catcher's client: it caught pitch 7, owns the ball and published the catch.
    private void TheCatcherCaughtForTest(VRCPlayerApi pitcher, VRCPlayerApi catcher)
    {
        pitchCatchHitWaitSeconds = 0f;
        AcceptedPitchForTest(pitcher.playerId, pitcher.playerId, 7);
        CatchPitchForTest(catcher.playerId);
    }

    // On the batter's client: it struck pitch 7 at 10.0, took the ball and published the Hit.
    private void TheBatterHitForTest(VRCPlayerApi pitcher, VRCPlayerApi batter)
    {
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        pitchCatchHitWaitSeconds = 0f;
        AcceptedPitchForTest(pitcher.playerId, pitcher.playerId, 7);
        QueueHit(Vector3.one, new Vector3(0f, 10f, 30f), Vector3.right, 10.0, batter.playerId, 0.8f, false);
    }

    // ---- The Hit event (the reproduction of the issue) ----

    // The catcher won the ownership race and its catch is shown on a third client. The batter's
    // Hit never arrives as a snapshot (the batter owns the ball only on its own client); only its
    // Hit event does.
    [TsukimiTest]
    public void TheBattersHitEventCancelsTheCatchThatWonTheOwnershipRace()
    {
        VRCPlayerApi pitcher = Mimic.Join();
        VRCPlayerApi batter = Mimic.Join();
        VRCPlayerApi catcher = Mimic.Join();
        VRCPlayerApi observer = Mimic.Join();
        Networking.SetOwner(pitcher, gameObject);
        Mimic.Become(observer);
        TheCatchWonForTest(pitcher, catcher);
        Assert.AreEqual(PossessionState, _acceptedKind, "the catch is shown: no snapshot of the batter arrives");
        Assert.AreEqual(catcher.playerId, LocalHolderId());
        Assert.IsTrue(HitEventArrives(batter.playerId, 10.2, 10.0, pitcher.playerId, 7, 2), "the Hit event is taken 0.2 s after the contact");
        Assert.AreEqual(HitState, _acceptedKind, "the catch never happened");
        Assert.AreEqual(batter.playerId, _acceptedPublisherId);
        Assert.AreEqual(10.0, _acceptedServerTime, "the batted flight starts at the contact");
        Assert.AreEqual(HoldFree, LocalHoldState());
        // What the catcher goes on to publish from that catch is ignored.
        ArriveOfPitch(3, ThrowState, HoldFree, 0, catcher.playerId, 10.6, pitcher.playerId, 7, true);
        Assert.AreEqual(HitState, _acceptedKind);
    }

    [TsukimiTest]
    public void TheOwnerRepublishesTheHitOfTheEventAsItsOwnStateAndAnswersTheBatter()
    {
        VRCPlayerApi pitcher = Mimic.Join();
        VRCPlayerApi batter = Mimic.Join();
        VRCPlayerApi catcher = Mimic.Join();
        Networking.SetOwner(pitcher, gameObject);
        Mimic.Become(catcher);
        TheCatcherCaughtForTest(pitcher, catcher);
        Assert.AreEqual(catcher.playerId, _acceptedPublisherId, "the catcher owns the ball and published its catch");
        int caught = _acceptedSequence;
        Assert.IsTrue(HitEventArrives(batter.playerId, 10.2, 10.0, pitcher.playerId, 7, 2));
        Assert.AreEqual(HitState, _acceptedKind, "the catch never happened");
        Assert.AreEqual(HoldFree, LocalHoldState());
        Assert.AreEqual(catcher.playerId, OwnerId());
        Assert.AreEqual(catcher.playerId, _acceptedPublisherId, "the owner sends the Hit as its own state");
        Assert.IsTrue(_acceptedSequence > caught);
        Assert.AreEqual((byte)HitState, _kind);
        Assert.AreEqual(catcher.playerId, _publisherId);
        Assert.AreEqual(10.0, _serverTime);
        // It still owns the ball when the check comes: the batter's ownership never came here.
        Assert.IsTrue(OwnerAnswersTheHitEvent(), "the batter is told that the views of the owner are split");
        Assert.AreEqual(AnswerSplit, HitAnswerVerdict());
    }

    [TsukimiTest]
    public void NoAnswerIsSentWhenTheBattersOwnershipArrived()
    {
        VRCPlayerApi pitcher = Mimic.Join();
        VRCPlayerApi batter = Mimic.Join();
        VRCPlayerApi catcher = Mimic.Join();
        Networking.SetOwner(pitcher, gameObject);
        Mimic.Become(catcher);
        TheCatcherCaughtForTest(pitcher, catcher);
        HitEventArrives(batter.playerId, 10.2, 10.0, pitcher.playerId, 7, 2);
        Networking.SetOwner(batter, gameObject);
        Assert.IsFalse(OwnerAnswersTheHitEvent(), "ordinary play: nothing more is sent");
    }

    [TsukimiTest]
    public void AHitEventOfAHitAlreadyKnownChangesNothing()
    {
        VRCPlayerApi pitcher = Mimic.Join();
        VRCPlayerApi batter = Mimic.Join();
        VRCPlayerApi observer = Mimic.Join();
        Networking.SetOwner(pitcher, gameObject);
        Mimic.Become(observer);
        pitchCatchHitWaitSeconds = 0f;
        AcceptedPitchForTest(pitcher.playerId, pitcher.playerId, 7);
        Networking.SetOwner(batter, gameObject);
        ArriveOfPitch(2, HitState, HoldFree, 0, batter.playerId, 10.0, pitcher.playerId, 7, false);
        Assert.AreEqual(HitState, _acceptedKind);
        Assert.IsTrue(HitEventArrives(batter.playerId, 10.2, 10.0, pitcher.playerId, 7, 2));
        Assert.AreEqual(2, _acceptedSequence);
        Assert.AreEqual(batter.playerId, _acceptedPublisherId);
        Assert.IsFalse(HasCandidates());
        Assert.IsFalse(OwnerAnswersTheHitEvent());
    }

    // The Hit event came first, and the batter's snapshot of that Hit (here its republish, one
    // sequence higher) carries values that went through another path: the transport may round
    // them differently (ClientSim Net sends synced doubles as 15-digit text and event values as
    // they are). It is the same Hit, so the flight and its contact sound are not started again.
    [TsukimiTest]
    public void TheSnapshotOfAHitKnownFromItsEventIsThatHitAgain()
    {
        VRCPlayerApi pitcher = Mimic.Join();
        VRCPlayerApi batter = Mimic.Join();
        VRCPlayerApi observer = Mimic.Join();
        Networking.SetOwner(pitcher, gameObject);
        Mimic.Become(observer);
        pitchCatchHitWaitSeconds = 0f;
        AcceptedPitchForTest(pitcher.playerId, pitcher.playerId, 7);
        Assert.IsTrue(HitEventArrives(batter.playerId, 10.2, 10.0, pitcher.playerId, 7, 2));
        Assert.AreEqual(HitState, _acceptedKind);
        Networking.SetOwner(batter, gameObject);
        _sequence = 3;
        _kind = (byte)HitState;
        _position = new Vector3(0f, 1f, 0f);
        _velocity = new Vector3(0f, 10f, 30f);
        _spin = Vector3.right;
        _serverTime = 10.000000000000002;
        _batterOrHolderId = -1;
        _hitStrengthOrWakeCoefficient = 0.8000001f;
        _hold = (byte)HoldFree;
        _publisherId = batter.playerId;
        _pitchPitcher = pitcher.playerId;
        _pitchNumber = 7;
        Assert.IsTrue(SameAsAccepted(), "one pitch is hit once: the Hit of the accepted Hit's pitch is that Hit");
        _pitchNumber = 8;
        Assert.IsFalse(SameAsAccepted(), "a Hit of another pitch is another Hit");
        _pitchNumber = 7;
        ReceiveSnapshot();
        Assert.AreEqual(3, _acceptedSequence, "the owner's snapshot is still accepted");
        Assert.AreEqual(batter.playerId, _acceptedPublisherId);
    }

    [TsukimiTest]
    public void OnlyAHitOfAPitchIsAnnounced()
    {
        VRCPlayerApi batter = Mimic.Join();
        // A knock, or a ball with no pitch behind it: the receivers' rules go by the pitch.
        QueueHit(Vector3.one, new Vector3(0f, 10f, 30f), Vector3.right, 10.0, batter.playerId, 0.8f, false);
        Assert.AreEqual(HitState, _acceptedKind);
        Assert.AreEqual(0, AnnouncedHitSequence());
        _lineage = LineageForTest(3, 7);
        QueueHit(Vector3.one, new Vector3(0f, 10f, 30f), Vector3.right, 12.0, batter.playerId, 0.8f, false);
        Assert.AreEqual(_acceptedSequence, AnnouncedHitSequence(), "the event carries the Hit's own sequence");
        Assert.IsTrue(AnnouncedHitSequence() > 0);
        localOnly = true;
        Assert.AreEqual(0, AnnouncedHitSequence(), "a LocalRig ball sends nothing");
    }

    // ---- The batter repairs a split ----

    [TsukimiTest]
    public void TheBatterTakesTheBallBackAndSendsTheHitAgainWhenTheOwnerAnswersASplit()
    {
        VRCPlayerApi pitcher = Mimic.Join();
        VRCPlayerApi batter = Mimic.Join();
        VRCPlayerApi catcher = Mimic.Join();
        Networking.SetOwner(pitcher, gameObject);
        Mimic.Become(batter);
        TheBatterHitForTest(pitcher, batter);
        Assert.AreEqual(HitState, _acceptedKind);
        int published = _acceptedSequence;
        // Every other client sees the catcher as the owner.
        Networking.SetOwner(catcher, gameObject);
        HitAnswerArrives(catcher, batter.playerId, pitcher.playerId, 7, AnswerSplit);
        RetakeWaitPassesForTest();
        Assert.AreEqual(batter.playerId, OwnerId(), "the batter takes the ball back");
        Assert.IsTrue(_acceptedSequence > published, "and sends its Hit again");
        Assert.AreEqual((byte)HitState, _kind);
        Assert.AreEqual(batter.playerId, _publisherId);
        Assert.AreEqual(10.0, _serverTime);
        // An answer about another pitch, or to another batter, changes nothing.
        int again = _acceptedSequence;
        HitAnswerArrives(catcher, batter.playerId, pitcher.playerId, 6, AnswerSplit);
        HitAnswerArrives(catcher, catcher.playerId, pitcher.playerId, 7, AnswerSplit);
        Assert.AreEqual(again, _acceptedSequence);
    }

    // Asking for the ball again has no effect on a client that already sees itself as its owner
    // (issue #60): its view follows the answering owner, which published the Hit as its own state.
    [TsukimiTest]
    public void ABatterThatSeesItselfAsTheOwnerFollowsTheOwnerThatAnswersASplit()
    {
        VRCPlayerApi pitcher = Mimic.Join();
        VRCPlayerApi batter = Mimic.Join();
        VRCPlayerApi catcher = Mimic.Join();
        Networking.SetOwner(pitcher, gameObject);
        Mimic.Become(batter);
        TheBatterHitForTest(pitcher, batter);
        Assert.AreEqual(batter.playerId, OwnerId());
        int published = _acceptedSequence;
        HitAnswerArrives(catcher, batter.playerId, pitcher.playerId, 7, AnswerSplit);
        Assert.AreEqual(catcher.playerId, OwnerId());
        Assert.AreEqual(HitState, _acceptedKind, "the Hit stands");
        Assert.AreEqual(published, _acceptedSequence, "and is not sent again");
    }

    // The batter struck the pitch right after another player's transfer, and that owner publishes
    // the Hit of the event before the batter has taken the ball.
    [TsukimiTest]
    public void AHitThatWaitsForTheBallIsNotRequestedOnceTheOwnerPublishedIt()
    {
        VRCPlayerApi pitcher = Mimic.Join();
        VRCPlayerApi batter = Mimic.Join();
        VRCPlayerApi catcher = Mimic.Join();
        Networking.SetOwner(pitcher, gameObject);
        Mimic.Become(batter);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        AcceptedPitchForTest(pitcher.playerId, pitcher.playerId, 7);
        Networking.SetOwner(catcher, gameObject);
        QueueHit(Vector3.one, new Vector3(0f, 10f, 30f), Vector3.right, 10.0, batter.playerId, 0.8f, false);
        Assert.IsTrue(_pending, "the request waits");
        Assert.AreEqual(2, AnnouncedHitSequence(), "the Hit event does not");
        int flight = flightSequence;
        _sequence = 3;
        _kind = (byte)HitState;
        _position = Vector3.one;
        _velocity = new Vector3(0f, 10f, 30f);
        _spin = Vector3.right;
        _serverTime = 10.0;
        _batterOrHolderId = batter.playerId;
        _hitStrengthOrWakeCoefficient = 0.8f;
        _hold = HoldFree;
        _publisherId = catcher.playerId;
        _pitchPitcher = pitcher.playerId;
        _pitchNumber = 7;
        ReceiveSnapshot();
        Assert.IsFalse(_pending);
        Assert.AreEqual(HitState, _acceptedKind);
        Assert.AreEqual(catcher.playerId, _acceptedPublisherId);
        Assert.AreEqual(flight, flightSequence, "the flight shown is not started again");
        RetakeWaitPassesForTest();
        Assert.AreEqual(catcher.playerId, OwnerId(), "nothing is requested");
    }

    // ---- A Hit that arrives more than two seconds late ----

    [TsukimiTest]
    public void AHitEventOlderThanTwoSecondsIsDiscardedAndTheOwnerRefusesIt()
    {
        VRCPlayerApi pitcher = Mimic.Join();
        VRCPlayerApi batter = Mimic.Join();
        VRCPlayerApi catcher = Mimic.Join();
        Networking.SetOwner(pitcher, gameObject);
        Mimic.Become(catcher);
        TheCatcherCaughtForTest(pitcher, catcher);
        int caught = _acceptedSequence;
        Assert.IsFalse(HitEventArrives(batter.playerId, 12.1, 10.0, pitcher.playerId, 7, 2));
        Assert.AreEqual(PossessionState, _acceptedKind, "the catch stands");
        Assert.AreEqual(catcher.playerId, LocalHolderId());
        Assert.IsTrue(OwnerAnswersTheHitEvent(), "the batter is told");
        Assert.AreEqual(AnswerRefused, HitAnswerVerdict());
        // The owner's state is sent once more, for the batter to take.
        _ResolveOwnershipConflict();
        Assert.IsTrue(_acceptedSequence > caught);
        Assert.AreEqual((byte)PossessionState, _kind);
        Assert.AreEqual(catcher.playerId, _publisherId);
    }

    // The device case: the batter's Hit reached the others 3.4 s after the contact, when the
    // batter took the ball back, and replaced the catch and the return throw.
    [TsukimiTest]
    public void AHitSnapshotOlderThanTwoSecondsDoesNotReplaceTheCatch()
    {
        VRCPlayerApi pitcher = Mimic.Join();
        VRCPlayerApi batter = Mimic.Join();
        VRCPlayerApi catcher = Mimic.Join();
        VRCPlayerApi observer = Mimic.Join();
        Networking.SetOwner(pitcher, gameObject);
        Mimic.Become(observer);
        TheCatchWonForTest(pitcher, catcher);
        Networking.SetOwner(batter, gameObject);
        ReceptionsAt(13.4);
        ArriveOfPitch(4, HitState, HoldFree, 0, batter.playerId, 10.0, pitcher.playerId, 7, false);
        Assert.AreEqual(PossessionState, _acceptedKind, "the ball does not turn into a batted ball after the play went on");
        Assert.AreEqual(catcher.playerId, LocalHolderId());
    }

    [TsukimiTest]
    public void AHitSnapshotWithinTwoSecondsStillCancelsTheCatch()
    {
        VRCPlayerApi pitcher = Mimic.Join();
        VRCPlayerApi batter = Mimic.Join();
        VRCPlayerApi catcher = Mimic.Join();
        VRCPlayerApi observer = Mimic.Join();
        Networking.SetOwner(pitcher, gameObject);
        Mimic.Become(observer);
        TheCatchWonForTest(pitcher, catcher);
        Networking.SetOwner(batter, gameObject);
        ReceptionsAt(11.9);
        ArriveOfPitch(4, HitState, HoldFree, 0, batter.playerId, 10.0, pitcher.playerId, 7, false);
        Assert.AreEqual(HitState, _acceptedKind);
        Assert.AreEqual(HoldFree, LocalHoldState());
    }

    [TsukimiTest]
    public void ThePublisherOfTheCatchTakesTheBallBackFromAHitThatCameTooLate()
    {
        VRCPlayerApi pitcher = Mimic.Join();
        VRCPlayerApi batter = Mimic.Join();
        VRCPlayerApi catcher = Mimic.Join();
        Networking.SetOwner(pitcher, gameObject);
        Mimic.Become(catcher);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        TheCatcherCaughtForTest(pitcher, catcher);
        int caught = _acceptedSequence;
        Networking.SetOwner(batter, gameObject);
        ReceptionsAt(13.4);
        ArriveOfPitch(caught + 1, HitState, HoldFree, 0, batter.playerId, 10.0, pitcher.playerId, 7, false);
        Assert.AreEqual(PossessionState, _acceptedKind);
        Assert.AreEqual(catcher.playerId, LocalHolderId(), "the ball stays in the glove");
        RetakeWaitPassesForTest();
        Assert.AreEqual(catcher.playerId, OwnerId(), "taken back from the batter");
        Assert.IsTrue(_acceptedSequence > caught + 1, "and published above the late Hit");
        Assert.AreEqual(catcher.playerId, _publisherId);
    }

    // The catch side never received the Hit and goes on publishing its catch: for two seconds the
    // Hit comes first on a client that knows it, then the catch side's state stands there too.
    [TsukimiTest]
    public void AfterTwoSecondsTheCatchSidesStateStandsOverAHitThatNeverReachedIt()
    {
        VRCPlayerApi pitcher = Mimic.Join();
        VRCPlayerApi batter = Mimic.Join();
        VRCPlayerApi catcher = Mimic.Join();
        VRCPlayerApi observer = Mimic.Join();
        Networking.SetOwner(pitcher, gameObject);
        Mimic.Become(observer);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        pitchCatchHitWaitSeconds = 0f;
        AcceptedPitchForTest(pitcher.playerId, pitcher.playerId, 7);
        Networking.SetOwner(batter, gameObject);
        ArriveOfPitch(2, HitState, HoldFree, 0, batter.playerId, 10.0, pitcher.playerId, 7, false);
        Assert.AreEqual(HitState, _acceptedKind);
        Networking.SetOwner(catcher, gameObject);
        ReceptionsAt(11.0);
        ArriveOfPitch(3, PossessionState, HoldGlove, catcher.playerId, catcher.playerId, 10.9, pitcher.playerId, 7, true);
        Assert.AreEqual(HitState, _acceptedKind, "within two seconds the Hit comes first");
        ReceptionsAt(12.6);
        ArriveOfPitch(4, ThrowState, HoldFree, 0, catcher.playerId, 12.5, pitcher.playerId, 7, true);
        Assert.AreEqual(ThrowState, _acceptedKind, "later the catch side's state stands");
        Assert.AreEqual(catcher.playerId, _acceptedPublisherId);
    }

    [TsukimiTest]
    public void TheBatterFollowsTheCatchSideWhenItsHitIsRefused()
    {
        VRCPlayerApi pitcher = Mimic.Join();
        VRCPlayerApi batter = Mimic.Join();
        VRCPlayerApi catcher = Mimic.Join();
        Networking.SetOwner(pitcher, gameObject);
        Mimic.Become(batter);
        TheBatterHitForTest(pitcher, batter);
        Assert.AreEqual(batter.playerId, OwnerId(), "the batter sees itself as the owner");
        HitAnswerArrives(catcher, batter.playerId, pitcher.playerId, 7, AnswerRefused);
        Assert.AreEqual(catcher.playerId, OwnerId(), "its view of the owner is handed to the catch side");
        // The owner's state, sent once more after its answer, is taken now.
        ArriveOfPitch(_acceptedSequence + 1, PossessionState, HoldGlove, catcher.playerId, catcher.playerId, 10.05, pitcher.playerId, 7, true);
        Assert.AreEqual(PossessionState, _acceptedKind, "the batter's screen follows the catch side");
        Assert.AreEqual(catcher.playerId, LocalHolderId());
    }

    // ---- The two-second limit on server times that wrap ----

    [TsukimiTest]
    public void TheHitLimitIsMeasuredAcrossTheServerTimeWrap()
    {
        VRCPlayerApi pitcher = Mimic.Join();
        VRCPlayerApi batter = Mimic.Join();
        VRCPlayerApi catcher = Mimic.Join();
        VRCPlayerApi observer = Mimic.Join();
        Networking.SetOwner(pitcher, gameObject);
        Mimic.Become(observer);
        TheCatchWonForTest(pitcher, catcher);
        // The contact 0.05 s before the wrap; the event arrives 3.0 s and then 1.0 s after it.
        Assert.IsFalse(HitEventArrives(batter.playerId, -2147480.698, 2147483.598, pitcher.playerId, 7, 2), "3.0 s late across the wrap");
        Assert.AreEqual(PossessionState, _acceptedKind);
        Assert.IsTrue(HitEventArrives(batter.playerId, -2147482.698, 2147483.598, pitcher.playerId, 7, 2), "1.0 s after the contact across the wrap");
        Assert.AreEqual(HitState, _acceptedKind);
    }
}
