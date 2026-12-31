using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

public partial class BallBehaviour
{
    // The main plate's zone, half extents 0.4 x 0.5 x 1.2 m (local): the box test is inclusive.
    [TsukimiTest]
    public void TheContactZoneBoxIsTheBatContactBox()
    {
        Vector3 half = new Vector3(0.4f, 0.5f, 1.2f);
        Assert.IsTrue(InsideBox(new Vector3(0f, 0f, 1.2f), half), "the far face is still inside");
        Assert.IsFalse(InsideBox(new Vector3(0f, 0f, 1.21f), half), "past the far face");
        Assert.IsFalse(InsideBox(new Vector3(0f, -0.51f, 0f), half), "below it (a pitch in the dirt)");
        Assert.IsFalse(InsideBox(new Vector3(0.41f, 0f, 0f), half), "wide of it");
    }

    // Without a zone (no BatContact on the lane) and for any flight but a pitch nothing is held.
    [TsukimiTest]
    public void OnlyAPitchIsHeldByTheContactZone()
    {
        _flightOrigin = PitchState;
        Assert.IsFalse(PitchInContactZone(Vector3.zero), "a lane without a zone");
        // The runner does not model InverseTransformPoint, so the zone's own transform is checked
        // in play (F5); here only the flight kind gate.
        SetContactZone(transform, new Vector3(0.4f, 0.5f, 1.2f));
        _flightOrigin = ThrowState;
        Assert.IsFalse(PitchInContactZone(transform.position), "a throw is never held");
    }

    // 160 km/h is 44.4 m/s: one 20 ms step moves the ball 0.89 m, past a glove whose
    // catch radius plus ball radius is about 0.16 m. Neither endpoint is inside. A zero
    // half axis is a sphere.
    [TsukimiTest]
    public void SweptCatchFindsA160KmhBallThatSkipsOverTheGlove()
    {
        float radius = 0.12f + 0.0366f;
        Vector3 glove = new Vector3(0f, 1f, 0f);
        Vector3 from = new Vector3(-0.45f, 1.02f, 0f);
        Vector3 to = from + new Vector3(160f / 3.6f * 0.02f, 0f, 0f);
        Assert.IsTrue((from - glove).magnitude > radius && (to - glove).magnitude > radius, "a discrete check misses");
        Assert.IsTrue(SweptCatch(from, to, glove, glove, Vector3.zero, radius));
        Vector3 high = new Vector3(0f, 0.2f, 0f);
        Assert.IsFalse(SweptCatch(from + high, to + high, glove, glove, Vector3.zero, radius), "passing 0.2 m above is not caught");
    }

    [TsukimiTest]
    public void OnlyAThrowWidensTheCatchRadius()
    {
        Assert.AreEqual(2f, throwCatchRadiusMultiplier, "the package default");
        float ball = 0.037f;
        Assert.IsTrue(Mathf.Abs(CatchTestRadius(0.12f, ball, ThrowState, 2f) - (0.24f + ball)) < 0.00001f, "a throw: glove radius x2, ball radius unchanged");
        Assert.IsTrue(Mathf.Abs(CatchTestRadius(0.12f, ball, HitState, 2f) - (0.12f + ball)) < 0.00001f, "a hit (or knock) is unchanged");
        Assert.IsTrue(Mathf.Abs(CatchTestRadius(0.12f, ball, PitchState, 2f) - (0.12f + ball)) < 0.00001f, "a pitch is unchanged");
        Assert.IsTrue(Mathf.Abs(CatchTestRadius(0.12f, ball, FlightOriginUnknown, 2f) - (0.12f + ball)) < 0.00001f, "an unknown origin is unchanged");
        Assert.IsTrue(Mathf.Abs(CatchTestRadius(0.18f, ball, ThrowState, 2f) - (0.36f + ball)) < 0.00001f, "the perk-scaled radius is doubled");
        // A throw passing 0.25 m from the capsule is caught; the same hit is not.
        Vector3 glove = new Vector3(0f, 1f, 0f);
        Vector3 from = new Vector3(-1f, 1.25f, 0f);
        Vector3 to = new Vector3(1f, 1.25f, 0f);
        Assert.IsTrue(SweptCatch(from, to, glove, glove, Vector3.zero, CatchTestRadius(0.12f, ball, ThrowState, 2f)));
        Assert.IsFalse(SweptCatch(from, to, glove, glove, Vector3.zero, CatchTestRadius(0.12f, ball, HitState, 2f)));
    }

