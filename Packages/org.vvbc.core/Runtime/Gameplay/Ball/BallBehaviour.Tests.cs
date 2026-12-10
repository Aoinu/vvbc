using Tsukimi;
using UnityEngine;

public partial class BallBehaviour
{
    [TsukimiTest]
    public void BackspinProducesUpwardMagnusAndDragOpposesMotion()
    {
        Vector3 velocity = new Vector3(0f, 0f, 40f);
        Vector3 spin = Vector3.Cross(Vector3.forward, Vector3.up).normalized * (2500f * 2f * Mathf.PI / 60f);
        Vector3 acceleration = BallAerodynamics.Acceleration(velocity, spin, 0.00622f, 0.00063f);
        Assert.IsTrue(acceleration.y > 6.5f && acceleration.y < 6.7f);
        Assert.IsTrue(acceleration.z < -9.9f && acceleration.z > -10.0f);
        Assert.IsTrue(Mathf.Abs(spin.magnitude - 261.7994f) < 0.01f);
    }

    [TsukimiTest]
    public void NoMotionProducesNoAerodynamicForce()
    {
        Assert.AreEqual(Vector3.zero, BallAerodynamics.Acceleration(Vector3.zero, Vector3.one, 0.00622f, 0.00063f));
    }

    [TsukimiTest]
    public void MotionSamplesInterpolateAndRejectTimesOutsideHistory()
    {
        RecordMotion(1f, Vector3.zero, Vector3.right, Vector3.up);
        RecordMotion(2f, Vector3.right * 2f, Vector3.right * 3f, Vector3.up * 3f);
        Assert.IsFalse(TrySampleMotion(0.9f));
        Assert.IsTrue(TrySampleMotion(1.5f));
        Assert.AreEqual(Vector3.right, sampledPosition);
        Assert.AreEqual(Vector3.right * 2f, sampledVelocity);
        Assert.AreEqual(Vector3.up * 2f, sampledAngularVelocity);
        Assert.IsFalse(TrySampleMotion(2.1f));
        Stage(Vector3.zero);
        Assert.IsFalse(TrySampleMotion(1.5f));
    }

    [TsukimiTest]
    public void MotionHistoryDiscardsOldestSamples()
    {
        for (int i = 0; i < 70; i++)
            RecordMotion(i, Vector3.right * i, Vector3.zero, Vector3.zero);
        Assert.IsFalse(TrySampleMotion(5f));
        Assert.IsTrue(TrySampleMotion(6f));
        Assert.AreEqual(Vector3.right * 6f, sampledPosition);
        Assert.IsTrue(TrySampleMotion(68.5f));
        Assert.AreEqual(Vector3.right * 68.5f, sampledPosition);
        Assert.IsFalse(TrySampleMotion(70f));
    }

    [TsukimiTest]
    public void ContactReconstructionUsesHermiteDerivativeAndDoesNotStorePrediction()
    {
        RecordMotion(1f, Vector3.zero, Vector3.zero, Vector3.zero);
        RecordMotion(2f, Vector3.right * 2f, Vector3.right * 4f, Vector3.up);
        Assert.IsTrue(SampleContactMotion(1.5f, 0.025f, Vector3.down * 9.81f, 0.02f));
        Assert.IsTrue(Mathf.Abs(sampledPosition.x - 0.5f) < 0.0001f);
        Assert.IsTrue(Mathf.Abs(sampledVelocity.x - 2f) < 0.0001f);
        Assert.IsTrue(SampleContactMotion(2.02f, 0.025f, Vector3.down * 9.81f, 0.02f));
        Assert.IsFalse(SampleContactMotion(2.04f, 0.1f, Vector3.down * 9.81f, 0.02f));
        Assert.IsFalse(TrySampleMotion(2.02f));
    }

