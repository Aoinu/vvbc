using UnityEngine;

public partial class BallBehaviour
{
    public void ConfigureBody()
    {
        if (body == null) return;
        body.useGravity = true;
        body.drag = 0f;
        body.angularDrag = 0f;
        body.maxAngularVelocity = 400f;
    }

#if VVBC_PROFILING
    public void Stage(Vector3 position)
    {
        double vvbcStart = VvbcBegin(49, false);
        VvbcBody_Stage(position);
        VvbcEnd(49, vvbcStart);
    }
    private void VvbcBody_Stage(Vector3 position)
#else
    public void Stage(Vector3 position)
#endif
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
    // velocity when elapsed is 0).
#if VVBC_PROFILING
    private void LaunchPitch(Vector3 releasePosition, Vector3 releaseVelocity, Vector3 position, Vector3 velocity, Vector3 angularVelocity, WakeProfile wake, float elapsed)
    {
        double vvbcStart = VvbcBegin(50, false);
        VvbcBody_LaunchPitch(releasePosition, releaseVelocity, position, velocity, angularVelocity, wake, elapsed);
        VvbcEnd(50, vvbcStart);
    }
    private void VvbcBody_LaunchPitch(Vector3 releasePosition, Vector3 releaseVelocity, Vector3 position, Vector3 velocity, Vector3 angularVelocity, WakeProfile wake, float elapsed)
#else
    private void LaunchPitch(Vector3 releasePosition, Vector3 releaseVelocity, Vector3 position, Vector3 velocity,
        Vector3 angularVelocity, WakeProfile wake, float elapsed)
#endif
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
            // ownership callback), so the next FixedUpdate, at Time.fixedTime + fixedDeltaTime,
            // samples this state first and applies the wake at flight time elapsed.
            if (motionObserver != null)
                motionObserver.SetPitchWake(wake.mode, wake.coefficient, wake.direction, wake.coneAngle, wake.initialPhase,
                    elapsed, Time.fixedTime + Time.fixedDeltaTime);
        }
        RecordReleasedPitch(releasePosition, releaseVelocity, angularVelocity, wake);
    }

    // The launched pitch is complete here (flight, wake and strike observer). Local visual
    // listeners (the pitch fade) read the released* fields once; nothing here is synced.
#if VVBC_PROFILING
    private void RecordReleasedPitch(Vector3 position, Vector3 velocity, Vector3 spin, WakeProfile wake)
    {
        double vvbcStart = VvbcBegin(51, false);
        VvbcBody_RecordReleasedPitch(position, velocity, spin, wake);
        VvbcEnd(51, vvbcStart);
    }
    private void VvbcBody_RecordReleasedPitch(Vector3 position, Vector3 velocity, Vector3 spin, WakeProfile wake)
#else
    private void RecordReleasedPitch(Vector3 position, Vector3 velocity, Vector3 spin, WakeProfile wake)
#endif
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

#if VVBC_PROFILING
    private void StartFlight(Vector3 position, Vector3 velocity, Vector3 angularVelocity, bool pitch, float spinHalfLife = ThrowSpinHalfLife)
    {
        double vvbcStart = VvbcBegin(52, false);
        VvbcBody_StartFlight(position, velocity, angularVelocity, pitch, spinHalfLife);
        VvbcEnd(52, vvbcStart);
    }
    private void VvbcBody_StartFlight(Vector3 position, Vector3 velocity, Vector3 angularVelocity, bool pitch, float spinHalfLife = ThrowSpinHalfLife)
#else
    private void StartFlight(Vector3 position, Vector3 velocity, Vector3 angularVelocity, bool pitch, float spinHalfLife = ThrowSpinHalfLife)
#endif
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
        flying = true;
        SetPresentation(true);
        BeginFlight();
        if (pitch && contactListener != null) contactListener.SendCustomEvent("OnBallPitchStarted");
        RecordMotion(Time.fixedTime, position, velocity, angularVelocity);
        if (pitch && motionObserver != null && ballCollider != null)
        {
            Vector3 scale = ballCollider.transform.lossyScale;
            float largestScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
            motionObserver.BeginPitch(Time.fixedTime, position, velocity, ballCollider.radius * largestScale);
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
        double vvbcStart = VvbcBegin(10, true);
        VvbcBody_FixedUpdate();
        VvbcEnd(10, vvbcStart);
    }
    private void VvbcBody_FixedUpdate()
#else
    public void FixedUpdate()
