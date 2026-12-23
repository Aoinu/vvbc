using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

// Ownership contests: local fielding actions taken before ownership is granted, and
// snapshots that arrive out of order or from players who are not the owner.
// RecordPending stands for "ownership was requested but not granted yet": the test
// runner applies Networking.SetOwner at once, so the request itself is not made here.
public partial class BallBehaviour
{
    // A snapshot received from the network.
    private void Arrive(int sequence, int kind, int hold, int holder, int publisher, double time)
    {
        ArriveAt(sequence, kind, hold, holder, publisher, time, new Vector3(sequence, 1f, 0f));
    }

    // The same, at a given position, so that a republished state can carry identical content.
    private void ArriveAt(int sequence, int kind, int hold, int holder, int publisher, double time, Vector3 position)
    {
        _sequence = sequence;
        _kind = (byte)kind;
        _position = position;
        _velocity = Vector3.zero;
        _spin = Vector3.zero;
        _serverTime = time;
        _batterOrHolderId = kind == PossessionState ? holder : -1;
        _hitStrengthOrWakeCoefficient = 0f;
        _hold = (byte)hold;
        _publisherId = publisher;
        ReceiveSnapshot();
    }

    [TsukimiTest]
    public void ALocalCatchSurvivesASnapshotFromTheOldOwner()
    {
        VRCPlayerApi a = Mimic.Join();
        VRCPlayerApi b = Mimic.Join();
        Mimic.Become(b);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        EnterHold(HoldGlove, b.playerId, Vector3.zero);
        RecordPending(PossessionState, Vector3.one, Vector3.zero, Vector3.zero, 10.0, -1, 0f, HoldGlove, b.playerId);
        Arrive(4, PitchState, HoldFree, 0, a.playerId, 9.0);
        Assert.AreEqual(4, _acceptedSequence, "the owner's state is still the network truth");
        Assert.IsTrue(_pending, "the catch is still waiting for ownership");
        Assert.AreEqual(HoldGlove, LocalHoldState(), "and is still shown");
        Assert.AreEqual(b.playerId, LocalHolderId());
    }

    [TsukimiTest]
    public void ACatchIsPublishedWhenOwnershipArrivesAfterAnOldOwnerSnapshot()
    {
        VRCPlayerApi a = Mimic.Join();
        VRCPlayerApi b = Mimic.Join();
        Mimic.Become(b);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        EnterHold(HoldGlove, b.playerId, Vector3.zero);
        RecordPending(PossessionState, Vector3.one, Vector3.zero, Vector3.zero, 10.0, -1, 0f, HoldGlove, b.playerId);
        Arrive(4, PitchState, HoldFree, 0, a.playerId, 9.0);
        Networking.SetOwner(b, gameObject);
        Assert.IsFalse(_pending);
        Assert.AreEqual((byte)PossessionState, _kind, "the catch is sent");
        Assert.AreEqual(b.playerId, _publisherId);
        Assert.AreEqual(b.playerId, SyncedHolderId());
        Assert.AreEqual(5, _sequence, "above the old owner's snapshot");
        Assert.AreEqual(HoldGlove, LocalHoldState());
    }

    [TsukimiTest]
    public void CatchTransferAndThrowWhileOwnershipIsPendingPublishTheThrow()
    {
        VRCPlayerApi a = Mimic.Join();
        VRCPlayerApi b = Mimic.Join();
        Mimic.Become(b);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        EnterHold(HoldGlove, b.playerId, Vector3.zero);
        RecordPending(PossessionState, Vector3.one, Vector3.zero, Vector3.zero, 10.0, -1, 0f, HoldGlove, b.playerId);
        Arrive(4, PitchState, HoldFree, 0, a.playerId, 9.0);
        EnterHold(HoldHand, b.playerId, Vector3.forward * 0.05f);
        RecordPending(PossessionState, Vector3.one, Vector3.forward * 0.05f, Vector3.zero, 10.5, -1, 0f, HoldHand, b.playerId);
        ExitHold();
        Vector3 throwVelocity = new Vector3(0f, 3f, 30f);
        RecordPending(ThrowState, Vector3.one, throwVelocity, Vector3.right, 11.0, -1, 0f, HoldFree, 0);
        Arrive(5, PitchState, HoldFree, 0, a.playerId, 9.5);
        Assert.IsTrue(_pending, "the throw is still waiting");
        Assert.AreEqual(ThrowState, _pendingKind);
        Assert.AreEqual(HoldFree, LocalHoldState(), "the old owner's snapshot does not re-attach the ball");
        Networking.SetOwner(b, gameObject);
        Assert.AreEqual((byte)ThrowState, _kind, "the final throw is sent, not the catch");
        Assert.AreEqual(throwVelocity, _velocity);
        Assert.AreEqual(11.0, _serverTime);
        Assert.AreEqual(b.playerId, _publisherId);
        Assert.IsFalse(IsHeld());
    }

    [TsukimiTest]
    public void AStaleNotificationDoesNotCancelACatchThatWinsOwnership()
    {
        Mimic.Join();
        VRCPlayerApi b = Mimic.Join();
        VRCPlayerApi c = Mimic.Join();
        Mimic.Become(b);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        EnterHold(HoldGlove, b.playerId, Vector3.zero);
        RecordPending(PossessionState, Vector3.one, Vector3.zero, Vector3.zero, 10.0, -1, 0f, HoldGlove, b.playerId);
        // An earlier transfer to c is reported before the transfer to b.
        Networking.SetOwner(c, gameObject);
        Assert.IsTrue(_pending, "a notification alone does not decide the contest");
        Assert.AreEqual(HoldGlove, LocalHoldState());
        Networking.SetOwner(b, gameObject);
        Assert.AreEqual((byte)PossessionState, _kind);
        Assert.AreEqual(b.playerId, _publisherId);
        Assert.AreEqual(HoldGlove, LocalHoldState());
    }

    [TsukimiTest]
    public void AnOlderCandidateDoesNotReplaceANewerOneFromTheSamePublisher()
    {
        VRCPlayerApi a = Mimic.Join();
        VRCPlayerApi b = Mimic.Join();
        VRCPlayerApi observer = Mimic.Join();
        Networking.SetOwner(a, gameObject);
        Mimic.Become(observer);
        Arrive(3, PitchState, HoldFree, 0, a.playerId, 1.0);
        Arrive(7, PossessionState, HoldGlove, b.playerId, b.playerId, 3.0);
        Arrive(5, ThrowState, HoldFree, 0, b.playerId, 2.0);
        Assert.AreEqual(3, _acceptedSequence, "b is not the owner yet");
        Networking.SetOwner(b, gameObject);
        Assert.AreEqual(7, _acceptedSequence, "the newest snapshot of b is taken");
        Assert.AreEqual(PossessionState, _acceptedKind);
        Assert.AreEqual(b.playerId, LocalHolderId());
    }