    [TsukimiTest]
    public void SweptCatchIncludesTheGloveMotion()
    {
        float radius = 0.1566f;
        Vector3 ball = new Vector3(0.5f, 1f, 0f);
        Assert.IsTrue(SweptCatch(ball, ball, new Vector3(0f, 1f, 0f), new Vector3(0.9f, 1f, 0f), Vector3.zero, radius), "glove swept over a resting ball");
        Assert.IsFalse(SweptCatch(ball, ball, new Vector3(0f, 1f, 0f), new Vector3(0.2f, 1f, 0f), Vector3.zero, radius));
        // Ball and glove moving together never meet.
        Assert.IsFalse(SweptCatch(new Vector3(-1f, 1f, 0f), new Vector3(-0.1f, 1f, 0f),
            new Vector3(0f, 1f, 0f), new Vector3(0.9f, 1f, 0f), Vector3.zero, radius));
    }

    // A glove lowered for a grounder: the controller at 1 m, the capsule (0.12 m radius, 0.48 m
    // long) pointing straight down, so its tip hemisphere centre is at 0.76 m and it reaches 0.64 m.
    // A fast ball 0.3 m below the controller is caught; one 0.3 m beside it (across the axis) is not.
    [TsukimiTest]
    public void TheCapsuleReachesAlongItsAxisOnly()
    {
        float radius = 0.12f + 0.0366f;
        Vector3 halfAxis = new Vector3(0f, -0.12f, 0f);
        Vector3 center = new Vector3(0f, 0.88f, 0f);
        Vector3 step = new Vector3(0f, 0f, 160f / 3.6f * 0.02f);
        Vector3 low = new Vector3(0f, 0.7f, -0.45f);
        Assert.IsTrue(SweptCatch(low, low + step, center, center, halfAxis, radius), "below the controller, along the axis");
        Assert.IsFalse(SweptCatch(low, low + step, center, center, Vector3.zero, radius), "the sphere at the midpoint misses it");
        Vector3 side = new Vector3(0.3f, 1f, -0.45f);
        Assert.IsFalse(SweptCatch(side, side + step, center, center, halfAxis, radius), "beside the controller, across the axis");
        Vector3 under = new Vector3(0f, 0.55f, -0.45f);
        Assert.IsFalse(SweptCatch(under, under + step, center, center, halfAxis, radius), "below the tip");
    }

    // A ball travelling along the axis (parallel segments) is caught at the tip, and a slow ball
    // that stops short of the tip is not.
    [TsukimiTest]
    public void ABallAlongTheAxisMeetsTheTip()
    {
        float radius = 0.1566f;
        Vector3 halfAxis = new Vector3(0.12f, 0f, 0f);
        Vector3 center = new Vector3(0.12f, 1f, 0f);
        Assert.IsTrue(SweptCatch(new Vector3(1.2f, 1f, 0f), new Vector3(0.3f, 1f, 0f), center, center, halfAxis, radius));
        Assert.IsFalse(SweptCatch(new Vector3(1.2f, 1f, 0f), new Vector3(0.45f, 1f, 0f), center, center, halfAxis, radius));
        Assert.IsTrue(SweptCatch(new Vector3(0.3f, 1f, 0f), new Vector3(0.3f, 1f, 0f), center, center, halfAxis, radius), "resting inside");
    }

    [TsukimiTest]
    public void BroadPhaseStopsADistantBallBeforeTheNarrowPhase()
    {
        catchBroadPhaseTests = 0;
        catchNarrowPhaseTests = 0;
        Vector3 glove = new Vector3(0f, 1f, 0f);
        Vector3 halfAxis = new Vector3(0.085f, 0f, 0.085f);
        Assert.IsFalse(SweptCatch(new Vector3(10f, 1f, 0f), new Vector3(9.2f, 1f, 0f), glove, glove, halfAxis, 0.16f));
        Assert.AreEqual(1, catchBroadPhaseTests);
        Assert.AreEqual(0, catchNarrowPhaseTests);
        SweptCatch(new Vector3(-0.45f, 1f, 0f), new Vector3(0.44f, 1f, 0f), glove, glove, halfAxis, 0.16f);
        Assert.AreEqual(2, catchBroadPhaseTests);
        Assert.AreEqual(1, catchNarrowPhaseTests);
    }

    [CostLimit(steps: 115, externs: 13)]
    [TsukimiTest]
    public void CatchBroadPhaseRejectCost()
    {
        SweptCatch(new Vector3(10f, 1f, 0f), new Vector3(9.2f, 1f, 0f), Vector3.up, Vector3.up, new Vector3(0.085f, 0f, 0.085f), 0.16f);
    }

    [CostLimit(steps: 326, externs: 45)]
    [TsukimiTest]
    public void CatchNarrowPhaseCost()
    {
        SweptCatch(new Vector3(-0.45f, 1f, 0f), new Vector3(0.44f, 1f, 0f), Vector3.up, Vector3.up, new Vector3(0.085f, 0f, 0.085f), 0.16f);
    }

    // Most fixed steps on most clients: the local glove is not worn. The per-step cost is
    // the difference between these two cases divided by ten (about 64 steps, 4 externs).
    [CostLimit(steps: 60, externs: 3)]
    [TsukimiTest]
    public void CatchCheckWithoutAWornGloveCostOnce()
    {
        Assert.IsNull(ReadyCatchGlove());
    }

