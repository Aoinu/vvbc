using Tsukimi;
using UnityEngine;

public partial class BatMotionBehaviour
{
    [TsukimiTest]
    public void BattingGeometryAndTimingRejectInvalidUpdates()
    {
        float originalLength = batLength;
        float originalSweetSpot = sweetSpotNormalized;
        Assert.IsFalse(SetBatGeometry(1f, null, 0.5f, 0f, 1f, 0f, 0.5f));
        Assert.IsFalse(BatGeometry.ValidContactRange(0.8f, 0.2f, 0.5f));
        Assert.IsFalse(BatGeometry.ValidContactRange(0f, 1f, 1.1f));
        Assert.IsFalse(BatGeometry.ValidContactRange(float.NaN, 1f, 0.5f));
        Assert.IsFalse(SetBattingTiming(91f));
        Assert.IsFalse(SetBattingTiming(float.NaN));
        Assert.IsFalse(SetBattingCapSetting(11, 1.1f));
        Assert.IsFalse(SetBattingCapSetting(0, 0f));
        Assert.AreEqual(originalLength, batLength);
        Assert.AreEqual(originalSweetSpot, sweetSpotNormalized);
        Assert.AreEqual(30f, timingYawDegrees);
    }

    [TsukimiTest]
    public void BattingSettingsRestoreInspectorDefaults()
    {
        batLength = 0.855f;
        radiusCurve = null;
        sweetSpotNormalized = 0.68f / 0.855f;
        contactStartNormalized = 0.1f / 0.855f;
        contactEndNormalized = 1f;
        contactMargin = 0f;
        float defaultSweetSpot = sweetSpotNormalized;
        CaptureBattingDefaults();
        batLength = 1f; sweetSpotNormalized = 0.5f; contactStartNormalized = 0.1f;
        contactEndNormalized = 0.9f; contactMargin = 0.01f; minimumQuality = 0.4f;
        Assert.IsTrue(SetBattingTiming(15f));
        Assert.IsTrue(SetBattingCapSetting(11, 0.6f));
        Assert.AreEqual(1f, batLength);
        Assert.AreEqual(15f, timingYawDegrees);
        Assert.AreEqual(0.6f, wristPowerCap);
        ResetBattingSettings();
        Assert.AreEqual(0.855f, batLength);
        Assert.AreEqual(defaultSweetSpot, sweetSpotNormalized);
        Assert.AreEqual(0f, contactMargin);
        Assert.IsTrue(radiusCurve == null);
        Assert.AreEqual(0.25f, minimumQuality);
        Assert.AreEqual(30f, timingYawDegrees);
        Assert.AreEqual(0.3f, wristPowerCap);
    }

    [TsukimiTest]
    public void BatGeometryConvertsNormalizedPositionsAndScalesWithLength()
    {
        Assert.AreEqual(0f, BatGeometry.NormalizedToLocalY(0.855f, 0f));
        Assert.IsTrue(Mathf.Abs(BatGeometry.NormalizedToLocalY(0.855f, 0.5f) - 0.4275f) < 0.00001f);
        Assert.AreEqual(0.855f, BatGeometry.NormalizedToLocalY(0.855f, 1f));
        Assert.IsTrue(Mathf.Abs(BatGeometry.NormalizedToLocalY(1.2f, 0.5f) - 0.6f) < 0.00001f);
        Assert.IsTrue(Mathf.Abs(BatGeometry.LocalYToNormalized(1.2f, 0.6f) - 0.5f) < 0.00001f);
        Assert.AreEqual(0f, BatGeometry.LocalYToNormalized(1.2f, -1f));
        Assert.AreEqual(1f, BatGeometry.LocalYToNormalized(1.2f, 2f));
    }

    [TsukimiTest]
    public void NormalizedContactXUsesAsymmetricSweetSpotWithoutClamping()
    {
        batLength = 2f; contactStartNormalized = 0.1f; sweetSpotNormalized = 0.7f; contactEndNormalized = 0.9f;
        Assert.IsTrue(Mathf.Abs(NormalizedContactXAtLocalY(0.2f) + 1f) < 0.00001f);
        Assert.IsTrue(Mathf.Abs(NormalizedContactXAtLocalY(1.4f)) < 0.00001f);
        Assert.IsTrue(Mathf.Abs(NormalizedContactXAtLocalY(1.8f) - 1f) < 0.00001f);
        Assert.IsTrue(Mathf.Abs(NormalizedContactXAtLocalY(0.8f) + 0.5f) < 0.00001f);
        Assert.IsTrue(Mathf.Abs(NormalizedContactXAtLocalY(1.6f) - 0.5f) < 0.00001f);
        Assert.IsTrue(NormalizedContactXAtLocalY(0f) < -1f);
        Assert.IsTrue(NormalizedContactXAtLocalY(2f) > 1f);
    }

    [TsukimiTest]
    public void NormalizedContactXRejectsInvalidGeometryAndNonFiniteResults()
    {
        Assert.IsFalse(BatGeometry.ValidContactRange(0.2f, 1f, 0.2f));
        Assert.IsFalse(BatGeometry.ValidContactRange(0f, 0.8f, 0.8f));
        Assert.IsTrue(float.IsNaN(BatGeometry.NormalizedContactX(1f, 0.2f, 0.2f, 0.2f, 1f)));
        Assert.IsTrue(float.IsNaN(BatGeometry.NormalizedContactX(0f, 0.2f, 0f, 0.5f, 1f)));
        Assert.IsTrue(float.IsNaN(BatGeometry.NormalizedContactX(1f, float.PositiveInfinity, 0f, 0.5f, 1f)));
        Assert.IsTrue(float.IsNaN(BatGeometry.NormalizedContactX(float.Epsilon, float.MaxValue, 0f, 0.5f, 1f)));
    }