    [TsukimiTest]
    public void ALateJoinerDoesNotTakeAFirstSnapshotFromANonOwner()
    {
        VRCPlayerApi a = Mimic.Join();
        VRCPlayerApi b = Mimic.Join();
        VRCPlayerApi late = Mimic.Join();
        Networking.SetOwner(a, gameObject);
        Mimic.Become(late);
        Arrive(9, PossessionState, HoldGlove, b.playerId, b.playerId, 5.0);
        Assert.AreEqual(0, _acceptedSequence, "b's snapshot is not confirmed");
        Assert.IsFalse(IsHeld());
        Arrive(6, ThrowState, HoldFree, 0, a.playerId, 4.0);
        Assert.AreEqual(6, _acceptedSequence, "the owner's snapshot is taken");
        Assert.AreEqual(a.playerId, _acceptedPublisherId);
    }

    [TsukimiTest]
    public void TheConfirmedOwnerWinsDespiteALowerSequenceAndThenDoesNotRollBack()
    {
        VRCPlayerApi a = Mimic.Join();
        VRCPlayerApi b = Mimic.Join();
        VRCPlayerApi observer = Mimic.Join();
        Networking.SetOwner(b, gameObject);
        Mimic.Become(observer);
        Arrive(10, PossessionState, HoldGlove, b.playerId, b.playerId, 5.0);
        Assert.AreEqual(10, _acceptedSequence);
        Arrive(8, PossessionState, HoldGlove, a.playerId, a.playerId, 5.1);
        Assert.AreEqual(10, _acceptedSequence, "a is not the owner here yet");
        Networking.SetOwner(a, gameObject);
        Assert.AreEqual(8, _acceptedSequence, "the confirmed owner's state despite the lower sequence");
        Assert.AreEqual(a.playerId, LocalHolderId());
        Arrive(7, ThrowState, HoldFree, 0, a.playerId, 4.0);
        Assert.AreEqual(8, _acceptedSequence, "an older snapshot of the owner does not roll back");
        Assert.AreEqual(a.playerId, LocalHolderId());
    }

    [TsukimiTest]
    public void ADelayedPossessionOfTheSamePublisherDoesNotUndoItsThrow()
    {
        VRCPlayerApi a = Mimic.Join();
        VRCPlayerApi observer = Mimic.Join();
        Networking.SetOwner(a, gameObject);
        Mimic.Become(observer);
        Arrive(12, ThrowState, HoldFree, 0, a.playerId, 6.0);
        Arrive(11, PossessionState, HoldHand, a.playerId, a.playerId, 5.5);
        Assert.AreEqual(ThrowState, _acceptedKind);
        Assert.IsFalse(IsHeld());
    }

    [TsukimiTest]
    public void TheSameSnapshotIsNotAppliedTwice()
    {
        VRCPlayerApi a = Mimic.Join();
        VRCPlayerApi b = Mimic.Join();
        VRCPlayerApi observer = Mimic.Join();
        Networking.SetOwner(a, gameObject);
        Mimic.Become(observer);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        Arrive(4, PossessionState, HoldGlove, a.playerId, a.playerId, 2.0);
        Assert.AreEqual(HoldGlove, LocalHoldState());
        // The ball is moved locally (for example by a later local event); a duplicate must
        // not re-run the possession.
        ExitHold();
        Arrive(4, PossessionState, HoldGlove, a.playerId, a.playerId, 2.0);
        Assert.AreEqual(HoldFree, LocalHoldState(), "a duplicate of the accepted snapshot is ignored");
        Arrive(7, PossessionState, HoldGlove, b.playerId, b.playerId, 3.0);
        Arrive(7, PossessionState, HoldGlove, b.playerId, b.playerId, 3.0);
        Networking.SetOwner(b, gameObject);
        Assert.AreEqual(7, _acceptedSequence);
        Assert.AreEqual(b.playerId, LocalHolderId());
    }

    [TsukimiTest]
    public void APendingCatchThatIsNeverGrantedConvergesToTheOwnersState()
    {
        VRCPlayerApi a = Mimic.Join();
        VRCPlayerApi b = Mimic.Join();
        Mimic.Become(b);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        EnterHold(HoldGlove, b.playerId, Vector3.zero);
        RecordPending(PossessionState, Vector3.one, Vector3.zero, Vector3.zero, 10.0, -1, 0f, HoldGlove, b.playerId);
        Arrive(4, PossessionState, HoldGlove, a.playerId, a.playerId, 9.9);
        Assert.AreEqual(b.playerId, LocalHolderId(), "still the local catch while ownership is requested");
        // The bounded re-requests are used up and the ownership never came.
        _ownershipAttempts = maximumSerializationRetries;
        _CheckPendingOwnership();
        Assert.IsFalse(_pending);
        Assert.AreEqual(a.playerId, LocalHolderId(), "the owner's catch is shown");
        Assert.AreEqual(4, _acceptedSequence);
    }

    [TsukimiTest]
    public void APendingCatchLosesToAnotherPlayerNotifiedBeforeTheirSnapshot()
    {
        Mimic.Join();
        VRCPlayerApi b = Mimic.Join();
        VRCPlayerApi c = Mimic.Join();
        Mimic.Become(b);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        EnterHold(HoldGlove, b.playerId, Vector3.zero);
        RecordPending(PossessionState, Vector3.one, Vector3.zero, Vector3.zero, 10.0, -1, 0f, HoldGlove, b.playerId);
        Networking.SetOwner(c, gameObject);
        Arrive(6, PossessionState, HoldGlove, c.playerId, c.playerId, 10.1);
        Assert.AreEqual(6, _acceptedSequence, "c's state is the network truth");
        Assert.AreEqual(b.playerId, LocalHolderId(), "but the contest is not settled yet");
        _CheckPendingOwnership();
        Assert.IsFalse(_pending);
        Assert.AreEqual(c.playerId, LocalHolderId(), "converged on the confirmed owner");
    }

    [TsukimiTest]
    public void APendingCatchLosesToAnotherPlayerWhoseSnapshotCameFirst()
    {
        Mimic.Join();
        VRCPlayerApi b = Mimic.Join();
        VRCPlayerApi c = Mimic.Join();
        Mimic.Become(b);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        EnterHold(HoldGlove, b.playerId, Vector3.zero);
        RecordPending(PossessionState, Vector3.one, Vector3.zero, Vector3.zero, 10.0, -1, 0f, HoldGlove, b.playerId);
        Arrive(6, PossessionState, HoldGlove, c.playerId, c.playerId, 10.1);
        Assert.AreEqual(0, _acceptedSequence, "c is not the owner yet: kept as a candidate");
        Networking.SetOwner(c, gameObject);
        Assert.AreEqual(6, _acceptedSequence, "taken when c becomes the owner");
        Assert.AreEqual(b.playerId, LocalHolderId());
        _CheckPendingOwnership();
        Assert.AreEqual(c.playerId, LocalHolderId());
    }

