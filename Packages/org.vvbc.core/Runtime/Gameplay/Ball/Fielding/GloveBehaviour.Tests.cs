using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

public partial class GloveBehaviour
{
    [TsukimiTest]
    public void ScaleStepsStayOnTheGridAndInsideTheLimits()
    {
        Assert.IsTrue(Mathf.Abs(FieldingMath.StepScale(1f, 1, 0.05f, 0.8f, 1.2f) - 1.05f) < 0.0001f);
        Assert.IsTrue(Mathf.Abs(FieldingMath.StepScale(1.0249f, 1, 0.05f, 0.8f, 1.2f) - 1.05f) < 0.0001f, "snaps to the grid");
        Assert.IsTrue(Mathf.Abs(FieldingMath.StepScale(1.2f, 1, 0.05f, 0.8f, 1.2f) - 1.2f) < 0.0001f, "upper limit");
        Assert.IsTrue(Mathf.Abs(FieldingMath.StepScale(0.8f, -1, 0.05f, 0.8f, 1.2f) - 0.8f) < 0.0001f, "lower limit");
    }

    [TsukimiTest]
    public void FittingLimitsRejectFarOffsetsAndOutOfRangeScale()
    {
        Assert.IsTrue(FieldingMath.FittingValid(new Vector3(0.3f, 0f, 0f), 1f, 0.3f, 0.8f, 1.2f));
        Assert.IsFalse(FieldingMath.FittingValid(new Vector3(0.2f, 0.2f, 0.2f), 1f, 0.3f, 0.8f, 1.2f), "0.35 m");
        Assert.IsFalse(FieldingMath.FittingValid(Vector3.zero, 1.25f, 0.3f, 0.8f, 1.2f));
        Assert.IsFalse(FieldingMath.FittingValid(Vector3.zero, 0.75f, 0.3f, 0.8f, 1.2f));
        Assert.IsFalse(FieldingMath.FittingValid(new Vector3(float.NaN, 0f, 0f), 1f, 0.3f, 0.8f, 1.2f));
    }

    [TsukimiTest]
    public void InvalidBonePosesAreRejected()
    {
        Assert.IsFalse(FieldingMath.ValidPose(Vector3.zero, Quaternion.identity), "missing bone");
        Assert.IsFalse(FieldingMath.ValidPose(Vector3.one, new Quaternion(0f, 0f, 0f, 0f)), "zero rotation");
        Assert.IsFalse(FieldingMath.ValidPose(new Vector3(float.PositiveInfinity, 1f, 1f), Quaternion.identity));
        Assert.IsTrue(FieldingMath.ValidPose(new Vector3(0f, 1.2f, 0.3f), Quaternion.Euler(10f, 20f, 30f)));
    }

    [TsukimiTest]
    public void SaveCommitsTheDraftAndSendsIt()
    {
        _listener = null; // the menu row is tested on its own (GloveLockerBehaviour)
        Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        Start();
        Assert.IsFalse(equipped);
        Assert.IsTrue(_BeginCalibration());
        Assert.IsTrue(equipped, "adjusting wears the glove");
        StepDraftScale(1);
        Assert.AreEqual(1f, gloveScale, "the synced scale waits for Save");
        Assert.IsTrue(CommitDraft());
        Assert.IsFalse(IsCalibrating());
        Assert.IsTrue(Mathf.Abs(gloveScale - 1.05f) < 0.0001f);
        Mimic.Deliver();
        Mimic.Become(other);
        Assert.IsTrue(equipped);
        Assert.IsTrue(Mathf.Abs(gloveScale - 1.05f) < 0.0001f, "remote clients receive the fitting");
    }

    [TsukimiTest]
    public void CancelRestoresTheCommittedFitting()
    {
        _listener = null; // the menu row is tested on its own (GloveLockerBehaviour)
        Mimic.Join();
        Start();
        _BeginCalibration();
        StepDraftScale(1);
        StepDraftScale(1);
        SetDraftThrowHand(HandLeft);
        Assert.IsTrue(Mathf.Abs(DraftScale() - 1.1f) < 0.0001f);
        _CancelCalibration();
        Assert.IsFalse(IsCalibrating());
        Assert.AreEqual(1f, DraftScale());
        Assert.AreEqual(HandRight, DraftThrowHand());
        Assert.AreEqual(HandRight, throwHand);
    }

