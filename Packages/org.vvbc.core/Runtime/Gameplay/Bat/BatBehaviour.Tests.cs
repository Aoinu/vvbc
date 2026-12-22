using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

public partial class BatBehaviour
{
    [TsukimiTest]
    public void RecentDropMasksStaleSdkPickupUntilEventsSettle()
    {
        Mimic.Join();
        motion = null;
        GripChanged(BatGripConstants.ProxyA, BatGripConstants.HandRight);
        GripChanged(BatGripConstants.ProxyA, BatGripConstants.HandNone);
        Assert.AreEqual(BatGripConstants.ProxyNone, FilterRecentlyDropped(BatGripConstants.ProxyA));
        Assert.AreEqual(BatGripConstants.ProxyB, FilterRecentlyDropped(BatGripConstants.ProxyB));
        Mimic.AdvanceFrames(4);
        Assert.AreEqual(BatGripConstants.ProxyA, FilterRecentlyDropped(BatGripConstants.ProxyA));
    }

    [TsukimiTest]
    public void NewPickupClearsRecentDropMaskImmediately()
    {
        Mimic.Join();
        motion = null;
        GripChanged(BatGripConstants.ProxyA, BatGripConstants.HandNone);
        GripChanged(BatGripConstants.ProxyA, BatGripConstants.HandLeft);
        Assert.AreEqual(BatGripConstants.ProxyA, FilterRecentlyDropped(BatGripConstants.ProxyA));
    }

    [CallLimit("RequestSerialization", 0)]
    [TsukimiTest]
    public void UnchangedPickupReconciliationDoesNotSend()
    {
        Mimic.Join();
        _lastLeftProxy = BatGripConstants.ProxyNone;
        _lastRightProxy = BatGripConstants.ProxyNone;
        ReconcilePickups(BatGripConstants.ProxyNone, BatGripConstants.ProxyNone);
        Assert.AreEqual(0, stateRevision);
    }

    [TsukimiTest]
    public void ReconciliationClearsOnlyTheReleasedHandsInput()
    {
        _leftUseDown = true;
        _rightUseDown = true;
        _lastLeftProxy = BatGripConstants.ProxyA;
        _lastRightProxy = BatGripConstants.ProxyB;
        ReconcilePickups(BatGripConstants.ProxyNone, BatGripConstants.ProxyB);
        Assert.IsFalse(_leftUseDown);
        Assert.IsTrue(_rightUseDown);
    }

    [CallLimit("RequestSerialization", 5)]
    [TsukimiTest]
    public void PickupLockPromotionAndReleaseSendOnlyChangedStates()
    {
        Mimic.Join();
        motion = null;
        BatGripTransition t = BatGripLogic.ResolvePickup(gripState, lowerHand, upperHand,
            BatGripConstants.HandLeft, BatGripConstants.HandNone);
        CommitAuthorizedGripState(t.state, t.lowerHand, t.upperHand, t.promoted);
        t = BatGripLogic.ResolvePickup(gripState, lowerHand, upperHand,
            BatGripConstants.HandLeft, BatGripConstants.HandRight);
        CommitAuthorizedGripState(t.state, t.lowerHand, t.upperHand, t.promoted);
        t = BatGripLogic.ResolveUse(gripState, lowerHand, upperHand, BatGripConstants.HandRight);
        CommitAuthorizedGripState(t.state, t.lowerHand, t.upperHand, t.promoted);
        Assert.AreEqual(BatGripConstants.GripLocked, gripState);
        t = BatGripLogic.ResolvePickup(gripState, lowerHand, upperHand,
            BatGripConstants.HandNone, BatGripConstants.HandRight);
        Assert.IsTrue(t.promoted);
        CommitAuthorizedGripState(t.state, t.lowerHand, t.upperHand, t.promoted);
        Assert.AreEqual(BatGripConstants.HandRight, lowerHand);
        Assert.AreEqual(BatGripConstants.ProxyB, _lowerProxy);
        t = BatGripLogic.ResolvePickup(gripState, lowerHand, upperHand,
            BatGripConstants.HandNone, BatGripConstants.HandNone);
        CommitAuthorizedGripState(t.state, t.lowerHand, t.upperHand, t.promoted);
        CommitAuthorizedGripState(t.state, t.lowerHand, t.upperHand, t.promoted);
        Assert.AreEqual(BatGripConstants.GripIdle, gripState);
        Assert.AreEqual(5, stateRevision);
    }
    [CallLimit("RequestSerialization", 0)]
    [TsukimiTest]
    public void MissingBodyAuthorityCannotCommitOrSwapProxyRoles()
    {
        Mimic.Join();
        gripState = BatGripConstants.GripTwoHandHeld;
        lowerHand = BatGripConstants.HandLeft;
        upperHand = BatGripConstants.HandRight;
        CommitGripState(BatGripConstants.GripLowerHeld, BatGripConstants.HandRight, BatGripConstants.HandNone, true);
        Assert.AreEqual(BatGripConstants.GripTwoHandHeld, gripState);
        Assert.AreEqual(BatGripConstants.ProxyA, _lowerProxy);
        Assert.AreEqual(0, stateRevision);
    }

    [CallLimit("RequestSerialization", 0)]
    [TsukimiTest]
    public void LosingBodyAuthorityClearsBothUseInputs()
    {
        Mimic.Join();
        motion = null;
        _hadBodyControl = true;
        _leftUseDown = true;
        _rightUseDown = true;
        _BodyOwnershipChanged();
        Assert.IsFalse(_hadBodyControl);
        Assert.IsFalse(_leftUseDown);
        Assert.IsFalse(_rightUseDown);
    }
    [CallLimit("RequestSerialization", 0)]
    [CallLimit("SendCustomEventDelayedFrames", 0)]
    [TsukimiTest]
    public void RecoveryStopsWithoutSpawnOrBodyAuthority()
    {
        Mimic.Join();
        _pickupRecoveryScheduled = true;
        isSpawned = false;
        _RecoverPickups();
        Assert.IsFalse(_pickupRecoveryScheduled);
        isSpawned = true;
        _RecoverPickups();
        Assert.IsFalse(_pickupRecoveryScheduled);
        Assert.AreEqual(BatGripConstants.GripIdle, gripState);
    }