    [TsukimiTest]
    public void AnOwnerWithoutAnActionAdoptsTheStateSoALateJoinerReceivesIt()
    {
        VRCPlayerApi p = Mimic.Join();
        VRCPlayerApi x = Mimic.Join();
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        EnterHold(HoldGlove, p.playerId, Vector3.zero);
        QueueSnapshot(PossessionState, Vector3.one, Vector3.zero, Vector3.zero, 3.0, -1, 0f, HoldGlove, p.playerId);
        // Moved locally afterwards, so a re-applied snapshot would be visible.
        ExitHold();
        Mimic.Deliver();
        Mimic.Become(x);
        Assert.AreEqual(p.playerId, _acceptedPublisherId);
        // x becomes owner without a fielding action of its own (a pickup or an automatic transfer).
        Networking.SetOwner(x, gameObject);
        Assert.AreEqual(x.playerId, _publisherId, "the accepted state is republished as the owner's own");
        Assert.AreEqual(2, _sequence);
        Assert.AreEqual(p.playerId, SyncedHolderId(), "with the same content");
        Mimic.Deliver();
        Mimic.Become(p);
        Assert.AreEqual(x.playerId, _acceptedPublisherId);
        // The content equals the accepted state, but this ball no longer shows it: it converges.
        Assert.AreEqual(HoldGlove, LocalHoldState(), "a diverged ball converges on the republished state");
        Assert.AreEqual(p.playerId, LocalHolderId());
        VRCPlayerApi late = Mimic.Join();
        Mimic.Become(late);
        Assert.AreEqual(2, _acceptedSequence, "a late joiner accepts the owner's snapshot");
        Assert.AreEqual(p.playerId, LocalHolderId());
    }

    [TsukimiTest]
    public void ARepublishedStateRestoresAnObserverWhoseBallDiverged()
    {
        VRCPlayerApi a = Mimic.Join();
        VRCPlayerApi x = Mimic.Join();
        VRCPlayerApi observer = Mimic.Join();
        Networking.SetOwner(a, gameObject);
        Mimic.Become(observer);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        Vector3 at = new Vector3(2f, 1f, 3f);
        ArriveAt(4, PossessionState, HoldGlove, a.playerId, a.playerId, 2.0, at);
        Assert.AreEqual(a.playerId, LocalHolderId());
        // The local ball shows something else (for example a speculation that was dropped).
        ExitHold();
        Networking.SetOwner(x, gameObject);
        ArriveAt(5, PossessionState, HoldGlove, a.playerId, x.playerId, 2.0, at);
        Assert.AreEqual(x.playerId, _acceptedPublisherId);
        Assert.AreEqual(HoldGlove, LocalHoldState(), "the same accepted content is shown again");
        Assert.AreEqual(a.playerId, LocalHolderId());
    }

    [TsukimiTest]
    public void ARepublishedStateIsNotAppliedAgainWhileItIsShown()
    {
        VRCPlayerApi a = Mimic.Join();
        VRCPlayerApi x = Mimic.Join();
        VRCPlayerApi observer = Mimic.Join();
        Networking.SetOwner(a, gameObject);
        Mimic.Become(observer);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        Vector3 at = new Vector3(2f, 1f, 3f);
        ArriveAt(4, PossessionState, HoldGlove, a.playerId, a.playerId, 2.0, at);
        // EnterHold resets the remote-glove retries; clearing them marks whether it runs again.
        _holderGloveRetries = 0;
        Networking.SetOwner(x, gameObject);
        ArriveAt(5, PossessionState, HoldGlove, a.playerId, x.playerId, 2.0, at);
        Assert.AreEqual(5, _acceptedSequence);
        Assert.AreEqual(0, _holderGloveRetries, "the possession is not entered again");
        // A different content from the same owner is applied.
        ArriveAt(6, PossessionState, HoldHand, a.playerId, x.playerId, 2.5, at);
        Assert.AreEqual(HoldHand, LocalHoldState());
    }

    [TsukimiTest]
    public void ARepublishStashedUnderAnotherOwnerIsNotAppliedAgainWhenItsPublisherOwnsTheBall()
    {
        VRCPlayerApi a = Mimic.Join();
        VRCPlayerApi x = Mimic.Join();
        VRCPlayerApi observer = Mimic.Join();
        Networking.SetOwner(a, gameObject);
        Mimic.Become(observer);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        Vector3 at = new Vector3(2f, 1f, 3f);
        ArriveAt(4, PossessionState, HoldGlove, a.playerId, a.playerId, 2.0, at);
        _holderGloveRetries = 0;
        // Another player takes the ball; the first publisher's republish of the same state
        // arrives meanwhile and waits as its candidate, then that publisher owns the ball again.
        Networking.SetOwner(x, gameObject);
        ArriveAt(5, PossessionState, HoldGlove, a.playerId, a.playerId, 2.0, at);
        Assert.AreEqual(4, _acceptedSequence, "kept as a candidate while another player owns the ball");
        Networking.SetOwner(a, gameObject);
        Assert.AreEqual(5, _acceptedSequence, "the candidate is taken from the owner");
        Assert.AreEqual(0, _holderGloveRetries, "the shown possession is not entered again");
    }

    [TsukimiTest]
    public void ALateNotificationForAFormerOwnerDoesNotAdoptItsCandidate()
    {
        VRCPlayerApi a = Mimic.Join();
        VRCPlayerApi b = Mimic.Join();
        VRCPlayerApi c = Mimic.Join();
        VRCPlayerApi observer = Mimic.Join();
        Networking.SetOwner(a, gameObject);
        Mimic.Become(observer);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        Arrive(3, PitchState, HoldFree, 0, a.playerId, 1.0);
        Arrive(5, PossessionState, HoldGlove, b.playerId, b.playerId, 2.0);
        Assert.AreEqual(3, _acceptedSequence, "b's snapshot is a candidate");
        // Ownership went from b on to c; the notification for c is handled first.
        Networking.SetOwner(c, gameObject);
        // The notification of the earlier transfer to b arrives late.
        OnOwnershipTransferred(b);
        Assert.AreEqual(a.playerId, _acceptedPublisherId, "b no longer owns the ball: its candidate is not taken");
        Assert.AreEqual(3, _acceptedSequence);
        Assert.IsFalse(IsHeld());
        Arrive(2, PossessionState, HoldGlove, c.playerId, c.playerId, 2.5);
        Assert.AreEqual(c.playerId, _acceptedPublisherId, "converged on the current owner");
        Assert.AreEqual(c.playerId, LocalHolderId());
        // Further late notifications of b change nothing.
        OnOwnershipTransferred(b);
        Assert.AreEqual(c.playerId, LocalHolderId());
    }

    [TsukimiTest]
    public void ALateNotificationDoesNotDropALocalCatchThatOwnsTheBall()
    {
        VRCPlayerApi a = Mimic.Join();
        VRCPlayerApi b = Mimic.Join();
        Mimic.Become(b);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        EnterHold(HoldGlove, b.playerId, Vector3.zero);
        QueueSnapshot(PossessionState, Vector3.one, Vector3.zero, Vector3.zero, 10.0, -1, 0f, HoldGlove, b.playerId);
        Networking.SetOwner(b, gameObject);
        Assert.AreEqual(b.playerId, _acceptedPublisherId);
        // A notification about a, from before b took the ball, arrives now.
        OnOwnershipTransferred(a);
        Assert.IsFalse(_lossSuspected, "b is the owner now; nothing is in doubt");
        Assert.AreEqual(HoldGlove, LocalHoldState());
        Assert.AreEqual(b.playerId, LocalHolderId());
    }