    [TsukimiTest]
    public void ADraftCountsAsChangedOnlyWhenItDiffersFromTheFitting()
    {
        _listener = null; // the menu row is tested on its own (GloveLockerBehaviour)
        Mimic.Join();
        Start();
        Assert.IsFalse(DraftChanged(), "not adjusting");
        _BeginCalibration();
        Assert.IsFalse(DraftChanged(), "the draft starts as the fitting");
        StepDraftScale(1);
        Assert.IsTrue(DraftChanged());
        StepDraftScale(-1);
        Assert.IsFalse(DraftChanged(), "back to the saved size");
        SetDraftThrowHand(HandLeft);
        Assert.IsTrue(DraftChanged());
        Assert.IsTrue(CommitDraft());
        Assert.IsFalse(DraftChanged(), "saved");
        Assert.IsFalse(CommitDraft(), "a second save of the same adjustment finds nothing");
    }

    [TsukimiTest]
    public void SaveIsRefusedOutsideTheLimits()
    {
        Mimic.Join();
        Start();
        _BeginCalibration();
        _activePosition = new Vector3(0.31f, 0f, 0f);
        Assert.IsFalse(DraftValid());
        Assert.IsFalse(_ConfirmCalibration());
        Assert.IsFalse(CommitDraft());
        Assert.IsTrue(IsCalibrating(), "still adjusting");
        Assert.AreEqual(Vector3.zero, offsetPosition, "nothing committed");
    }

    [TsukimiTest]
    public void SwitchingTheThrowingHandStartsFromTheDefaults()
    {
        _listener = null; // the menu row is tested on its own (GloveLockerBehaviour)
        Mimic.Join();
        defaultOffsetPosition = new Vector3(0f, 0.02f, 0.05f);
        Start();
        _BeginCalibration();
        _activePosition = new Vector3(0.1f, 0f, 0f);
        SetDraftThrowHand(HandLeft);
        Assert.AreEqual(HandLeft, DraftThrowHand());
        Assert.AreEqual(new Vector3(0f, 0.02f, 0.05f), _activePosition);
    }

    [TsukimiTest]
    public void RestoredFittingIsAppliedOnlyWithinTheLimits()
    {
        Mimic.Join();
        Start();
        Assert.IsTrue(RestoreFitting(HandLeft, new Vector3(0.1f, 0f, 0.05f), Quaternion.Euler(0f, 90f, 0f), 0.9f));
        Assert.AreEqual(HandLeft, throwHand);
        Assert.IsTrue(Mathf.Abs(gloveScale - 0.9f) < 0.0001f);
        Assert.IsFalse(RestoreFitting(HandRight, new Vector3(0.4f, 0f, 0f), Quaternion.identity, 1f), "too far");
        Assert.IsFalse(RestoreFitting(3, Vector3.zero, Quaternion.identity, 1f), "no such hand");
        Assert.AreEqual(HandLeft, throwHand, "an invalid store changes nothing");
    }

    [TsukimiTest]
    public void ALateJoinerKeepsTheReceivedFittingWhenItStarts()
    {
        Mimic.Join();
        Start();
        RestoreFitting(HandLeft, new Vector3(0.05f, 0f, 0f), Quaternion.identity, 1.1f);
        Mimic.Deliver();
        VRCPlayerApi late = Mimic.Join();
        Mimic.Become(late);
        Start();
        Assert.AreEqual(HandLeft, throwHand);
        Assert.IsTrue(Mathf.Abs(gloveScale - 1.1f) < 0.0001f);
    }

    [TsukimiTest]
    public void OnlyTheOwnerChangesTheGlove()
    {
        Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        Mimic.Become(other);
        Start();
        SetEquipped(true);
        Assert.IsFalse(equipped);
        Assert.IsFalse(_BeginCalibration());
    }

    [TsukimiTest]
    public void AGloveHoldingTheBallCannotBeRemovedOrAdjusted()
    {
        Mimic.Join();
        Start();
        SetEquipped(true);
        HoldBall(transform, BallInSocket, Vector3.zero);
        Assert.IsTrue(HoldsBall());
        SetEquipped(false);
        Assert.IsTrue(equipped);
        Assert.IsFalse(_BeginCalibration());
        _ReleaseBall();
        Assert.IsFalse(HoldsBall());
        SetEquipped(false);
        Assert.IsFalse(equipped);
    }

    [TsukimiTest]
    public void TheCatchTriggerIsOffOnlyWhileTheBallIsInTheGlove()
    {
        Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        Start();
        Assert.IsFalse(CatchTriggerEnabled(), "not worn");
        SetEquipped(true);
        Assert.IsTrue(CatchTriggerEnabled(), "worn, free ball");
        HoldBall(transform, BallInSocket, Vector3.zero);
        Assert.IsFalse(CatchTriggerEnabled(), "caught: the ball is inside the trigger");
        _ReleaseBall();
        Assert.IsTrue(CatchTriggerEnabled(), "taken into the hand, released or reset");
        HoldBall(transform, BallInSocket, Vector3.zero);
        HoldBall(null, BallInSocket, Vector3.zero);
        Assert.IsTrue(CatchTriggerEnabled(), "no ball bound");
        Mimic.Deliver();
        Mimic.Become(other);
        Start();
        Assert.IsTrue(equipped);
        HoldBall(transform, BallInRemoteHand, Vector3.zero);
        Assert.IsFalse(CatchTriggerEnabled(), "never on another player's glove");
        _ReleaseBall();
        Assert.IsFalse(CatchTriggerEnabled(), "never on another player's glove");
    }