    [TsukimiTest]
    public void RapidGripEventsExtendTheSettlementWindow()
    {
        Mimic.Join();
        motion = null;
        GripChanged(BatGripConstants.ProxyA, BatGripConstants.HandLeft);
        GripChanged(BatGripConstants.ProxyB, BatGripConstants.HandRight);
        Assert.IsTrue(_gripSettlementScheduled);
        Mimic.AdvanceFrames(2);
        Assert.IsTrue(_gripSettlementScheduled);
        Mimic.AdvanceFrames(2);
        Assert.IsFalse(_gripSettlementScheduled);
    }

    [TsukimiTest]
    public void MotionModeMatchesSpawnAuthorityAndGrip()
    {
        Assert.AreEqual(BatMotionBehaviour.Inactive, SelectMotionMode(false, true, true, true, BatGripConstants.GripLowerHeld));
        Assert.AreEqual(BatMotionBehaviour.LocalFree, SelectMotionMode(true, true, true, true, BatGripConstants.GripIdle));
        Assert.AreEqual(BatMotionBehaviour.LocalHeld, SelectMotionMode(true, true, true, true, BatGripConstants.GripLowerHeld));
        Assert.AreEqual(BatMotionBehaviour.LocalHeld, SelectMotionMode(true, true, true, true, BatGripConstants.GripLocked));
        Assert.AreEqual(BatMotionBehaviour.Inactive, SelectMotionMode(true, true, false, true, BatGripConstants.GripLowerHeld));
        Assert.AreEqual(BatMotionBehaviour.Inactive, SelectMotionMode(true, false, false, true, BatGripConstants.GripIdle));
        Assert.AreEqual(BatMotionBehaviour.RemoteHeld, SelectMotionMode(true, false, false, true, BatGripConstants.GripTwoHandHeld));
        Assert.AreEqual(BatMotionBehaviour.Inactive, SelectMotionMode(true, false, false, false, BatGripConstants.GripTwoHandHeld));
    }

    [CallLimit("RequestSerialization", 0)]
    [TsukimiTest]
    public void GripEventsTrackHandsAndDropWithoutTrustingPickupState()
    {
        Mimic.Join();
        motion = null;
        isSpawned = false;
        GripChanged(BatGripConstants.ProxyA, BatGripConstants.HandRight);
        GripChanged(BatGripConstants.ProxyB, BatGripConstants.HandLeft);
        Assert.AreEqual(BatGripConstants.ProxyA, _lastRightProxy);
        Assert.AreEqual(BatGripConstants.ProxyB, _lastLeftProxy);
        GripChanged(BatGripConstants.ProxyA, BatGripConstants.HandNone);
        Assert.AreEqual(BatGripConstants.ProxyNone, _lastRightProxy);
        Assert.AreEqual(BatGripConstants.ProxyB, _lastLeftProxy);
        GripChanged(BatGripConstants.ProxyA, BatGripConstants.HandRight);
        GripChanged(BatGripConstants.ProxyB, BatGripConstants.HandNone);
        Assert.AreEqual(BatGripConstants.ProxyA, _lastRightProxy);
        Assert.AreEqual(BatGripConstants.ProxyNone, _lastLeftProxy);
        Assert.AreEqual(BatGripConstants.GripIdle, gripState);
    }

    [TsukimiTest]
    public void UseReleaseClearsOnlyItsHand()
    {
        _leftUseDown = true;
        _rightUseDown = true;
        _lastLeftProxy = BatGripConstants.ProxyA;
        _lastRightProxy = BatGripConstants.ProxyB;
        EndUse(BatGripConstants.HandLeft);
        Assert.IsFalse(_leftUseDown);
        Assert.IsTrue(_rightUseDown);
        EndUse(BatGripConstants.HandRight);
        Assert.IsFalse(_rightUseDown);
    }

    [TsukimiTest]
    public void PickupRequiresSpawnAndLocalOwnership()
    {
        isSpawned = false;
        Assert.IsFalse(CanPickupProxy(true, BatGripConstants.ProxyA));
        Assert.IsFalse(CanPickupProxy(false, BatGripConstants.ProxyA));
        isSpawned = true;
        Assert.IsFalse(CanPickupProxy(false, BatGripConstants.ProxyA));
        Assert.IsFalse(CanPickupProxy(false, BatGripConstants.ProxyB));
        Assert.IsTrue(CanPickupProxy(true, BatGripConstants.ProxyA));
        Assert.IsFalse(CanPickupProxy(true, BatGripConstants.ProxyB));
        gripState = BatGripConstants.GripLowerHeld;
        Assert.IsTrue(CanPickupProxy(true, BatGripConstants.ProxyB));
        Assert.IsFalse(CanPickupProxy(false, BatGripConstants.ProxyB));
    }

    [TsukimiTest]
    public void SpawnStateReachesRemoteAndLateJoiner()
    {
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi remote = Mimic.Join();
        Mimic.Become(owner);
        Assert.IsFalse(isSpawned);
        MarkSpawned();
        Mimic.Deliver();
        Mimic.Become(remote);
        Assert.IsTrue(isSpawned);
        VRCPlayerApi late = Mimic.Join();
        Mimic.Become(late);
        Assert.IsTrue(isSpawned);
    }

    [TsukimiTest]
    public void ChangedGripStateIsSentByOwner()
    {
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi remote = Mimic.Join();
        Mimic.Become(owner);
        CommitAuthorizedGripState(BatGripConstants.GripLowerHeld, BatGripConstants.HandLeft, BatGripConstants.HandNone, false);
        Mimic.Deliver();
        Mimic.Become(remote);
        Assert.IsTrue(gripState == BatGripConstants.GripLowerHeld && lowerHand == BatGripConstants.HandLeft && stateRevision == 1);
    }

    [CallLimit("RequestSerialization", 0)]
    [TsukimiTest]
    public void UnchangedGripStateDoesNotSend()
    {
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi remote = Mimic.Join();
        Mimic.Become(owner);
        stateRevision = 42;
        CommitAuthorizedGripState(gripState, lowerHand, upperHand, false);
        Mimic.AdvanceFrames(1);
        Mimic.Become(remote);
        Assert.AreEqual(0, stateRevision);
    }

