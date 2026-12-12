using UnityEngine;

public partial class BallBehaviour
{
    private void ConfigureBody()
    {
        if (body == null) return;
        body.useGravity = true;
        body.drag = 0f;
        body.angularDrag = 0f;
        body.maxAngularVelocity = 400f;
    }

    public void Stage(Vector3 position)
    {
        ExitHold();
        _releaseReassert = false;
        flying = false;
        if (contactListener != null) contactListener.SendCustomEvent("OnBallPitchStopped");
        EndFlight();
        StopBallAudio();
        SetPresentation(false);
        ClearWake();
        CancelHandPitchWait();
        _lineage = new PitchLineage();
        _flightGrounded = false;
        flightSequence++;
        contactConsumed = false;
        _contactPending = false;
        if (motionObserver != null) motionObserver.CancelPitch();
        _nextSample = 0;
        _sampleCount = 0;
        if (body == null) return;
        if (!body.isKinematic)
        {
            body.velocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
        }
        body.isKinematic = true;
        body.position = position;
        if (feedbackListener != null)
        {
            feedbackListener.enabled = true;
            feedbackListener.SendCustomEvent("OnBallReset");
        }
    }

    public void Launch(Vector3 position, Vector3 velocity, Vector3 angularVelocity)
    {
        StartFlight(position, velocity, angularVelocity, true);
    }

    // A pitch released with its wake; elapsed is the flight time since the release that the
    // given state is at (non-zero after a network catch-up). releasePosition and
    // releaseVelocity are the pitch's own state at flight time 0 (equal to position and
    // velocity when elapsed is 0). pitcher is the pitch's lineage pitcher (a player, a machine
    // pitcher ID, or 0 for none), handed to the listeners as releasedPitchPitcher.
    private void LaunchPitch(Vector3 releasePosition, Vector3 releaseVelocity, Vector3 position, Vector3 velocity,
        Vector3 angularVelocity, WakeProfile wake, float elapsed, int pitcher)
    {
        StartFlight(position, velocity, angularVelocity, true);
        if (body == null) return;
        _wake = BallAerodynamics.PrepareWake(wake, angularVelocity);
        if (pitchSyncDiagnostics) FlightDiagBegin(position, velocity, angularVelocity, elapsed);
        if (_wake.mode != BallAerodynamics.WakeNone)
        {
            _wakeTime = elapsed;
            _wakeSampleTime = elapsed;
            // A launch runs outside the fixed step (a delayed event, a deserialization or an
            // ownership callback), so the next FixedUpdate, at Time.fixedTimeAsDouble + fixedDeltaTime,
            // samples this state first and applies the wake at flight time elapsed.
            if (motionObserver != null)
                motionObserver.SetPitchWake(wake.mode, wake.coefficient, wake.direction, wake.coneAngle, wake.initialPhase,
                    elapsed, Time.fixedTimeAsDouble + Time.fixedDeltaTime);
        }
        // A catch-up start past the strike zone: the crossing it skipped is predicted from the release.
        if (elapsed > 0f && motionObserver != null && ballCollider != null) motionObserver.PredictSkippedCrossing(releasePosition, releaseVelocity, angularVelocity, elapsed);
        releasedPitchPitcher = pitcher;
        RecordReleasedPitch(releasePosition, releaseVelocity, angularVelocity, wake);
    }

    // The launched pitch is complete here (flight, wake and strike observer). Local visual
    // listeners (the pitch fade) read the released* fields once; nothing here is synced.
    private void RecordReleasedPitch(Vector3 position, Vector3 velocity, Vector3 spin, WakeProfile wake)
    {
        releasedPitchPosition = position;
        releasedPitchVelocity = velocity;
        releasedPitchSpin = spin;
        releasedPitchWakeMode = wake.mode;
        releasedPitchWakeCoefficient = wake.coefficient;
        releasedPitchWakeDirection = wake.direction;
        releasedPitchWakeConeAngle = wake.coneAngle;
        releasedPitchWakePhase = wake.initialPhase;
        NotifyPitchReleasedListeners();
    }

    // A flight that is not the pitch released with the wake never carries it on.
    private void ClearWake()
    {
        _wake.mode = BallAerodynamics.WakeNone;
    }