    [TsukimiTest]
    public void TheCatchVolumeIsShownOnlyToTheOwnerWhenEnabled()
    {
        Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        Start();
        SetEquipped(true);
        Assert.IsFalse(showCatchVolume, "off by default");
        Assert.IsFalse(CatchVolumeVisible());
        SetCatchVolumeVisible(true);
        Assert.IsTrue(CatchVolumeVisible(), "worn by the owner");
        SetEquipped(false);
        Assert.IsFalse(CatchVolumeVisible(), "not while the glove is off");
        Assert.IsTrue(_BeginCalibration());
        Assert.IsTrue(CatchVolumeVisible(), "shown while calibrating");
        Mimic.Deliver();
        Mimic.Become(other);
        Start();
        showCatchVolume = true;
        Assert.IsTrue(equipped, "the glove is worn as far as this client knows");
        Assert.IsFalse(CatchVolumeVisible(), "never for another player's glove");
    }

    [TsukimiTest]
    public void TheCatchVolumeDisplayDoesNotChangeCatching()
    {
        Mimic.Join();
        Start();
        SetEquipped(true);
        catchReady = true;
        catchRadius = 0.12f;
        catchCenter = new Vector3(1f, 2f, 3f);
        SetCatchVolumeVisible(true);
        SetCatchVolumeVisible(false);
        Assert.IsTrue(catchReady);
        Assert.AreEqual(0.12f, catchRadius);
        Assert.AreEqual(new Vector3(1f, 2f, 3f), catchCenter);
    }

    [TsukimiTest]
    public void TheCatchVolumeMeshMatchesTheTriggerCapsule()
    {
        // Unity's capsule mesh: 1 wide, 2 long along its Y.
        Assert.IsTrue((CatchVolumeLocalScale(0.12f, 0.48f) - new Vector3(0.24f, 0.24f, 0.24f)).sqrMagnitude < 0.00000001f);
        Assert.IsTrue((CatchVolumeLocalScale(0.18f, 0.72f) - new Vector3(0.36f, 0.36f, 0.36f)).sqrMagnitude < 0.00000001f, "perk x1.5");
        Assert.IsTrue((CatchVolumeLocalScale(0.12f, 0.1f) - new Vector3(0.24f, 0.12f, 0.24f)).sqrMagnitude < 0.00000001f, "shorter than a sphere: a sphere");
    }

    // The capsule's base follows the controller, its axis the glove (Mount's local X); half axis
    // 0.12 m for the 0.12 m x 0.48 m capsule.
    [TsukimiTest]
    public void TheCatchCapsuleStartsAtTheControllerAndPointsAlongTheGlove()
    {
        _catchHalfLength = 0.12f;
        catchBaseOffset = Vector3.zero;
        Vector3 controller = new Vector3(0f, 1f, 0f);
        PlaceCatch(controller, Quaternion.identity, Quaternion.identity);
        Vector3 half = new Vector3(0.12f, 0f, 0f);
        Assert.IsTrue((catchHalfAxis - half).sqrMagnitude < 0.00000001f);
        Assert.IsTrue((catchCenter - (controller + half)).sqrMagnitude < 0.00000001f);
        // The glove turned 90 degrees about Y: its X (fingertips) points to world -Z, and the
        // controller rotation does not change the axis.
        PlaceCatch(controller, Quaternion.Euler(0f, 0f, 45f), Quaternion.Euler(0f, 90f, 0f));
        Assert.IsTrue((catchHalfAxis - new Vector3(0f, 0f, -0.12f)).sqrMagnitude < 0.00000001f);
        Assert.IsTrue((catchCenter - (controller + new Vector3(0f, 0f, -0.12f))).sqrMagnitude < 0.00000001f);
        // The glove pointing down (a grounder): the capsule reaches 0.36 m below the controller.
        PlaceCatch(controller, Quaternion.identity, Quaternion.Euler(0f, 0f, -90f));
        Assert.IsTrue((catchCenter + catchHalfAxis - (controller + new Vector3(0f, -0.24f, 0f))).sqrMagnitude < 0.00000001f);
        // The base offset is in the tracking frame, not the glove's.
        catchBaseOffset = new Vector3(0f, 0f, 0.05f);
        PlaceCatch(controller, Quaternion.Euler(0f, 90f, 0f), Quaternion.identity);
        Assert.IsTrue((catchCenter - (controller + new Vector3(0.05f, 0f, 0f) + half)).sqrMagnitude < 0.00000001f);
    }