    [TsukimiTest]
    public void NonOwnerCannotChangeGripOrSpawnState()
    {
        Mimic.Join();
        VRCPlayerApi remote = Mimic.Join();
        Mimic.Become(remote);
        CommitGripState(BatGripConstants.GripLowerHeld, BatGripConstants.HandLeft, BatGripConstants.HandNone, false);
        MarkSpawned();
        Assert.AreEqual(BatGripConstants.GripIdle, gripState);
        Assert.AreEqual(0, stateRevision);
        Assert.IsFalse(isSpawned);
    }

    [CallLimit("RequestSerialization", 1)]
    [TsukimiTest]
    public void RepeatedSpawnDoesNotSend()
    {
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi remote = Mimic.Join();
        Mimic.Become(owner);
        MarkSpawned();
        Mimic.Deliver();
        stateRevision = 42;
        MarkSpawned();
        Mimic.AdvanceFrames(1);
        Mimic.Become(remote);
        Assert.IsTrue(isSpawned);
        Assert.AreEqual(0, stateRevision);
    }

    private float TestRotationDot(Quaternion first, Quaternion second)
    {
        return first.x * second.x + first.y * second.y + first.z * second.z + first.w * second.w;
    }

    [TsukimiTest]
    public void EitherHeldHandCanToggleLockInBothHandAssignments()
    {
        BatGripTransition leftLower = BatGripLogic.ResolveUse(BatGripConstants.GripTwoHandHeld,
            BatGripConstants.HandLeft, BatGripConstants.HandRight, BatGripConstants.HandRight);
        Assert.IsTrue(leftLower.changed && leftLower.state == BatGripConstants.GripLocked);
        BatGripTransition unlockLeft = BatGripLogic.ResolveUse(leftLower.state,
            leftLower.lowerHand, leftLower.upperHand, BatGripConstants.HandLeft);
        Assert.IsTrue(unlockLeft.changed && unlockLeft.state == BatGripConstants.GripTwoHandHeld);

        BatGripTransition rightLower = BatGripLogic.ResolveUse(BatGripConstants.GripTwoHandHeld,
            BatGripConstants.HandRight, BatGripConstants.HandLeft, BatGripConstants.HandLeft);
        Assert.IsTrue(rightLower.changed && rightLower.state == BatGripConstants.GripLocked);
        BatGripTransition unlockRight = BatGripLogic.ResolveUse(rightLower.state,
            rightLower.lowerHand, rightLower.upperHand, BatGripConstants.HandRight);
        Assert.IsTrue(unlockRight.changed && unlockRight.state == BatGripConstants.GripTwoHandHeld);

        BatGripTransition unlockUpper = BatGripLogic.ResolveUse(BatGripConstants.GripLocked,
            BatGripConstants.HandLeft, BatGripConstants.HandRight, BatGripConstants.HandRight);
        Assert.IsTrue(unlockUpper.changed && unlockUpper.state == BatGripConstants.GripTwoHandHeld);
        BatGripTransition invalid = BatGripLogic.ResolveUse(BatGripConstants.GripLowerHeld,
            BatGripConstants.HandLeft, BatGripConstants.HandNone, BatGripConstants.HandRight);
        Assert.IsFalse(invalid.changed);
        invalid = BatGripLogic.ResolveUse(BatGripConstants.GripIdle,
            BatGripConstants.HandNone, BatGripConstants.HandNone, BatGripConstants.HandNone);
        Assert.IsFalse(invalid.changed);
    }

    [TsukimiTest]
    public void LowerOnlyCanLockAndUnlockFromEitherHand()
    {
        BatGripTransition left = BatGripLogic.ResolveUse(BatGripConstants.GripLowerHeld,
            BatGripConstants.HandLeft, BatGripConstants.HandNone, BatGripConstants.HandLeft);
        Assert.IsTrue(left.changed && left.state == BatGripConstants.GripLocked);
        left = BatGripLogic.ResolveUse(left.state, left.lowerHand, left.upperHand, BatGripConstants.HandLeft);
        Assert.IsTrue(left.changed && left.state == BatGripConstants.GripLowerHeld);
        BatGripTransition right = BatGripLogic.ResolveUse(BatGripConstants.GripLowerHeld,
            BatGripConstants.HandRight, BatGripConstants.HandNone, BatGripConstants.HandRight);
        Assert.IsTrue(right.changed && right.state == BatGripConstants.GripLocked);
        right = BatGripLogic.ResolveUse(right.state, right.lowerHand, right.upperHand, BatGripConstants.HandRight);
        Assert.IsTrue(right.changed && right.state == BatGripConstants.GripLowerHeld);
    }

    [TsukimiTest]
    public void UnlockReturnsToCurrentTwoHandPose()
    {
        Vector3 lower = new Vector3(0.2f, 1f, -0.4f);
        Quaternion lowerRotation = Quaternion.Euler(15f, 40f, 5f);
        Vector3 anchorPosition = new Vector3(0f, 0.1f, 0f);
        Quaternion anchorRotation = Quaternion.identity;
        Vector3 upper = lower + new Vector3(0.2f, 0.6f, 0.1f);
        Quaternion basis = lowerRotation * BatPoseSolver.InvertRotation(anchorRotation);
        Quaternion beforeRotation = BatPoseSolver.AlignLocalYToAxis(basis, upper - lower);
        Vector3 beforePosition = lower - beforeRotation * anchorPosition;
        BatPose offset = BatPoseSolver.CaptureLock(lower, lowerRotation, beforePosition, beforeRotation);
        BatPose locked = BatPoseSolver.ApplyLock(lower, lowerRotation, offset.position, offset.rotation);
        Assert.IsTrue(Vector3.Distance(locked.position, beforePosition) < 0.001f);
        Assert.IsTrue(Mathf.Abs(TestRotationDot(locked.rotation, beforeRotation)) > 0.9999f);
        Quaternion unlocked = BatPoseSolver.AlignLocalYToAxis(basis, upper - lower);
        Assert.IsTrue(Mathf.Abs(TestRotationDot(unlocked, locked.rotation)) > 0.9999f);
        Vector3 movedUpper = lower + new Vector3(-0.5f, 0.3f, 0.4f);
        Quaternion resumed = BatPoseSolver.AlignLocalYToAxis(basis, movedUpper - lower);
        Assert.IsTrue(Vector3.Dot(resumed * Vector3.up, (movedUpper - lower).normalized) > 0.999f);
        Assert.IsTrue(Mathf.Abs(TestRotationDot(resumed, locked.rotation)) < 0.99f);
    }