#endif
    {
        if (_releaseReassert) ReassertRelease();
        if (!flying || body == null || body.isKinematic) return;
        if (_contactPending && _pendingSequence == flightSequence && Time.fixedTime >= _pendingTime)
            ApplyPendingContact(Time.fixedTime);
        UpdateFlightVisual();
        UpdateWind();
        // Only this client's glove is tested, before the new sample replaces the previous one.
        if (_localHold == HoldFree)
        {
            GloveBehaviour glove = ReadyCatchGlove();
            if (glove != null) CheckLocalCatch(glove, body.position);
        }
        if (!flying) return;
        if (_diagFlightStep >= 0) FlightDiagStep();
        RecordMotion(Time.fixedTime, body.position, body.velocity, body.angularVelocity);
        if (!contactConsumed && motionObserver != null) motionObserver.AcceptSample(Time.fixedTime, body.position, body.velocity);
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
        double vvbcStart = VvbcBegin(11, false);
        VvbcBody_OnCollisionEnter(collision);
        VvbcEnd(11, vvbcStart);
    }
    private void VvbcBody_OnCollisionEnter(Collision collision)
#else
    public void OnCollisionEnter(Collision collision)
#endif
    {
        // The strike observer extrapolates the pre-impact pitch, wake included.
        BallWake wake = _wake;
        if (_diagFlightStep >= 0) FlightDiagCollision(collision);
        if (flying && body != null && collision != null && !body.isKinematic && (groundLayers.value & (1 << collision.gameObject.layer)) != 0)
        {
            // The first ground bounce ends the pitch's wake; walls and fences do not.
            ClearWake();
            _flightGrounded = true;
            // Every ground bounce kills most of the spin; angularDrag then also acts as rolling resistance.
            body.angularVelocity *= bounceSpinRetention;
            body.angularDrag = rollingAngularDrag;
            NotifyGroundContactListeners();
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

    // Called after the result has been computed from a frozen contact snapshot.
    // The incoming values are preserved for the strike observer; Launch is not
    // used because it would start a new pitch and overwrite the strike state.
#if VVBC_PROFILING
    public bool ApplyContactResult(int sequence, float time, Vector3 position, Vector3 incomingVelocity, Vector3 incomingSpin, Vector3 velocity, Vector3 spin, int batterId, float strength, bool bunt)
    {
        double vvbcStart = VvbcBegin(53, false);
        bool vvbcResult = VvbcBody_ApplyContactResult(sequence, time, position, incomingVelocity, incomingSpin, velocity, spin, batterId, strength, bunt);
        VvbcEnd(53, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_ApplyContactResult(int sequence, float time, Vector3 position, Vector3 incomingVelocity, Vector3 incomingSpin, Vector3 velocity, Vector3 spin, int batterId, float strength, bool bunt)
#else
    public bool ApplyContactResult(int sequence, float time, Vector3 position,
        Vector3 incomingVelocity, Vector3 incomingSpin, Vector3 velocity, Vector3 spin, int batterId, float strength, bool bunt)
#endif
    {
        if (!flying || body == null || body.isKinematic || contactConsumed || sequence != flightSequence ||
            !Finite(time) || !FiniteVector(position) || !FiniteVector(incomingVelocity) ||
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
        if (Time.fixedTime >= time) ApplyPendingContact(Time.fixedTime);
        double eventTime = VRC.SDKBase.Networking.GetServerTimeInSeconds() - (Time.time - time);
        QueueHit(position, velocity, spin, eventTime, batterId, strength, bunt);
        return true;
    }

#if VVBC_PROFILING
    private void ApplyPendingContact(float physicsTime)
    {
        double vvbcStart = VvbcBegin(54, false);
        VvbcBody_ApplyPendingContact(physicsTime);
        VvbcEnd(54, vvbcStart);
    }
    private void VvbcBody_ApplyPendingContact(float physicsTime)
#else
    private void ApplyPendingContact(float physicsTime)
#endif
    {
        if (!_contactPending || _pendingSequence != flightSequence || body == null || physicsTime < _pendingTime) return;
        BallFlightState state = new BallFlightState();
        state.position = _pendingPosition;
        state.velocity = _pendingVelocity;
        float remaining = physicsTime - _pendingTime;
        float step = Time.fixedDeltaTime;
        if (step <= 0f) return;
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
        OnLocalHitApplied();
        _nextSample = 0;
        _sampleCount = 0;
        RecordMotion(physicsTime, state.position, state.velocity, state.spin);
        _contactPending = false;
        NotifyBattedFlightListeners();
    }

    private bool Finite(float value)
    {
        return !float.IsNaN(value) && value <= float.MaxValue && value >= -float.MaxValue;
    }

    private bool FiniteVector(Vector3 value)
    {
        return Finite(value.x) && Finite(value.y) && Finite(value.z);
    }

}
