using Tsukimi;
using UnityEngine;

public partial class UmpirePitchReporterBehaviour
{
    private bool SampleSwing(double time, float yaw, float x)
    {
        float radians = yaw * Mathf.Deg2Rad;
        Vector3 axis = new Vector3(Mathf.Cos(radians), 0f, Mathf.Sin(radians));
        return _stroke.Observe(time, new Vector3(x, 1f, 0.2159f), axis, 0.2159f + 0.68f * axis.z,
            0.855f, new Vector2(0.4275f, 0.855f), 0.4318f, 0.4318f);
    }

    private bool SampleUpright(double time)
    {
        return _stroke.Observe(time, new Vector3(-0.54f, 1f, 0.2159f), new Vector3(0.2f, 0.98f, 0f), 0.2159f,
            0.855f, new Vector2(0.4275f, 0.855f), 0.4318f, 0.4318f);
    }

    [TsukimiTest]
    public void SwingAtThirtyFpsAndRearmForDrySwing()
    {
        Assert.IsFalse(SampleSwing(1, -75f, -0.54f));
        Assert.IsFalse(SampleSwing(1.033, -40f, -0.54f));
        Assert.IsFalse(SampleSwing(1.066, 0f, -0.54f));
        Assert.AreEqual(SwingRules.Direct, _stroke.pass);
        Assert.IsFalse(SampleSwing(1.099, 50f, -0.54f));
        Assert.IsTrue(SampleSwing(1.132, 73f, -0.54f), "the next observation past the deep pose completes it");
        Assert.IsFalse(SampleSwing(1.165, 108f, -0.54f));
        Assert.IsFalse(SampleSwing(1.198, 115f, -0.54f));
        Assert.AreEqual(1, _stroke.serial);
        SampleSwing(1.25, 10f, -0.54f);
        SampleSwing(1.30, -60f, -0.54f);
        SampleSwing(1.40, 75f, -0.54f);
        Assert.IsTrue(SampleSwing(1.50, 115f, -0.54f));
        Assert.AreEqual(2, _stroke.serial);
    }

    [TsukimiTest]
    public void TenFpsPassNeedsIndependentFollowThrough()
    {
        SampleSwing(0, -60f, -0.54f);
        Assert.IsFalse(SampleSwing(0.1, 75f, -0.54f));
        Assert.AreEqual(SwingRules.Bracket, _stroke.pass);
        Assert.AreEqual(SwingStroke.Deep, _stroke.phase);
        Assert.IsTrue(SampleSwing(0.2, 115f, -0.54f));
        Assert.AreEqual(SwingStroke.Through, _stroke.reason);
    }

    [TsukimiTest]
    public void CheckedAndFrozenPosesCannotBecomeStrikes()
    {
        SampleSwing(0, -60f, -0.54f);
        SampleSwing(0.1, 75f, -0.54f);
        // One observation turned back is held; a later one, 30 ms or more after it and still back, checks the attempt.
        Assert.IsFalse(SampleSwing(0.2, 60f, -0.54f));
        Assert.AreEqual(SwingStroke.Normal, _stroke.reason);
        Assert.AreEqual(SwingStroke.Deep, _stroke.phase);
        Assert.IsFalse(SampleSwing(0.25, 58f, -0.54f));
        Assert.AreEqual(SwingStroke.Check, _stroke.reason);
        Assert.IsFalse(SampleSwing(0.3, 95f, -0.54f));
        SampleSwing(0.4, -50f, -0.54f);
        SampleSwing(0.5, 70f, -0.54f);
        Assert.IsFalse(SampleSwing(0.6, 70f, -0.54f));
        Assert.IsFalse(SampleSwing(0.7, 70f, -0.54f));
        Assert.IsFalse(SampleSwing(0.8, 70f, -0.54f));
        Assert.IsFalse(SampleSwing(0.9, 80f, -0.54f));
        Assert.AreEqual(SwingStroke.Inconclusive, _stroke.reason);
        Assert.AreEqual(0, _stroke.serial);
    }