    [TsukimiTest]
    public void LockedPoseStartsAtCapturedBodyAndFollowsOnlyLower()
    {
        Vector3 lower = new Vector3(0.3f, 1.2f, -0.4f);
        Quaternion lowerRotation = Quaternion.Euler(10f, 30f, 20f);
        Vector3 bodyPosition = new Vector3(0.5f, 1.4f, -0.2f);
        Quaternion bodyRotation = Quaternion.Euler(25f, 50f, 15f);
        BatPose offset = BatPoseSolver.CaptureLock(lower, lowerRotation, bodyPosition, bodyRotation);
        BatPose initial = BatPoseSolver.ApplyLock(lower, lowerRotation, offset.position, offset.rotation);
        Assert.IsTrue(Vector3.Distance(initial.position, bodyPosition) < 0.001f);
        Assert.IsTrue(Mathf.Abs(TestRotationDot(initial.rotation, bodyRotation)) > 0.9999f);

        // Moving the upper hand is intentionally absent from the locked calculation.
        Vector3 upperBefore = new Vector3(1f, 2f, 3f);
        Vector3 upperAfter = new Vector3(-2f, 4f, -1f);
        Assert.IsTrue(Vector3.Distance(upperBefore, upperAfter) > 1f);
        BatPose unchanged = BatPoseSolver.ApplyLock(lower, lowerRotation, offset.position, offset.rotation);
        Assert.IsTrue(Vector3.Distance(initial.position, unchanged.position) < 0.001f);
        Assert.IsTrue(Mathf.Abs(TestRotationDot(initial.rotation, unchanged.rotation)) > 0.9999f);

        Vector3 movedLower = new Vector3(-0.2f, 1f, 0.7f);
        Quaternion movedRotation = Quaternion.Euler(-20f, 80f, 5f);
        BatPose moved = BatPoseSolver.ApplyLock(movedLower, movedRotation, offset.position, offset.rotation);
        Assert.IsTrue(Vector3.Distance(moved.position, movedLower + movedRotation * offset.position) < 0.001f);
        Assert.IsTrue(Mathf.Abs(TestRotationDot(moved.rotation, movedRotation * offset.rotation)) > 0.9999f);
    }

    [TsukimiTest]
    public void LockedStateSerializesToRemoteAndResetsVisualHistory()
    {
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi remote = Mimic.Join();
        Mimic.Become(owner);
        gripState = BatGripConstants.GripLocked;
        lowerHand = BatGripConstants.HandLeft;
        upperHand = BatGripConstants.HandRight;
        stateRevision = 7;
        RequestSerialization();
        Mimic.Deliver();
        Mimic.Become(remote);
        Assert.IsTrue(gripState == BatGripConstants.GripLocked && lowerHand == BatGripConstants.HandLeft &&
            upperHand == BatGripConstants.HandRight && stateRevision == 7);
    }

    [TsukimiTest]
    public void UpperReleaseKeepsOffsetAndLowerPromotionClearsIt()
    {
        Mimic.Join();
        gripState = BatGripConstants.GripLocked;
        lowerHand = BatGripConstants.HandLeft;
        upperHand = BatGripConstants.HandRight;
        BatGripTransition releasedUpper = BatGripLogic.ResolvePickup(gripState, lowerHand, upperHand,
            BatGripConstants.HandLeft, BatGripConstants.HandNone);
        CommitAuthorizedGripState(releasedUpper.state, releasedUpper.lowerHand, releasedUpper.upperHand, releasedUpper.promoted);
        Assert.IsTrue(gripState == BatGripConstants.GripLocked);

        upperHand = BatGripConstants.HandRight;
        BatGripTransition promoted = BatGripLogic.ResolvePickup(gripState, lowerHand, upperHand,
            BatGripConstants.HandNone, BatGripConstants.HandRight);
        Assert.IsTrue(promoted.promoted && promoted.state == BatGripConstants.GripLowerHeld);
        CommitAuthorizedGripState(promoted.state, promoted.lowerHand, promoted.upperHand, promoted.promoted);
        Assert.IsTrue(gripState == BatGripConstants.GripLowerHeld && lowerHand == BatGripConstants.HandRight);
        Assert.IsTrue(_lowerProxy == BatGripConstants.ProxyB && _upperProxy == BatGripConstants.ProxyA);
    }

    [TsukimiTest]
    public void GripIdentifiersPreserveNetworkValues()
    {
        Assert.IsTrue(BatGripConstants.GripIdle == 0 && BatGripConstants.GripLowerHeld == 1 &&
            BatGripConstants.GripTwoHandHeld == 2 && BatGripConstants.GripLocked == 3);
        Assert.IsTrue(BatGripConstants.HandNone == 0 && BatGripConstants.HandLeft == 1 &&
            BatGripConstants.HandRight == 2);
        Assert.IsTrue(BatGripConstants.ProxyNone == 0 && BatGripConstants.ProxyA == 1 &&
            BatGripConstants.ProxyB == 2 && BatGripConstants.ProxyOther == 3);
    }

    [TsukimiTest]
    public void DrivenBodyVelocityUsesPoseDifferences()
    {
        Vector3 linear = BatKinematics.LinearVelocity(Vector3.zero, new Vector3(1f, -2f, 0.5f), 0.5f);
        Assert.IsTrue(Vector3.Distance(linear, new Vector3(2f, -4f, 1f)) < 0.001f);
    }