    [TsukimiTest]
    public void ANewOwnerWithoutAnAcceptedStateTakesOverThePreviousOwnersSnapshot()
    {
        VRCPlayerApi a = Mimic.Join();
        VRCPlayerApi b = Mimic.Join();
        VRCPlayerApi n = Mimic.Join();
        Networking.SetOwner(a, gameObject);
        Mimic.Become(n);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        // n has seen a as the owner but accepted nothing: b's snapshot is only a candidate.
        Arrive(9, PossessionState, HoldGlove, b.playerId, b.playerId, 5.0);
        Assert.AreEqual(0, _acceptedSequence);
        // a's state was on its way when ownership passed to n without an action of n.
        Networking.SetOwner(n, gameObject);
        Assert.AreEqual(0, _acceptedSequence, "nothing to take over yet");
        Arrive(6, PossessionState, HoldGlove, a.playerId, a.playerId, 4.0);
        Assert.AreEqual(a.playerId, LocalHolderId(), "the previous owner's state is taken over");
        Assert.AreEqual(n.playerId, _publisherId, "and published as the new owner's own");
        Assert.AreEqual(10, _sequence, "above every sequence seen");
        Assert.AreEqual(a.playerId, SyncedHolderId());
        Assert.IsTrue(HasCandidates(), "b's snapshot is still not taken");
        // A later snapshot of a is now a conflict, not a second take-over.
        Arrive(7, ThrowState, HoldFree, 0, a.playerId, 4.5);
        Assert.AreEqual(10, _acceptedSequence);
        Assert.AreEqual(a.playerId, LocalHolderId());
        Mimic.Deliver();
        VRCPlayerApi late = Mimic.Join();
        Mimic.Become(late);
        Assert.AreEqual(n.playerId, _acceptedPublisherId, "a late joiner restores the new owner's state");
        Assert.AreEqual(a.playerId, LocalHolderId());
    }

    [TsukimiTest]
    public void ANewOwnerTakesOverACandidateItAlreadyHoldsFromThePreviousOwner()
    {
        VRCPlayerApi a = Mimic.Join();
        VRCPlayerApi n = Mimic.Join();
        Networking.SetOwner(a, gameObject);
        Mimic.Become(n);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        // The snapshot arrived while the owner could not be read, so it waits as a candidate.
        _sequence = 4;
        _kind = PossessionState;
        _position = Vector3.one;
        _velocity = Vector3.zero;
        _spin = Vector3.zero;
        _serverTime = 3.0;
        _hold = HoldGlove;
        _batterOrHolderId = a.playerId;
        _publisherId = a.playerId;
        StoreCandidate();
        _lastRemoteOwner = a.playerId;
        Networking.SetOwner(n, gameObject);
        Assert.AreEqual(a.playerId, LocalHolderId());
        Assert.AreEqual(n.playerId, _publisherId);
        Assert.AreEqual(5, _sequence);
    }

    [TsukimiTest]
    public void ANewOwnerTakesNothingOverWithoutAKnownPreviousOwner()
    {
        VRCPlayerApi a = Mimic.Join();
        VRCPlayerApi n = Mimic.Join();
        Networking.SetOwner(a, gameObject);
        Mimic.Become(n);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        // n never learned who owned the ball before it.
        _lastRemoteOwner = 0;
        Networking.SetOwner(n, gameObject);
        Arrive(6, PossessionState, HoldGlove, a.playerId, a.playerId, 4.0);
        Assert.AreEqual(0, _acceptedSequence, "no state is adopted without a basis");
        Assert.IsFalse(IsHeld());
        Assert.AreEqual(0, _publishedSequence, "nothing is published");
    }

    [TsukimiTest]
    public void ALostSpeculativeThrowIsStoppedAndNeverPublished()
    {
        VRCPlayerApi a = Mimic.Join();
        VRCPlayerApi b = Mimic.Join();
        VRCPlayerApi c = Mimic.Join();
        Networking.SetOwner(a, gameObject);
        Mimic.Become(b);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        Arrive(4, PitchState, HoldFree, 0, a.playerId, 9.0);
        EnterHold(HoldGlove, b.playerId, Vector3.zero);
        RecordPending(PossessionState, Vector3.one, Vector3.zero, Vector3.zero, 10.0, -1, 0f, HoldGlove, b.playerId);
        EnterHold(HoldHand, b.playerId, Vector3.forward * 0.05f);
        RecordPending(PossessionState, Vector3.one, Vector3.forward * 0.05f, Vector3.zero, 10.5, -1, 0f, HoldHand, b.playerId);
        // Released: ReleaseThrow shows the flight and re-asserts it on the next fixed step.
        ExitHold();
        _releaseReassert = true;
        RecordPending(ThrowState, Vector3.one, new Vector3(0f, 3f, 30f), Vector3.right, 11.0, -1, 0f, HoldFree, 0);
        // c wins the ball; its state has not arrived.
        Networking.SetOwner(c, gameObject);
        Assert.IsTrue(_pending, "the contest is settled by the delayed check, not the notification");
        _CheckPendingOwnership();
        Assert.IsFalse(_pending);
        Assert.IsFalse(_releaseReassert, "the local throw is stopped where it is");
        Assert.AreEqual(a.playerId, _acceptedPublisherId, "the throw was never accepted");
        Assert.AreNotEqual((byte)ThrowState, _kind, "nor sent");
        Assert.IsFalse(IsHeld());
        Arrive(2, PossessionState, HoldGlove, c.playerId, c.playerId, 10.4);
        Assert.AreEqual(c.playerId, LocalHolderId(), "the owner's later state is applied");
        Assert.AreEqual(HoldGlove, LocalHoldState());
    }

    [TsukimiTest]
    public void ALostSpeculativeThrowConvergesOnAnOwnerStateThatArrivedFirst()
    {
        VRCPlayerApi a = Mimic.Join();
        VRCPlayerApi b = Mimic.Join();
        VRCPlayerApi c = Mimic.Join();
        Networking.SetOwner(a, gameObject);
        Mimic.Become(b);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        EnterHold(HoldHand, b.playerId, Vector3.zero);
        RecordPending(PossessionState, Vector3.one, Vector3.zero, Vector3.zero, 10.0, -1, 0f, HoldHand, b.playerId);
        ExitHold();
        _releaseReassert = true;
        RecordPending(ThrowState, Vector3.one, new Vector3(0f, 3f, 30f), Vector3.right, 11.0, -1, 0f, HoldFree, 0);
        Arrive(3, PossessionState, HoldGlove, c.playerId, c.playerId, 10.4);
        Networking.SetOwner(c, gameObject);
        Assert.AreEqual(c.playerId, _acceptedPublisherId, "taken when c is confirmed");
        Assert.AreEqual(HoldFree, LocalHoldState(), "the local throw is still shown while unsettled");
        _CheckPendingOwnership();
        Assert.IsFalse(_releaseReassert);
        Assert.AreEqual(c.playerId, LocalHolderId(), "converged on the owner");
        Assert.AreEqual(HoldGlove, LocalHoldState());
    }

