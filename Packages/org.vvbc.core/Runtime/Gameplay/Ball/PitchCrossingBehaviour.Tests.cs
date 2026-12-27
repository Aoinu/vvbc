using Tsukimi;
using UnityEngine;
using VRC.Udon;

public partial class PitchCrossingBehaviour
{
    // The listener is this Behaviour in these tests: it counts what it is told.
    private int _resultNoticesForTest;
    private int _plateNoticesForTest;
    public void _OnPitchCrossingResult() { _resultNoticesForTest++; }
    public void _OnPitchPlateReached() { _plateNoticesForTest++; }

    private void BouncedPitchForTest()
    {
        _origin = Vector3.zero; _forward = Vector3.forward; _right = Vector3.right;
        _depth = 0.4318f; _width = 0.4318f; _bottom = 0.7f; _top = 1.3f; _radius = 0.04f;
        _previousTime = 1f; _previousPosition = new Vector3(0.1f, 0.1f, 1.5f);
        _previousVelocity = new Vector3(0f, -2f, -30f); tracking = true;
        hasFrontCrossing = true; frontCrossing = new Vector3(0.1f, 0.3f, 0.4318f);
        resultListener = (UdonBehaviour)(Component)this;
        _resultNoticesForTest = 0; _plateNoticesForTest = 0;
        // In the dirt 1.2 m before the plate.
        NotifyGroundContact(1.01f, new Vector3(0.1f, 0.04f, 1.2f), new Vector3(0f, -2f, -30f), Vector3.zero,
            new Vector3(0f, 3f, -28f));
    }

    [TsukimiTest]
    public void ABouncedPitchIsWatchedUntilItPassesThePlate()
    {
        BouncedPitchForTest();
        Assert.IsTrue(bounced && hasResult && !isStrike, "the displayed result is the bounce, as before");
        Assert.AreEqual(1, _resultNoticesForTest);
        Assert.IsTrue(PlateWatching(), "the batter may still swing at it");
        double resultBefore = resultTime;
        // After the bounce, toward the catcher.
        AcceptSample(1.02f, new Vector3(0.1f, 0.3f, 0.9f), new Vector3(0f, 3f, -28f));
        Assert.AreEqual(0, _plateNoticesForTest, "the first sample after the bounce is still before the plate");
        AcceptSample(1.03f, new Vector3(0.1f, 0.33f, 0.62f), new Vector3(0f, 2f, -28f));
        Assert.AreEqual(0, _plateNoticesForTest, "not at the front edge yet");
        AcceptSample(1.04f, new Vector3(0.1f, 0.35f, 0.34f), new Vector3(0f, 2f, -28f));
        Assert.IsTrue(plateReached);
        Assert.AreEqual(1, _plateNoticesForTest);
        Assert.IsTrue(plateTime > 1.03f && plateTime < 1.04f);
        Assert.IsTrue(Mathf.Abs(platePoint.z - 0.4318f) < 0.001f);
        Assert.AreEqual(resultBefore, resultTime, "the zone result is untouched");
        Assert.IsFalse(PlateWatching());
        AcceptSample(1.08f, new Vector3(0.1f, 0.4f, -0.8f), new Vector3(0f, 1f, -28f));
        Assert.AreEqual(1, _plateNoticesForTest, "told once");
    }

    // The broadcast hears the same notice, also at a crossing no umpire listens to; the plate watch
    // stays the umpire's.
    [TsukimiTest]
    public void ASecondListenerHearsTheResultOnce()
    {
        observerListener = (UdonBehaviour)(Component)this;
        BouncedPitchForTest();
        Assert.AreEqual(2, _resultNoticesForTest, "both listeners, once each");
        hasResult = false;
        BouncedPitchForTest();
        Assert.AreEqual(0, _resultNoticesForTest, "this pitch was told already");
        // The next pitch, without an umpire's listener.
        resultListener = null;
        _resultNotified = false;
        hasResult = false;
        tracking = true;
        NotifyGroundContact(1.03f, new Vector3(0.1f, 0.04f, 1.2f), new Vector3(0f, -2f, -30f), Vector3.zero,
            new Vector3(0f, 3f, -28f));
        Assert.AreEqual(1, _resultNoticesForTest);
        Assert.IsFalse(PlateWatching());
    }