    // At 20 fps: one observation turned back 17° from the peak is held, and the stroke goes on when the next
    // one, 50 ms later, is back past the peak (device logs 2026-12-20: the solved axis shook for one frame).
    [TsukimiTest]
    public void OneObservationTurnedBackIsHeld()
    {
        SampleSwing(0, -60f, -0.54f);
        SampleSwing(0.05, 0f, -0.54f);
        SampleSwing(0.1, 30f, -0.54f);
        Assert.IsFalse(SampleSwing(0.15, 13f, -0.54f));
        Assert.AreEqual(SwingStroke.Normal, _stroke.reason);
        Assert.AreEqual(SwingStroke.Started, _stroke.phase);
        Assert.IsFalse(SampleSwing(0.2, 50f, -0.54f));
        Assert.AreEqual(SwingStroke.Deep, _stroke.phase);
    }

    // The same stroke with the hands `back` metres farther from the pitcher than in SampleSwing.
    private bool SampleSwingFrom(double time, float yaw, float back)
    {
        float radians = yaw * Mathf.Deg2Rad;
        Vector3 axis = new Vector3(Mathf.Cos(radians), 0f, Mathf.Sin(radians));
        float z = 0.2159f - back;
        return _stroke.Observe(time, new Vector3(-0.54f, 1f, z), axis, z + 0.68f * axis.z,
            0.855f, new Vector2(0.4275f, 0.855f), 0.4318f, 0.4318f);
    }

    // D needs the sweet spot in front of the plate's rear tip: a bat turned in the stance passes 45° too
    // (device logs 2026-12-27 and 12-29). The attempt goes on and is deep once it gets there.
    [TsukimiTest]
    public void DeepPoseNeedsTheBatNearThePlate()
    {
        SampleSwingFrom(0, -60f, 1.1f);
        SampleSwingFrom(0.03, 0f, 1.1f);
        SampleSwingFrom(0.06, 50f, 1.1f);
        Assert.AreEqual(SwingStroke.Started, _stroke.phase, "sweet spot 0.36 m behind the rear tip");
        SampleSwingFrom(0.09, 55f, 0.8f);
        Assert.AreEqual(SwingStroke.Started, _stroke.phase, "0.03 m behind it");
        SampleSwingFrom(0.12, 58f, 0.75f);
        Assert.AreEqual(SwingStroke.Deep, _stroke.phase, "0.04 m in front of it");
        Assert.AreEqual(0.12, _stroke.deepAt);
    }

    // A steep pose has no yaw: before D the first one is held, and the stroke goes on from the last measured pose.
    [TsukimiTest]
    public void OneSteepObservationIsHeld()
    {
        SampleSwing(0, -60f, -0.54f);
        Assert.IsFalse(SampleUpright(0.05));
        Assert.AreEqual(SwingStroke.Normal, _stroke.reason);
        Assert.AreEqual(SwingStroke.Ready, _stroke.phase);
        SampleSwing(0.1, 10f, -0.54f);
        Assert.AreEqual(SwingStroke.Started, _stroke.phase);
        Assert.IsFalse(SampleUpright(0.15));
        Assert.AreEqual(SwingStroke.Started, _stroke.phase);
        SampleSwing(0.2, 50f, -0.54f);
        Assert.AreEqual(SwingStroke.Deep, _stroke.phase);
    }

    // Steep for 30 ms or more: the attempt ends, and only a new ready pose starts another.
    [TsukimiTest]
    public void SteepObservationsThatLastEndTheAttempt()
    {
        SampleSwing(0, -60f, -0.54f);
        SampleSwing(0.03, 0f, -0.54f);
        SampleUpright(0.04);
        SampleUpright(0.06);
        Assert.AreEqual(SwingStroke.Started, _stroke.phase, "20 ms");
        SampleUpright(0.08);
        Assert.AreEqual(SwingStroke.Check, _stroke.reason, "40 ms");
        Assert.AreEqual(SwingStroke.Idle, _stroke.phase);
        SampleSwing(0.1, 50f, -0.54f);
        Assert.AreEqual(SwingStroke.Idle, _stroke.phase);
        // From a ready pose, a stance: no swing, and not a check.
        SampleSwing(0.2, -60f, -0.54f);
        SampleUpright(0.22);
        SampleUpright(0.26);
        Assert.AreEqual(SwingStroke.Upright, _stroke.reason);
        Assert.AreEqual(SwingStroke.Idle, _stroke.phase);
    }