    [TsukimiTest]
    public void OwnerRechecksAreBounded()
    {
        Mimic.Join();
        for (int i = 0; i < 10; i++)
        {
            ScheduleOwnerRecheck();
            _ownerRecheckScheduled = false;
        }
        Assert.AreEqual(maximumSerializationRetries, _ownerRechecks);
    }

    [TsukimiTest]
    public void TheOwnerViewWatchReportsASplitAndAClientLeftBehind()
    {
        // The same owner, nothing newer over there: nothing to report.
        Assert.AreEqual(OwnerViewAgree, OwnerViewFinding(1, 10, 1, 10, 60f));
        Assert.AreEqual(OwnerViewAgree, OwnerViewFinding(1, 12, 1, 10, 60f), "this client saw more");
        // Two owners.
        Assert.AreEqual(OwnerViewSplit, OwnerViewFinding(1, 10, 2, 10, 0f));
        Assert.AreEqual(OwnerViewAgree, OwnerViewFinding(-1, 10, 2, 10, 0f), "an owner not known yet is no split");
        // The other client saw newer snapshots: in flight when something arrived here lately, lost otherwise.
        Assert.AreEqual(OwnerViewAgree, OwnerViewFinding(1, 10, 1, 11, 1f));
        Assert.AreEqual(OwnerViewBehind, OwnerViewFinding(1, 10, 1, 11, 3.5f));
    }

    // Issue #59: the owner reports the sequence it is about to send, and the report can arrive
    // before that snapshot when the ball was idle for a while.
    [TsukimiTest]
    public void AReportThatOvertookItsSnapshotIsNotBehind()
    {
        _maxSeenSequence = 519;
        Assert.AreEqual(OwnerViewBehind, OwnerViewFinding(1, 519, 1, 520, 4.578f), "only a reason to look again");
        NoteBehind(2, 1, 520);
        _maxSeenSequence = 520;
        Assert.IsFalse(BehindConfirmed(), "the snapshot arrived before the second look");
        Assert.IsFalse(BehindConfirmed(), "nothing waits any more");
    }

    [TsukimiTest]
    public void ASequenceThatNeverArrivesIsBehind()
    {
        _maxSeenSequence = 519;
        NoteBehind(2, 1, 520);
        NoteBehind(3, 1, 522);
        NoteBehind(4, 1, 521);
        _maxSeenSequence = 521;
        Assert.IsTrue(BehindConfirmed(), "the newest report decides");
        Assert.AreEqual(3, _behindBy);
        Assert.AreEqual(522, _behindSeen);
        Assert.IsFalse(BehindConfirmed(), "reported once");
    }

    // ---- A recall ends a split view of the owner (issue #60) ----

    [TsukimiTest]
    public void ARecallByAnotherPlayerEndsTheLocalActionAndHandsOverTheOwnerView()
    {
        VRCPlayerApi a = Mimic.Join();
        VRCPlayerApi b = Mimic.Join();
        Mimic.Become(b);
        // b sees itself as the owner and holds a catch nobody else knows of.
        Networking.SetOwner(b, gameObject);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        EnterHold(HoldGlove, b.playerId, Vector3.zero);
        RecordPending(PossessionState, Vector3.one, Vector3.zero, Vector3.zero, 10.0, -1, 0f, HoldGlove, b.playerId);
        Assert.IsTrue(FollowRecall(a));
        Assert.IsFalse(_pending, "the local action is dropped");
        Assert.AreEqual(HoldFree, LocalHoldState(), "the ball leaves the glove");
        Assert.AreEqual(a.playerId, OwnerId(), "the recalling player is the owner here");
        Arrive(9, PossessionState, HoldGlove, a.playerId, a.playerId, 20.0);
        Assert.AreEqual(9, _acceptedSequence, "and its possession is accepted");
        Assert.AreEqual(a.playerId, LocalHolderId());
        Assert.AreEqual(HoldGlove, LocalHoldState());
    }

    [TsukimiTest]
    public void ARecallIsNotFollowedByItsOwnPlayerOrByALocalOnlyBall()
    {
        VRCPlayerApi a = Mimic.Join();
        VRCPlayerApi b = Mimic.Join();
        Mimic.Become(b);
        Networking.SetOwner(b, gameObject);
        RecordPending(ThrowState, Vector3.one, Vector3.forward, Vector3.zero, 1.0, -1, 0f, HoldFree, 0);
        Assert.IsFalse(FollowRecall(b), "its own recall");
        localOnly = true;
        Assert.IsFalse(FollowRecall(a), "a local-only ball has no network owner to follow");
        Assert.IsTrue(_pending, "nothing was dropped");
        Assert.AreEqual(b.playerId, OwnerId());
    }

    // ---- Recall: nobody takes the ball back before the recalled possession arrives (issue #60) ----

    // Every timer of the wait after another player's transfer has run.
    private void RetakeWaitPassesForTest()
    {
        while (_retakeTimers > 0) _RetakeOwnership();
    }

    [TsukimiTest]
    public void ARecallBlocksTakingTheBallUntilTheRecalledPossessionArrives()
    {
        VRCPlayerApi a = Mimic.Join();
        VRCPlayerApi b = Mimic.Join();
        VRCPlayerApi c = Mimic.Join();
        Mimic.Become(b);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        Networking.SetOwner(c, gameObject);
        Assert.IsTrue(FollowRecall(a), "also on a client that did not hold the ball");
        Assert.IsTrue(_recallWait);
        Arrive(8, PossessionState, HoldGlove, c.playerId, c.playerId, 19.0);
        Assert.IsTrue(_recallWait, "another player's state does not end the wait");
        Arrive(9, PossessionState, HoldGlove, a.playerId, a.playerId, 20.0);
        Assert.IsFalse(_recallWait);
        Assert.AreEqual(a.playerId, LocalHolderId());
        _EndRecallWait();
        Assert.AreEqual(a.playerId, LocalHolderId(), "the timer changes nothing any more");
    }

    [TsukimiTest]
    public void AThrowThatOvertookTheRecalledPossessionEndsTheWait()
    {
        VRCPlayerApi a = Mimic.Join();
        VRCPlayerApi b = Mimic.Join();
        Mimic.Become(b);
        FollowRecall(a);
        Arrive(9, ThrowState, HoldFree, 0, a.playerId, 20.0);
        Assert.IsFalse(_recallWait);
    }

    [TsukimiTest]
    public void OnlyTheNewestRecallsTimerEndsTheWait()
    {
        VRCPlayerApi a = Mimic.Join();
        VRCPlayerApi b = Mimic.Join();
        VRCPlayerApi c = Mimic.Join();
        Mimic.Become(b);
        FollowRecall(a);
        FollowRecall(c);
        _EndRecallWait();
        Assert.IsTrue(_recallWait, "the first recall's timer");
        _EndRecallWait();
        Assert.IsFalse(_recallWait, "nothing arrived: the ball is free again");
    }