    [TsukimiTest]
    public void ABounceJustBeforeThePlateIsWatchedFromTheContact()
    {
        _origin = Vector3.zero; _forward = Vector3.forward; _right = Vector3.right;
        _depth = 0.4318f; _width = 0.4318f; _bottom = 0.7f; _top = 1.3f; _radius = 0.04f;
        _previousTime = 1f; _previousPosition = new Vector3(0.1f, 0.15f, 1.1f);
        _previousVelocity = new Vector3(0f, -4f, -30f); tracking = true;
        hasFrontCrossing = true; frontCrossing = new Vector3(0.1f, 0.1f, 0.4318f);
        resultListener = (UdonBehaviour)(Component)this;
        _resultNoticesForTest = 0; _plateNoticesForTest = 0;
        // On the ground 0.1 m before the front edge.
        NotifyGroundContact(1.01f, new Vector3(0.1f, 0.04f, 0.53f), new Vector3(0f, -4f, -30f), Vector3.zero,
            new Vector3(0f, 1.2f, -26f));
        Assert.IsTrue(bounced && PlateWatching());
        // The next physics step already ends behind the front edge.
        AcceptSample(1.02f, new Vector3(0.1f, 0.05f, 0.27f), new Vector3(0f, 1.1f, -26f));
        Assert.IsTrue(plateReached, "the front edge was passed between the contact and this sample");
        Assert.AreEqual(1, _plateNoticesForTest);
        Assert.IsTrue(plateTime > 1.01f && plateTime < 1.02f);
        Assert.IsTrue(Mathf.Abs(platePoint.z - 0.4318f) < 0.001f);
    }

    [TsukimiTest]
    public void ABouncedPitchHitBeforeThePlateEndsTheWatch()
    {
        BouncedPitchForTest();
        NotifyContact(1.03f, new Vector3(0.1f, 0.3f, 0.6f), new Vector3(0f, 2f, -28f), Vector3.zero);
        Assert.IsTrue(contactEnded);
        Assert.IsFalse(plateReached);
        Assert.AreEqual(1, _plateNoticesForTest, "the listener is told of the contact");
        Assert.AreEqual(1, _resultNoticesForTest, "and the pitch's result only once");
        CancelPitch();
        Assert.AreEqual(1, _plateNoticesForTest);
    }

    // A late launch (network catch-up) 0.6 s into a pitch released at (0, 1.6, 17): its start is
    // already past the plate. The release state is the one BeginTestPitch sets.
    private Vector3 SkippedStartForTest(float time)
    {
        BeginTestPitch(time);
        resultListener = (UdonBehaviour)(Component)this;
        _resultNoticesForTest = 0;
        _previousPosition = new Vector3(0f, 0.3f, -5f);
        _previousVelocity = new Vector3(0f, -5f, -36f);
        return new Vector3(0f, -0.5f, -38f);
    }

    [TsukimiTest]
    public void ALateLaunchPastThePlatePredictsTheCrossingItSkipped()
    {
        Vector3 releaseVelocity = SkippedStartForTest(2f);
        Vector3 release = new Vector3(0f, 1.6f, 17f);
        PredictSkippedCrossing(release, releaseVelocity, Vector3.zero, 0.6f, 0.02f, Vector3.down * 9.81f);
        Assert.IsTrue(hasResult && hasFrontCrossing && !tracking);
        Vector3 expected = ExpectedCrossing(new WakeProfile(), 0f, release, releaseVelocity, Vector3.zero, _depth);
        Assert.IsTrue((resultCrossing - expected).magnitude < 0.001f, "the flight model's crossing from the release");
        float flightTime = (float)(resultTime - (2f - 0.6f));
        Assert.IsTrue(flightTime > 0.4f && flightTime < 0.5f, "dated from the release, before the launch");
        Assert.AreEqual(0, _resultNoticesForTest, "told with the first sample, not at the launch");
        AcceptSample(2.02f, new Vector3(0f, 0.2f, -5.7f), new Vector3(0f, -5f, -36f));
        Assert.AreEqual(1, _resultNoticesForTest);
        AcceptSample(2.04f, new Vector3(0f, 0.1f, -6.4f), new Vector3(0f, -5f, -36f));
        Assert.AreEqual(1, _resultNoticesForTest, "once");
    }

    [TsukimiTest]
    public void ALateLaunchBeforeThePlateIsTrackedAsUsual()
    {
        SkippedStartForTest(2f);
        _previousPosition = new Vector3(0f, 1.2f, 3f);
        PredictSkippedCrossing(new Vector3(0f, 1.6f, 17f), new Vector3(0f, -0.5f, -38f), Vector3.zero, 0.37f, 0.02f, Vector3.down * 9.81f);
        Assert.IsTrue(tracking && !hasResult, "the crossing is still ahead");
    }

