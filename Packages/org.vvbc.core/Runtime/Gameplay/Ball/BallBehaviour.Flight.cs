using UnityEngine;
using VRC.Udon;

public partial class BallBehaviour
{
    [Header("Ground Bounce")]
    [Tooltip("Vertical speed kept at a ground bounce computed by script, when the ground collider has no PhysicMaterial (a collider with one gives its bounciness). Also the AI's path prediction. Default 0.3.")]
    public float groundRestitution = 0.3f;
    [Tooltip("Friction at a ground bounce computed by script, when the ground collider has no PhysicMaterial (a collider with one gives its dynamic friction). Also the AI's path prediction. Default 0.35.")]
    public float groundFriction = 0.35f;
    [Tooltip("A ground contact closing faster than this is computed by script from the state before it, in m/s; a slower one (rolling, the last small hops) is left to the physics engine. 0 or less = never by script. Default 1.")]
    public float scriptedBounceMinSpeed = 1f;
    [Tooltip("A flight that falls this far below where it started is stopped where it is (a ball that left through the stands), in metres. 0 = never. Default 30.")]
    public float fallStopDepth = 30f;
    // The bounce PrepareGroundBounce computed, applied by ApplyGroundBounce(true).
    private Vector3 _bounceVelocity, _bounceSpin;
    // The height below which the flight is stopped (StartFlight).
    private float _fallStopY = float.NegativeInfinity;
    // Contacts with something that is not the ground told to the listeners in this flight.
    private const int MaxObstacleNotices = 8;
    private int _obstacleFlight = -1;
    private int _obstacleNotices;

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
        _flightCarriedGround = false;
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
    // velocity when elapsed is 0). pitcher and number are the pitch's lineage (a player, a machine
    // pitcher ID, or 0 for none): the ball's own from here, before any listener is told, and
    // handed to the listeners as releasedPitchPitcher and releasedPitchNumber.
    [HideInInspector] public int releasedPitchNumber;
    [HideInInspector] public double releasedPitchServerTime;
    [HideInInspector] public UdonBehaviour pitchFactListener;
    [HideInInspector] public int factPitcher, factNumber;
    [HideInInspector] public Vector3 pitchFactPoint;
    private void PitchFact(string notice, Vector3 position)
    {
        if (pitchFactListener == null || !_lineage.SamePitch(releasedPitchPitcher, releasedPitchNumber) && releasedPitchNumber > 0) return;
        factPitcher = _lineage.pitcher;
        factNumber = _lineage.number;
        pitchFactPoint = position;
        pitchFactListener.SendCustomEvent(notice);
    }