    // A remote hit replaces the physical trajectory without starting another pitch.
    public void ApplyRemoteHit(Vector3 position, Vector3 velocity, Vector3 angularVelocity)
    {
        StartFlight(position, velocity, angularVelocity, false, battedSpinHalfLife);
    }

    private void StartFlight(Vector3 position, Vector3 velocity, Vector3 angularVelocity, bool pitch, float spinHalfLife = ThrowSpinHalfLife)
    {
        ClearWake();
        CancelHandPitchWait();
        _flightGrounded = false;
        if (body == null) return;
        ExitHold();
        flightSequence++;
        contactConsumed = !pitch;
        _contactPending = false;
        ConfigureBody();
        // Hits and throws use their own decay; pitches keep angularDrag 0.
        if (!pitch) body.angularDrag = BallFlightModel.AngularDragForHalfLife(spinHalfLife);
        body.maxAngularVelocity = Mathf.Max(body.maxAngularVelocity, angularVelocity.magnitude + 1f);
        body.position = position;
        body.isKinematic = false;
        body.velocity = velocity;
        body.angularVelocity = angularVelocity;
        _nextSample = 0;
        _sampleCount = 0;
        // A non-pitch caller that knows the origin (hit, throw) sets it after this.
        _flightOrigin = pitch ? PitchState : FlightOriginUnknown;
        _flightFromPitch = pitch;
        flying = true;
        SetPresentation(true);
        BeginFlight(pitch);
        if (pitch && contactListener != null) contactListener.SendCustomEvent("OnBallPitchStarted");
        RecordMotion(Time.fixedTimeAsDouble, position, velocity, angularVelocity);
        if (pitch && motionObserver != null && ballCollider != null)
        {
            Vector3 scale = ballCollider.transform.lossyScale;
            float largestScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
            motionObserver.BeginPitch(Time.fixedTimeAsDouble, position, velocity, ballCollider.radius * largestScale);
        }
        if (!pitch && motionObserver != null) motionObserver.CancelPitch();
        if (pitch && feedbackListener != null)
        {
            feedbackListener.enabled = true;
            feedbackListener.SendCustomEvent("OnFlightStarted");
        }
    }

#if VVBC_PROFILING
    public void FixedUpdate()
    {
        double vvbcStart = VvbcBegin(true);
        VvbcBody_FixedUpdate();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_FixedUpdate()
#else
    public void FixedUpdate()
#endif
    {
        if (_releaseReassert) ReassertRelease();
        if (_catchDeferred) ResumeDeferredCatch();
        if (!flying || body == null || body.isKinematic) return;
        if (_groundExpectedFlight == flightSequence && Time.fixedTimeAsDouble > _groundExpectedTime + 2.5f * Time.fixedDeltaTime)
            ApplyExpectedGround();
        if (_contactPending && _pendingSequence == flightSequence && Time.fixedTimeAsDouble >= _pendingTime)
            ApplyPendingContact(Time.fixedTimeAsDouble);
        UpdateFlightVisual();
        UpdateWind();
        // Only this client's glove is tested, before the new sample replaces the previous one.
        if (_localHold == HoldFree)
        {
            GloveBehaviour glove = ReadyCatchGlove();
            if (glove != null) CheckLocalCatch(glove, body.position);
            // The AI director's host catches for its actors (BallBehaviour.Ai.cs).
            if (aiDirector != null && _localHold == HoldFree && flying) CheckAiCatch(body.position);
        }
        if (!flying) return;
        if (_diagFlightStep >= 0) FlightDiagStep();
        RecordMotion(Time.fixedTimeAsDouble, body.position, body.velocity, body.angularVelocity);
        if (!contactConsumed && motionObserver != null) motionObserver.AcceptSample(Time.fixedTimeAsDouble, body.position, body.velocity);
        Vector3 velocity = body.velocity;
        Vector3 acceleration = BallFlightModel.AerodynamicAcceleration(velocity, body.angularVelocity,
            dragCoefficient, magnusCoefficient);
        if (_wake.mode != BallAerodynamics.WakeNone)
        {
            acceleration += BallAerodynamics.WakeAcceleration(_wake, velocity, _wakeTime);
            _wakeSampleTime = _wakeTime;
            _wakeTime += Time.fixedDeltaTime;
        }
        body.AddForce(acceleration, ForceMode.Acceleration);
    }

#if VVBC_PROFILING
    public void OnCollisionEnter(Collision collision)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnCollisionEnter(collision);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnCollisionEnter(Collision collision)
#else
    public void OnCollisionEnter(Collision collision)
#endif
    {
        // The strike observer extrapolates the pre-impact pitch, wake included.
        BallWake wake = _wake;
        if (_diagFlightStep >= 0) FlightDiagCollision(collision);
        // A protected object (a player, an avatar, a user's Item) reports no GameObject; reading
        // its layer would halt this Behaviour.
        if (collision == null || !VRC.SDKBase.Utilities.IsValid(collision.gameObject)) return;
        if (flying && body != null && collision != null && !body.isKinematic && (groundLayers.value & (1 << collision.gameObject.layer)) != 0)
        {
            // The ground contact a catch-up already applied (ApplyGroundAtStart) is not counted twice.
            bool applied = _groundAtStartFlight == flightSequence && Time.fixedTimeAsDouble <= _groundAtStartTime + 2f * Time.fixedDeltaTime;
            _groundAtStartFlight = -1;
            if (!applied) ApplyGroundBounce();
        }
        PlayImpact(collision);
        if (contactConsumed) return;
        if (!flying || body == null || ballCollider == null || motionObserver == null ||
            collision == null || collision.contactCount == 0 || _sampleCount == 0) return;
        if ((groundLayers.value & (1 << collision.gameObject.layer)) == 0) return;
        int last = (_nextSample - 1 + HistoryCapacity) % HistoryCapacity;
        Vector3 velocity = _velocities[last];
        Vector3 spin = _angularVelocities[last];
        Vector3 scale = ballCollider.transform.lossyScale;
        float radius = ballCollider.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
        ContactPoint contact = collision.GetContact(0);
        Vector3 normal = contact.normal;
        if (Vector3.Dot(body.position - contact.point, normal) < 0f) normal = -normal;
        Vector3 contactCenter = contact.point + normal * radius;
        float speedSquared = velocity.sqrMagnitude;
        float elapsed = speedSquared > 0.000001f
            ? Mathf.Clamp(Vector3.Dot(contactCenter - _positions[last], velocity) / speedSquared, 0f, Time.fixedDeltaTime)
            : 0f;
        velocity += (Physics.gravity + BallFlightModel.AerodynamicAcceleration(velocity, spin,
            dragCoefficient, magnusCoefficient, wake, _wakeSampleTime)) * elapsed;
        motionObserver.NotifyGroundContact(_times[last] + elapsed, contactCenter, velocity, spin);
    }

    // A ground bounce of the flight: it ends the pitch's wake (walls and fences do not), kills most
    // of the spin, and angularDrag then also acts as rolling resistance.
    private void ApplyGroundBounce()
    {
        ClearWake();
        _flightGrounded = true;
        body.angularVelocity *= bounceSpinRetention;
        body.angularDrag = rollingAngularDrag;
        NotifyGroundContactListeners();
    }

    // A received flight whose catch-up stopped at its first ground contact starts on the ground.
    // A ball already resting or rolling there keeps its contact, so physics reports no new
    // collision: the contact is applied here. A collision the next steps do report for it is
    // the same contact (OnCollisionEnter).
    private int _groundAtStartFlight = -1;
    private double _groundAtStartTime;

    private void ApplyGroundAtStart()
    {
        if (!flying || body == null || body.isKinematic) return;
        ApplyGroundBounce();
        _groundAtStartFlight = flightSequence;
        _groundAtStartTime = Time.fixedTimeAsDouble;
    }

    // A received flight whose catch-up stopped one step before its first ground contact. Physics
    // normally reports that bounce (OnCollisionEnter). A ball that already touched the same
    // collider before the catch-up keeps its contact pair and reports none, so once the step
    // that meets the ground (and one more) has run, a bounce still missing is applied here.
    private int _groundExpectedFlight = -1;
    private double _groundExpectedTime;

    private void ExpectGroundBounce()
    {
        _groundExpectedFlight = flightSequence;
        _groundExpectedTime = Time.fixedTimeAsDouble;
    }

    private void ApplyExpectedGround()
    {
        _groundExpectedFlight = -1;
        if (!_flightGrounded) ApplyGroundAtStart();
    }

    // Called after the result has been computed from a frozen contact snapshot.
    // The incoming values are preserved for the strike observer; Launch is not
    // used because it would start a new pitch and overwrite the strike state.
    public bool ApplyContactResult(int sequence, double time, Vector3 position,
        Vector3 incomingVelocity, Vector3 incomingSpin, Vector3 velocity, Vector3 spin, int batterId, float strength, bool bunt)
    {
        if (!flying || body == null || body.isKinematic || contactConsumed || sequence != flightSequence ||
            !FiniteTime(time) || !FiniteVector(position) || !FiniteVector(incomingVelocity) ||
            !FiniteVector(incomingSpin) || !FiniteVector(velocity) || !FiniteVector(spin)) return false;
        if (_sampleCount == 0) return false;
        int oldest = (_nextSample - _sampleCount + HistoryCapacity) % HistoryCapacity;
        int latest = (_nextSample - 1 + HistoryCapacity) % HistoryCapacity;
        if (time < _times[oldest] || time > _times[latest] + 0.03f) return false;
        contactConsumed = true;
        _contactPending = true;
        _pendingSequence = sequence;
        _pendingTime = time;
        _pendingPosition = position;
        _pendingVelocity = velocity;
        _pendingSpin = spin;
        if (motionObserver != null) motionObserver.NotifyContact(time, position, incomingVelocity, incomingSpin);
        if (Time.fixedTimeAsDouble >= time) ApplyPendingContact(Time.fixedTimeAsDouble);
        double eventTime = FoldServerTime(VRC.SDKBase.Networking.GetServerTimeInSeconds() - (Time.timeAsDouble - time));
        QueueHit(position, velocity, spin, eventTime, batterId, strength, bunt);
        // The same Hit once more over a path that needs no ownership (issue #19).
        AnnounceHit(position, velocity, spin, eventTime, HitSoundCode(strength, bunt));
        return true;
    }

    private void ApplyPendingContact(double physicsTime)
    {
        if (!_contactPending || _pendingSequence != flightSequence || body == null || physicsTime < _pendingTime) return;
        BallFlightState state = new BallFlightState();
        state.position = _pendingPosition;
        state.velocity = _pendingVelocity;
        float step = Time.fixedDeltaTime;
        if (step <= 0f) return;
        // Whole fixed steps from the contact, the grid receivers catch up on (WholeSteps): the
        // flight is up to half a step early or late, and its bounces match theirs.
        float remaining = WholeSteps((float)(physicsTime - _pendingTime), step);
        // The batted ball flies on its own spin only.
        ClearWake();
        state = BallFlightModel.AdvanceDecayingSpin(state, _pendingSpin, Physics.gravity,
            dragCoefficient, magnusCoefficient, remaining, step, battedSpinHalfLife);
        body.angularDrag = BallFlightModel.AngularDragForHalfLife(battedSpinHalfLife);
        body.maxAngularVelocity = Mathf.Max(body.maxAngularVelocity, _pendingSpin.magnitude + 1f);
        body.position = state.position;
        body.velocity = state.velocity;
        body.angularVelocity = state.spin;
        _flightOrigin = HitState;
        _flightFromPitch = false;
        OnLocalHitApplied();
        _nextSample = 0;
        _sampleCount = 0;
        RecordMotion(physicsTime, state.position, state.velocity, state.spin);
        _contactPending = false;
        NotifyBattedFlightListeners();
    }

    private bool FiniteTime(double value) { return !double.IsNaN(value) && value <= double.MaxValue && value >= -double.MaxValue; }

    private bool Finite(float value)
    {
        return !float.IsNaN(value) && value <= float.MaxValue && value >= -float.MaxValue;
    }

    private bool FiniteVector(Vector3 value)
    {
        return Finite(value.x) && Finite(value.y) && Finite(value.z);
    }

}