    [TsukimiTest]
    public void ContactQualityUsesNormalizedRangeAndSweetSpotAndTracksLength()
    {
        float start = 0.1f / 0.855f, sweet = 0.68f / 0.855f;
        Assert.AreEqual(1f, BatGeometry.ContactQuality(sweet, start, 1f, sweet, 0.25f));
        Assert.AreEqual(0.25f, BatGeometry.ContactQuality(start, start, 1f, sweet, 0.25f));
        Assert.AreEqual(0.25f, BatGeometry.ContactQuality(1f, start, 1f, sweet, 0.25f));
        Assert.IsTrue(Mathf.Abs(BatGeometry.ContactQuality((start + sweet) * 0.5f,
            start, 1f, sweet, 0.25f) - 0.625f) < 0.00001f);
        Assert.IsTrue(Mathf.Abs(BatGeometry.ContactQuality((sweet + 1f) * 0.5f,
            start, 1f, sweet, 0.25f) - 0.625f) < 0.00001f);
        batLength = 1.1f; sweetSpotNormalized = 0.75f;
        Assert.IsTrue(Mathf.Abs(SweetSpotLocalY() - 0.825f) < 0.00001f);
    }

    [TsukimiTest]
    public void GeometryApiRejectsMissingCurveWithoutChangingSettings()
    {
        _contactCount = 2; _contactNext = 2; _measuredCount = 1; _measuredNext = 1;
        int revision = contactHistoryRevision;
        Assert.IsFalse(SetBatGeometry(0.9f, null, 0.6f, 0.1f, 1f, 0.01f, 0.25f));
        Assert.AreEqual(0.855f, batLength);
        Assert.AreEqual(2, _contactCount);
        Assert.AreEqual(1, _measuredCount);
        Assert.AreEqual(revision, contactHistoryRevision);
        Assert.IsTrue(Mathf.Abs(SweetSpotLocalY() - 0.68f) < 0.00001f);
    }

    [TsukimiTest]
    public void ContactWidthAddsScaledBallRadiusAndMarginOnce()
    {
        batLength = 1f; contactStartNormalized = 0f; contactEndNormalized = 1f;
        radiusCurve = null;
        sweetSpotNormalized = 0.5f; contactMargin = 0.005f; minimumQuality = 0.25f;
        Assert.IsTrue(Mathf.Abs(BatGeometry.ContactWidthFromRadius(0.01f, 0.0366f, 0.005f, 1f) - 0.0516f) < 0.00001f);
        Assert.IsTrue(Mathf.Abs(BatGeometry.ContactWidthFromRadius(0.01f, 0.0366f, 0.005f, 2f) - 0.0616f) < 0.00001f);
        Assert.AreEqual(0.0416f, BatGeometry.ContactWidthFromRadius(-1f, 0.0366f, 0.005f, 1f));
        Assert.IsTrue(Mathf.Abs(BatGeometry.EffectiveSphereRadius(0.0366f, new Vector3(2f, 1f, 1f)) - 0.0732f) < 0.00001f);
        Assert.AreEqual(-1f, BatGeometry.EffectiveSphereRadius(0.0366f, new Vector3(float.NaN, 1f, 1f)));
    }

    [TsukimiTest]
    public void FeedbackGeometryRejectsInvalidInputsAndClearsPreviousSnapshot()
    {
        _feedbackGeometryValid = true;
        radiusCurve = null;
        PrepareFeedbackGeometry(0.0366f);
        Assert.IsFalse(_feedbackGeometryValid);
        Assert.AreEqual(0f, FeedbackSampleWidth(0.5f));
        Assert.AreEqual(0f, FeedbackOutlineWidth(0.5f));
        _feedbackGeometryValid = true;
        PrepareFeedbackGeometry(float.NaN);
        Assert.IsFalse(_feedbackGeometryValid);
        Assert.AreEqual(0f, FeedbackSampleWidth(float.NaN));
        Assert.AreEqual(0f, FeedbackOutlineWidth(float.NaN));
    }

    [TsukimiTest]
    public void FeedbackHandsReflectOnlyLocallyHeldGrips()
    {
        _mode = LocalHeld; lowerHand = BatGripConstants.HandLeft; upperHand = BatGripConstants.HandNone;
        Assert.IsTrue(LocalHeldHands() == 1);
        upperHand = BatGripConstants.HandRight;
        Assert.IsTrue(LocalHeldHands() == 3);
        lowerHand = BatGripConstants.HandRight; upperHand = BatGripConstants.HandNone;
        Assert.IsTrue(LocalHeldHands() == 2);
        _mode = RemoteHeld;
        Assert.IsTrue(LocalHeldHands() == 0);
    }

    [TsukimiTest]
    public void MeasuredPeaksUseFrameSamplesAndInclusiveTimeWindow()
    {
        RecordMeasuredSpeed(0.69f, 100f, 1000f);
        RecordMeasuredSpeed(0.70f, 4f, 120f);
        RecordMeasuredSpeed(1.00f, 12f, 60f);
        RecordMeasuredSpeed(1.10f, 8f, 240f);
        RecordMeasuredSpeed(1.11f, 200f, 2000f);
        Assert.IsTrue(TryGetMeasuredPeaks(0.70f, 1.10f));
        Assert.IsTrue(Mathf.Abs(measuredPeakReferenceSpeed - 12f) < 0.0001f);
        Assert.IsTrue(Mathf.Abs(measuredPeakAngularSpeed - 240f) < 0.0001f);
        Assert.IsFalse(TryGetMeasuredPeaks(2f, 3f));
        Assert.IsTrue(measuredPeakReferenceSpeed == 0f && measuredPeakAngularSpeed == 0f);
        Assert.IsFalse(TryGetMeasuredPeaks(2f, 1f));
    }