    [TsukimiTest]
    public void BrokenTrackingAndUnprovenCrossings()
    {
        SampleSwing(0, -60f, -0.54f);
        SampleSwing(0.1, 75f, -0.54f);
        Assert.IsFalse(SampleSwing(0.33, 120f, -0.54f), "230 ms without an observation");
        Assert.AreEqual(SwingStroke.Broken, _stroke.reason);
        SampleSwing(0.40, -60f, -0.54f);
        SampleSwing(0.53, 75f, -0.54f);
        Assert.IsFalse(SampleSwing(0.63, 115f, -0.54f), "130 ms is too long to infer a pass");
        Assert.AreEqual(SwingStroke.Inconclusive, _stroke.reason);
        SampleSwing(0.8, -60f, -1.2f);
        SampleSwing(0.9, 75f, -1.2f);
        Assert.IsFalse(SampleSwing(1.0, 115f, -1.2f));
        Assert.AreEqual(SwingStroke.Outside, _stroke.reason);
        SampleSwing(1.3, -60f, -0.54f);
        SampleSwing(1.4, 75f, -0.54f);
        _stroke.BreakTrack();
        Assert.IsFalse(SampleSwing(1.5, 110f, -0.54f));
        Assert.AreEqual(0, _stroke.serial);
    }

    [TsukimiTest]
    public void FollowThroughPastTheHalfTurnAndAnUprightBat()
    {
        SampleSwing(0, -60f, -0.54f);
        SampleSwing(0.03, 0f, -0.54f);
        Assert.IsFalse(SampleSwing(0.06, 50f, -0.54f));
        Assert.AreEqual(SwingStroke.Deep, _stroke.phase);
        Assert.IsTrue(SampleSwing(0.09, -170f, -0.54f), "190 degrees on the continuous yaw");
        Assert.AreEqual(1, _stroke.serial);

        // An upright bat is observed, not lost: a take from that stance stays a plain no.
        Assert.IsFalse(SampleUpright(0.2));
        Assert.AreEqual(SwingStroke.Upright, _stroke.reason);
        SampleSwing(0.3, -60f, -0.54f);
        SampleSwing(0.33, 0f, -0.54f);
        Assert.AreEqual(SwingStroke.Started, _stroke.phase);
        // After the start the first one is held; a later one that is still upright checks the attempt.
        Assert.IsFalse(SampleUpright(0.36));
        Assert.AreEqual(SwingStroke.Started, _stroke.phase);
        Assert.IsFalse(SampleUpright(0.4));
        Assert.AreEqual(SwingStroke.Check, _stroke.reason);
        Assert.AreEqual(1, _stroke.serial);
    }

    [TsukimiTest]
    public void OnlyTheBarrelInsideThePhysicalPentagonCounts()
    {
        Vector2 barrel = new Vector2(0.4275f, 0.855f);
        Assert.IsTrue(SwingRules.Crosses(new Vector3(-0.54f, 0.04f, 0.11f), Vector3.right, barrel, 0.4318f, 0.4318f));
        Assert.IsTrue(SwingRules.Crosses(new Vector3(-0.54f, 2f, 0.25f), Vector3.right, barrel, 0.4318f, 0.4318f));
        Assert.IsFalse(SwingRules.Crosses(new Vector3(-0.1f, 1f, 0.25f), Vector3.right, barrel, 0.4318f, 0.4318f), "handle only");
        Assert.IsFalse(SwingRules.Crosses(new Vector3(-0.54f, 1f, 0f), Vector3.right, barrel, 0.4318f, 0.4318f), "rear point");
        Assert.IsFalse(SwingRules.Crosses(new Vector3(-0.54f, 0f, 0.25f), Vector3.right, barrel, 0.4318f, 0.4318f));
        Assert.IsFalse(SwingRules.Crosses(new Vector3(-0.54f, 1f, 0.4318f), Vector3.right, barrel, 0.4318f, 0.4318f));
    }