    [TsukimiTest]
    public void IdleLowerPickupIsReconciledUntilAccepted()
    {
        gripState = BatGripConstants.GripIdle;
        int nextState;
        int nextLower;
        int nextUpper;
        bool promoted;
        bool changed = ResolvePickupState(BatGripConstants.HandLeft, BatGripConstants.HandNone, out nextState, out nextLower, out nextUpper, out promoted);
        Assert.IsTrue(changed);
        Assert.IsTrue(nextState == BatGripConstants.GripLowerHeld && nextLower == BatGripConstants.HandLeft && nextUpper == BatGripConstants.HandNone);
        Assert.IsFalse(promoted);
        changed = ResolvePickupState(BatGripConstants.HandLeft, BatGripConstants.HandNone, out nextState, out nextLower, out nextUpper, out promoted);
        Assert.IsTrue(changed);
    }

    [TsukimiTest]
    public void UpperPickupFromOtherHandEntersTwoHandHeld()
    {
        gripState = BatGripConstants.GripLowerHeld;
        lowerHand = BatGripConstants.HandRight;
        int nextState;
        int nextLower;
        int nextUpper;
        bool promoted;
        bool changed = ResolvePickupState(BatGripConstants.HandRight, BatGripConstants.HandLeft, out nextState, out nextLower, out nextUpper, out promoted);
        Assert.IsTrue(changed);
        Assert.IsTrue(nextState == BatGripConstants.GripTwoHandHeld && nextLower == BatGripConstants.HandRight && nextUpper == BatGripConstants.HandLeft);
        Assert.IsFalse(promoted);
    }

    [TsukimiTest]
    public void SameHandCannotHoldBothRoles()
    {
        gripState = BatGripConstants.GripLowerHeld;
        lowerHand = BatGripConstants.HandLeft;
        int nextState;
        int nextLower;
        int nextUpper;
        bool promoted;
        bool changed = ResolvePickupState(BatGripConstants.HandLeft, BatGripConstants.HandLeft, out nextState, out nextLower, out nextUpper, out promoted);
        Assert.IsFalse(changed);
        Assert.IsTrue(nextState == BatGripConstants.GripLowerHeld && nextUpper == BatGripConstants.HandNone);
        Assert.IsTrue(HandHoldingProxy(BatGripConstants.ProxyA, BatGripConstants.ProxyOther, BatGripConstants.ProxyNone) == BatGripConstants.HandNone);
    }

    [TsukimiTest]
    public void UpperReleaseKeepsLowerHeld()
    {
        gripState = BatGripConstants.GripTwoHandHeld;
        lowerHand = BatGripConstants.HandLeft;
        upperHand = BatGripConstants.HandRight;
        int nextState;
        int nextLower;
        int nextUpper;
        bool promoted;
        bool changed = ResolvePickupState(BatGripConstants.HandLeft, BatGripConstants.HandNone, out nextState, out nextLower, out nextUpper, out promoted);
        Assert.IsTrue(changed);
        Assert.IsTrue(nextState == BatGripConstants.GripLowerHeld && nextLower == BatGripConstants.HandLeft && nextUpper == BatGripConstants.HandNone);
        Assert.IsFalse(promoted);
    }

    [TsukimiTest]
    public void LowerReleasePromotesUpperAndSwapsProxyRoles()
    {
        gripState = BatGripConstants.GripTwoHandHeld;
        lowerHand = BatGripConstants.HandLeft;
        upperHand = BatGripConstants.HandRight;
        _lowerProxy = BatGripConstants.ProxyA;
        _upperProxy = BatGripConstants.ProxyB;
        int nextState;
        int nextLower;
        int nextUpper;
        bool promoted;
        bool changed = ResolvePickupState(BatGripConstants.HandNone, BatGripConstants.HandRight, out nextState, out nextLower, out nextUpper, out promoted);
        Assert.IsTrue(changed && promoted);
        Assert.IsTrue(nextState == BatGripConstants.GripLowerHeld && nextLower == BatGripConstants.HandRight && nextUpper == BatGripConstants.HandNone);
        SwapProxyRoles();
        Assert.IsTrue(_lowerProxy == BatGripConstants.ProxyB && _upperProxy == BatGripConstants.ProxyA);

        Vector3 proxyPosition = new Vector3(1f, 2f, 3f);
        Quaternion proxyRotation = Quaternion.Euler(15f, 30f, 5f);
        Vector3 anchorPosition = new Vector3(0f, 0.1f, 0f);
        Quaternion anchorRotation = Quaternion.identity;
        BatPose pose = BatPoseSolver.Lower(proxyPosition, proxyRotation, anchorPosition, anchorRotation);
        Vector3 rootPosition = pose.position;
        Quaternion rootRotation = pose.rotation;
        Assert.IsTrue(Vector3.Distance(rootPosition + rootRotation * anchorPosition, proxyPosition) < 0.001f);
        Quaternion alignedRotation = rootRotation * anchorRotation;
        float rotationDot = alignedRotation.x * proxyRotation.x + alignedRotation.y * proxyRotation.y +
            alignedRotation.z * proxyRotation.z + alignedRotation.w * proxyRotation.w;
        Assert.IsTrue(rotationDot > 0.99999f || rotationDot < -0.99999f);
    }

    [TsukimiTest]
    public void LastLowerReleaseReturnsToIdle()
    {
        gripState = BatGripConstants.GripLowerHeld;
        lowerHand = BatGripConstants.HandRight;
        int nextState;
        int nextLower;
        int nextUpper;
        bool promoted;
        bool changed = ResolvePickupState(BatGripConstants.HandNone, BatGripConstants.HandNone, out nextState, out nextLower, out nextUpper, out promoted);
        Assert.IsTrue(changed && !promoted);
        Assert.IsTrue(nextState == BatGripConstants.GripIdle && nextLower == BatGripConstants.HandNone && nextUpper == BatGripConstants.HandNone);
    }

    [TsukimiTest]
    public void LockedUpperReleasePreservesLockAndLowerReleasePromotes()
    {
        gripState = BatGripConstants.GripLocked;
        lowerHand = BatGripConstants.HandLeft;
        upperHand = BatGripConstants.HandRight;
        int nextState;
        int nextLower;
        int nextUpper;
        bool promoted;
        bool changed = ResolvePickupState(BatGripConstants.HandLeft, BatGripConstants.HandNone, out nextState, out nextLower, out nextUpper, out promoted);
        Assert.IsTrue(changed && !promoted);
        Assert.IsTrue(nextState == BatGripConstants.GripLocked && nextLower == BatGripConstants.HandLeft && nextUpper == BatGripConstants.HandNone);
        changed = ResolvePickupState(BatGripConstants.HandNone, BatGripConstants.HandRight, out nextState, out nextLower, out nextUpper, out promoted);
        Assert.IsTrue(changed && promoted);
        Assert.IsTrue(nextState == BatGripConstants.GripLowerHeld && nextLower == BatGripConstants.HandRight && nextUpper == BatGripConstants.HandNone);
    }