    [CostLimit(steps: 697, externs: 46)]
    [TsukimiTest]
    public void CatchCheckWithoutAWornGloveCostElevenTimes()
    {
        for (int i = 0; i < 11; i++) ReadyCatchGlove();
        Assert.IsFalse(_hasGloveSample);
    }

    [TsukimiTest]
    public void ANonOwnerPossessionWaitsUntilItsPublisherOwnsTheBall()
    {
        Mimic.Join();
        VRCPlayerApi x = Mimic.Join();
        VRCPlayerApi y = Mimic.Join();
        Networking.SetOwner(x, gameObject);
        _acceptedSequence = 3;
        _acceptedKind = PitchState;
        _acceptedPublisherId = x.playerId;
        _sequence = 4;
        _kind = PossessionState;
        _hold = HoldGlove;
        _batterOrHolderId = y.playerId;
        _publisherId = y.playerId;
        ReceiveSnapshot();
        Assert.AreEqual(3, _acceptedSequence, "y is not the owner");
        Assert.IsFalse(IsHeld());
        Networking.SetOwner(y, gameObject);
        Assert.AreEqual(4, _acceptedSequence, "applied when y owns the ball");
        Assert.IsTrue(IsHeld());
        Assert.AreEqual(HoldGlove, LocalHoldState());
        Assert.AreEqual(y.playerId, LocalHolderId());
    }

    // ---- Confirmed possession (match Time conditions) ----

    [TsukimiTest]
    public void ConfirmedHoldWaitsForTheOwnersPossession()
    {
        Mimic.Join();
        VRCPlayerApi x = Mimic.Join();
        VRCPlayerApi y = Mimic.Join();
        Networking.SetOwner(x, gameObject);
        _acceptedSequence = 3;
        _acceptedKind = PitchState;
        _acceptedPublisherId = x.playerId;
        _sequence = 4;
        _kind = PossessionState;
        _hold = HoldHand;
        _batterOrHolderId = y.playerId;
        _publisherId = y.playerId;
        ReceiveSnapshot();
        Assert.IsFalse(HasConfirmedHold(), "a possession whose publisher does not own the ball is not confirmed");
        Assert.AreEqual(0, ConfirmedHolderId());
        Networking.SetOwner(y, gameObject);
        Assert.IsTrue(HasConfirmedHold());
        Assert.AreEqual(HoldHand, ConfirmedHoldMode(), "a hand hold counts");
        Assert.AreEqual(y.playerId, ConfirmedHolderId());
        Assert.AreEqual(4, ConfirmedHoldSequence());
    }

    [TsukimiTest]
    public void ConfirmedHoldIgnoresLocalSpeculation()
    {
        Mimic.Join();
        VRCPlayerApi owner = Mimic.Join();
        Networking.SetOwner(owner, gameObject);
        _acceptedSequence = 6;
        _acceptedKind = PossessionState;
        _acceptedHold = HoldGlove;
        _acceptedHolderId = owner.playerId;
        _acceptedPublisherId = owner.playerId;
        Assert.IsTrue(HasConfirmedHold(), "a glove hold published by the owner counts");
        Assert.AreEqual(HoldGlove, ConfirmedHoldMode());
        _pending = true;
        Assert.IsTrue(IsHeld());
        Assert.IsFalse(HasConfirmedHold(), "a local action waiting for ownership is not confirmed");
        _pending = false;
        _lossSuspected = true;
        Assert.IsFalse(HasConfirmedHold(), "neither is a suspected loss");
        _lossSuspected = false;
        _acceptedHold = HoldFree;
        _localHold = HoldGlove;
        Assert.IsTrue(IsHeld(), "IsHeld includes the unconfirmed local hold");
        Assert.IsFalse(HasConfirmedHold());
        Assert.AreEqual(HoldFree, ConfirmedHoldMode());
        _acceptedHold = HoldGlove;
        localOnly = true;
        Assert.IsFalse(HasConfirmedHold(), "a LocalRig ball never confirms a hold");
    }

    [TsukimiTest]
    public void ALocalBallTakenBackFromTheGloveIsFree()
    {
        Mimic.Join();
        localOnly = true;
        for (int i = 0; i < 3; i++)
        {
            _localHold = HoldGlove;
            _localHolderId = LocalId();
            QueueSnapshot(PossessionState, Vector3.zero, Vector3.zero, Vector3.zero, 1.0, -1, 0f, HoldGlove, LocalId());
            Assert.IsTrue(IsHeld(), "caught");
            TakeBackLocal(Vector3.up, 2.0);
            Assert.IsFalse(IsHeld(), "taken back: the next throw is not refused");
            Assert.IsFalse(FieldingPending());
        }
    }