    [TsukimiTest]
    public void AStaleLaunchCancelledAtOnceShowsAndTellsNothing()
    {
        Vector3 releaseVelocity = SkippedStartForTest(2f);
        PredictSkippedCrossing(new Vector3(0f, 1.6f, 17f), releaseVelocity, Vector3.zero, 0.6f, 0.02f, Vector3.down * 9.81f);
        CancelPitch();
        Assert.IsFalse(hasResult || hasFrontCrossing);
        AcceptSample(2.02f, new Vector3(0f, 0.2f, -5.7f), new Vector3(0f, -5f, -36f));
        Assert.AreEqual(0, _resultNoticesForTest);
    }

    [TsukimiTest]
    public void AContactRightAfterALateLaunchStillTellsTheSkippedResult()
    {
        Vector3 releaseVelocity = SkippedStartForTest(2f);
        PredictSkippedCrossing(new Vector3(0f, 1.6f, 17f), releaseVelocity, Vector3.zero, 0.6f, 0.02f, Vector3.down * 9.81f);
        NotifyContact(2.01f, new Vector3(0f, 0.3f, -5.2f), new Vector3(0f, -5f, -36f), Vector3.zero);
        Assert.AreEqual(1, _resultNoticesForTest);
        Assert.IsTrue(hasResult && !contactEnded, "the crossing came before the contact");
    }

    [TsukimiTest]
    public void WithoutAListenerABounceEndsTheTracking()
    {
        _origin = Vector3.zero; _forward = Vector3.forward; _right = Vector3.right;
        _depth = 0.4318f; _width = 0.4318f; _bottom = 0.7f; _top = 1.3f; _radius = 0.04f;
        _previousTime = 1f; _previousPosition = new Vector3(0.1f, 0.1f, 1.5f);
        _previousVelocity = new Vector3(0f, -2f, -30f); tracking = true;
        hasFrontCrossing = true; frontCrossing = new Vector3(0.1f, 0.3f, 0.4318f);
        resultListener = null;
        NotifyGroundContact(1.01f, new Vector3(0.1f, 0.04f, 1.2f), new Vector3(0f, -2f, -30f), Vector3.zero,
            new Vector3(0f, 3f, -28f));
        Assert.IsFalse(PlateWatching(), "the batting pitcher's displays need nothing more");
    }

    [TsukimiTest]
    public void ContactAfterStrikeResultDoesNotChangeItsGeometry()
    {
        tracking = true;
        hasResult = true;
        isStrike = true;
        resultTime = 3f;
        resultCrossing = new Vector3(0.1f, 1f, 0.2f);
        NotifyContact(2f, Vector3.zero, Vector3.forward * 10f, Vector3.up * 100f);
        Assert.IsTrue(hasResult && isStrike);
        Assert.AreEqual(3.0, resultTime);
        Assert.AreEqual(new Vector3(0.1f, 1f, 0.2f), resultCrossing);
    }

    [TsukimiTest]
    public void HermiteUsesVelocityAndFindsPitcherToCatcherCrossing()
    {
        Vector3 p0 = new Vector3(0f, 1f, 1f);
        Vector3 p1 = new Vector3(0f, 1f, -1f);
        Vector3 v0 = new Vector3(2f, 0f, -2f);
        Vector3 v1 = new Vector3(-2f, 0f, -2f);
        float t = CrossingFraction(p0, v0, p1, v1, 1f, Vector3.zero, Vector3.forward);
        Assert.IsTrue(Mathf.Abs(t - 0.5f) < 0.0001f);
        Vector3 crossing = Hermite(p0, v0, p1, v1, 1f, t);
        Assert.IsTrue(Mathf.Abs(crossing.x - 0.5f) < 0.0001f);
        Assert.IsTrue(Mathf.Abs(crossing.z) < 0.0001f);
        Assert.IsTrue(CrossingFraction(p1, -v1, p0, -v0, 1f, Vector3.zero, Vector3.forward) < 0f);
    }