    [TsukimiTest]
    public void MeasuredHistoryWrapAndResetDoNotReturnStaleFrames()
    {
        for (int i = 0; i < 130; i++) RecordMeasuredSpeed(i, i, i * 2f);
        Assert.IsTrue(measuredOldestTime == 2f && measuredLatestTime == 129f);
        Assert.IsFalse(TryGetMeasuredPeaks(0f, 1f));
        Assert.IsTrue(TryGetMeasuredPeaks(2f, 3f));
        Assert.IsTrue(measuredPeakReferenceSpeed == 3f && measuredPeakAngularSpeed == 6f);
        ResetContactHistory();
        Assert.IsFalse(TryGetMeasuredPeaks(2f, 3f));
        Assert.IsTrue(measuredOldestTime == 0f && measuredLatestTime == 0f);
    }

    [TsukimiTest]
    public void StaleProxyPoseIsSkippedOnceWhileHandsMove()
    {
        Assert.IsFalse(IsStaleProxyPose(Vector3.zero, 3, Vector3.right, Vector3.right));
        _contactCount = 1; _contactNext = 1;
        _contactReferencePositions[0] = Vector3.zero;
        _contactTrackHands = 3; _contactTrackLeft = Vector3.zero; _contactTrackRight = Vector3.zero;
        // Hands moved 20 cm, the sweet spot 1 cm: the pickups had not moved yet.
        Assert.IsTrue(IsStaleProxyPose(new Vector3(0.01f, 0f, 0f), 3, new Vector3(0.2f, 0f, 0f), new Vector3(0.15f, 0f, 0f)));
        // A Bat that follows the hands, still hands, or a hand tracked on only one side is kept.
        Assert.IsFalse(IsStaleProxyPose(new Vector3(0.3f, 0f, 0f), 3, new Vector3(0.2f, 0f, 0f), new Vector3(0.2f, 0f, 0f)));
        Assert.IsFalse(IsStaleProxyPose(Vector3.zero, 3, new Vector3(0.005f, 0f, 0f), Vector3.zero));
        _contactTrackHands = 1;
        Assert.IsFalse(IsStaleProxyPose(Vector3.zero, 2, Vector3.zero, new Vector3(0.2f, 0f, 0f)));
        Assert.IsTrue(IsStaleProxyPose(Vector3.zero, 3, new Vector3(0.2f, 0f, 0f), new Vector3(0.2f, 0f, 0f)));
        // Never twice in a row, and a reset history starts over.
        _contactSkipped = true;
        Assert.IsFalse(IsStaleProxyPose(Vector3.zero, 3, new Vector3(0.2f, 0f, 0f), new Vector3(0.2f, 0f, 0f)));
        ResetContactHistory();
        Assert.IsFalse(_contactSkipped);
        Assert.AreEqual(0, _contactTrackHands);
    }

    [TsukimiTest]
    public void ContactHistoryRejectsMissingSamplesAndDoesNotExtrapolateBeyondLimit()
    {
        Assert.IsFalse(TrySampleContactPose(1f, 0.025f));
        _contactCount = 2; _contactNext = 2;
        _contactTimes[0] = 1f; _contactTimes[1] = 1.02f;
        _contactPositions[0] = Vector3.zero; _contactPositions[1] = Vector3.right;
        _contactRotations[0] = Quaternion.identity; _contactRotations[1] = Quaternion.identity;
        _contactVelocities[0] = Vector3.right; _contactVelocities[1] = Vector3.right;
        Assert.IsTrue(TrySampleContactPose(1.04f, 0.025f));
        Assert.IsTrue(Mathf.Abs(contactSamplePosition.x - 1.02f) < 0.0001f);
        Assert.IsFalse(TrySampleContactPose(1.06f, 0.1f));
        ResetContactHistory();
        Assert.IsFalse(TrySampleContactPose(1.02f, 0.025f));
    }

    [TsukimiTest]
    public void ContactOriginIsTheRecordedBatRootForRotatedAndExtrapolatedSamples()
    {
        // Equal sample times take the exact-sample path. Interpolation with
        // rotation is covered by the Unity contact integration fixture.
        _contactCount = 2; _contactNext = 2;
        _contactTimes[0] = 1f; _contactTimes[1] = 1f;
        _contactPositions[0] = new Vector3(1f, 2f, 3f); _contactPositions[1] = _contactPositions[0];
        // 40 degrees about +Y.
        _contactRotations[0] = new Quaternion(0f, 0.3420201f, 0f, 0.9396926f);
        _contactRotations[1] = _contactRotations[0];
        _contactVelocities[0] = Vector3.right * 5f; _contactVelocities[1] = Vector3.right * 5f;
        Assert.IsTrue(TrySampleContactPose(1f, 0f));
        Assert.IsTrue((contactSamplePosition - new Vector3(1f, 2f, 3f)).magnitude < 0.0001f);
        Assert.IsTrue(contactSampleRootPosition == contactSamplePosition);
        Assert.IsTrue(TrySampleContactPose(1.02f, 0.025f));
        Assert.IsTrue((contactSamplePosition - new Vector3(1.1f, 2f, 3f)).magnitude < 0.0001f);
        Assert.IsTrue(contactSampleRootPosition == contactSamplePosition);
    }

    [TsukimiTest]
    public void ContactHistoryKeepsItsResolutionLateInALongSession()
    {
        // 100,000 s is past the point where a float clock steps by 8 ms (udon-pitfall-hardening A1).
        double t = 100000.0;
        _contactCount = 3; _contactNext = 3;
        _contactTimes[0] = t; _contactTimes[1] = t + 0.011; _contactTimes[2] = t + 0.022;
        Assert.IsTrue(System.Math.Abs(NextContactSampleTime(t + 0.005, t + 1.0) - (t + 0.011)) < 0.000001);
        Assert.IsTrue(System.Math.Abs(NextContactSampleTime(t + 0.011, t + 1.0) - (t + 0.022)) < 0.000001);
        Assert.IsTrue(System.Math.Abs(NextContactSampleTime(t + 0.022, t + 0.025) - (t + 0.025)) < 0.000001);
    }