    [TsukimiTest]
    public void TheSharedBallIsNeverTakenBackLocally()
    {
        Mimic.Join();
        _localHold = HoldGlove;
        TakeBackLocal(Vector3.up, 2.0);
        Assert.IsTrue(IsHeld());
        Assert.AreEqual(HoldGlove, LocalHoldState());
    }

    [TsukimiTest]
    public void AnOlderSnapshotOfTheOwnerDoesNotRollBack()
    {
        Mimic.Join();
        VRCPlayerApi x = Mimic.Join();
        VRCPlayerApi y = Mimic.Join();
        Networking.SetOwner(x, gameObject);
        _acceptedSequence = 5;
        _acceptedKind = ThrowState;
        _acceptedPublisherId = x.playerId;
        _sequence = 4;
        _kind = PossessionState;
        _hold = HoldGlove;
        _batterOrHolderId = x.playerId;
        _publisherId = x.playerId;
        ReceiveSnapshot();
        Assert.AreEqual(5, _acceptedSequence);
        Assert.IsFalse(HasCandidates(), "an old snapshot of the owner is dropped, not kept");
        _sequence = 9;
        _publisherId = y.playerId;
        ReceiveSnapshot();
        Assert.AreEqual(5, _acceptedSequence, "a higher sequence from a non-owner does not win");
    }

    [TsukimiTest]
    public void TheOwnersStateReplacesAHigherSequenceFromTheLoser()
    {
        Mimic.Join();
        VRCPlayerApi loser = Mimic.Join();
        VRCPlayerApi winner = Mimic.Join();
        Networking.SetOwner(winner, gameObject);
        // The loser's speculative chain arrived first and was taken while it looked like the owner.
        _acceptedSequence = 7;
        _acceptedKind = PossessionState;
        _acceptedHold = HoldHand;
        _acceptedHolderId = loser.playerId;
        _acceptedPublisherId = loser.playerId;
        Assert.IsTrue(IsHeld());
        _sequence = 5;
        _kind = ThrowState;
        _hold = HoldFree;
        _batterOrHolderId = -1;
        _publisherId = winner.playerId;
        ReceiveSnapshot();
        Assert.AreEqual(5, _acceptedSequence);
        Assert.AreEqual(ThrowState, _acceptedKind);
        Assert.IsFalse(IsHeld());
    }

    [TsukimiTest]
    public void ALateJoinerTakesTheFirstStateOfTheOwner()
    {
        Mimic.Join();
        VRCPlayerApi x = Mimic.Join();
        Mimic.Join();
        Networking.SetOwner(x, gameObject);
        _sequence = 12;
        _kind = PossessionState;
        _hold = HoldGlove;
        _batterOrHolderId = x.playerId;
        _publisherId = x.playerId;
        ReceiveSnapshot();
        Assert.AreEqual(12, _acceptedSequence);
        Assert.AreEqual(x.playerId, LocalHolderId());
    }

    [TsukimiTest]
    public void ALostLocalCatchFallsBackAndConvergesToTheWinner()
    {
        VRCPlayerApi me = Mimic.Join();
        VRCPlayerApi winner = Mimic.Join();
        EnterHold(HoldGlove, me.playerId, Vector3.zero);
        QueueSnapshot(PossessionState, Vector3.one, Vector3.zero, Vector3.zero, 1.0, -1, 0f, HoldGlove, me.playerId);
        Assert.AreEqual(1, _acceptedSequence, "published at once by the local owner");
        Assert.AreEqual(HoldGlove, LocalHoldState());
        Mimic.Deliver();
        Mimic.Become(winner);
        Networking.SetOwner(winner, gameObject);
        Mimic.Become(me);
        Assert.AreEqual(HoldGlove, LocalHoldState(), "the notification alone does not release the catch");
        // The winner's snapshot arrives: the catch here was published before (nothing is
        // pending), so the owner's newer state is shown at once, without the delayed check.
        _sequence = 1;
        _kind = PossessionState;
        _hold = HoldGlove;
        _batterOrHolderId = winner.playerId;
        _publisherId = winner.playerId;
        ReceiveSnapshot();
        Assert.AreEqual(winner.playerId, LocalHolderId(), "the owner's catch is shown");
        Assert.AreEqual(HoldGlove, LocalHoldState());
        _CheckPendingOwnership();
        Assert.AreEqual(winner.playerId, LocalHolderId());
    }

    [TsukimiTest]
    public void ALostLocalCatchWithoutTheWinnersStateFallsBackUntilItArrives()
    {
        VRCPlayerApi me = Mimic.Join();
        VRCPlayerApi winner = Mimic.Join();
        EnterHold(HoldGlove, me.playerId, Vector3.zero);
        QueueSnapshot(PossessionState, Vector3.one, Vector3.zero, Vector3.zero, 1.0, -1, 0f, HoldGlove, me.playerId);
        Mimic.Deliver();
        Mimic.Become(winner);
        Networking.SetOwner(winner, gameObject);
        Mimic.Become(me);
        _CheckPendingOwnership();
        Assert.AreEqual(HoldFree, LocalHoldState(), "released locally until the owner's state arrives");
        _sequence = 1;
        _kind = PossessionState;
        _hold = HoldGlove;
        _batterOrHolderId = winner.playerId;
        _publisherId = winner.playerId;
        ReceiveSnapshot();
        Assert.AreEqual(winner.playerId, LocalHolderId());
        Assert.AreEqual(HoldGlove, LocalHoldState());
    }

