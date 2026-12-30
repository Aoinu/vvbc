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
        // 2 - g (t^2 + t / 90) / 2: the reference step's course, whatever the steps.
        Assert.IsTrue(Mathf.Abs(later.position.y - 1.993833f) < 0.0001f);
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

    private float FarBound(float time)
    {
        return (1.1f * Mathf.Sqrt(motionMaxSpeedSq) + 2f) * (Mathf.Abs((float)latestMotionTime - time) + 0.04f) + 0.1f;
    }

    // The far phase of Bat Contact and Feedback relies on this bound for every reconstructed point.
    [TsukimiTest(maxSteps: 20000000)]
    public void FarPhaseBoundCoversEveryPointOfTheHistoryAndItsTail()
    {
        // Samples that move faster than their velocities say, with velocities that bulge the Hermite path.
        RecordMotion(0f, new Vector3(-3f, 0.2f, 0f), new Vector3(40f, 30f, 0f), Vector3.zero);
        RecordMotion(0.02f, new Vector3(-1.5f, 0.6f, 0f), new Vector3(40f, -30f, 0f), Vector3.zero);
        RecordMotion(0.04f, new Vector3(-0.9f, 0.2f, 0.8f), new Vector3(0f, 20f, 45f), Vector3.zero);
        RecordMotion(0.06f, new Vector3(-0.9f, 0.5f, 1.7f), new Vector3(-10f, 20f, 40f), Vector3.zero);
        Assert.AreEqual(new Vector3(-0.9f, 0.5f, 1.7f), latestMotionPosition);
        float speed = Mathf.Sqrt(motionMaxSpeedSq);
        Assert.IsTrue(speed >= 77f && speed < 78f); // first step: 1.55 m in 0.02 s
        int checkedPoints = 0;
        for (int i = 0; i <= 170; i++)
        {
            float t = i * 0.0005f;
            if (!SampleContactMotion(t, 0.025f, Vector3.down * 9.81f, 0.02f)) continue;
            checkedPoints++;
            Assert.IsTrue((sampledPosition - latestMotionPosition).magnitude <= FarBound(t));
        }
        Assert.IsTrue(checkedPoints > 160);
        // Rewriting the latest sample moves the reference point and keeps the bound.
        RecordMotion(0.06f, new Vector3(-0.9f, 2.5f, 1.7f), new Vector3(-10f, 20f, 40f), Vector3.zero);
        Assert.AreEqual(new Vector3(-0.9f, 2.5f, 1.7f), latestMotionPosition);
        Assert.IsTrue(Mathf.Sqrt(motionMaxSpeedSq) >= 115f);
        for (int i = 0; i <= 120; i++)
        {
            float t = i * 0.0005f;
            if (!SampleContactMotion(t, 0.025f, Vector3.down * 9.81f, 0.02f)) continue;
            Assert.IsTrue((sampledPosition - latestMotionPosition).magnitude <= FarBound(t));
        }
    }

    [TsukimiTest]
    public void FarPhaseBoundRestartsWithTheHistoryAndGivesUpOnLongSteps()
    {
        RecordMotion(0f, Vector3.zero, Vector3.right * 40f, Vector3.zero);
        RecordMotion(0.02f, Vector3.right * 0.8f, Vector3.right * 40f, Vector3.zero);
        Assert.IsTrue(Mathf.Abs(Mathf.Sqrt(motionMaxSpeedSq) - 40f) < 0.01f);
        // A slower sample does not lower the flight's bound.
        RecordMotion(0.04f, Vector3.right * 1f, Vector3.right * 10f, Vector3.zero);
        Assert.IsTrue(Mathf.Abs(Mathf.Sqrt(motionMaxSpeedSq) - 40f) < 0.01f);
        // A step longer than the consumers' allowance cannot be bounded.
        RecordMotion(0.14f, Vector3.right * 2f, Vector3.right * 10f, Vector3.zero);
        Assert.AreEqual(float.MaxValue, motionMaxSpeedSq);
        Stage(Vector3.zero);
        RecordMotion(1f, Vector3.up, Vector3.up * 5f, Vector3.zero);
        Assert.AreEqual(25f, motionMaxSpeedSq);
        Assert.AreEqual(Vector3.up, latestMotionPosition);
    }

    // ---- Ground bounce (issue #41) ----

    private static bool Near(Vector3 a, Vector3 b, float tolerance) { return (a - b).magnitude < tolerance; }

    private static BallFlightState BounceForTest(Vector3 velocity, Vector3 spin, Vector3 normal, float restitution, float friction, float retention)
    {
        BallFlightState state = new BallFlightState();
        state.position = new Vector3(1f, 2f, 3f);
        state.time = 0.5f;
        state.velocity = velocity;
        state.spin = spin;
        return BallFlightModel.GroundBounce(state, normal, 0.0366f, restitution, friction, retention);
    }

    [TsukimiTest]
    public void AGroundBounceKeepsTheRestitutionOfTheClosingSpeed()
    {
        BallFlightState after = BounceForTest(new Vector3(0f, -20f, 0f), Vector3.zero, Vector3.up, 0.3f, 0.35f, 1f);
        Assert.IsTrue(Near(after.velocity, new Vector3(0f, 6f, 0f), 0.0001f), "straight down: 30 % back up");
        Assert.IsTrue(Near(after.spin, Vector3.zero, 0.0001f));
        Assert.IsTrue(Near(after.position, new Vector3(1f, 2f, 3f), 0.0001f) && after.time == 0.5f, "position and time are not touched");
        // On a slope the normal decides what closing means.
        Vector3 slope = new Vector3(0f, 0.8f, 0.6f);
        after = BounceForTest(slope * -5f, Vector3.zero, slope, 0.3f, 0.35f, 1f);
        Assert.IsTrue(Near(after.velocity, slope * 1.5f, 0.0001f));
        // Moving away from the ground (or along it) there is no bounce.
        after = BounceForTest(new Vector3(0f, 2f, 10f), new Vector3(5f, 0f, 0f), Vector3.up, 0.3f, 0.35f, 0.4f);
        Assert.IsTrue(Near(after.velocity, new Vector3(0f, 2f, 10f), 0.0001f) && Near(after.spin, new Vector3(5f, 0f, 0f), 0.0001f));
    }

    [TsukimiTest]
    public void AGroundBounceLosesForwardSpeedToFrictionUpToItsLimitOrTheGrip()
    {
        // A long hit landing (25 m/s forward, 20 m/s down), no spin: the ball grips before the
        // friction limit 0.35 x 1.3 x 20 = 9.1 is used up, 5/7 of the forward speed is left and
        // the ball leaves rolling (spin = speed / radius, forward).
        BallFlightState after = BounceForTest(new Vector3(0f, -20f, 25f), Vector3.zero, Vector3.up, 0.3f, 0.35f, 1f);
        Assert.IsTrue(Near(after.velocity, new Vector3(0f, 6f, 25f * 5f / 7f), 0.001f), "about 18 m/s forward, 6 m/s up");
        Assert.IsTrue(Near(after.spin, new Vector3(25f * 5f / 7f / 0.0366f, 0f, 0f), 0.05f), "rolling forward");
        // A liner (30 m/s forward, 8 m/s down): the friction limit 0.35 x 1.3 x 8 = 3.64 comes first
        // and the ball is still sliding.
        after = BounceForTest(new Vector3(0f, -8f, 30f), Vector3.zero, Vector3.up, 0.3f, 0.35f, 1f);
        Assert.IsTrue(Near(after.velocity, new Vector3(0f, 2.4f, 26.36f), 0.001f), "about 26 m/s forward");
        Assert.IsTrue(Near(after.spin, new Vector3(2.5f * 3.64f / 0.0366f, 0f, 0f), 0.05f), "what the centre lost is forward spin");
        Assert.IsTrue(after.spin.x * 0.0366f < after.velocity.z, "not rolling yet");
        // No friction, no loss and no spin.
        after = BounceForTest(new Vector3(0f, -8f, 30f), Vector3.zero, Vector3.up, 0.3f, 0f, 1f);
        Assert.IsTrue(Near(after.velocity, new Vector3(0f, 2.4f, 30f), 0.0001f) && Near(after.spin, Vector3.zero, 0.0001f));
    }

    [TsukimiTest]
    public void AGroundBounceActsOnTheSlipOfTheContactPointSpinIncluded()
    {
        // Backspin (the bottom of the ball moves forward): more slip, so the friction limit applies.
        BallFlightState after = BounceForTest(new Vector3(0f, -20f, 25f), new Vector3(-200f, 0f, 0f), Vector3.up, 0.3f, 0.35f, 1f);
        Assert.IsTrue(Near(after.velocity, new Vector3(0f, 6f, 25f - 9.1f), 0.001f));
        Assert.IsTrue(Near(after.spin, new Vector3(-200f + 2.5f * 9.1f / 0.0366f, 0f, 0f), 0.05f), "the backspin turns into forward spin");
        // Topspin faster than rolling: the ground pushes the ball forward and takes spin.
        after = BounceForTest(new Vector3(0f, -10f, 10f), new Vector3(1000f, 0f, 0f), Vector3.up, 0.3f, 0.35f, 1f);
        Assert.IsTrue(Near(after.velocity, new Vector3(0f, 3f, 14.55f), 0.001f));
        Assert.IsTrue(Near(after.spin, new Vector3(1000f - 2.5f * 4.55f / 0.0366f, 0f, 0f), 0.05f));
        // A ball already rolling keeps its forward speed and spin.
        after = BounceForTest(new Vector3(0f, -3f, 10f), new Vector3(10f / 0.0366f, 0f, 0f), Vector3.up, 0.3f, 0.35f, 1f);
        Assert.IsTrue(Near(after.velocity, new Vector3(0f, 0.9f, 10f), 0.001f) && Near(after.spin, new Vector3(10f / 0.0366f, 0f, 0f), 0.05f));
        // Spin about the normal is not part of the slip; spinRetention scales the whole spin afterwards.
        after = BounceForTest(new Vector3(0f, -8f, 30f), new Vector3(0f, 50f, 0f), Vector3.up, 0.3f, 0.35f, 0.4f);
        Assert.IsTrue(Near(after.velocity, new Vector3(0f, 2.4f, 26.36f), 0.001f));
        Assert.IsTrue(Near(after.spin, new Vector3(2.5f * 3.64f / 0.0366f, 50f, 0f) * 0.4f, 0.05f));
    }

    [TsukimiTest]
    public void TheScriptedBounceComesFromTheSampleBeforeTheContactOnly()
    {
        Vector3 gravity = new Vector3(0f, -9.81f, 0f);
        bounceSpinRetention = 0.4f;
        scriptedBounceMinSpeed = 1f;
        // The sample before the step, one step of gravity, then the bounce: (20 + 0.1962) down.
        Assert.IsTrue(PrepareGroundBounce(new Vector3(0f, -20f, 25f), Vector3.zero, gravity, 0.02f, Vector3.up, 0.0366f, 0.3f, 0.35f));
        Assert.IsTrue(Near(_bounceVelocity, new Vector3(0f, 0.3f * 20.1962f, 25f * 5f / 7f), 0.001f));
        Assert.IsTrue(Near(_bounceSpin, new Vector3(25f * 5f / 7f / 0.0366f, 0f, 0f) * 0.4f, 0.05f));
        Vector3 first = _bounceVelocity;
        Vector3 firstSpin = _bounceSpin;
        // The same sample gives the same bounce again: nothing else is read.
        Assert.IsTrue(PrepareGroundBounce(new Vector3(0f, -20f, 25f), Vector3.zero, gravity, 0.02f, Vector3.up, 0.0366f, 0.3f, 0.35f));
        Assert.IsTrue(_bounceVelocity == first && _bounceSpin == firstSpin, "the same input, the same bounce");
        // Slower than the limit: left to the physics engine (rolling, the last small hops).
        Assert.IsFalse(PrepareGroundBounce(new Vector3(0f, -0.7f, 10f), Vector3.zero, gravity, 0.02f, Vector3.up, 0.0366f, 0.3f, 0.35f), "0.9 m/s down");
        Assert.IsTrue(PrepareGroundBounce(new Vector3(0f, -0.9f, 10f), Vector3.zero, gravity, 0.02f, Vector3.up, 0.0366f, 0.3f, 0.35f), "1.1 m/s down");
        Assert.IsFalse(PrepareGroundBounce(new Vector3(0f, 3f, 10f), Vector3.zero, gravity, 0.02f, Vector3.up, 0.0366f, 0.3f, 0.35f), "moving up");
        Assert.IsFalse(PrepareGroundBounce(new Vector3(0f, float.NaN, 10f), Vector3.zero, gravity, 0.02f, Vector3.up, 0.0366f, 0.3f, 0.35f));
        // A material outside 0-1 is limited, a negative friction is none.
        Assert.IsTrue(PrepareGroundBounce(new Vector3(0f, -10f, 5f), Vector3.zero, Vector3.zero, 0f, Vector3.up, 0.0366f, 1.5f, -1f));
        Assert.IsTrue(Near(_bounceVelocity, new Vector3(0f, 10f, 5f), 0.0001f));
        scriptedBounceMinSpeed = 0f;
        Assert.IsFalse(PrepareGroundBounce(new Vector3(0f, -20f, 25f), Vector3.zero, gravity, 0.02f, Vector3.up, 0.0366f, 0.3f, 0.35f), "switched off");
    }

    // The remote agreement of a bounce: the batter flies its hit from the contact by whole fixed
    // steps (ApplyPendingContact), a receiver catches the same snapshot up by its age rounded to
    // whole steps (LaunchAccepted). Both then stand on the same step with the same state, and the
    // bounce computed from that state is the same on both, whatever their physics engines did.
    [TsukimiTest]
    public void SenderAndReceiverComputeTheSameBounceFromTheSameSnapshot()
    {
        Vector3 gravity = new Vector3(0f, -9.81f, 0f);
        bounceSpinRetention = 0.4f;
        scriptedBounceMinSpeed = 1f;
        Vector3 position = new Vector3(0.2f, 0.9f, 0.4f);
        Vector3 velocity = new Vector3(6f, -3f, 28f);
        Vector3 spin = new Vector3(-120f, 30f, 15f);
        // The fixed step follows the display. Just above 200 Hz it is below 5 ms: hits and throws
        // were refused there.
        for (int run = 0; run < 9; run++)
        {
            float step = run < 3 ? 1f / 90f : run < 6 ? 1f / 200.01f : 1f / 240f;
            int late = run % 3;
            // The sender: n steps from the contact, one at a time, as its physics steps run.
            int steps = Mathf.RoundToInt(0.444f / step);
            BallFlightState sender = new BallFlightState();
            sender.position = position;
            sender.velocity = velocity;
            sender.spin = spin;
            for (int i = 0; i < steps; i++)
                sender = BallFlightModel.AdvanceDecayingSpin(sender, sender.spin, gravity, dragCoefficient, magnusCoefficient, step, step, battedSpinHalfLife);
            // The receiver: the snapshot arrives 0, 100 or 300 ms late (not a whole number of
            // steps); it catches up the first part at once and steps the rest.
            float age = late == 0 ? 0f : late == 1 ? 0.1f : 0.3f;
            float caughtUp = WholeSteps(age, step);
            int ahead = Mathf.RoundToInt(caughtUp / step);
            BallFlightState receiver = AdvanceSnapshot(position, velocity, spin, gravity, dragCoefficient, magnusCoefficient, caughtUp, step, battedSpinHalfLife);
            for (int i = ahead; i < steps; i++)
                receiver = BallFlightModel.AdvanceDecayingSpin(receiver, receiver.spin, gravity, dragCoefficient, magnusCoefficient, step, step, battedSpinHalfLife);
            Assert.IsTrue(Near(sender.position, receiver.position, 0.001f), "the same place before the bounce");
            Vector3 acceleration = gravity + BallFlightModel.AerodynamicAcceleration(sender.velocity, sender.spin, dragCoefficient, magnusCoefficient);
            Assert.IsTrue(PrepareGroundBounce(sender.velocity, sender.spin, acceleration, step, Vector3.up, 0.0366f, 0.3f, 0.35f));
            Vector3 sent = _bounceVelocity;
            Vector3 sentSpin = _bounceSpin;
            acceleration = gravity + BallFlightModel.AerodynamicAcceleration(receiver.velocity, receiver.spin, dragCoefficient, magnusCoefficient);
            Assert.IsTrue(PrepareGroundBounce(receiver.velocity, receiver.spin, acceleration, step, Vector3.up, 0.0366f, 0.3f, 0.35f));
            Assert.IsTrue(Near(sent, _bounceVelocity, 0.01f), "the velocity after the bounce agrees (the limit is 0.5 m/s)");
            Assert.IsTrue(Near(sentSpin, _bounceSpin, 0.5f), "the spin after the bounce agrees");
            Assert.IsTrue(sent.y > 0f && sent.z < velocity.z, "it is a bounce");
        }
    }

    // Issue #160: the batter's own ball catches up with AdvanceToGround as the receivers' do. Where
    // no ground is met (mask 0; the runner has no colliders) it flies exactly as it did before.
    [TsukimiTest]
    public void TheBattersCatchUpInTheAirIsTheFreeFlight()
    {
        Vector3 gravity = new Vector3(0f, -9.81f, 0f);
        Vector3 position = new Vector3(0.1f, 0.9f, 0.3f);
        Vector3 spin = new Vector3(-200f, 30f, 15f);
        float step = 1f / 60f;
        for (int shot = 0; shot < 4; shot++)
        {
            Vector3 velocity = shot == 0 ? new Vector3(4f, 25f, 32f)       // a fly
                : shot == 1 ? new Vector3(-6f, 8f, 42f)                    // a liner
                : shot == 2 ? new Vector3(5f, -4f, 30f)                    // a grounder
                : new Vector3(1f, -1f, 6f);                                // a bunt
            BallFlightState free = new BallFlightState();
            free.position = position;
            free.velocity = velocity;
            float late = WholeSteps(0.082f, step);
            free = BallFlightModel.AdvanceDecayingSpin(free, spin, gravity, dragCoefficient, magnusCoefficient, late, step, battedSpinHalfLife);
            BallFlightState state = AdvanceToGroundOn(position, velocity, spin, new BallWake(), late, step, battedSpinHalfLife, true, 0, gravity);
            Assert.IsTrue(state.position == free.position && state.velocity == free.velocity && state.spin == free.spin, "the same course");
            Assert.IsFalse(_catchUpTouching || _catchUpBeforeGround, "no ground met");
        }
    }

    // Issue #160: the pitch often touches the ground before the contact is known, and the local hit
    // goes on in the same flight: the batted ball's own first bounce must still be computed.
    [TsukimiTest]
    public void ALocalHitForgetsWhatThePitchDidOnTheGround()
    {
        flightSequence = 7;
        _flightGrounded = true;
        _flightCarriedGround = true;
        _groundExpectedFlight = 7;
        _groundAtStartFlight = 7;
        ForgetPitchGround();
        Assert.IsFalse(FlightGrounded());
        Assert.IsFalse(GroundedBeforeTake(), "caught now, it is caught in the air");
        Assert.IsFalse(_groundExpectedFlight == flightSequence, "no bounce of the pitch is added");
        Assert.IsFalse(_groundAtStartFlight == flightSequence, "the first bounce is not taken for the pitch's");
    }
}