    private void LaunchPitch(Vector3 releasePosition, Vector3 releaseVelocity, Vector3 position, Vector3 velocity,
        Vector3 angularVelocity, WakeProfile wake, float elapsed, int pitcher, int number, double releaseServerTime)
    {
        _lineage = new PitchLineage();
        _lineage.pitcher = pitcher;
        _lineage.number = number;
        StartFlight(position, velocity, angularVelocity, true);
        if (body == null) return;
        _wake = BallAerodynamics.PrepareWake(wake, angularVelocity);
        if (pitchSyncDiagnostics) FlightDiagBegin(position, velocity, angularVelocity, elapsed);
        if (_wake.mode != BallAerodynamics.WakeNone)
        {
            _wakeTime = elapsed;
            _wakeSampleTime = elapsed;
            // Normally the next FixedUpdate, at Time.fixedTimeAsDouble + fixedDeltaTime, samples
            // this state first and applies the wake at flight time elapsed. A launch between
            // FixedUpdate and the physics has flown one step by then (RedoLaunchStep).
            if (motionObserver != null)
                motionObserver.SetPitchWake(wake.mode, wake.coefficient, wake.direction, wake.coneAngle, wake.initialPhase,
                    elapsed, Time.fixedTimeAsDouble + Time.fixedDeltaTime);
        }
        // A catch-up start past the strike zone: the crossing it skipped is predicted from the release.
        if (elapsed > 0f && motionObserver != null && ballCollider != null) motionObserver.PredictSkippedCrossing(releasePosition, releaseVelocity, angularVelocity, elapsed);
        releasedPitchPitcher = pitcher;
        releasedPitchNumber = number;
        releasedPitchServerTime = releaseServerTime;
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
        _flightCarriedGround = false;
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
        // The transform too: a transform written earlier this frame (an AI actor keeps the ball
        // it holds in its glove every Update) is pushed to the Rigidbody before the next physics
        // step and would start the flight there (device 2026-12-14: the batted ball left the AI
        // catcher's glove and was caught again).
        transform.position = position;
        body.isKinematic = false;
        body.velocity = BodyVelocity(velocity, angularVelocity);
        body.angularVelocity = angularVelocity;
        WatchLaunchStep(position, velocity, angularVelocity);
        _nextSample = 0;
        _sampleCount = 0;
        // A non-pitch caller that knows the origin (hit, throw) sets it after this.
        _flightOrigin = pitch ? PitchState : FlightOriginUnknown;
        _flightFromPitch = pitch;
        _fallStopY = fallStopDepth > 0f ? position.y - fallStopDepth : float.NegativeInfinity;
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

    // The first physics step of a flight that started between this Ball's FixedUpdate and the
    // physics of the same fixed step: VRChat hands a client its network events there (issue #125).
    // That step runs without the new flight's own drag, Magnus force and wake, and with the force
    // the previous flight (the pitch a received Hit was struck on) had already queued, so the
    // receivers' ball left the batter's course by up to about a metre at the fence. The next
    // FixedUpdate finds the ball one step on and does that step again with the flight model.
    private int _launchFlight = -1;
    private Vector3 _launchPosition, _launchVelocity, _launchSpin;
    // Farthest the wrong forces of one step move the ball (some 40 m/s^2 over 0.02 s), with room.
    private const float LaunchStepTolerance = 0.05f;

    // The velocity the Rigidbody needs to fly the flight model's course at this client's fixed
    // step, and the flight model's velocity of the flying Rigidbody
    // (docs/development/batted-ball-agreement.md#part-1-one-course-for-every-fixed-step).
    private Vector3 BodyVelocity(Vector3 velocity, Vector3 spin)
    {
        return BallFlightModel.BodyVelocity(velocity, spin, Physics.gravity, dragCoefficient, magnusCoefficient, Time.fixedDeltaTime);
    }

    public Vector3 ReferenceVelocity()
    {
        return BallFlightModel.ReferenceVelocity(body.velocity, body.angularVelocity, Physics.gravity, dragCoefficient,
            magnusCoefficient, Time.fixedDeltaTime);
    }

    private void WatchLaunchStep(Vector3 position, Vector3 velocity, Vector3 spin)
    {
        _launchFlight = flightSequence;
        _launchPosition = position;
        _launchVelocity = velocity;
        _launchSpin = spin;
    }

    private void CheckLaunchStep()
    {
        _launchFlight = -1;
        if (LaunchStepRan(body.position, _launchPosition, _launchVelocity, Time.fixedDeltaTime)) RedoLaunchStep();
    }

    // Whether the ball is where one physics step takes it from its launch, rather than still at
    // the launch or moved elsewhere (the hand after a release: ReassertRelease).
    private bool LaunchStepRan(Vector3 position, Vector3 launch, Vector3 velocity, float step)
    {
        float missed = (position - launch - velocity * step).sqrMagnitude;
        return missed < LaunchStepTolerance * LaunchStepTolerance && missed < (position - launch).sqrMagnitude;
    }

    private void RedoLaunchStep()
    {
        BallFlightState state = new BallFlightState();
        state.position = _launchPosition;
        state.velocity = _launchVelocity;
        state.time = _wakeTime;
        state = BallFlightModel.Step(state, _launchSpin, Physics.gravity, dragCoefficient, magnusCoefficient, _wake, Time.fixedDeltaTime);
        body.position = state.position;
        body.velocity = BodyVelocity(state.velocity, _launchSpin);
        if (_wake.mode == BallAerodynamics.WakeNone) return;
        _wakeTime = state.time;
        _wakeSampleTime = state.time;
        if (motionObserver != null)
            motionObserver.SetPitchWake(releasedPitchWakeMode, releasedPitchWakeCoefficient, releasedPitchWakeDirection,
                releasedPitchWakeConeAngle, releasedPitchWakePhase, state.time, Time.fixedTimeAsDouble);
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
        if (_diagYieldSteps > 0) YieldDiagStep();
        if (_releaseReassert) ReassertRelease();
        if (_catchDeferred) ResumeDeferredCatch();
        if (!flying || body == null || body.isKinematic) return;
        if (_groundExpectedFlight == flightSequence && Time.fixedTimeAsDouble > _groundExpectedTime + 2.5f * Time.fixedDeltaTime)
            ApplyExpectedGround();
        if (_contactPending && _pendingSequence == flightSequence && Time.fixedTimeAsDouble >= _pendingTime)
            ApplyPendingContact(Time.fixedTimeAsDouble);
        if (_launchFlight == flightSequence) CheckLaunchStep();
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
        Vector3 position = body.position;
        // A ball that left the field through the stands falls on below them: it is stopped there
        // (on every client by its own copy; nothing is sent).
        if (position.y < _fallStopY)
        {
            StopFlightForHold();
            return;
        }
        RecordMotion(Time.fixedTimeAsDouble, position, body.velocity, body.angularVelocity);
        if (!contactConsumed && motionObserver != null) motionObserver.AcceptSample(Time.fixedTimeAsDouble, position, body.velocity);
        // The force of the reference course's velocity, whatever this client's fixed step.
        Vector3 velocity = ReferenceVelocity();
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
        _launchFlight = -1;
        if (_diagFlightStep >= 0) FlightDiagCollision(collision);
        // A protected object (a player, an avatar, a user's Item) reports no GameObject; reading
        // its layer would halt this Behaviour.
        if (collision == null || !VRC.SDKBase.Utilities.IsValid(collision.gameObject)) return;
        bool ground = (groundLayers.value & (1 << collision.gameObject.layer)) != 0;
        if (flying && body != null && !body.isKinematic && ground)
        {
            // The ground contact a catch-up already applied (ApplyGroundAtStart) is not counted twice.
            bool applied = _groundAtStartFlight == flightSequence && Time.fixedTimeAsDouble <= _groundAtStartTime + 2f * Time.fixedDeltaTime;
            _groundAtStartFlight = -1;
            if (!applied) ApplyGroundBounce(PrepareCollisionBounce(collision, wake));
        }
        // Anything else a batted ball touches (a fence, a wall, a net) is a fact for the umpire.
        else if (flying && !ground && _flightOrigin == HitState) NoteObstacleContact();
        PlayImpact(collision);
        if (contactConsumed) return;
        if (!flying || body == null || ballCollider == null || motionObserver == null ||
            collision == null || collision.contactCount == 0 || _sampleCount == 0) return;
        if (!ground) return;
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
        // The callback comes after the step: body.velocity is what the bounce left (scripted or not).
        motionObserver.NotifyGroundContact(_times[last] + elapsed, contactCenter, velocity, spin, body.velocity);
    }

    // A ground bounce of the flight: it ends the pitch's wake (walls and fences do not), kills most
    // of the spin, and angularDrag then also acts as rolling resistance. scripted: the velocity
    // and spin after it are the ones PrepareGroundBounce computed, whatever the physics engine
    // made of the contact; otherwise the engine's result stands and only the spin is cut.
    private void ApplyGroundBounce(bool scripted)
    {
        ClearWake();
        if (!_flightGrounded) Record(PlayRecordEvents.GroundContact, 0, 0, RecordSpeed(body.velocity), 0.0, body.position);
        _flightGrounded = true;
        if (scripted)
        {
            body.velocity = _bounceVelocity;
            body.angularVelocity = _bounceSpin;
        }
        else body.angularVelocity *= bounceSpinRetention;
        body.angularDrag = rollingAngularDrag;
        NoteBattedContact(FactGround);
        NotifyGroundContactListeners();
    }

    // The scripted ground bounce (issue #41, docs/development/ball-flight-model.md#ground-bounce).
    // PhysX resolves a ground contact in two ways: a ball that reaches the ground within one step
    // is stopped by continuous collision detection, which applies no friction at all; a step that
    // starts within the contact offset is solved as a contact, with friction. Which one a bounce
    // gets depends on the step phase, so the result is not taken from the engine: it is computed
    // from the motion sample recorded before the step that met the ground, which every client
    // has alike on the shared step grid (velocity and spin; `acceleration` is gravity plus the
    // aerodynamic acceleration of that sample, integrated over the step as PhysX does before it
    // resolves the contact). The engine only detects the contact and keeps the ball out of the
    // ground. False (nothing computed) when the ball closes on the ground slower than
    // scriptedBounceMinSpeed: rolling and the last small hops stay with the engine.
    private bool PrepareGroundBounce(Vector3 velocity, Vector3 spin, Vector3 acceleration, float step,
        Vector3 normal, float radius, float restitution, float friction)
    {
        if (!(scriptedBounceMinSpeed > 0f)) return false;
        Vector3 incoming = velocity + acceleration * step;
        if (!(-Vector3.Dot(incoming, normal) >= scriptedBounceMinSpeed) || !FiniteVector(incoming) || !FiniteVector(spin)) return false;
        BallFlightState state = new BallFlightState();
        state.velocity = incoming;
        state.spin = spin;
        state = BallFlightModel.GroundBounce(state, normal, radius, Mathf.Clamp01(restitution), Mathf.Max(0f, friction), bounceSpinRetention);
        _bounceVelocity = state.velocity;
        _bounceSpin = state.spin;
        return true;
    }

    // The bounce of a collision with the ground: the newest motion sample, the contact's normal
    // and the ground collider's own PhysicMaterial (artificial turf, the mound), or the Ball's
    // groundRestitution and groundFriction for a collider without one.
    private bool PrepareCollisionBounce(Collision collision, BallWake wake)
    {
        if (_sampleCount == 0 || collision.contactCount == 0) return false;
        int last = (_nextSample - 1 + HistoryCapacity) % HistoryCapacity;
        Vector3 velocity = _velocities[last];
        Vector3 spin = _angularVelocities[last];
        ContactPoint contact = collision.GetContact(0);
        Vector3 normal = contact.normal;
        if (Vector3.Dot(body.position - contact.point, normal) < 0f) normal = -normal;
        float restitution = groundRestitution;
        float friction = groundFriction;
        Collider surface = collision.collider;
        PhysicMaterial material = surface != null ? surface.sharedMaterial : null;
        if (material != null)
        {
            restitution = material.bounciness;
            friction = material.dynamicFriction;
        }
        return PrepareGroundBounce(velocity, spin, Physics.gravity + BallFlightModel.AerodynamicAcceleration(velocity, spin,
            dragCoefficient, magnusCoefficient, wake, _wakeSampleTime), Time.fixedDeltaTime, normal, BallRadius(), restitution, friction);
    }

    // A batted ball touched a collider that is not on groundLayers. Listeners (the umpire engine)
    // read where the ball is; at most MaxObstacleNotices per flight.
    private void NoteObstacleContact()
    {
        NoteBattedContact(FactObstacle);
        if (_obstacleFlight != flightSequence)
        {
            _obstacleFlight = flightSequence;
            _obstacleNotices = 0;
        }
        if (_obstacleNotices >= MaxObstacleNotices) return;
        _obstacleNotices++;
        for (int i = 0; i < _presentationListeners.Length; i++)
            if (_presentationListeners[i] != null) _presentationListeners[i].SendCustomEvent("_OnBallObstacleContact");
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
        // The state the flight starts with is the state before this contact: its bounce is
        // computed from it on level ground (a ball moving away from the ground has bounced
        // already and keeps what the physics engine gave it).
        ApplyGroundBounce(PrepareGroundBounce(body.velocity, body.angularVelocity, Vector3.zero, 0f,
            Vector3.up, BallRadius(), groundRestitution, groundFriction));
        if (_launchFlight == flightSequence) WatchLaunchStep(body.position, body.velocity, body.angularVelocity);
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
        PitchFact("_OnPitchContact", position);
        if (motionObserver != null) motionObserver.NotifyContact(time, position, incomingVelocity, incomingSpin);
        double eventTime = FoldServerTime(VRC.SDKBase.Networking.GetServerTimeInSeconds() - (Time.timeAsDouble - time));
        BeginBatted(LocalId(), eventTime, _lineage);
        _battedHereFlight = sequence;
        if (Time.fixedTimeAsDouble >= time) ApplyPendingContact(Time.fixedTimeAsDouble);
        QueueHit(position, velocity, spin, eventTime, batterId, strength, bunt);
        // The same Hit once more over a path that needs no ownership (issue #19).
        AnnounceHit(position, velocity, spin, eventTime, HitSoundCode(strength, bunt));
        return true;
    }

    private void ApplyPendingContact(double physicsTime)
    {
        if (!_contactPending || _pendingSequence != flightSequence || body == null || physicsTime < _pendingTime) return;
        float step = Time.fixedDeltaTime;
        if (step <= 0f) return;
        // Whole fixed steps from the contact, the grid receivers catch up on (WholeSteps): the
        // flight is up to half a step early or late, and its bounces match theirs.
        float remaining = WholeSteps((float)(physicsTime - _pendingTime), step);
        // The batted ball flies on its own spin only.
        ClearWake();
        // Stopped before the ground as a receiver's catch-up is: a contact is known up to 80 ms
        // late, and a ball hit down was placed under the field (issue #160).
        BallFlightState state = AdvanceToGround(_pendingPosition, _pendingVelocity, _pendingSpin, new BallWake(),
            remaining, step, battedSpinHalfLife, true);
        ForgetPitchGround();
        body.angularDrag = BallFlightModel.AngularDragForHalfLife(battedSpinHalfLife);
        body.maxAngularVelocity = Mathf.Max(body.maxAngularVelocity, _pendingSpin.magnitude + 1f);
        body.position = state.position;
        body.velocity = BodyVelocity(state.velocity, state.spin);
        body.angularVelocity = state.spin;
        WatchLaunchStep(state.position, state.velocity, state.spin);
        _flightOrigin = HitState;
        _flightFromPitch = false;
        OnLocalHitApplied();
        _nextSample = 0;
        _sampleCount = 0;
        RecordMotion(physicsTime, state.position, state.velocity, state.spin);
        _contactPending = false;
        NotifyBattedFlightListeners();
        // Last: the bounce is the batted ball's first contact, which is sent to the others.
        if (_catchUpTouching) ApplyGroundAtStart();
        else if (_catchUpBeforeGround) ExpectGroundBounce();
    }

    // The local hit goes on in the pitch's flight (same flightSequence): what the pitch did on the
    // ground before the contact was known is not the batted ball's.
    private void ForgetPitchGround()
    {
        _flightGrounded = false;
        _flightCarriedGround = false;
        _groundExpectedFlight = -1;
        _groundAtStartFlight = -1;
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