    [TsukimiTest]
    public void AHeldBallIsNotStagedOrReadyForAPitch()
    {
        VRCPlayerApi me = Mimic.Join();
        QueueSnapshot(PossessionState, Vector3.one, Vector3.zero, Vector3.zero, 1.0, -1, 0f, HoldGlove, me.playerId);
        QueueState(StageState, Vector3.zero, Vector3.zero, Vector3.zero, 2.0);
        Assert.AreEqual(1, _acceptedSequence, "the stage is refused");
        Assert.AreEqual(PossessionState, _acceptedKind);
        Assert.IsFalse(ReadyForPitch());
        Assert.IsTrue(IsHeld());
    }

    [TsukimiTest]
    public void AThrowFreesTheBallAndIsNeitherPitchNorHit()
    {
        VRCPlayerApi me = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        EnterHold(HoldHand, me.playerId, Vector3.zero);
        QueueSnapshot(PossessionState, Vector3.one, Vector3.zero, Vector3.zero, 1.0, -1, 0f, HoldHand, me.playerId);
        ExitHold();
        QueueSnapshot(ThrowState, Vector3.one, new Vector3(0f, 2f, 30f), Vector3.zero, 2.0, -1, 0f, HoldFree, 0);
        Assert.IsFalse(IsHeld());
        Assert.AreEqual((byte)ThrowState, _kind);
        Assert.AreEqual(-1, SyncedBatterId(), "no batter for a throw");
        Mimic.Deliver();
        Mimic.Become(other);
        Assert.AreEqual(ThrowState, _acceptedKind);
        Assert.IsFalse(IsHeld());
        Assert.AreEqual(HoldFree, LocalHoldState());
    }

    // Holds the ball in the local hand with the given grab offset published, and starts the
    // offset settle of that hand session (fields set directly: no delayed event in tests).
    private void HoldWithOffsetSettle(VRCPlayerApi me, Vector3 published)
    {
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        _handSession = 1;
        EnterHold(HoldHand, me.playerId, published);
        QueueSnapshot(PossessionState, Vector3.one, published, EncodeHandSession(1), 1.0, -1, 0f, HoldHand, me.playerId);
        _offsetSettleSession = 1;
        _offsetSamples = 0;
        _offsetStable = 0;
        _offsetLast = published;
        _offsetPosition = Vector3.one;
        _offsetTime = 1.0;
    }

    // The pickup moves the ball into the hand after OnPickup: the offset read there is the
    // pre-grab one. Once the ball rests in the hand the settled offset is published again.
    [TsukimiTest]
    public void AGrabOffsetThatMovesAfterThePickupIsRepublishedOnceSettled()
    {
        VRCPlayerApi me = Mimic.Join();
        HoldWithOffsetSettle(me, new Vector3(0.3f, 0f, 0f));
        int sequence = _sequence;
        Vector3 inHand = new Vector3(0.05f, 0.02f, 0f);
        Assert.IsTrue(SampleHandOffset(new Vector3(0.15f, 0f, 0f), true), "still moving");
        Assert.IsTrue(SampleHandOffset(inHand, true), "arrived");
        Assert.IsTrue(SampleHandOffset(inHand, true), "stable 1");
        Assert.IsTrue(SampleHandOffset(inHand, true), "stable 2");
        Assert.AreEqual(sequence, _sequence, "nothing is sent while settling");
        Assert.IsFalse(SampleHandOffset(inHand, true), "stable 3: settled");
        Assert.AreEqual(sequence + 1, _sequence, "the possession is published again");
        Vector3 sent = _velocity;
        Assert.AreEqual(inHand, sent, "with the settled offset");
        Assert.AreEqual(HoldHand, LocalHoldState());
        Assert.AreEqual(me.playerId, LocalHolderId());
        Assert.AreEqual(0, _offsetSettleSession);
    }

    [TsukimiTest]
    public void AGrabOffsetThatWasAlreadyInTheHandIsNotSentAgain()
    {
        Vector3 inHand = new Vector3(0.05f, 0.02f, 0f);
        HoldWithOffsetSettle(Mimic.Join(), inHand);
        int sequence = _sequence;
        Assert.IsTrue(SampleHandOffset(inHand + new Vector3(0.005f, 0f, 0f), true), "tracking noise resets the count");
        Assert.IsTrue(SampleHandOffset(inHand + new Vector3(0.005f, 0f, 0f), true));
        Assert.IsTrue(SampleHandOffset(inHand + new Vector3(0.005f, 0f, 0f), true));
        Assert.IsFalse(SampleHandOffset(inHand + new Vector3(0.005f, 0f, 0f), true), "settled within the resend distance");
        Assert.AreEqual(sequence, _sequence, "nothing is sent");
    }