    [TsukimiTest]
    public void ContactHistoryKeepsItsResolutionLateInALongSession()
    {
        // 100,000 s is past the point where a float clock steps by 8 ms (udon-pitfall-hardening A1).
        double t = 100000.0;
        RecordMotion(t, Vector3.zero, Vector3.forward, Vector3.zero);
        RecordMotion(t + 0.02, Vector3.forward * 0.02f, Vector3.forward, Vector3.zero);
        RecordMotion(t + 0.04, Vector3.forward * 0.04f, Vector3.forward, Vector3.zero);
        Assert.IsTrue(System.Math.Abs(NextMotionSampleTime(t + 0.01, t + 1.0) - (t + 0.02)) < 0.000001);
        Assert.IsTrue(System.Math.Abs(NextMotionSampleTime(t + 0.02, t + 1.0) - (t + 0.04)) < 0.000001);
        Assert.IsTrue(TrySampleMotion(t + 0.025));
        Assert.IsTrue(Mathf.Abs(sampledPosition.z - 0.025f) < 0.0001f, "a quarter of the way through the second step");
        Assert.IsTrue(TrySampleMotion(t + 0.031));
        Assert.IsTrue(Mathf.Abs(sampledPosition.z - 0.031f) < 0.0001f, "1 ms steps are still told apart");
    }

    [TsukimiTest]
    public void AReceivedSnapshotWithNonFiniteOrAbsurdValuesIsNotSane()
    {
        Vector3 p = new Vector3(1f, 2f, 3f);
        Assert.IsTrue(SnapshotSane(p, p, p, Vector3.forward, 0.5f, -2000000.0), "a negative server time is an ordinary time");
        Assert.IsFalse(SnapshotSane(new Vector3(float.NaN, 0f, 0f), p, p, Vector3.forward, 0.5f, 10.0));
        Assert.IsFalse(SnapshotSane(p, new Vector3(0f, float.PositiveInfinity, 0f), p, Vector3.forward, 0.5f, 10.0));
        Assert.IsFalse(SnapshotSane(p, p, new Vector3(0f, 0f, 1e20f), Vector3.forward, 0.5f, 10.0));
        Assert.IsFalse(SnapshotSane(p, p, p, Vector3.forward, float.NaN, 10.0));
        Assert.IsFalse(SnapshotSane(p, p, p, Vector3.forward, 0.5f, double.NaN));
        Assert.IsFalse(SnapshotSane(p, p, p, Vector3.forward, 0.5f, double.PositiveInfinity));
    }

    [TsukimiTest]
    public void ContactHistoryFindsFixedSampleBoundaries()
    {
        RecordMotion(1f, Vector3.zero, Vector3.forward, Vector3.zero);
        RecordMotion(1.02f, Vector3.forward, Vector3.forward, Vector3.zero);
        RecordMotion(1.04f, Vector3.forward * 2f, Vector3.forward, Vector3.zero);
        Assert.IsTrue(Mathf.Abs((float)(NextMotionSampleTime(1.01f, 2f) - 1.02f)) < 0.00001f);
        Assert.IsTrue(Mathf.Abs((float)(NextMotionSampleTime(1.02f, 2f) - 1.04f)) < 0.00001f);
        Assert.IsTrue(Mathf.Abs((float)(NextMotionSampleTime(1.04f, 1.05f) - 1.05f)) < 0.00001f);
    }

    [TsukimiTest]
    public void StagingDiscardsPendingResultAndAdvancesGeneration()
    {
        flightSequence = 4;
        contactConsumed = true;
        _contactPending = true;
        _pendingSequence = 4;
        Stage(Vector3.zero);
        Assert.AreEqual(5, flightSequence);
        Assert.IsFalse(contactConsumed);
        Assert.IsFalse(_contactPending);
        Assert.IsFalse(ApplyContactResult(4, 1f, Vector3.zero, Vector3.zero,
            Vector3.zero, Vector3.forward, Vector3.zero, 1, 0.5f, false));
    }

    [TsukimiTest]
    public void ContactFlightAdvancesFromContactTimeInFixedAndPartialSteps()
    {
        BallFlightState state = new BallFlightState();
        state.position = new Vector3(1f, 2f, 3f);
        state.velocity = Vector3.right * 10f;
        BallFlightState same = BallFlightModel.Advance(state, Vector3.zero, Vector3.down * 10f, 0f, 0f, 0f, 0.02f);
        Assert.AreEqual(state.position, same.position);
        BallFlightState later = BallFlightModel.Advance(state, Vector3.zero, Vector3.down * 10f, 0f, 0f, 0.03f, 0.02f);
        Assert.IsTrue(Mathf.Abs(later.position.x - 1.3f) < 0.0001f);
        Assert.IsTrue(Mathf.Abs(later.position.y - 1.993f) < 0.0001f);
        Assert.IsTrue(Mathf.Abs(later.velocity.y + 0.3f) < 0.0001f);
    }