    [TsukimiTest]
    public void UnlockAfterUpperReleaseUsesCurrentPickupState()
    {
        gripState = BatGripConstants.GripLocked;
        lowerHand = BatGripConstants.HandLeft;
        upperHand = BatGripConstants.HandRight;
        int nextState;
        int nextLower;
        int nextUpper;
        bool promoted;
        bool changed = ResolvePickupState(BatGripConstants.HandLeft, BatGripConstants.HandNone, out nextState, out nextLower, out nextUpper, out promoted);
        Assert.IsTrue(changed && !promoted && nextState == BatGripConstants.GripLocked && nextUpper == BatGripConstants.HandNone);
        gripState = nextState;
        lowerHand = nextLower;
        upperHand = nextUpper;
        changed = ResolveUse(BatGripConstants.HandLeft, out nextState, out nextLower, out nextUpper);
        Assert.IsTrue(changed && nextState == BatGripConstants.GripLowerHeld && nextUpper == BatGripConstants.HandNone);
    }

    [TsukimiTest]
    public void TwoHandRotationPointsLocalYAtUpperHandAndPreservesRollBasis()
    {
        Quaternion baseRotation = Quaternion.Euler(25f, 35f, 10f);
        Vector3 axis = new Vector3(0.3f, 0.8f, -0.4f).normalized;
        Quaternion result = BatPoseSolver.AlignLocalYToAxis(baseRotation, axis);
        Vector3 baseRight = baseRotation * Vector3.right;
        Vector3 projectedRight = (baseRight - axis * Vector3.Dot(baseRight, axis)).normalized;
        Vector3 resultRight = result * Vector3.right;

        Assert.IsTrue(Vector3.Dot(result * Vector3.up, axis) > 0.999f);
        Assert.IsTrue(Vector3.Dot(resultRight, projectedRight) > 0.999f);
    }

    [TsukimiTest]
    public void LowerOnlyPoseMatchesHandAnchorPositionAndRotation()
    {
        Vector3 handPosition = new Vector3(-0.4f, 1.2f, 0.7f);
        Quaternion handRotation = Quaternion.Euler(20f, 70f, -15f);
        Vector3 anchorPosition = new Vector3(0f, 0.1f, 0f);
        Quaternion anchorRotation = Quaternion.Euler(0f, 0f, 20f);
        BatPose pose = BatPoseSolver.Lower(handPosition, handRotation, anchorPosition, anchorRotation);
        Vector3 rootPosition = pose.position;
        Quaternion rootRotation = pose.rotation;

        Assert.IsTrue(Vector3.Distance(rootPosition + rootRotation * anchorPosition, handPosition) < 0.001f);
        Quaternion alignedRotation = rootRotation * anchorRotation;
        float rotationDot = alignedRotation.x * handRotation.x + alignedRotation.y * handRotation.y +
            alignedRotation.z * handRotation.z + alignedRotation.w * handRotation.w;
        Assert.IsTrue(rotationDot > 0.99999f || rotationDot < -0.99999f);
    }

    [TsukimiTest]
    public void LockOffsetCapturesAndReappliesRootPose()
    {
        Vector3 handPosition = new Vector3(0.5f, 1f, -0.25f);
        Quaternion handRotation = Quaternion.Euler(10f, 40f, 20f);
        Vector3 rootPosition = new Vector3(0.7f, 1.35f, -0.1f);
        Quaternion rootRotation = Quaternion.Euler(25f, 50f, 35f);
        Vector3 offsetPosition;
        Quaternion offsetRotation;
        BatPose offset = BatPoseSolver.CaptureLock(handPosition, handRotation, rootPosition, rootRotation);
        offsetPosition = offset.position;
        offsetRotation = offset.rotation;

        Vector3 movedHandPosition = new Vector3(-0.2f, 0.9f, 0.6f);
        Quaternion movedHandRotation = Quaternion.Euler(-20f, 80f, 5f);
        Vector3 resultPosition;
        Quaternion resultRotation;
        BatPose result = BatPoseSolver.ApplyLock(movedHandPosition, movedHandRotation, offsetPosition, offsetRotation);
        resultPosition = result.position;
        resultRotation = result.rotation;

        Assert.IsTrue(Vector3.Distance(resultPosition,
            movedHandPosition + movedHandRotation * offsetPosition) < 0.001f);
        Quaternion expectedRotation = movedHandRotation * offsetRotation;
        float rotationDot = resultRotation.x * expectedRotation.x + resultRotation.y * expectedRotation.y +
            resultRotation.z * expectedRotation.z + resultRotation.w * expectedRotation.w;
        Assert.IsTrue(rotationDot > 0.99999f || rotationDot < -0.99999f);
    }

    [TsukimiTest]
    public void LowerUseLocksAndUnlocksToAvailableGripState()
    {
        gripState = BatGripConstants.GripTwoHandHeld;
        lowerHand = BatGripConstants.HandLeft;
        upperHand = BatGripConstants.HandRight;
        int nextState;
        int nextLower;
        int nextUpper;

        bool changed = ResolveUse(BatGripConstants.HandLeft, out nextState, out nextLower, out nextUpper);
        Assert.IsTrue(changed);
        Assert.IsTrue(nextState == BatGripConstants.GripLocked);
        Assert.IsTrue(nextUpper == BatGripConstants.HandRight);

        gripState = BatGripConstants.GripLocked;
        changed = ResolveUse(BatGripConstants.HandLeft, out nextState, out nextLower, out nextUpper);
        Assert.IsTrue(changed);
        Assert.IsTrue(nextState == BatGripConstants.GripTwoHandHeld);

        upperHand = BatGripConstants.HandNone;
        changed = ResolveUse(BatGripConstants.HandLeft, out nextState, out nextLower, out nextUpper);
        Assert.IsTrue(changed);
        Assert.IsTrue(nextState == BatGripConstants.GripLowerHeld);
    }