    [TsukimiTest]
    public void AGrabOffsetSettleEndsWithTheHold()
    {
        HoldWithOffsetSettle(Mimic.Join(), new Vector3(0.3f, 0f, 0f));
        int sequence = _sequence;
        Assert.IsTrue(SampleHandOffset(new Vector3(0.05f, 0f, 0f), true));
        ExitHold();
        Assert.IsFalse(SampleHandOffset(new Vector3(0.05f, 0f, 0f), true), "the hold ended (released or dropped)");
        Assert.AreEqual(0, _offsetSettleSession);
        Assert.AreEqual(sequence, _sequence, "a released ball's possession is never sent again");
    }

    [TsukimiTest]
    public void AGrabOffsetSettleOfAnEarlierHandSessionEnds()
    {
        HoldWithOffsetSettle(Mimic.Join(), new Vector3(0.3f, 0f, 0f));
        int sequence = _sequence;
        _handSession = 2;
        Assert.IsFalse(SampleHandOffset(new Vector3(0.05f, 0f, 0f), true));
        Assert.AreEqual(sequence, _sequence);
    }

    [TsukimiTest]
    public void AGrabOffsetThatNeverSettlesIsSentAtTheFrameLimit()
    {
        HoldWithOffsetSettle(Mimic.Join(), new Vector3(0.3f, 0f, 0f));
        int sequence = _sequence;
        bool again = true;
        int samples = 0;
        while (again && samples < 100)
        {
            samples++;
            // Moves 1 cm every frame: never stable.
            again = SampleHandOffset(new Vector3(0.01f * samples, 0f, 0f), true);
        }
        Assert.AreEqual(HandOffsetMaximumSamples, samples);
        Assert.AreEqual(sequence + 1, _sequence, "the last sample is sent");
        Vector3 sent = _velocity;
        Assert.AreEqual(new Vector3(0.01f * samples, 0f, 0f), sent);
    }

    [TsukimiTest]
    public void TheOwnerRepublishesAboveAConflictOnlyABoundedNumberOfTimes()
    {
        VRCPlayerApi me = Mimic.Join();
        VRCPlayerApi rival = Mimic.Join();
        QueueSnapshot(PossessionState, Vector3.one, Vector3.zero, Vector3.zero, 1.0, -1, 0f, HoldGlove, me.playerId);
        Mimic.Deliver();
        _sequence = 3;
        _kind = PossessionState;
        _hold = HoldGlove;
        _batterOrHolderId = rival.playerId;
        _publisherId = rival.playerId;
        ReceiveSnapshot();
        Assert.IsTrue(HasCandidates(), "the rival's catch is held back");
        Assert.AreEqual(1, _acceptedSequence);
        _ResolveOwnershipConflict();
        Assert.AreEqual(4, _acceptedSequence, "republished above every sequence seen");
        Assert.AreEqual(4, _sequence);
        Assert.AreEqual(me.playerId, _publisherId);
        Assert.AreEqual(me.playerId, SyncedHolderId(), "the owner's own state is sent again");
        Assert.AreEqual(1, _conflictRepublishes);
        Assert.IsTrue(CanRepublishConflict());
        _conflictRepublishes = maximumSerializationRetries;
        Assert.IsFalse(CanRepublishConflict(), "no further republish after the limit");
    }

    [TsukimiTest]
    public void AnAssignedThrowAimIsKeptWithoutSearching()
    {
        ThrowAimBehaviour assigned = throwAim;
        Assert.IsNotNull(assigned, "the runner wires the ThrowAim of this folder");
        ResolveThrowAim();
        ResolveThrowAim();
        Assert.IsTrue(throwAim == assigned, "the Inspector reference wins");
        Assert.AreEqual(0, _throwAimSearches, "no scene search");
    }

    // While aiming, a mound entering or leaving pitcher mode reaches ThrowAim at once (the
    // targets it offers change); while not aiming, BeginAim and the release pass it instead.
    [TsukimiTest]
    public void PitcherModeReachesThrowAimWhileAiming()
    {
        Assert.IsNotNull(throwAim);
        ManualPitchBehaviour mound = manualPitcher;
        Assert.IsNotNull(mound, "the runner wires the mound of this folder");
        manualPitcher = null;
        _aimActive = true;
        SetManualPitcher(mound);
        Assert.IsTrue(throwAim.PitcherMode(), "entered while holding");
        ClearManualPitcher(mound);
        Assert.IsFalse(throwAim.PitcherMode(), "left while holding");
        _aimActive = false;
        SetManualPitcher(mound);
        Assert.IsFalse(throwAim.PitcherMode(), "not aiming: nothing is sent");
    }