    [TsukimiTest]
    public void ABatHeldOverOrJustInFrontOfThePlateOffers()
    {
        Vector2 barrel = new Vector2(0.4275f, 0.855f);
        Assert.IsTrue(SwingRules.Offers(new Vector3(-0.54f, 1f, 0.25f), Vector3.right, barrel, 0.4318f, 0.4318f));
        Assert.IsTrue(SwingRules.Offers(new Vector3(-0.54f, 1f, 0.70f), Vector3.right, barrel, 0.4318f, 0.4318f), "in front of the plate");
        Assert.IsFalse(SwingRules.Crosses(new Vector3(-0.54f, 1f, 0.70f), Vector3.right, barrel, 0.4318f, 0.4318f));
        Assert.IsFalse(SwingRules.Offers(new Vector3(-0.54f, 1f, 0.74f), Vector3.right, barrel, 0.4318f, 0.4318f), "beyond the reach");
        Assert.IsFalse(SwingRules.Offers(new Vector3(-0.54f, 1f, -0.05f), Vector3.right, barrel, 0.4318f, 0.4318f), "behind the plate");
        Assert.IsFalse(SwingRules.Offers(new Vector3(-0.1f, 1f, 0.6f), Vector3.right, barrel, 0.4318f, 0.4318f), "handle only");
        Assert.IsFalse(SwingRules.Offers(new Vector3(-1.2f, 1f, 0.6f), Vector3.right, barrel, 0.4318f, 0.4318f), "short of the plate");
    }

    [TsukimiTest]
    public void ALostFrameAtALowFrameRateKeepsTheStroke()
    {
        // 200 ms between a ready pose and the deep pose (two frames at 20 fps, one of them lost).
        SampleSwing(0, -60f, -0.54f);
        SampleSwing(0.2, 75f, -0.54f);
        Assert.AreEqual(SwingStroke.Deep, _stroke.phase);
        Assert.IsTrue(_stroke.deepAt == 0.2);
        // A turn of 160 degrees between two observations, the sweet spot ending forward: the forward turn.
        SampleSwing(0.5, -60f, -0.54f);
        SampleSwing(0.6, 100f, -0.54f);
        Assert.AreEqual(SwingStroke.Deep, _stroke.phase);
        Assert.IsTrue(_stroke.deepAt == 0.6);
        Assert.IsTrue(_stroke.angle > 99f && _stroke.angle < 101f);
        // A take-back past the half turn ends beyond the range a stroke starts in: still a break.
        SampleSwing(1.0, -30f, -0.54f);
        SampleSwing(1.1, -190f, -0.54f);
        Assert.AreEqual(SwingStroke.Broken, _stroke.reason);
        Assert.AreEqual(SwingStroke.Idle, _stroke.phase);
    }

    [TsukimiTest]
    public void ExpiredOnsetStillAllowsANewOnTimeStroke()
    {
        SampleSwing(1.0, -90f, -0.54f);
        SampleSwing(1.1, -55f, -0.54f);
        SampleSwing(1.2, -55f, -0.54f);
        SampleSwing(1.3, -55f, -0.54f);
        SampleSwing(1.4, 70f, -0.54f);
        Assert.IsTrue(SampleSwing(1.5, 110f, -0.54f));
        Assert.IsTrue(SwingRules.Eligible(_stroke.motionAt, _stroke.startedAt, _stroke.lastAt, 1.0, 1.4));
        Assert.IsFalse(SwingRules.Eligible(_stroke.motionAt, _stroke.startedAt, _stroke.lastAt, 1.0, 1.35));
    }

    [TsukimiTest]
    public void CatchDeadlineAndPreDeadlineMotion()
    {
        double close = SwingRules.Close(1.0, -1, 1.08, 1);
        Assert.IsTrue(System.Math.Abs(close - 1.33) < 0.00001);
        Assert.IsTrue(SwingRules.Eligible(-1, close, close + 0.2, 0.75, close));
        Assert.IsFalse(SwingRules.Eligible(-1, close + 0.001, close + 0.12, 0.75, close));
        Assert.IsTrue(SwingRules.Eligible(1.30, 1.40, 1.51, 0.75, close));
        Assert.IsFalse(SwingRules.Eligible(1.30, 1.40, 1.531, 0.75, close));
        Assert.IsFalse(SwingRules.Eligible(1.30, 1.501, 1.51, 0.75, close));
        Assert.IsTrue(SwingRules.Eligible(-1, 0.74, 0.87, 0.75, close), "started just before the window, completed in it");
        Assert.IsFalse(SwingRules.Eligible(-1, 0.60, 0.74, 0.75, close), "completed before the window");
        Assert.IsTrue(SwingRules.Close(1.0, -1, 1.501, 1) == 1.5);
        Assert.IsTrue(SwingRules.Close(1.0, -1, 1.5, 1) == 1.75);
        SampleSwing(1.2, -80f, -0.54f);
        SampleSwing(1.3, -55f, -0.54f);
        Assert.IsTrue(_stroke.Deadline(0.75, close) > 1.49);
        SampleSwing(1.4, 65f, -0.54f);
        Assert.AreEqual(SwingStroke.Deep, _stroke.phase);
        Assert.IsTrue(_stroke.Deadline(0.75, close) == close, "a deep stroke is already a swing: nothing to wait for");
        Assert.IsTrue(SampleSwing(1.5, 110f, -0.54f));
        Assert.IsTrue(SwingRules.Eligible(_stroke.motionAt, _stroke.startedAt, _stroke.lastAt, 0.75, close));
    }