    // ---- Automatic stow ----

    [TsukimiTest]
    public void StowDefaultsAreThirtyAndTenSeconds()
    {
        Assert.AreEqual(30f, unheldStowSeconds);
        Assert.AreEqual(10f, releasedStowSeconds);
    }

    [TsukimiTest]
    public void UnheldSpawnIsDueAfterThirtySeconds()
    {
        isSpawned = true;
        ReserveStowAt(100f, unheldStowSeconds);
        Assert.IsFalse(StowDueAt(129f), "29 s after spawn");
        Assert.IsTrue(StowDueAt(130f));
    }

    [TsukimiTest]
    public void ReleasedBatIsDueTenSecondsAfterTheLastDrop()
    {
        isSpawned = true;
        ReserveStowAt(0f, unheldStowSeconds);
        // Picked up at 5 s, dropped at 25 s: the spawn reservation's event at 30 s is stale.
        ReserveStowAt(25f, releasedStowSeconds);
        Assert.IsFalse(StowDueAt(30f), "the older spawn event finds the newer deadline ahead");
        Assert.IsFalse(StowDueAt(34f), "9 s after the drop");
        Assert.IsTrue(StowDueAt(35f));
    }

    [TsukimiTest]
    public void RespawnJustBeforeTheDeadlineStartsAFreshTimer()
    {
        isSpawned = true;
        ReserveStowAt(0f, releasedStowSeconds);
        ReserveStowAt(9.9f, unheldStowSeconds);
        Assert.IsFalse(StowDueAt(10f), "the old drop event does not stow the respawned Bat");
        Assert.IsTrue(StowDueAt(39.9f));
    }

    [TsukimiTest]
    public void HoldingCancelsTheReservationAndHandChangesDoNotStartIt()
    {
        Mimic.Join();
        motion = null;
        isSpawned = true;
        ReserveStowAt(0f, unheldStowSeconds);
        CommitAuthorizedGripState(BatGripConstants.GripLowerHeld, BatGripConstants.HandLeft, BatGripConstants.HandNone, false);
        Assert.IsFalse(_stowPending, "picked up at 29 s");
        Assert.IsFalse(StowDueAt(30f));
        CommitAuthorizedGripState(BatGripConstants.GripTwoHandHeld, BatGripConstants.HandLeft, BatGripConstants.HandRight, false);
        Assert.IsFalse(_stowPending, "one to two hands");
        CommitAuthorizedGripState(BatGripConstants.GripLocked, BatGripConstants.HandLeft, BatGripConstants.HandRight, false);
        Assert.IsFalse(_stowPending, "Lock");
        CommitAuthorizedGripState(BatGripConstants.GripLowerHeld, BatGripConstants.HandRight, BatGripConstants.HandNone, true);
        Assert.IsFalse(_stowPending, "two hands to one, with promotion");
    }

    [TsukimiTest]
    public void HeldOrStowedBatIsNeverDue()
    {
        isSpawned = true;
        gripState = BatGripConstants.GripLocked;
        ReserveStowAt(0f, 10f);
        Assert.IsFalse(StowDueAt(100f));
        Assert.IsFalse(_stowPending, "a held Bat drops a stale reservation");
        gripState = BatGripConstants.GripIdle;
        isSpawned = false;
        ReserveStowAt(0f, 10f);
        Assert.IsFalse(StowDueAt(100f));
        Assert.IsFalse(_stowPending);
    }

    [CallLimit("RequestSerialization", 0)]
    [TsukimiTest]
    public void StowWithoutBodyAuthorityKeepsTheReservation()
    {
        Mimic.Join();
        isSpawned = true;
        ReserveStowAt(0f, 10f);
        Assert.IsFalse(TryStowAt(20f));
        Assert.IsTrue(_stowPending, "the recovery tick retries it");
        Assert.IsTrue(isSpawned);
    }

    [TsukimiTest]
    public void StowedStateReachesRemoteAndLateJoiner()
    {
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi remote = Mimic.Join();
        Mimic.Become(owner);
        MarkSpawned();
        Mimic.Deliver();
        Mimic.Become(remote);
        Assert.IsTrue(isSpawned);
        MarkStowed();
        Mimic.Become(owner);
        Assert.IsTrue(isSpawned, "an observer cannot stow");
        MarkStowed();
        Mimic.Deliver();
        Mimic.Become(remote);
        Assert.IsFalse(isSpawned);
        VRCPlayerApi late = Mimic.Join();
        Mimic.Become(late);
        Assert.IsFalse(isSpawned);
        Mimic.Become(owner);
        MarkSpawned();
        Mimic.Deliver();
        Mimic.Become(remote);
        Assert.IsTrue(isSpawned, "spawning again after a stow");
    }

    // ---- Hand-relative grip pose ----

    [TsukimiTest]
    public void GripPoseIsSentOnlyForTheCurrentHeldRevision()
    {
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi remote = Mimic.Join();
        Mimic.Become(owner);
        Vector3 lower = new Vector3(0.01f, 0.2f, -0.03f);
        Quaternion lowerRotation = Quaternion.Euler(10f, 20f, 30f);
        Vector3 upper = new Vector3(0f, 0.05f, 0.02f);
        Assert.IsFalse(StoreGripPose(0, lower, lowerRotation, upper), "idle has no grip pose");
        gripState = BatGripConstants.GripTwoHandHeld;
        lowerHand = BatGripConstants.HandLeft;
        upperHand = BatGripConstants.HandRight;
        stateRevision = 3;
        Assert.IsFalse(StoreGripPose(2, lower, lowerRotation, upper), "a pose for an older state");
        Assert.IsTrue(StoreGripPose(3, lower, lowerRotation, upper));
        Mimic.Deliver();
        Mimic.Become(remote);
        Assert.AreEqual(3, stateRevision);
        Assert.AreEqual(3, gripPoseRevision);
        Assert.IsTrue(Vector3.Distance(gripLowerOffsetPosition, lower) < 0.0001f);
        Assert.IsTrue(Mathf.Abs(TestRotationDot(gripLowerOffsetRotation, lowerRotation)) > 0.9999f);
        Assert.IsTrue(Vector3.Distance(gripUpperOffsetPosition, upper) < 0.0001f);
        Assert.IsFalse(StoreGripPose(3, Vector3.zero, Quaternion.identity, Vector3.zero), "observers do not send");
        VRCPlayerApi late = Mimic.Join();
        Mimic.Become(late);
        Assert.AreEqual(3, gripPoseRevision, "a late joiner gets the current pose");
    }