    // ---- The wait before the ball is taken back (issue #60) ----

    [TsukimiTest]
    public void ACatchRightAfterAnotherPlayersTransferIsRequestedOnceTheWaitIsOver()
    {
        VRCPlayerApi a = Mimic.Join();
        VRCPlayerApi b = Mimic.Join();
        Mimic.Join();
        VRCPlayerApi c = Mimic.Join();
        Mimic.Become(b);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        Networking.SetOwner(c, gameObject);
        EnterHold(HoldGlove, b.playerId, Vector3.zero);
        QueueSnapshot(PossessionState, Vector3.one, Vector3.zero, Vector3.zero, 10.0, -1, 0f, HoldGlove, b.playerId);
        Assert.AreEqual(c.playerId, OwnerId(), "not requested yet");
        Assert.IsTrue(_pending);
        Assert.AreEqual(b.playerId, LocalHolderId(), "but shown at once");
        // Another transfer starts the wait again.
        Networking.SetOwner(a, gameObject);
        _RetakeOwnership();
        Assert.AreEqual(a.playerId, OwnerId(), "the older transfer's timer");
        _RetakeOwnership();
        Assert.AreEqual(b.playerId, OwnerId());
        Assert.IsFalse(_pending);
        Assert.AreEqual(b.playerId, _acceptedPublisherId);
        Assert.AreEqual(PossessionState, _acceptedKind);
    }

    [TsukimiTest]
    public void ACatchAfterTheWaitIsRequestedAtOnce()
    {
        Mimic.Join();
        VRCPlayerApi b = Mimic.Join();
        VRCPlayerApi c = Mimic.Join();
        Mimic.Become(b);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        Networking.SetOwner(c, gameObject);
        RetakeWaitPassesForTest();
        EnterHold(HoldGlove, b.playerId, Vector3.zero);
        QueueSnapshot(PossessionState, Vector3.one, Vector3.zero, Vector3.zero, 10.0, -1, 0f, HoldGlove, b.playerId);
        Assert.AreEqual(b.playerId, OwnerId());
        Assert.IsFalse(_pending);
    }

    [TsukimiTest]
    public void NothingIsRequestedAfterTheWaitForAnActionThatEnded()
    {
        VRCPlayerApi a = Mimic.Join();
        VRCPlayerApi b = Mimic.Join();
        VRCPlayerApi c = Mimic.Join();
        Mimic.Become(b);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        Networking.SetOwner(c, gameObject);
        EnterHold(HoldGlove, b.playerId, Vector3.zero);
        QueueSnapshot(PossessionState, Vector3.one, Vector3.zero, Vector3.zero, 10.0, -1, 0f, HoldGlove, b.playerId);
        FollowRecall(a);
        RetakeWaitPassesForTest();
        Assert.AreEqual(a.playerId, OwnerId(), "the recalling player keeps the ball");
    }

    // ---- A requested send that is never made (issue #60) ----

    [TsukimiTest]
    public void ASendThatIsNeverMadeIsReportedOnce()
    {
        VRCPlayerApi a = Mimic.Join();
        VRCPlayerApi b = Mimic.Join();
        Networking.SetOwner(a, gameObject);
        _sendWaiting = false;
        _stallCheckScheduled = false;
        WatchSend();
        _sendWaiting = false;
        Assert.IsFalse(SendStalled(), "the send was made");
        WatchSend();
        // Made, and another one requested before the check: looked at once more.
        _sendWaiting = false;
        WatchSend();
        Assert.IsFalse(SendStalled(), "the newer send has not waited for a whole check");
        Assert.IsTrue(_stallCheckScheduled);
        Assert.IsTrue(SendStalled());
        Assert.IsFalse(SendStalled(), "once");
        WatchSend();
        Networking.SetOwner(b, gameObject);
        Assert.IsFalse(SendStalled(), "no longer the owner here");
    }

    // ---- A pitch catch against a Hit whose data is late or lost (issues #14, #15) ----

    // The pitch (pitcher, number) released by publisher is the accepted state and flies here.
    private void AcceptedPitchForTest(int publisher, int pitcher, int number)
    {
        _acceptedSequence = 1;
        _maxSeenSequence = 1;
        _acceptedKind = PitchState;
        _acceptedPublisherId = publisher;
        _acceptedLineage = LineageForTest(pitcher, number);
        _lineage = _acceptedLineage;
        _flightFromPitch = true;
    }

    // A snapshot received from the network that carries a pitch lineage.
    private void ArriveOfPitch(int sequence, int kind, int hold, int holder, int publisher, double time, int pitcher, int number, bool fromPitch)
    {
        _sequence = sequence;
        _kind = (byte)kind;
        _position = new Vector3(sequence, 1f, 0f);
        _velocity = Vector3.zero;
        _spin = Vector3.zero;
        _serverTime = time;
        _batterOrHolderId = kind == PossessionState ? holder : -1;
        _hitStrengthOrWakeCoefficient = CatchCode(fromPitch, false);
        _hold = (byte)hold;
        _publisherId = publisher;
        _pitchPitcher = pitcher;
        _pitchNumber = number;
        ReceiveSnapshot();
        _pitchPitcher = 0;
        _pitchNumber = 0;
    }

    // The local player catches the pitch flight in the glove.
    private void CatchPitchForTest(int local)
    {
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        _localFromPitch = true;
        EnterHold(HoldGlove, local, Vector3.zero);
        QueueSnapshot(PossessionState, Vector3.one, Vector3.zero, Vector3.zero, 10.0, -1, 0f, HoldGlove, local);
    }

    [TsukimiTest]
    public void AnOwnPitchCatchWaitsForTheNewOwnersStateAndAHitCancelsIt()
    {
        VRCPlayerApi pitcher = Mimic.Join();
        VRCPlayerApi batter = Mimic.Join();
        VRCPlayerApi catcher = Mimic.Join();
        Networking.SetOwner(pitcher, gameObject);
        Mimic.Become(catcher);
        pitchCatchHitWaitSeconds = 0f;
        AcceptedPitchForTest(pitcher.playerId, pitcher.playerId, 7);
        // The bat's contact moved the ball to the batter; the Hit itself has not arrived here.
        Networking.SetOwner(batter, gameObject);
        CatchPitchForTest(catcher.playerId);
        Assert.IsTrue(_pending);
        Assert.IsTrue(_catchPublishHeld, "the catch is neither requested nor published yet");
        Assert.AreEqual(batter.playerId, OwnerId(), "ownership is not taken back: the Hit would be dropped here");
        Assert.AreEqual(catcher.playerId, LocalHolderId(), "the catch is shown here meanwhile");
        Assert.AreEqual(1, _acceptedSequence);
        ArriveOfPitch(2, HitState, HoldFree, 0, batter.playerId, 9.9, pitcher.playerId, 7, false);
        Assert.IsFalse(_pending, "the catch never happened");
        Assert.IsFalse(_catchPublishHeld);
        Assert.AreEqual(HitState, _acceptedKind);
        Assert.AreEqual(HoldFree, LocalHoldState());
        _PublishHeldCatch();
        Assert.AreEqual(batter.playerId, OwnerId(), "nothing is requested for a cancelled catch");
        Assert.AreEqual(HitState, _acceptedKind);
    }