    [TsukimiTest]
    public void ContactHistoryFindsEachLaterSampleBoundary()
    {
        _contactCount = 3; _contactNext = 3;
        _contactTimes[0] = 1f; _contactTimes[1] = 1.01f; _contactTimes[2] = 1.02f;
        Assert.IsTrue(Mathf.Abs((float)(NextContactSampleTime(1.005f, 2f) - 1.01f)) < 0.00001f);
        Assert.IsTrue(Mathf.Abs((float)(NextContactSampleTime(1.01f, 2f) - 1.02f)) < 0.00001f);
        Assert.IsTrue(Mathf.Abs((float)(NextContactSampleTime(1.02f, 1.025f) - 1.025f)) < 0.00001f);
    }

    [TsukimiTest]
    public void HandPowerCapLimitsClearOneHandAndPreservesNormalSlowMotion()
    {
        _contactCount = 2; _contactNext = 2;
        _contactTimes[0] = 1f; _contactTimes[1] = 1.2f;
        _contactHandsValid[0] = true; _contactHandsValid[1] = true;
        _contactLeftRotations[0] = Quaternion.identity; _contactLeftRotations[1] = Quaternion.identity;
        _contactRightRotations[0] = Quaternion.identity; _contactRightRotations[1] = Quaternion.identity;
        _contactLeftPositions[1] = Vector3.right * 0.2f;
        Assert.IsTrue(Mathf.Abs(ContactPowerCap(1.2f, Vector3.forward, 0.8f) - 0.4f) < 0.0001f);
        Assert.IsTrue(contactPowerCapReason == 1);
        _contactRightPositions[1] = Vector3.right * 0.2f;
        Assert.IsTrue(Mathf.Abs(ContactPowerCap(1.2f, Vector3.forward, 0.2f) - 1f) < 0.0001f);
        Assert.IsTrue(contactPowerCapReason == 0);
        _contactHandsValid[0] = false;
        Assert.IsTrue(Mathf.Abs(ContactPowerCap(1.2f, Vector3.forward, 0.8f) - 1f) < 0.0001f);
    }

    [TsukimiTest]
    public void HandPowerCapUsesStrictestPushWristAndSpikeCaps()
    {
        _contactCount = 2; _contactNext = 2;
        _contactTimes[0] = 1f; _contactTimes[1] = 1.2f;
        _contactHandsValid[0] = true; _contactHandsValid[1] = true;
        _contactLeftRotations[0] = Quaternion.identity; _contactLeftRotations[1] = Quaternion.identity;
        _contactRightRotations[0] = Quaternion.identity; _contactRightRotations[1] = Quaternion.identity;
        _contactRotations[0] = Quaternion.identity; _contactRotations[1] = Quaternion.identity;
        _contactLeftPositions[1] = Vector3.forward * 0.2f;
        _contactRightPositions[1] = Vector3.forward * 0.2f;
        Assert.IsTrue(Mathf.Abs(ContactPowerCap(1.2f, Vector3.forward, 0.8f) - 0.35f) < 0.0001f);
        _contactRotations[1] = new Quaternion(0f, 0.258819f, 0f, 0.965926f);
        Assert.IsTrue(Mathf.Abs(ContactPowerCap(1.2f, Vector3.forward, 0.8f) - 1f) < 0.0001f);
        _contactRotations[1] = Quaternion.identity;
        _contactLeftPositions[1] = Vector3.zero;
        _contactRightPositions[1] = Vector3.zero;
        _contactLeftRotations[1] = new Quaternion(0f, 0.258819f, 0f, 0.965926f);
        _contactRightRotations[1] = _contactLeftRotations[1];
        Assert.IsTrue(Mathf.Abs(ContactPowerCap(1.2f, Vector3.forward, 0.8f) - 0.3f) < 0.0001f);
        Assert.IsTrue(Mathf.Abs(ContactPowerCap(1.2f, Vector3.forward, 0.2f) - 1f) < 0.0001f);
        // The new curve gives 0.50 at 10 m/s and 0.75 at 20 m/s. The
        // existing 0.55 wrist threshold must still classify them differently.
        Assert.AreEqual(1f, ContactPowerCap(1.2f, Vector3.forward, 0.50f));
        Assert.AreEqual(0.3f, ContactPowerCap(1.2f, Vector3.forward, 0.75f));
        Assert.AreEqual(2, contactPowerCapReason);
        _contactLeftPositions[1] = Vector3.right * 6f;
        Assert.IsTrue(Mathf.Abs(ContactPowerCap(1.2f, Vector3.forward, 0.8f) - 0.2f) < 0.0001f);
    }

    [TsukimiTest]
    public void MissingReferencesRejectLockAndClearOldOffset()
    {
        body = null;
        _hasLockOffset = true;
        Assert.IsFalse(CaptureLock());
        Assert.IsFalse(_hasLockOffset);
    }

    [TsukimiTest]
    public void SavedLockOffsetSurvivesTheIdleToLockedConfigure()
    {
        _mode = LocalFree;
        gripState = BatGripConstants.GripIdle;
        Vector3 position = new Vector3(0.01f, -0.2f, 0.03f);
        Quaternion rotation = Quaternion.Euler(0f, 45f, 0f);
        SetLockOffset(position, rotation);
        Configure(LocalHeld, BatGripConstants.GripLocked, BatGripConstants.HandLeft,
            BatGripConstants.HandNone, BatGripConstants.ProxyA, BatGripConstants.ProxyB,
            BatGripConstants.ProxyA, BatGripConstants.ProxyNone, 1, null, false, false, false, null);
        Assert.IsTrue(_hasLockOffset);
        Assert.IsTrue(Vector3.Distance(lockPositionOffset, position) < 0.0001f);
        float dot = lockRotationOffset.x * rotation.x + lockRotationOffset.y * rotation.y +
            lockRotationOffset.z * rotation.z + lockRotationOffset.w * rotation.w;
        Assert.IsTrue(Mathf.Abs(dot) > 0.9999f);
    }