    // Rubber contact: a mound with no foot on the pitcher's plate offers every target, and a release
    // is not given to it (PitcherModeOn). The runner has no Rigidbody, so no throw is launched here;
    // what the throw does to the mound is in ManualPitchBehaviour.Rubber.Tests.cs.
    [TsukimiTest]
    public void OffTheRubberTheBallIsNotInPitcherMode()
    {
        ManualPitchBehaviour mound = manualPitcher;
        Assert.IsNotNull(mound, "the runner wires the mound of this folder");
        Assert.IsTrue(PitcherModeOn(), "without the setting");
        mound.offRubber = true;
        _aimActive = true;
        SetManualPitcher(mound);
        Assert.IsFalse(PitcherModeOn());
        Assert.IsFalse(throwAim.PitcherMode(), "home and the catcher are offered");
        mound.offRubber = false;
        _UpdateAimPitcherMode();
        Assert.IsTrue(PitcherModeOn());
        Assert.IsTrue(throwAim.PitcherMode(), "a foot took the pitcher's plate");
        mound.offRubber = true;
        _UpdateAimPitcherMode();
        Assert.IsFalse(throwAim.PitcherMode());
        ClearManualPitcher(mound);
        Assert.IsFalse(PitcherModeOn(), "no mound");
    }

    [TsukimiTest]
    public void ThrowAimSearchesAreBoundedAndAMissingOneFallsBack()
    {
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        ResolveThrowAim();
        Assert.IsNull(throwAim);
        Assert.AreEqual(MaxThrowAimSearches, _throwAimSearches, "no further search");
        BeginAim();
        Assert.IsFalse(_aimActive, "without ThrowAim the release uses the fallback throw");
    }

    [TsukimiTest]
    public void AHolderWhoLeavesDropsTheBallAndTheOwnerPublishesIt()
    {
        VRCPlayerApi me = Mimic.Join();
        VRCPlayerApi holder = Mimic.Join();
        int holderId = holder.playerId;
        Mimic.Become(holder);
        QueueSnapshot(PossessionState, Vector3.one, Vector3.zero, Vector3.zero, 1.0, -1, 0f, HoldGlove, holderId);
        Mimic.Deliver();
        Mimic.Become(me);
        Assert.AreEqual(holderId, LocalHolderId());
        // The holder leaves and ownership passes here. _CheckHolderPresent confirms the departure
        // with GetPlayerById, which this runner does not model, so the release is called directly.
        Networking.SetOwner(me, gameObject);
        ReleaseDepartedHolder(5.0);
        Assert.AreEqual(HoldFree, LocalHoldState());
        Assert.IsFalse(IsHeld());
        Assert.AreEqual(ThrowState, _acceptedKind, "the new owner publishes the drop");
        Assert.AreEqual(me.playerId, _acceptedPublisherId);
    }

    // ---- Throw elevation against the Ball's own flight model ----

    // ThrowAim's elevation is solved with a planar prediction. Here the solved launch flies
    // in 3D with BallFlightModel.Step, the throw backspin (FieldingMath.Backspin, 1500 rpm)
    // and BallFlightModel.DecaySpin with this Ball's coefficients, as AdvanceDecayingSpin
    // and the Rigidbody do. Speeds 90/115/145 km/h; 6 m to 65 m; release 0.7 m and 1.5 m
    // above, level with and 0.5 m below the target. Both step with the
    // reference step, as at runtime; BallBehaviour.FlightStep.Tests.cs compares the steps.
    [TsukimiTest(seeds: 3, maxSteps: 4000000)]
    public void SolvedThrowsPassTheTargetAtItsHeightInTheBallFlightModel(int seed)
    {
        float speed = (seed == 0 ? 90f : seed == 1 ? 115f : 145f) / 3.6f;
        float[] distances = { 6f, 18f, 27.43f, 38.8f, 50f, 65f };
        float[] heights = { -0.7f, -1.5f, 0f, 0.5f };
        Vector3 heading = new Vector3(0.6f, 0f, 0.8f);
        int reached = 0;
        for (int d = 0; d < distances.Length; d++)
        {
            for (int h = 0; h < heights.Length; h++)
            {
                Vector4 solved = FieldingMath.SolveLaunchElevation(speed, distances[d], heights[h], dragCoefficient,
                    magnusCoefficient, 1500f, ThrowSpinHalfLife, 9.81f, BallFlightModel.ReferenceStep, 12f, float.NaN);
                if ((int)solved.z != FieldingMath.ReachExact) continue;
                reached++;
                Vector3 direction = FieldingMath.LaunchDirection(heading, solved.x, 0f);
                float flown = FlyThrow(direction * speed, FieldingMath.Backspin(direction, 1500f), distances[d], BallFlightModel.ReferenceStep);
                Assert.IsTrue(Mathf.Abs(flown - heights[h]) < 0.01f,
                    "speed " + speed + " distance " + distances[d] + " height " + heights[h] + ": " + (flown - heights[h]));
            }
        }
        // With the 12 degree limit, 90 km/h reaches catch height only to about 27 m.
        Assert.IsTrue(reached >= (seed == 0 ? 9 : 14), "reachable cases at " + speed + ": " + reached);
    }