    [CostLimit(steps: 49, externs: 3)]
    [TsukimiTest]
    public void AnIdleGloveReturnsImmediately()
    {
        PostLateUpdate();
    }
    // The tag sensor is a separate region: usable only with the ball in this glove and a valid
    // hand pose, and the catch trigger stays off then as before.
    [TsukimiTest]
    public void TheTagSensorWorksOnlyWithTheBallInTheGlove()
    {
        tagSensor = null;
        equipped = true;
        _ballMode = BallInSocket;
        _mountValid = true;
        Assert.IsFalse(TagSensorReady(), "no sensor assigned");
        Assert.AreEqual(0f, TagSensorRadius());
        tagSensor = transform;
        tagSensorRadius = 0.1f;
        Assert.IsTrue(TagSensorReady());
        _activeScale = 1.2f;
        Assert.AreEqual(0.1f, TagSensorRadius(), "the glove scale does not change it");
        Assert.IsFalse(CatchTriggerEnabled(), "catching stays off while the ball is in the glove");
        _mountValid = false;
        Assert.IsFalse(TagSensorReady(), "the hand pose is not valid");
        _mountValid = true;
        _ballMode = BallInRemoteHand;
        Assert.IsFalse(TagSensorReady(), "the ball is in the hand: the ball's region is used instead");
        _ballMode = BallNone;
        Assert.IsFalse(TagSensorReady());
        _ballMode = BallInSocket;
        equipped = false;
        Assert.IsFalse(TagSensorReady(), "not worn");
    }

    // ---- Automatic equipment (match roster) ----

    [TsukimiTest]
    public void AutomaticEquipmentOverridesTheManualPaths()
    {
        Mimic.Join();
        Start();
        SetAutomaticEquipment(true, true, false, AutoReasonDefense, NoRole);
        Assert.IsTrue(equipped, "a fielder of the defense wears it");
        Assert.IsTrue(IsAutomaticEquipment());
        SetEquipped(false);
        Assert.IsTrue(equipped, "the locker cannot take it off during a match");
        Assert.IsFalse(_BeginCalibration(), "no adjusting while the ball is live");
        SetAutomaticEquipment(true, false, false, AutoReasonOffense, NoRole);
        Assert.IsFalse(equipped, "the offense goes without");
        SetEquipped(true);
        Assert.IsFalse(equipped, "and cannot put it on");
        Assert.IsFalse(_BeginCalibration());
        SetAutomaticEquipment(false, false, true, AutoReasonNone, NoRole);
        Assert.IsFalse(IsAutomaticEquipment());
        Assert.IsFalse(equipped, "the glove is left as it was");
        SetEquipped(true);
        Assert.IsTrue(equipped, "manual equipping is back after the match");
    }

    [TsukimiTest]
    public void UnequippingWaitsForTheBallToLeaveTheGlove()
    {
        Mimic.Join();
        Start();
        SetAutomaticEquipment(true, true, false, AutoReasonDefense, NoRole);
        HoldBall(transform, BallInSocket, Vector3.zero);
        SetAutomaticEquipment(true, false, false, AutoReasonOffense, NoRole);   // sides changed
        Assert.IsTrue(equipped, "never taken off with the ball inside");
        Assert.IsTrue(IsAutomaticPending());
        Assert.IsTrue(HoldsBall(), "the ball is not dropped");
        _ReleaseBall();
        Assert.IsFalse(equipped, "taken off once the ball left");
        Assert.IsFalse(IsAutomaticPending());
    }

    [TsukimiTest]
    public void CalibrationIsForAFielderWhileDeadAndKeepsTheFitting()
    {
        Mimic.Join();
        Start();
        Vector3 fitted = offsetPosition;
        float scale = gloveScale;
        SetAutomaticEquipment(true, true, true, AutoReasonDefense, NoRole);    // dead ball, fielder
        Assert.IsTrue(_BeginCalibration());
        SetAutomaticEquipment(true, false, false, AutoReasonOffense, NoRole);  // sides changed meanwhile
        Assert.IsFalse(IsCalibrating(), "an adjustment no longer allowed is cancelled");
        Assert.IsFalse(equipped, "then the new state applies");
        Assert.AreEqual(fitted, offsetPosition, "the saved fitting is untouched");
        Assert.AreEqual(scale, gloveScale);
    }
}