    [TsukimiTest]
    public void RemoteRegripCancelsReleaseTransition()
    {
        _mode = RemoteRelease;
        _transitioning = true;
        Configure(RemoteHeld, BatGripConstants.GripLowerHeld, BatGripConstants.HandLeft,
            BatGripConstants.HandNone, BatGripConstants.ProxyA, BatGripConstants.ProxyB,
            BatGripConstants.ProxyNone, BatGripConstants.ProxyNone, 8, null, false, false, false, null);
        Assert.AreEqual(RemoteHeld, _mode);
        Assert.IsFalse(_transitioning);
    }

    [TsukimiTest]
    public void LockOffsetIsDiscardedOnPromotionAndStop()
    {
        _mode = LocalHeld;
        gripState = BatGripConstants.GripLocked;
        _hasLockOffset = true;
        Configure(LocalHeld, BatGripConstants.GripLowerHeld, BatGripConstants.HandRight,
            BatGripConstants.HandNone, BatGripConstants.ProxyB, BatGripConstants.ProxyA,
            BatGripConstants.ProxyNone, BatGripConstants.ProxyB, 1, null, false, false, false, null);
        Assert.IsFalse(_hasLockOffset);
        _hasLockOffset = true;
        StopMotion();
        Assert.IsFalse(_hasLockOffset);
    }

    [TsukimiTest]
    public void RemoteReleaseInterpolatesOnlyAHandFollowingVisual()
    {
        Assert.IsTrue(NeedsRemoteRelease(RemoteHeld, true, 0.15f));
        Assert.IsFalse(NeedsRemoteRelease(RemoteHeld, false, 0.15f), "a Visual already on Body has nothing to return");
        Assert.IsFalse(NeedsRemoteRelease(RemoteHeld, true, 0f));
        Assert.IsFalse(NeedsRemoteRelease(LocalHeld, true, 0.15f));
    }

    [TsukimiTest]
    public void ReleaseTransitionWithoutReferencesEndsAtOnce()
    {
        body = null;
        _transitioning = true;
        _visualCorrected = true;
        Assert.IsTrue(StepReleaseTransition(0.016f));
        Assert.IsFalse(_transitioning);
        Assert.IsFalse(_visualCorrected);
    }

    [TsukimiTest]
    public void StopClearsVelocityAndGripPoseState()
    {
        _mode = LocalHeld;
        _dropVelocity = new Vector3(1f, 2f, 3f);
        _dropAngularVelocity = Vector3.one;
        _hasPreviousDrivenPose = true;
        _gripPoseRequest = GripPoseCapture;
        _publishedPoseRevision = 3;
        _remotePoseRevision = 3;
        _visualCorrected = true;
        StopMotion();
        Assert.AreEqual(Inactive, _mode);
        Assert.AreEqual(Vector3.zero, _dropVelocity);
        Assert.AreEqual(Vector3.zero, _dropAngularVelocity);
        Assert.IsFalse(_hasPreviousDrivenPose);
        Assert.AreEqual(GripPoseNone, _gripPoseRequest);
        Assert.AreEqual(-1, _publishedPoseRevision);
        Assert.AreEqual(-1, _remotePoseRevision);
        Assert.IsFalse(_visualCorrected);
    }

    [CallLimit("SetPositionAndRotation", 0)]
    [TsukimiTest]
    public void InactiveMotionFrameHasNoPoseUpdate()
    {
        _mode = Inactive;
        PostLateUpdate();
        Assert.AreEqual(Inactive, _mode);
    }

    private void ConfigureLocal(int mode, int state, int lower, int upper, int lowerProxy, int upperProxy, int revision)
    {
        Configure(mode, state, lower, upper, lowerProxy, upperProxy,
            BatGripConstants.ProxyNone, BatGripConstants.ProxyNone, revision, null, false, false, false, null);
    }

    [TsukimiTest]
    public void EveryLocalGripStateTakesAFreshPose()
    {
        ConfigureLocal(LocalFree, BatGripConstants.GripIdle, BatGripConstants.HandNone, BatGripConstants.HandNone,
            BatGripConstants.ProxyA, BatGripConstants.ProxyB, 0);
        Assert.AreEqual(GripPoseNone, _gripPoseRequest, "not held: nothing to capture");
        ConfigureLocal(LocalHeld, BatGripConstants.GripLowerHeld, BatGripConstants.HandLeft, BatGripConstants.HandNone,
            BatGripConstants.ProxyA, BatGripConstants.ProxyB, 1);
        Assert.AreEqual(GripPoseCapture, _gripPoseRequest, "pickup");
        _gripPoseRequest = GripPoseNone;
        ConfigureLocal(LocalHeld, BatGripConstants.GripLowerHeld, BatGripConstants.HandLeft, BatGripConstants.HandNone,
            BatGripConstants.ProxyA, BatGripConstants.ProxyB, 1);
        Assert.AreEqual(GripPoseNone, _gripPoseRequest, "an unchanged state keeps the sent pose");
        ConfigureLocal(LocalHeld, BatGripConstants.GripTwoHandHeld, BatGripConstants.HandLeft, BatGripConstants.HandRight,
            BatGripConstants.ProxyA, BatGripConstants.ProxyB, 2);
        Assert.AreEqual(GripPoseCapture, _gripPoseRequest, "one hand to two hands");
        _gripPoseRequest = GripPoseNone;
        ConfigureLocal(LocalHeld, BatGripConstants.GripLocked, BatGripConstants.HandLeft, BatGripConstants.HandRight,
            BatGripConstants.ProxyA, BatGripConstants.ProxyB, 3);
        Assert.AreEqual(GripPoseCapture, _gripPoseRequest, "FreeGrip to Lock");
        _gripPoseRequest = GripPoseNone;
        ConfigureLocal(LocalHeld, BatGripConstants.GripLowerHeld, BatGripConstants.HandRight, BatGripConstants.HandNone,
            BatGripConstants.ProxyB, BatGripConstants.ProxyA, 4);
        Assert.AreEqual(GripPoseCapture, _gripPoseRequest, "the Lower role moved to the other hand");
        ConfigureLocal(LocalFree, BatGripConstants.GripIdle, BatGripConstants.HandNone, BatGripConstants.HandNone,
            BatGripConstants.ProxyB, BatGripConstants.ProxyA, 5);
        Assert.AreEqual(GripPoseNone, _gripPoseRequest, "release drops a pending capture");
    }