    [TsukimiTest]
    public void BounceWithoutCrossingPreservesSwingAndContactOverridesUnknown()
    {
        Assert.IsTrue(SwingRules.Close(-1, 0.5, -1, 1) == 1.5);
        Assert.IsTrue(SwingRules.Close(-1, -1, 1.0, 1) == 1.25);
        int bounced = OutcomeFlags(false, false, true, false);
        int swing = SwingFlags(bounced, SwingRules.SwingYes);
        Assert.AreEqual(ContactRules.PitchFlagBounced | ContactRules.PitchFlagNoCrossing | ContactRules.PitchFlagSwing, swing);
        int unknown = SwingFlags(bounced, SwingRules.SwingUnknown);
        Assert.AreEqual(bounced | ContactRules.PitchFlagSwingUnknown, unknown);
        int contact = SwingFlags(unknown | ContactRules.PitchFlagContact, SwingRules.SwingUnknown);
        Assert.AreEqual(swing | ContactRules.PitchFlagContact, contact);
        Assert.AreEqual(ContactRules.PitchFlagZoneStrike, SwingFlags(OutcomeFlags(true, true, false, false), SwingRules.SwingNo));
    }

    [TsukimiTest]
    public void ACrossingPredictedForAnotherPlayersHitDoesNotStandIn()
    {
        bool own = StandsIn(true, true);
        bool seen = StandsIn(false, false);
        bool predicted = StandsIn(false, true);
        Assert.IsTrue(own, "the batter's own pitch, hit");
        Assert.IsTrue(seen, "another player's pitch, crossing seen");
        Assert.IsFalse(predicted, "another player's pitch, hit before the crossing");
    }

    [TsukimiTest]
    public void PhantomColourReadsTheBattersPitchResultOfThatPitch()
    {
        int[] records = new int[3 * ContactRules.Stride];
        int at = ContactRules.Stride;
        records[at + ContactRules.RecType] = ContactRules.TypePitchResult;
        records[at + ContactRules.RecTarget] = 21;
        records[at + ContactRules.RecArg] = 7;
        records[at + ContactRules.RecParts] = ContactRules.PitchFlagSwing;
        int found = ContactRules.FindPitchResult(records, 21, 7);
        Assert.AreEqual(ContactRules.PitchFlagSwing, found);
        int otherPitch = ContactRules.FindPitchResult(records, 21, 8);
        Assert.AreEqual(-1, otherPitch);
        int otherPitcher = ContactRules.FindPitchResult(records, 22, 7);
        Assert.AreEqual(-1, otherPitcher);
        records[at + ContactRules.RecFlags] = ContactRules.FlagInvalid;
        int withdrawn = ContactRules.FindPitchResult(records, 21, 7);
        Assert.AreEqual(-1, withdrawn);
    }

    [TsukimiTest]
    public void LeavingTheBoxDuringAPitchKeepsMeasuring()
    {
        // No zone, no local occupant: _OnSwingAccess sees the batter leave.
        strikeZone = null;
        _inBox = true;
        _waiting = true;
        SampleSwing(1.0, -60f, -0.54f);
        _OnSwingAccess();
        Assert.IsFalse(_inBox);
        Assert.IsFalse(_missing, "walking off during the pitch is not a gap");
        SampleSwing(1.1, 75f, -0.54f);
        Assert.IsTrue(SampleSwing(1.2, 115f, -0.54f), "the stroke goes on");

        // Between pitches leaving the box ends the stroke.
        _waiting = false;
        _inBox = true;
        SampleSwing(2.0, -60f, -0.54f);
        _OnSwingAccess();
        SampleSwing(2.1, 75f, -0.54f);
        Assert.IsFalse(SampleSwing(2.2, 115f, -0.54f));
        Assert.AreEqual(1, _stroke.serial);
    }