    [TsukimiTest]
    public void ThePlanarThrowPredictionMatchesBallFlightModel()
    {
        Vector3 direction = FieldingMath.LaunchDirection(new Vector3(-0.3f, 0f, -0.9f), 7f, 0f);
        float speed = 35f;
        float predicted = FieldingMath.PredictThrowHeight(speed, 7f, 40f, dragCoefficient, magnusCoefficient,
            1500f * 2f * Mathf.PI / 60f, Mathf.Pow(0.5f, BallFlightModel.ReferenceStep / ThrowSpinHalfLife), 9.81f, BallFlightModel.ReferenceStep, -100f, 512);
        float flown = FlyThrow(direction * speed, FieldingMath.Backspin(direction, 1500f), 40f, BallFlightModel.ReferenceStep);
        Assert.IsTrue(Mathf.Abs(predicted - flown) < 0.002f, "planar " + predicted + " vs 3D " + flown);
    }

    // The earlier closed form ignored Magnus lift: at 115 km/h its second-base throw passed
    // the target well above the receiving height.
    [TsukimiTest]
    public void TheClosedFormThrewHighAndTheSolverDoesNot()
    {
        float speed = 115f / 3.6f;
        Vector3 heading = Vector3.forward;
        float old = FieldingMath.LaunchElevationDegrees(speed, 38.8f, -0.7f, dragCoefficient, 12f);
        Vector3 oldDirection = FieldingMath.LaunchDirection(heading, old, 0f);
        float oldHeight = FlyThrow(oldDirection * speed, FieldingMath.Backspin(oldDirection, 1500f), 38.8f, 0.02f) + 0.7f;
        Vector4 solved = FieldingMath.SolveLaunchElevation(speed, 38.8f, -0.7f, dragCoefficient, magnusCoefficient,
            1500f, ThrowSpinHalfLife, 9.81f, BallFlightModel.ReferenceStep, 12f, float.NaN);
        Vector3 newDirection = FieldingMath.LaunchDirection(heading, solved.x, 0f);
        float newHeight = FlyThrow(newDirection * speed, FieldingMath.Backspin(newDirection, 1500f), 38.8f, 0.02f) + 0.7f;
        Assert.IsTrue(oldHeight > 0.5f, "old: " + oldHeight + " m above the target");
        Assert.IsTrue(Mathf.Abs(newHeight) < 0.01f, "new: " + newHeight);
    }

    // Height relative to the start where the flight crosses the horizontal distance,
    // interpolated between fixed steps.
    private float FlyThrow(Vector3 velocity, Vector3 spin, float distance, float step)
    {
        BallFlightState state = new BallFlightState();
        state.velocity = velocity;
        Vector3 gravity = new Vector3(0f, -9.81f, 0f);
        for (int i = 0; i < 1000; i++)
        {
            Vector3 previous = state.position;
            state = BallFlightModel.Step(state, spin, gravity, dragCoefficient, magnusCoefficient, step);
            spin = BallFlightModel.DecaySpin(spin, ThrowSpinHalfLife, step);
            float before = new Vector2(previous.x, previous.z).magnitude;
            float after = new Vector2(state.position.x, state.position.z).magnitude;
            if (after >= distance) return previous.y + (state.position.y - previous.y) * ((distance - before) / (after - before));
        }
        return float.NegativeInfinity;
    }

    // ---- Batted flight (landing indicator) ----

    [TsukimiTest]
    public void OnlyAFreeFlyingHitIsABattedFlight()
    {
        flying = true;
        _flightOrigin = HitState;
        Assert.IsTrue(BattedFlight(), "a hit or bunt in the air or rolling");
        _flightOrigin = PitchState;
        Assert.IsFalse(BattedFlight(), "a pitch, even after its contact is consumed");
        _flightOrigin = ThrowState;
        Assert.IsFalse(BattedFlight(), "a fielder's throw");
        _flightOrigin = FlightOriginUnknown;
        Assert.IsFalse(BattedFlight(), "a flight whose origin is not known yet");
        _flightOrigin = HitState;
        flying = false;
        Assert.IsFalse(BattedFlight(), "held or staged");
    }

    [TsukimiTest]
    public void ACatchEndsTheBattedFlight()
    {
        VRCPlayerApi me = Mimic.Join();
        flying = true;
        flightSequence = 3;
        _flightOrigin = HitState;
        CatchLocally(null, me.playerId, Vector3.one, 30f, 1.0);
        Assert.IsFalse(BattedFlight());
        Assert.AreNotEqual(3, flightSequence, "the hold is another flight sequence");
    }
}