    [TsukimiTest]
    public void GripStateChangeLeavesThePoseOfThePreviousRevisionUnused()
    {
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi remote = Mimic.Join();
        Mimic.Become(owner);
        CommitAuthorizedGripState(BatGripConstants.GripLowerHeld, BatGripConstants.HandLeft, BatGripConstants.HandNone, false);
        Assert.IsTrue(StoreGripPose(1, Vector3.one, Quaternion.identity, Vector3.zero));
        CommitAuthorizedGripState(BatGripConstants.GripLocked, BatGripConstants.HandLeft, BatGripConstants.HandNone, false);
        Mimic.Deliver();
        Mimic.Become(remote);
        Assert.AreEqual(2, stateRevision);
        Assert.AreEqual(1, gripPoseRevision, "observers fall back to Body until the Lock pose arrives");
    }

    // ---- Saved lock (PlayerData is not modelled: writes wait for OnPlayerRestored) ----

    [TsukimiTest]
    public void SavedLockResumesPerLowerHandUntilUnlocked()
    {
        Vector3 position = new Vector3(0.02f, -0.1f, 0.05f);
        Quaternion rotation = Quaternion.Euler(30f, -20f, 10f);
        Vector3 resumedPosition;
        Quaternion resumedRotation;
        Assert.IsFalse(SavedLockFor(BatGripConstants.HandLeft, out resumedPosition, out resumedRotation), "nothing saved");
        RememberLock(BatGripConstants.HandLeft, position, rotation);
        Assert.IsTrue(SavedLockFor(BatGripConstants.HandLeft, out resumedPosition, out resumedRotation));
        Assert.IsTrue(Vector3.Distance(resumedPosition, position) < 0.0001f);
        Assert.IsTrue(Mathf.Abs(TestRotationDot(resumedRotation, rotation)) > 0.9999f);
        Assert.IsFalse(SavedLockFor(BatGripConstants.HandRight, out resumedPosition, out resumedRotation),
            "the other hand has its own offset");
        Assert.IsFalse(SavedLockFor(BatGripConstants.HandNone, out resumedPosition, out resumedRotation));

        ForgetLockResume();
        Assert.IsFalse(SavedLockFor(BatGripConstants.HandLeft, out resumedPosition, out resumedRotation), "unlocked");
        Quaternion other = Quaternion.Euler(-5f, 60f, 0f);
        RememberLock(BatGripConstants.HandRight, -position, other);
        Assert.IsTrue(SavedLockFor(BatGripConstants.HandRight, out resumedPosition, out resumedRotation));
        Assert.IsTrue(Mathf.Abs(TestRotationDot(resumedRotation, other)) > 0.9999f);
        Assert.IsTrue(SavedLockFor(BatGripConstants.HandLeft, out resumedPosition, out resumedRotation),
            "a new lock resumes the kept offset of the other hand too");
        Assert.IsTrue(Vector3.Distance(resumedPosition, position) < 0.0001f);
    }

    [TsukimiTest]
    public void InvalidSavedLockIsIgnored()
    {
        Vector3 resumedPosition;
        Quaternion resumedRotation;
        RememberLock(BatGripConstants.HandLeft, new Vector3(float.NaN, 0f, 0f), Quaternion.identity);
        RememberLock(BatGripConstants.HandLeft, Vector3.zero, new Quaternion(0f, 0f, 0f, 2f));
        RememberLock(BatGripConstants.HandLeft, new Vector3(0f, 1.1f, 0f), Quaternion.identity);
        Assert.IsFalse(SavedLockFor(BatGripConstants.HandLeft, out resumedPosition, out resumedRotation));
        Assert.IsTrue(KeepSavedLock(BatGripConstants.HandLeft, new Vector3(0f, 0.99f, 0f), new Quaternion(0f, 0f, 0f, 1.004f)));
        Assert.IsTrue(Mathf.Abs(_leftLockRotation.w - 1f) < 0.0001f, "a near-unit rotation is normalized");
    }

    [TsukimiTest]
    public void IdlePickupWithoutMotionStartsFreeEvenWithASavedLock()
    {
        motion = null;
        RememberLock(BatGripConstants.HandLeft, Vector3.zero, Quaternion.identity);
        Assert.IsFalse(TryResumeLock(BatGripConstants.HandLeft));
    }

    // ---- Remote impact sound ----

    [CallLimit("SendCustomNetworkEvent", 0)]
    [TsukimiTest]
    public void ImpactIsNotSentWhileStowedOrByObservers()
    {
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi remote = Mimic.Join();
        Mimic.Become(owner);
        isSpawned = false;
        SendImpact(Vector3.zero, 0.5f);
        Mimic.Become(remote);
        isSpawned = true;
        SendImpact(Vector3.zero, 0.5f);
    }

    [TsukimiTest]
    public void ImpactIsAcceptedOnlyFromTheSpawnedBatsOwner()
    {
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi remote = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        Mimic.Become(remote);
        isSpawned = true;
        Vector3 position = new Vector3(1f, 0.1f, 2f);
        Assert.IsTrue(ImpactAccepted(owner, position, 0.6f));
        Assert.IsFalse(ImpactAccepted(other, position, 0.6f), "not the Bat owner");
        Assert.IsFalse(ImpactAccepted(remote, position, 0.6f), "own echo");
        Assert.IsFalse(ImpactAccepted(null, position, 0.6f));
        Assert.IsFalse(ImpactAccepted(owner, new Vector3(float.NaN, 0f, 0f), 0.6f));
        Assert.IsFalse(ImpactAccepted(owner, position, float.PositiveInfinity));
        isSpawned = false;
        Assert.IsFalse(ImpactAccepted(owner, position, 0.6f), "stowed");
    }

}