    [TsukimiTest]
    public void PeriodicCheckNeverDowngradesAPendingCapture()
    {
        _mode = LocalHeld;
        RequestGripPoseCapture();
        RequestGripPoseCheck();
        Assert.AreEqual(GripPoseCapture, _gripPoseRequest);
        _gripPoseRequest = GripPoseNone;
        RequestGripPoseCheck();
        Assert.AreEqual(GripPoseCheck, _gripPoseRequest);
        _gripPoseRequest = GripPoseNone;
        _mode = RemoteHeld;
        RequestGripPoseCheck();
        RequestGripPoseCapture();
        Assert.AreEqual(GripPoseNone, _gripPoseRequest, "observers never capture");
    }

    [TsukimiTest]
    public void RemoteGripPoseIsUsedOnlyForItsRevisionAndWhenValid()
    {
        gripState = BatGripConstants.GripLowerHeld;
        stateRevision = 5;
        SetRemoteGripPose(5, new Vector3(0f, 0.1f, 0f), Quaternion.Euler(10f, 20f, 30f), Vector3.zero);
        Assert.IsTrue(RemoteGripPoseCurrent());
        stateRevision = 6;
        Assert.IsFalse(RemoteGripPoseCurrent(), "a state change waits for its own pose");
        SetRemoteGripPose(6, Vector3.zero, Quaternion.Euler(10f, 20f, 30f), Vector3.zero);
        Assert.IsTrue(RemoteGripPoseCurrent());
        gripState = BatGripConstants.GripIdle;
        Assert.IsFalse(RemoteGripPoseCurrent(), "not held");
        gripState = BatGripConstants.GripLowerHeld;
        Quaternion zero = Quaternion.identity;
        zero.w = 0f;
        SetRemoteGripPose(6, Vector3.zero, zero, Vector3.zero);
        Assert.IsFalse(RemoteGripPoseCurrent(), "a zero quaternion");
        SetRemoteGripPose(6, new Vector3(float.NaN, 0f, 0f), Quaternion.identity, Vector3.zero);
        Assert.IsFalse(RemoteGripPoseCurrent(), "a non-finite position");
        SetRemoteGripPose(6, Vector3.zero, Quaternion.identity, new Vector3(0f, float.PositiveInfinity, 0f));
        Assert.IsFalse(RemoteGripPoseCurrent(), "a non-finite upper position");
    }

    [TsukimiTest]
    public void OneHandAndLockedPoseFollowTheObservedBone()
    {
        // Owner: Body relative to its lower hand bone.
        Vector3 bone = new Vector3(0.3f, 1.2f, -0.4f);
        Quaternion boneRotation = Quaternion.Euler(10f, 30f, 20f);
        Vector3 bodyPosition = new Vector3(0.35f, 1.25f, -0.3f);
        Quaternion bodyRotation = Quaternion.Euler(80f, 45f, 5f);
        BatPose offset = BatPoseSolver.CaptureLock(bone, boneRotation, bodyPosition, bodyRotation);
        // Observer on the same bone pose: the owner's Body exactly.
        BatPose same = BatPoseSolver.ApplyLock(bone, boneRotation, offset.position, offset.rotation);
        Assert.IsTrue(Vector3.Distance(same.position, bodyPosition) < 0.001f);
        Assert.IsTrue(BatVisualCorrection.RotationAngleDegrees(same.rotation, bodyRotation) < 0.1f);
        // Observer on another bone pose (a swing, or another avatar): rigidly attached to it.
        Vector3 movedBone = new Vector3(-0.5f, 1.4f, 0.2f);
        Quaternion movedRotation = Quaternion.Euler(-40f, 120f, 10f);
        BatPose moved = BatPoseSolver.ApplyLock(movedBone, movedRotation, offset.position, offset.rotation);
        Assert.IsTrue(Mathf.Abs(Vector3.Distance(moved.position, movedBone) - Vector3.Distance(bodyPosition, bone)) < 0.001f);
        Assert.IsTrue(Vector3.Distance(BatPoseSolver.ToHandLocal(movedBone, movedRotation, moved.position), offset.position) < 0.001f);
    }

    private BatPose TestOwnerTwoHandPose(Vector3 lower, Quaternion lowerRotation, Vector3 upper,
        Vector3 anchor, Quaternion anchorRotation)
    {
        // The owner's inline FreeGrip geometry in SolveOwnerPose.
        BatPose pose = new BatPose();
        Quaternion baseRotation = lowerRotation * BatPoseSolver.InvertRotation(anchorRotation);
        pose.rotation = BatPoseSolver.AlignLocalYToAxis(baseRotation, upper - lower);
        pose.position = lower - pose.rotation * anchor;
        return pose;
    }