    [TsukimiTest]
    public void TheCrossingIsRecordedOnceOnTheFrontEdge()
    {
        _origin = Vector3.zero; _forward = Vector3.forward; _right = Vector3.right;
        _depth = 0.4318f; _width = 0.4318f; _bottom = 0.7f; _top = 1.3f; _radius = 0.0366f;
        _previousTime = 1f; _previousPosition = new Vector3(0f, 1f, 1f);
        _previousVelocity = new Vector3(0f, 0f, -100f); tracking = true;
        AcceptSample(1.02f, new Vector3(0f, 1f, -1f), _previousVelocity);
        Assert.IsTrue(hasFrontCrossing);
        Assert.IsTrue(hasResult);
        Assert.IsTrue(isStrike);
        Assert.IsTrue(Mathf.Abs(frontCrossing.z - 0.4318f) < 0.0001f);
        Assert.AreEqual(frontCrossing, resultCrossing, "the phantom and the judgment share the point");
        Vector3 result = resultCrossing;
        AcceptSample(1.04f, new Vector3(0f, 2f, 1f), Vector3.forward * 100f);
        Assert.AreEqual(result, resultCrossing);
    }

    [TsukimiTest]
    public void FirstForwardCrossingIsFoundInsideAReversingInterval()
    {
        float t = CrossingFraction(new Vector3(0f, 0f, 1f), Vector3.back * 8f,
            new Vector3(0f, 0f, 1f), Vector3.forward * 8f, 1f, Vector3.zero, Vector3.forward);
        Assert.IsTrue(t > 0f && t < 0.5f);
        float tangent = CrossingFraction(Vector3.forward, Vector3.back * 4f,
            Vector3.forward, Vector3.forward * 4f, 1f, Vector3.zero, Vector3.forward);
        Assert.IsTrue(tangent < 0f);
    }

    [TsukimiTest]
    public void GroundContactBeforeTheFrontOverridesTheGeometricResult()
    {
        _origin = Vector3.zero; _forward = Vector3.forward; _right = Vector3.right;
        _depth = 0.4318f; _width = 0.4318f; _bottom = 0.7f; _top = 1.3f; _radius = 0.04f;
        _previousTime = 1f; _previousPosition = new Vector3(0.1f, 0.1f, 0.7f);
        _previousVelocity = Vector3.back; tracking = true;
        // The point the prediction finds past the bounce (the fixed step it reads is not modelled here).
        hasFrontCrossing = true; frontCrossing = new Vector3(0.1f, 0.3f, 0.4318f);
        NotifyGroundContact(1.01f, new Vector3(0.1f, 0.04f, 0.6f), Vector3.back, Vector3.zero, Vector3.back);
        Assert.IsTrue(hasResult);
        Assert.IsTrue(bounced);
        Assert.IsFalse(isStrike);
        Assert.IsTrue(Mathf.Abs(frontCrossing.y - 0.04f) < 0.0001f);
        Assert.IsTrue(Mathf.Abs(frontCrossing.x - 0.1f) < 0.0001f);
        Assert.IsTrue(Mathf.Abs(frontCrossing.z - 0.4318f) < 0.0001f);
    }

    [TsukimiTest]
    public void GroundContactAfterTheResultDoesNotChangeIt()
    {
        hasResult = true; isStrike = true; tracking = false;
        NotifyGroundContact(2f, Vector3.zero, Vector3.back, Vector3.zero, Vector3.back);
        Assert.IsTrue(hasResult);
        Assert.IsTrue(isStrike);
        Assert.IsFalse(bounced);
    }

    [TsukimiTest]
    public void ReleaseOnThePlaneMovingForwardIsDetected()
    {
        float t = CrossingFraction(Vector3.zero, Vector3.back * 40f,
            Vector3.back, Vector3.back * 40f, 0.025f, Vector3.zero, Vector3.forward);
        Assert.IsTrue(t >= 0f && t < 0.0001f);
        float reverse = CrossingFraction(Vector3.zero, Vector3.forward * 40f,
            Vector3.forward, Vector3.forward * 40f, 0.025f, Vector3.zero, Vector3.forward);
        Assert.IsTrue(reverse < 0f);
    }