    // One pose of a bat whose root is x to the right of the plate's centre, on a plate at the origin.
    private void PoseAt(double time, float yaw, float x)
    {
        float radians = yaw * Mathf.Deg2Rad;
        Vector3 axis = new Vector3(Mathf.Cos(radians), 0f, Mathf.Sin(radians));
        Vector3 root = new Vector3(x, 1f, 0.2159f);
        ObservePose(time, root, root + axis * 0.68f, axis);
    }

    // Issue #98: more than 2147 s into the session, a stroke that is deep before it has passed the plate.
    [TsukimiTest]
    public void ADeepStrokeThatNeverPassedHasNoPassTime()
    {
        _origin = Vector3.zero;
        _right = Vector3.right;
        _forward = Vector3.forward;
        _depth = 0.4318f;
        _length = 0.855f;
        _barrel = new Vector2(0.4275f, 0.855f);
        _side = 1;
        _waiting = true;
        _plate = _ground = _caught = _passAt = -1;
        _release = 5410.9;
        PoseAt(5411.0, -60f, -3f);
        PoseAt(5411.05, 0f, -3f);
        PoseAt(5411.1, 50f, -3f);
        Assert.IsTrue(_deepAt == 5411.1, "the deep pose is recorded");
        Assert.AreEqual(0, _proof);
        Assert.IsTrue(_passAt == -1, "no pass");
        int missed = Offset(_passAt);
        Assert.AreEqual(-1, missed);

        // The next stroke passes the plate, and a later one that does not is not given its time.
        PoseAt(5411.4, -60f, -0.54f);
        PoseAt(5411.45, 0f, -0.54f);
        PoseAt(5411.5, 50f, -0.54f);
        Assert.IsTrue(_passAt == 5411.45);
        int passed = Offset(_passAt);
        Assert.IsTrue(passed > 549990 && passed < 550010);
        PoseAt(5411.8, -60f, -3f);
        PoseAt(5411.85, 0f, -3f);
        PoseAt(5411.9, 50f, -3f);
        Assert.IsTrue(_deepAt == 5411.9);
        Assert.IsTrue(_passAt == -1, "the pass of the stroke before");
    }

    [TsukimiTest]
    public void ATimeOutsideTheIntRangeIsNotObserved()
    {
        _release = 5410.6;
        int before = Offset(0.0);
        Assert.AreEqual(-1, before);
        int after = Offset(5410.6 + 2148.0);
        Assert.AreEqual(-1, after);
        int unset = Offset(-1);
        Assert.AreEqual(-1, unset);
        int near = Offset(5411.6);
        Assert.IsTrue(near > 999990 && near < 1000010);
    }

    // The trace's head for the play record (play-record.md): each slot its own, and what the release
    // tells is there before the pitch is judged, also when this Behaviour stops in between.
    [TsukimiTest]
    public void TheTraceHeadIsReadableBeforeAndAfterTheJudgment()
    {
        ShareTrace();
        _write = 1;
        _waitPitcher = 3;
        _waitNumber = 41;
        _release = 100;
        _releaseServer = 1000.5;
        _releaseFixed = 99.99;
        _origin = new Vector3(1f, 0f, -2f);
        _contact = false;
        _passFrame = 12;
        _passAt = _ground = -1;
        WriteHead(false);
        Assert.AreEqual(0, traceHeads[HeadWords]);
        Assert.AreEqual(3, traceHeads[HeadWords + 2]);
        Assert.AreEqual(41, traceHeads[HeadWords + 3]);
        Assert.AreEqual(1000500, traceHeads[HeadWords + 8]);
        Assert.AreEqual(10000, traceHeads[HeadWords + 12]);
        Assert.AreEqual(-20000, traceHeads[HeadWords + 14]);
        Assert.AreEqual(-1, tracePassRows[1]);
        _passAt = 100.25;
        _lastSwing = SwingRules.SwingYes;
        WriteHead(true);
        Assert.AreEqual(1, traceHeads[HeadWords]);
        Assert.AreEqual(-1, traceHeads[HeadWords + 29], "no bounce");
        Assert.AreEqual(250000, traceHeads[HeadWords + 39]);
        Assert.AreEqual(SwingRules.SwingYes, traceHeads[HeadWords + 52]);
        Assert.AreEqual(12, tracePassRows[1]);
        Assert.AreEqual(0, traceHeads[3], "the slot before it is untouched");
        Assert.AreEqual(0, traceHeads[2 * HeadWords + 3], "and the one after it");
    }
}