    [TsukimiTest]
    public void TwoHandRemotePoseRebuildsBothPickupsAndUsesTheOwnersGeometry()
    {
        minimumTwoHandSeparation = 0.04f;
        Vector3 anchor = new Vector3(0f, 0.1f, 0f);
        Quaternion anchorRotation = Quaternion.Euler(-90f, 0f, 0f);
        Vector3 lowerBone = new Vector3(0.1f, 1.1f, 0.2f);
        Quaternion lowerBoneRotation = Quaternion.Euler(5f, 60f, -20f);
        Vector3 upperBone = new Vector3(0.15f, 1.3f, 0.35f);
        Quaternion upperBoneRotation = Quaternion.Euler(-15f, 200f, 30f);
        Vector3 lowerPickup = lowerBone + new Vector3(0.02f, -0.03f, 0.04f);
        Quaternion lowerPickupRotation = Quaternion.Euler(20f, 70f, -10f);
        Vector3 upperPickup = upperBone + new Vector3(-0.03f, 0.01f, 0.02f);
        BatPose owner = TestOwnerTwoHandPose(lowerPickup, lowerPickupRotation, upperPickup, anchor, anchorRotation);

        BatPose lowerOffset = BatPoseSolver.CaptureLock(lowerBone, lowerBoneRotation, lowerPickup, lowerPickupRotation);
        gripState = BatGripConstants.GripTwoHandHeld;
        stateRevision = 4;
        SetRemoteGripPose(4, lowerOffset.position, lowerOffset.rotation,
            BatPoseSolver.ToHandLocal(upperBone, upperBoneRotation, upperPickup));
        Assert.IsTrue(RemoteGripPoseCurrent());
        BatPose remote = RemoteTwoHandPose(lowerBone, lowerBoneRotation, upperBone, upperBoneRotation, anchor, anchorRotation);
        Assert.IsTrue(Vector3.Distance(remote.position, owner.position) < 0.001f);
        Assert.IsTrue(BatVisualCorrection.RotationAngleDegrees(remote.rotation, owner.rotation) < 0.1f);

        // Both observed hands moved: the Bat axis still runs from the rebuilt Lower to Upper Pickup.
        Vector3 movedLower = lowerBone + new Vector3(0.4f, -0.2f, 0.1f);
        Vector3 movedUpper = movedLower + new Vector3(0.3f, 0.1f, -0.25f);
        BatPose moved = RemoteTwoHandPose(movedLower, lowerBoneRotation, movedUpper, upperBoneRotation, anchor, anchorRotation);
        Vector3 rebuiltLower = BatPoseSolver.FromHandLocal(movedLower, lowerBoneRotation, lowerOffset.position);
        Vector3 rebuiltUpper = BatPoseSolver.FromHandLocal(movedUpper, upperBoneRotation, _remoteUpperPosition);
        Assert.IsTrue(Vector3.Dot(moved.rotation * Vector3.up, (rebuiltUpper - rebuiltLower).normalized) > 0.999f);
        Assert.IsTrue(Vector3.Distance(moved.position + moved.rotation * anchor, rebuiltLower) < 0.001f);
    }

    [TsukimiTest]
    public void TwoHandRemotePoseFallsBackToTheOneHandPoseWhenHandsMeet()
    {
        minimumTwoHandSeparation = 0.04f;
        Vector3 anchor = new Vector3(0f, 0.1f, 0f);
        Quaternion anchorRotation = Quaternion.Euler(-90f, 0f, 0f);
        Vector3 bone = new Vector3(0.1f, 1.1f, 0.2f);
        Quaternion boneRotation = Quaternion.Euler(5f, 60f, -20f);
        gripState = BatGripConstants.GripTwoHandHeld;
        stateRevision = 1;
        SetRemoteGripPose(1, Vector3.zero, Quaternion.identity, new Vector3(0.01f, 0f, 0f));
        BatPose remote = RemoteTwoHandPose(bone, boneRotation, bone, boneRotation, anchor, anchorRotation);
        BatPose oneHand = BatPoseSolver.Lower(bone, boneRotation, anchor, anchorRotation);
        Assert.IsTrue(Vector3.Distance(remote.position, oneHand.position) < 0.001f);
        Assert.IsTrue(BatVisualCorrection.RotationAngleDegrees(remote.rotation, oneHand.rotation) < 0.1f);
    }

    [TsukimiTest]
    public void SentGripPoseIsResentOnlyAfterItDrifts()
    {
        gripPoseResyncDistance = 0.03f;
        gripPoseResyncAngle = 10f;
        _publishedLowerPosition = new Vector3(0f, 0.1f, 0f);
        _publishedLowerRotation = Quaternion.Euler(0f, 0f, 0f);
        _publishedUpperPosition = new Vector3(0f, 0.3f, 0f);
        Assert.IsFalse(GripPoseDrifted(new Vector3(0.02f, 0.1f, 0f), Quaternion.Euler(5f, 0f, 0f), new Vector3(0f, 0.32f, 0f)));
        Assert.IsTrue(GripPoseDrifted(new Vector3(0.04f, 0.1f, 0f), Quaternion.identity, _publishedUpperPosition));
        Assert.IsTrue(GripPoseDrifted(_publishedLowerPosition, Quaternion.Euler(0f, 15f, 0f), _publishedUpperPosition));
        Assert.IsTrue(GripPoseDrifted(_publishedLowerPosition, Quaternion.identity, new Vector3(0f, 0.3f, 0.05f)));
    }

    [TsukimiTest]
    public void AnEndedContactListenerIsRemovedAndDoesNotAccumulate()
    {
        VRC.Udon.UdonBehaviour self = (VRC.Udon.UdonBehaviour)GetComponent(typeof(VRC.Udon.UdonBehaviour));
        for (int i = 0; i < 3; i++)
        {
            RegisterContactListener(self, true);
            Assert.AreEqual(1, ContactListenerCount(), "registering again keeps one entry");
            UnregisterContactListener(self);
            Assert.AreEqual(0, ContactListenerCount(), "a LocalRig that ended leaves nothing behind");
        }
        UnregisterContactListener(self);
        Assert.AreEqual(0, ContactListenerCount());
    }