    // One pitch flown straight at (x, y) through the front edge, 0.5 m from sample to sample:
    // 1 a strike, 0 a ball, -1 not judged where it meets the front edge.
    private int StrikeAtForTest(float x, float y, float slopeX, float slopeY)
    {
        _origin = new Vector3(3f, 0.2f, -7f); _forward = new Vector3(0.6f, 0f, 0.8f);
        _right = StrikeZoneGeometry.Right(_forward);
        _depth = 0.4318f; _width = 0.4318f; _bottom = 0.5f; _top = 1f; _radius = 0.0366f;
        hasFrontCrossing = false; hasResult = false; tracking = true;
        Vector3 at = _origin + _forward * _depth + _right * x + Vector3.up * y;
        // The slopes are metres of sideways and downward drift per metre of flight.
        Vector3 flight = -_forward + _right * slopeX + Vector3.down * slopeY;
        _previousTime = 1f; _previousPosition = at - flight * 0.25f; _previousVelocity = flight * 40f;
        AcceptSample(1.0125f, at + flight * 0.25f, flight * 40f);
        if (!hasResult || (resultCrossing - at).magnitude >= 0.0005f) return -1;
        return isStrike ? 1 : 0;
    }

    [TsukimiTest]
    public void TheEdgesAndCornersOfTheFrontEdgeRectangleDecide()
    {
        const float half = 0.2159f, touch = 0.0356f, miss = 0.0376f, d = 0.7071f;
        Assert.AreEqual(1, StrikeAtForTest(0f, 0.75f, 0f, 0f));
        for (int side = -1; side <= 1; side += 2)
        {
            Assert.AreEqual(1, StrikeAtForTest(side * (half + touch), 0.75f, 0f, 0f), "touches the side");
            Assert.AreEqual(0, StrikeAtForTest(side * (half + miss), 0.75f, 0f, 0f), "misses the side");
            Assert.AreEqual(1, StrikeAtForTest(side * (half + touch * d), 1f + touch * d, 0f, 0f), "touches the top corner");
            Assert.AreEqual(0, StrikeAtForTest(side * (half + miss * d), 1f + miss * d, 0f, 0f), "misses the top corner");
            Assert.AreEqual(1, StrikeAtForTest(side * (half + touch * d), 0.5f - touch * d, 0f, 0f), "touches the bottom corner");
            Assert.AreEqual(0, StrikeAtForTest(side * (half + miss * d), 0.5f - miss * d, 0f, 0f), "misses the bottom corner");
        }
        Assert.AreEqual(1, StrikeAtForTest(0f, 1f + touch, 0f, 0f));
        Assert.AreEqual(0, StrikeAtForTest(0f, 1f + miss, 0f, 0f));
        Assert.AreEqual(1, StrikeAtForTest(0f, 0.5f - touch, 0f, 0f));
        Assert.AreEqual(0, StrikeAtForTest(0f, 0.5f - miss, 0f, 0f));
    }

    // Where the ball goes after the front edge no longer matters.
    [TsukimiTest]
    public void OnlyTheFrontEdgeDecidesNotTheRestOfThePlate()
    {
        const float half = 0.2159f, miss = 0.0376f;
        Assert.AreEqual(0, StrikeAtForTest(0f, 1f + miss, 0f, 0.2f), "over the front edge, in the zone at the middle");
        Assert.AreEqual(1, StrikeAtForTest(0f, 0.5f, 0f, 0.3f), "in the zone at the front edge, under it at the middle");
        Assert.AreEqual(0, StrikeAtForTest(-half - miss, 0.75f, 0.1f, 0f), "outside at the front edge, over the plate behind it");
        Assert.AreEqual(1, StrikeAtForTest(half, 0.75f, 0.2f, 0f), "over the front edge, outside behind it");
    }

    [TsukimiTest]
    public void ABounceOnThePlateBehindTheFrontEdgeIsAPassedPitch()
    {
        _origin = Vector3.zero; _forward = Vector3.forward; _right = Vector3.right;
        _depth = 0.4318f; _width = 0.4318f; _bottom = 0.7f; _top = 1.3f; _radius = 0.04f;
        _previousTime = 1f; _previousPosition = new Vector3(0.1f, 0.15f, 0.6f);
        _previousVelocity = new Vector3(0f, -8f, -28f); tracking = true;
        // On the plate, between its front edge and its middle.
        NotifyGroundContact(1.01f, new Vector3(0.1f, 0.04f, 0.32f), new Vector3(0f, -8f, -28f), Vector3.zero,
            new Vector3(0f, 3f, -26f));
        Assert.IsTrue(hasResult && hasFrontCrossing && !bounced);
        Assert.IsFalse(isStrike, "too low at the front edge");
        Assert.IsTrue(resultTime > 1f && resultTime < 1.01f);
        Assert.IsTrue(Mathf.Abs(resultCrossing.z - 0.4318f) < 0.001f);
        Assert.IsFalse(PlateWatching(), "nothing left to wait for");
    }
}