    [TsukimiTest]
    public void AHeldPitchCatchIsPublishedWhenTheOwnersStateDoesNotCome()
    {
        VRCPlayerApi pitcher = Mimic.Join();
        VRCPlayerApi batter = Mimic.Join();
        VRCPlayerApi catcher = Mimic.Join();
        Networking.SetOwner(pitcher, gameObject);
        Mimic.Become(catcher);
        AcceptedPitchForTest(pitcher.playerId, pitcher.playerId, 7);
        Networking.SetOwner(batter, gameObject);
        CatchPitchForTest(catcher.playerId);
        Assert.IsTrue(_catchPublishHeld);
        // Moving the ball to the hand meanwhile replaces the waiting catch; the wait goes on.
        QueueSnapshot(PossessionState, Vector3.one, Vector3.zero, Vector3.zero, 10.2, -1, 0f, HoldHand, catcher.playerId);
        Assert.IsTrue(_catchPublishHeld);
        Assert.AreEqual(batter.playerId, OwnerId());
        _CheckPendingOwnership();
        Assert.AreEqual(batter.playerId, OwnerId(), "the ownership check does not end the wait");
        _PublishHeldCatch();
        Assert.IsFalse(_catchPublishHeld);
        RetakeWaitPassesForTest();
        Assert.AreEqual(catcher.playerId, OwnerId());
        Assert.AreEqual(PossessionState, _acceptedKind);
        Assert.AreEqual(HoldHand, _acceptedHold, "the newest action is what is published");
        Assert.AreEqual(catcher.playerId, _acceptedPublisherId);
        Assert.IsTrue(_acceptedFromPitch);
    }

    [TsukimiTest]
    public void AHeldPitchCatchIsRequestedWhenTheOwnersStateIsNoHitOfThePitch()
    {
        VRCPlayerApi pitcher = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        VRCPlayerApi catcher = Mimic.Join();
        Networking.SetOwner(pitcher, gameObject);
        Mimic.Become(catcher);
        pitchCatchHitWaitSeconds = 0f;
        AcceptedPitchForTest(pitcher.playerId, pitcher.playerId, 7);
        Networking.SetOwner(other, gameObject);
        CatchPitchForTest(catcher.playerId);
        Assert.IsTrue(_catchPublishHeld);
        // The owner adopted the pitch as its own (an automatic transfer): nothing contradicts the catch.
        Arrive(2, PossessionState, HoldGlove, other.playerId, other.playerId, 9.9);
        Assert.IsFalse(_catchPublishHeld);
        RetakeWaitPassesForTest();
        Assert.AreEqual(catcher.playerId, OwnerId(), "the contest goes on as for any fielding action");
        Assert.AreEqual(catcher.playerId, _acceptedPublisherId);
        Assert.AreEqual(catcher.playerId, LocalHolderId());
    }

    // The catcher holds its catch of pitch 7 back while other owns the ball, and other's catch of
    // the same pitch arrives.
    private void OthersCatchReachesAHeldCatchForTest(VRCPlayerApi pitcher, VRCPlayerApi other, VRCPlayerApi catcher)
    {
        pitchCatchHitWaitSeconds = 0f;
        AcceptedPitchForTest(pitcher.playerId, pitcher.playerId, 7);
        Networking.SetOwner(other, gameObject);
        CatchPitchForTest(catcher.playerId);
        ArriveOfPitch(2, PossessionState, HoldGlove, other.playerId, other.playerId, 9.9, pitcher.playerId, 7, true);
    }

    [TsukimiTest]
    public void AHeldPitchCatchIsGivenUpWhenAnotherPlayersCatchOfThatPitchArrives()
    {
        VRCPlayerApi pitcher = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        VRCPlayerApi catcher = Mimic.Join();
        Networking.SetOwner(pitcher, gameObject);
        Mimic.Become(catcher);
        OthersCatchReachesAHeldCatchForTest(pitcher, other, catcher);
        Assert.IsFalse(_catchPublishHeld);
        Assert.IsFalse(_pending);
        Assert.AreEqual(other.playerId, LocalHolderId(), "the player who published first has the ball");
        _PublishHeldCatch();
        RetakeWaitPassesForTest();
        _CheckPendingOwnership();
        Assert.AreEqual(other.playerId, OwnerId(), "nothing is requested");
        Assert.AreEqual(other.playerId, LocalHolderId());
    }

    // The hold's timer ran right after the other player's transfer: the request still waits when
    // that player's catch arrives.
    [TsukimiTest]
    public void AReleasedPitchCatchThatIsNotRequestedYetIsGivenUpAsWell()
    {
        VRCPlayerApi pitcher = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        VRCPlayerApi catcher = Mimic.Join();
        Networking.SetOwner(pitcher, gameObject);
        Mimic.Become(catcher);
        pitchCatchHitWaitSeconds = 0f;
        AcceptedPitchForTest(pitcher.playerId, pitcher.playerId, 7);
        Networking.SetOwner(other, gameObject);
        CatchPitchForTest(catcher.playerId);
        _PublishHeldCatch();
        Assert.IsFalse(_catchPublishHeld);
        Assert.IsTrue(_pending);
        ArriveOfPitch(2, PossessionState, HoldGlove, other.playerId, other.playerId, 9.9, pitcher.playerId, 7, true);
        Assert.IsFalse(_pending);
        RetakeWaitPassesForTest();
        Assert.AreEqual(other.playerId, OwnerId(), "nothing is requested");
        Assert.AreEqual(other.playerId, LocalHolderId());
    }

    // The log of 2026-12-20: the other catch is itself held back here, and the timer ran meanwhile.
    [TsukimiTest]
    public void AHeldPitchCatchIsGivenUpWhileTheOtherPlayersCatchIsHeldBack()
    {
        VRCPlayerApi pitcher = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        VRCPlayerApi catcher = Mimic.Join();
        Networking.SetOwner(pitcher, gameObject);
        Mimic.Become(catcher);
        // A hand pitch not released here yet holds the received catch back (CatchAhead).
        _handPitchWaiting = true;
        _waitingLineage = LineageForTest(pitcher.playerId, 7);
        AcceptedPitchForTest(pitcher.playerId, pitcher.playerId, 7);
        Networking.SetOwner(other, gameObject);
        CatchPitchForTest(catcher.playerId);
        _handPitchWaiting = true;
        _waitingLineage = LineageForTest(pitcher.playerId, 7);
        ArriveOfPitch(2, PossessionState, HoldGlove, other.playerId, other.playerId, 9.9, pitcher.playerId, 7, true);
        Assert.IsTrue(_catchDeferred, "the other catch waits to be shown");
        Assert.IsFalse(_pending);
        Assert.AreEqual(catcher.playerId, LocalHolderId(), "the ball stays in the glove here until then");
        _PublishHeldCatch();
        RetakeWaitPassesForTest();
        Assert.AreEqual(other.playerId, OwnerId(), "the timer requests nothing");
        // A Hit of the pitch still wins over both catches.
        ArriveOfPitch(3, HitState, HoldFree, 0, other.playerId, 9.8, pitcher.playerId, 7, false);
        Assert.AreEqual(HitState, _acceptedKind);
        Assert.AreEqual(HoldFree, LocalHoldState());
        Assert.IsFalse(_catchDeferred);
    }