    // Three samples 10 ms apart; hand distances in metres (-1 = not a two-hand free pose).
    private void SetGripHistory(float d0, float d1, float d2)
    {
        _contactCount = 3; _contactNext = 3;
        _contactTimes[0] = 1f; _contactTimes[1] = 1.01f; _contactTimes[2] = 1.02f;
        _contactHandDistances[0] = d0; _contactHandDistances[1] = d1; _contactHandDistances[2] = d2;
        batLength = 1f;
        _poseLowerGripY = 0.1f;
    }

    [TsukimiTest]
    public void UpperGripFractionAddsLowerGripOffsetAndUsesContactTime()
    {
        SetGripHistory(0.40f, 0.50f, 0.60f);
        // lower grip 0.10 + interpolated 0.45 m at t=1.005.
        Assert.IsTrue(Mathf.Abs(ContactUpperGripFraction(1.005f) - 0.55f) < 0.0001f);
        Assert.IsTrue(Mathf.Abs(ContactUpperGripFraction(1.01f) - 0.60f) < 0.0001f);
        // Extrapolated tail keeps the latest recorded grip.
        Assert.IsTrue(Mathf.Abs(ContactUpperGripFraction(1.03f) - 0.70f) < 0.0001f);
        Assert.IsTrue(float.IsNaN(ContactUpperGripFraction(0.99f)), "before the history");
        batLength = 2f;
        Assert.IsTrue(Mathf.Abs(ContactUpperGripFraction(1.02f) - 0.35f) < 0.0001f, "fraction of Bat length");
    }

    [TsukimiTest]
    public void UpperGripFractionIsUnavailableForLockOrOneHandSamples()
    {
        SetGripHistory(0.55f, -1f, 0.55f);
        Assert.IsTrue(float.IsNaN(ContactUpperGripFraction(1.005f)));
        Assert.IsTrue(float.IsNaN(ContactUpperGripFraction(1.015f)));
        // A grip change after the contact time does not leak back into it.
        SetGripHistory(0.55f, 0.55f, -1f);
        Assert.IsTrue(Mathf.Abs(ContactUpperGripFraction(1.005f) - 0.65f) < 0.0001f);
        Assert.IsTrue(float.IsNaN(ContactUpperGripFraction(1.02f)));
        ResetContactHistory();
        Assert.IsTrue(float.IsNaN(ContactUpperGripFraction(1.005f)), "reset history has no grip");
    }

    [TsukimiTest]
    public void HomingAndBuntSettingsValidateAndRestoreDefaults()
    {
        Assert.IsFalse(buntEnabled, "no perk: no Bunt");
        Assert.IsFalse(homingEnabled, "no perk: no Homing");
        Assert.AreEqual(0f, homingRate);
        Assert.AreEqual(0f, EffectiveHomingRate());
        Assert.AreEqual(30f, timingYawDegrees);
        Assert.AreEqual(30f, NormalSwingEarlyYaw());
        Assert.AreEqual(30f, NormalSwingLateYaw());
        CaptureBattingDefaults();
        Assert.IsFalse(SetHoming(true, 1.1f));
        Assert.IsFalse(SetHoming(true, float.NaN));
        Assert.AreEqual(0f, homingRate);
        Assert.IsTrue(SetHoming(true, 0.75f));
        Assert.AreEqual(0.75f, EffectiveHomingRate());
        Assert.IsTrue(SetHoming(false, 0.25f));
        Assert.AreEqual(0f, EffectiveHomingRate(), "disabled Homing applies no correction");
        SetBuntEnabled(true);
        Assert.IsTrue(buntEnabled, "a perk turns Bunt on");
        ResetBattingSettings();
        Assert.IsFalse(buntEnabled);
        Assert.IsFalse(homingEnabled);
        Assert.AreEqual(0f, homingRate);
    }

    [TsukimiTest]
    public void BattingPerkSettersRejectInvalidValuesAndResetRestoresThem()
    {
        Assert.IsFalse(SetBattedBallSpeed(float.NaN, 0f));
        Assert.IsFalse(SetBattedBallSpeed(-1f, 0f));
        Assert.IsFalse(SetSpeedQualityGamma(0f));
        Assert.IsFalse(SetSpeedQualityGamma(float.PositiveInfinity));
        Assert.IsFalse(SetContactWidthOffset(1f));
        Assert.IsFalse(SetTimingTolerance(91f, 30f));
        Assert.IsFalse(SetTimingWindow(-0.001f));
        Assert.IsFalse(SetTimingWindow(0.051f));
        Assert.IsFalse(SetTimingWindow(float.NaN));
        Assert.AreEqual(0f, timingWindowSeconds, "no window by default, and a rejected value changes nothing");
        Assert.AreEqual(0f, battedSpeedBonusTopKmh, "a rejected value changes nothing");
        Assert.AreEqual(1f, speedQualityGamma);
        Assert.IsTrue(SetBattedBallSpeed(200f, 0f));
        Assert.IsTrue(SetSpeedQualityGamma(0.7f));
        Assert.IsTrue(SetContactWidthOffset(-0.02f));
        Assert.IsTrue(SetTimingTolerance(60f, 45f));
        Assert.AreEqual(60f, NormalSwingEarlyYaw());
        Assert.AreEqual(45f, NormalSwingLateYaw());
        Assert.IsTrue(SetTimingWindow(0.03f));
        Assert.AreEqual(0.03f, timingWindowSeconds);
        Assert.AreEqual(15f, timingSquareYawDegrees);
        ResetBattingSettings();
        Assert.AreEqual(0f, timingWindowSeconds);
        Assert.AreEqual(0f, battedSpeedBonusTopKmh);
        Assert.AreEqual(1f, speedQualityGamma);
        Assert.AreEqual(0f, contactWidthOffset);
        Assert.AreEqual(timingYawDegrees, NormalSwingEarlyYaw(), "0: the symmetric yaw");
        Assert.AreEqual(timingYawDegrees, NormalSwingLateYaw());
    }
}