    [TsukimiTest]
    public void BattedSpinHalvesEveryHalfLife()
    {
        BallFlightState state = new BallFlightState();
        BallFlightState decayed = BallFlightModel.AdvanceDecayingSpin(state, Vector3.up * 100f,
            Vector3.zero, 0f, 0f, 1f, 0.02f, 1f);
        Assert.IsTrue(Mathf.Abs(decayed.spin.y - 50f) < 0.01f);
        BallFlightState kept = BallFlightModel.AdvanceDecayingSpin(state, Vector3.up * 100f,
            Vector3.zero, 0f, 0f, 1f, 0.02f, 0f);
        Assert.IsTrue(Mathf.Abs(kept.spin.y - 100f) < 0.0001f);
    }

    [TsukimiTest]
    public void AngularDragForHalfLifeHalvesSpinOverOneHalfLife()
    {
        float drag = BallFlightModel.AngularDragForHalfLife(1f);
        Assert.IsTrue(Mathf.Abs(drag - 0.6931472f) < 0.0001f);
        Assert.AreEqual(0f, BallFlightModel.AngularDragForHalfLife(0f));
        Assert.AreEqual(0f, BallFlightModel.AngularDragForHalfLife(-1f));
        Assert.IsTrue(Mathf.Abs(BallFlightModel.AngularDragForHalfLife(2f) - 0.3465736f) < 0.0001f);
    }

    private bool Outside(float start, float end, float maxExtrapolation, Transform unused, Vector3 half)
    {
        return ContactPathOutsideLocalBox(start, end, maxExtrapolation, Vector3.zero, Quaternion.identity,
            Vector3.one, half, Vector3.down * 9.81f);
    }

    // Identity zone; half extents (1,1,1).
    [TsukimiTest(maxSteps: 20000000)]
    public void BroadPhaseNeverClaimsOutsideForAPathThatTouchesTheBox()
    {
        // Curved path with large end velocities that bulges through the box between
        // two samples that are both outside it, then continues to an extrapolated tail.
        RecordMotion(0f, new Vector3(-3f, 0.2f, 0f), new Vector3(40f, 30f, 0f), Vector3.zero);
        RecordMotion(0.1f, new Vector3(3f, 0.2f, 0f), new Vector3(40f, -30f, 0f), Vector3.zero);
        RecordMotion(0.2f, new Vector3(3f, 6f, 5f), new Vector3(0f, 20f, 20f), Vector3.zero);
        Vector3 half = Vector3.one;
        int outsideClaims = 0, insideTruth = 0;
        for (int a = 0; a < 40; a++)
        for (int w = 1; w <= 4; w++)
        {
            float start = a * 0.005f, end = Mathf.Min(0.2f, start + w * 0.01f);
            if (end <= start) continue;
            bool claim = Outside(start, end, 0.025f, null, half);
            bool touches = false;
            for (int i = 0; i <= 60; i++)
            {
                float t = Mathf.Lerp(start, end, i / 60f);
                if (!SampleContactMotion(t, 0.025f, Vector3.down * 9.81f, 0.02f)) continue;
                Vector3 p = sampledPosition;
                if (Mathf.Abs(p.x) <= 1f && Mathf.Abs(p.y) <= 1f && Mathf.Abs(p.z) <= 1f) touches = true;
            }
            if (touches) insideTruth++;
            if (claim) outsideClaims++;
            Assert.IsFalse(claim && touches);
        }
        Assert.IsTrue(insideTruth > 0 && outsideClaims > 0);
    }

    [TsukimiTest]
    public void BroadPhaseFallsBackForInvalidInputsAndUnboundedTails()
    {
        Assert.IsFalse(Outside(0f, 1f, 0.025f, null, Vector3.one));
        RecordMotion(0f, new Vector3(50f, 0f, 0f), Vector3.zero, Vector3.zero);
        RecordMotion(0.1f, new Vector3(50f, 0f, 0f), Vector3.zero, Vector3.zero);
        Assert.IsFalse(Outside(-0.1f, 0.05f, 0.025f, null, Vector3.one));
        Assert.IsFalse(Outside(0.05f, float.NaN, 0.025f, null, Vector3.one));
        Assert.IsFalse(Outside(0.1f, 0.2f, 0.025f, null, Vector3.one));
        Assert.IsTrue(Outside(0.1f, 0.12f, 0.025f, null, Vector3.one));
        Assert.IsTrue(Outside(0.02f, 0.05f, 0.025f, null, Vector3.one));
    }
}