    [TsukimiTest]
    public void APitchCatchIsRequestedAtOnceWhileThePitchsPublisherOwnsTheBall()
    {
        VRCPlayerApi pitcher = Mimic.Join();
        VRCPlayerApi catcher = Mimic.Join();
        Networking.SetOwner(pitcher, gameObject);
        Mimic.Become(catcher);
        AcceptedPitchForTest(pitcher.playerId, pitcher.playerId, 7);
        CatchPitchForTest(catcher.playerId);
        Assert.IsFalse(_catchPublishHeld);
        Assert.AreEqual(catcher.playerId, OwnerId());
        Assert.AreEqual(catcher.playerId, _acceptedPublisherId);
    }

    [TsukimiTest]
    public void AHitOfTheAcceptedPitchIsTakenFromAPlayerWhoNoLongerOwnsTheBall()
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
        Assert.IsTrue(HitOfAcceptedPitch(HitState, LineageForTest(pitcher.playerId, 7)));
        Assert.IsFalse(HitOfAcceptedPitch(HitState, LineageForTest(pitcher.playerId, 6)), "a Hit of another pitch stays a candidate");
        Assert.IsFalse(HitOfAcceptedPitch(HitState, LineageForTest(0, 0)), "a Hit without a pitch (a knock) stays a candidate");
        Assert.IsFalse(HitOfAcceptedPitch(ThrowState, LineageForTest(pitcher.playerId, 7)));
        // The catcher's ownership reached this client before the batter's Hit did.
        Networking.SetOwner(catcher, gameObject);
        ArriveOfPitch(2, HitState, HoldFree, 0, batter.playerId, 10.0, pitcher.playerId, 7, false);
        Assert.AreEqual(HitState, _acceptedKind, "the Hit came first whoever owns the ball");
        Assert.AreEqual(batter.playerId, _acceptedPublisherId);
        ArriveOfPitch(2, PossessionState, HoldGlove, catcher.playerId, catcher.playerId, 10.05, pitcher.playerId, 7, true);
        Assert.AreEqual(HitState, _acceptedKind, "the owner's catch of the hit pitch is ignored");
        Assert.AreEqual(HoldFree, LocalHoldState());
    }

    [TsukimiTest]
    public void AHeldBallFollowsAnotherPlayersNewerStateAtOnce()
    {
        VRCPlayerApi a = Mimic.Join();
        VRCPlayerApi b = Mimic.Join();
        VRCPlayerApi c = Mimic.Join();
        Mimic.Become(b);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        EnterHold(HoldGlove, b.playerId, Vector3.zero);
        QueueSnapshot(PossessionState, Vector3.one, Vector3.zero, Vector3.zero, 10.0, -1, 0f, HoldGlove, b.playerId);
        Assert.AreEqual(b.playerId, _acceptedPublisherId);
        // The hold continues a pitch that was hit; c then recalls the ball.
        _lineage = LineageForTest(a.playerId, 7);
        Networking.SetOwner(c, gameObject);
        Assert.IsTrue(_lossSuspected, "a notification alone decides nothing");
        Assert.AreEqual(b.playerId, LocalHolderId());
        Arrive(9, PossessionState, HoldGlove, c.playerId, c.playerId, 11.0);
        Assert.AreEqual(c.playerId, LocalHolderId(), "the ball leaves the hand when the owner's newer state is accepted");
        Assert.IsFalse(_lossSuspected);
        Assert.IsFalse(_lineage.IsPitch(), "what this client publishes next does not carry the old pitch");
    }

    [TsukimiTest]
    public void AHeldBallFollowsTheNewOwnersStateThatArrivedBeforeItsNotification()
    {
        Mimic.Join();
        VRCPlayerApi b = Mimic.Join();
        VRCPlayerApi c = Mimic.Join();
        Mimic.Become(b);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        EnterHold(HoldGlove, b.playerId, Vector3.zero);
        QueueSnapshot(PossessionState, Vector3.one, Vector3.zero, Vector3.zero, 10.0, -1, 0f, HoldGlove, b.playerId);
        Arrive(9, PossessionState, HoldGlove, c.playerId, c.playerId, 11.0);
        Assert.AreEqual(b.playerId, LocalHolderId(), "not the owner's: only a candidate");
        Networking.SetOwner(c, gameObject);
        Assert.AreEqual(9, _acceptedSequence);
        Assert.AreEqual(c.playerId, LocalHolderId());
        Assert.IsFalse(_lossSuspected);
    }

    [TsukimiTest]
    public void ThePublisherOfTheAcceptedStateTakesTheBallBackFromAnOwnerItIgnores()
    {
        Mimic.Join();
        VRCPlayerApi catcher = Mimic.Join();
        VRCPlayerApi pitcher = Mimic.Join();
        Mimic.Become(pitcher);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        // The pitch was hit; later the pitcher recalled the ball (accepted by everyone but the
        // catcher, who never received the Hit and still shows its own catch of that pitch).
        NoteHit(LineageForTest(pitcher.playerId, 7), 10.0);
        EnterHold(HoldGlove, pitcher.playerId, Vector3.zero);
        QueueSnapshot(PossessionState, Vector3.one, Vector3.zero, Vector3.zero, 10.0, -1, 0f, HoldGlove, pitcher.playerId);
        int published = _acceptedSequence;
        Assert.AreEqual(pitcher.playerId, _acceptedPublisherId);
        Networking.SetOwner(catcher, gameObject);
        ArriveOfPitch(published + 1, PossessionState, HoldHand, catcher.playerId, catcher.playerId, 11.0, pitcher.playerId, 7, true);
        Assert.AreEqual(published, _acceptedSequence, "nothing is published while the request waits");
        RetakeWaitPassesForTest();
        Assert.AreEqual(pitcher.playerId, OwnerId(), "taken back: nobody accepts what that owner publishes");
        Assert.AreEqual(pitcher.playerId, _acceptedPublisherId);
        Assert.IsTrue(_acceptedSequence > published + 1, "published again above everything seen");
        Assert.AreEqual(PossessionState, _acceptedKind);
        Assert.AreEqual(pitcher.playerId, LocalHolderId(), "the ball stays in the glove");
        Assert.IsFalse(_lossSuspected);
        Assert.AreEqual(1, _conflictRepublishes);
        // Bounded, like a conflict republish.
        _conflictRepublishes = maximumSerializationRetries;
        int before = _acceptedSequence;
        Networking.SetOwner(catcher, gameObject);
        ArriveOfPitch(before + 1, PossessionState, HoldHand, catcher.playerId, catcher.playerId, 12.0, pitcher.playerId, 7, true);
        Assert.AreEqual(before, _acceptedSequence);
    }
}
