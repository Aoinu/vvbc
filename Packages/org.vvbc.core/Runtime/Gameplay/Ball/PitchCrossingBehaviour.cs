using Tsukimi;
using UnityEngine;
using VRC.Udon;

// Per-pitch state. This component does not depend on a particular pitcher.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class PitchCrossingBehaviour : TsukimiBehaviour
{
    public StrikeZoneBehaviour zone;
    public BallPhantomBehaviour phantom;
    public BallBehaviour flight;
    public bool tracking;
    public bool hasFrontCrossing;
    public bool hasResult;
    public bool isStrike;
    public bool bounced;
    public Vector3 frontCrossing;
    public Vector3 resultCrossing;
    public double resultTime;
    // Told "_OnPitchCrossingResult" once per pitch when its outcome on this client is known: a
    // result (crossing or ground contact) or a contact that ended the tracking. The batter's pitch
    // reporter sets it at runtime; unset, nothing is sent.
    [HideInInspector] public UdonBehaviour resultListener;
    // A second listener of that notice, told after the first (the broadcast's pitch adapter sets it
    // at the first broadcast start).
    [HideInInspector] public UdonBehaviour observerListener;
    // The contact ended this pitch's tracking on this client (NotifyContact).
    [HideInInspector] public bool contactEnded;
    private bool _resultNotified;
    // A result predicted for the stretch a late launch skipped (PredictSkippedCrossing): shown and
    // told on the first sample, so a launch cancelled at once (a stale pitch) shows and tells nothing.
    private bool _skippedPending;
    // After a ground contact before the zone (bounced), the result above is final for the
    // displays, but the listener still needs when the ball passes the plate (the batter may
    // swing at it there): the flight is watched on until it crosses the plate's middle
    // (plateReached, plateTime, platePoint) or a bat contact ends it, and the listener is told
    // "_OnPitchPlateReached" once. Nothing of the zone result or the phantom changes.
    [HideInInspector] public bool plateReached;
    [HideInInspector] public double plateTime;
    [HideInInspector] public Vector3 platePoint;
    private bool _plateWatch;
    private bool _plateNotified;
    private bool _watchHasPrevious;
    private double _watchTime;
    private Vector3 _watchPosition, _watchVelocity;

    private Vector3 _origin, _forward, _right;
    private float _depth, _width, _bottom, _top, _radius;
    private double _previousTime;
    private Vector3 _previousPosition, _previousVelocity;
    // The batter's pitch result for this pitch (ApplyResult), kept for a phantom not shown yet.
    private bool _resultKnown, _resultStrike, _resultSwing, _resultContact;
    // Wake of the pitch being tracked: prediction continues it from the flight time at `time`.
    private WakeProfile _wakeProfile;
    private double _wakeStartTime; private float _wakeStartElapsed;

    public void BeginPitch(double time, Vector3 position, Vector3 velocity, float radius)
    {
        // A new pitch never inherits the previous pitch's wake.
        _wakeProfile.mode = BallAerodynamics.WakeNone;
        _wakeStartTime = time;
        _wakeStartElapsed = 0f;
        if (zone == null) return;
        zone._Snapshot();
        _origin = zone.snapshotOrigin;
        _forward = zone.snapshotForward;
        _right = zone.snapshotRight;
        _depth = zone.snapshotDepth;
        _width = zone.snapshotWidth;
        _bottom = zone.snapshotBottom;
        _top = zone.snapshotTop;
        _radius = radius;
        _previousTime = time;
        _previousPosition = position;
        _previousVelocity = velocity;
        tracking = true;
        hasFrontCrossing = false;
        hasResult = false;
        bounced = false;
        _resultKnown = false;
        contactEnded = false;
        _resultNotified = false;
        _skippedPending = false;
        plateReached = false;
        _plateWatch = false;
        _plateNotified = false;
        _watchHasPrevious = false;
    }

    // Watching a bounced pitch for the plate (until it crosses, a contact, or the pitch ends).
    public bool PlateWatching() { return _plateWatch; }

    private void NotifyPlateListener()
    {
        _plateWatch = false;
        if (_plateNotified || resultListener == null) return;
        _plateNotified = true;
        resultListener.SendCustomEvent("_OnPitchPlateReached");
    }

    private void WatchPlate(double time, Vector3 position, Vector3 velocity)
    {
        if (_watchHasPrevious && time > _watchTime)
        {
            float dt = (float)(time - _watchTime);
            float u = CrossingFraction(_watchPosition, _watchVelocity, position, velocity, dt, _origin + _forward * (_depth * 0.5f), _forward);
            if (u >= 0f)
            {
                platePoint = Hermite(_watchPosition, _watchVelocity, position, velocity, dt, u);
                plateTime = _watchTime + dt * u;
                plateReached = true;
                NotifyPlateListener();
                return;
            }
        }
        _watchHasPrevious = true;
        _watchTime = time;
        _watchPosition = position;
        _watchVelocity = velocity;
    }

    private void NotifyResultListener()
    {
        if (_resultNotified) return;
        _resultNotified = true;
        if (resultListener != null) resultListener.SendCustomEvent("_OnPitchCrossingResult");
        if (observerListener != null) observerListener.SendCustomEvent("_OnPitchCrossingResult");
    }

    // Called by the Ball right after BeginPitch for a pitch with a wake. sampleTime is the
    // Time.fixedTimeAsDouble of the first motion sample that is at flight time elapsed; a state at
    // time t is then at flight time elapsed + (t - sampleTime).
    public void SetPitchWake(int mode, float coefficient, Vector3 direction, float coneAngle, float initialPhase,
        float elapsed, double sampleTime)
    {
        _wakeProfile.mode = mode;
        _wakeProfile.coefficient = coefficient;
        _wakeProfile.direction = direction;
        _wakeProfile.coneAngle = coneAngle;
        _wakeProfile.initialPhase = initialPhase;
        _wakeStartElapsed = elapsed;
        _wakeStartTime = sampleTime;
    }

    public void CancelPitch()
    {
        tracking = false;
        _plateWatch = false;
        if (!_skippedPending) return;
        _skippedPending = false;
        hasResult = false;
        hasFrontCrossing = false;
    }

    // Called by the Ball right after BeginPitch (and SetPitchWake) for a pitch launched `elapsed`
    // seconds into its flight (a network catch-up). When that start is already past the result
    // plane, the crossing happened in the stretch it skipped: it is predicted from the release
    // (flight time 0, `elapsed` before BeginPitch's time) with the flight model, as the catch-up
    // flew it (the catch-up stops at the first ground contact, so nothing touched the ground
    // before). The result is shown and told with the first sample.
    public void PredictSkippedCrossing(Vector3 releasePosition, Vector3 releaseVelocity, Vector3 spin, float elapsed)
    {
        PredictSkippedCrossing(releasePosition, releaseVelocity, spin, elapsed, Time.fixedDeltaTime, Physics.gravity);
    }

    private void PredictSkippedCrossing(Vector3 releasePosition, Vector3 releaseVelocity, Vector3 spin, float elapsed,
        float dt, Vector3 gravity)
    {
        if (!tracking || hasResult || elapsed <= 0f) return;
        Vector3 plane = _origin + _forward * (_depth * 0.5f);
        if (Vector3.Dot(_previousPosition - plane, _forward) >= 0f) return;
        if (Vector3.Dot(releasePosition - plane, _forward) < 0f) return;
        PredictCrossingsAt(_previousTime - elapsed, 0f, releasePosition, releaseVelocity, spin, false, dt, gravity);
        if (!hasResult) return;
        tracking = false;
        _skippedPending = true;
    }

    private void FlushSkipped()
    {
        if (!_skippedPending) return;
        _skippedPending = false;
        ShowResult();
        NotifyResultListener();
    }

    public void AcceptSample(double time, Vector3 position, Vector3 velocity)
    {
        FlushSkipped();
        if (_plateWatch) WatchPlate(time, position, velocity);
        if (!tracking || time <= _previousTime) return;
        float dt = (float)(time - _previousTime);
        if (!hasFrontCrossing)
        {
            float u = CrossingFraction(_previousPosition, _previousVelocity, position, velocity,
                dt, _origin + _forward * _depth, _forward);
            if (u >= 0f)
            {
                frontCrossing = Hermite(_previousPosition, _previousVelocity, position, velocity, dt, u);
                hasFrontCrossing = true;
            }
        }
        if (!hasResult)
        {
            float u = CrossingFraction(_previousPosition, _previousVelocity, position, velocity,
                dt, _origin + _forward * (_depth * 0.5f), _forward);
            if (u >= 0f)
            {
                resultCrossing = Hermite(_previousPosition, _previousVelocity, position, velocity, dt, u);
                resultTime = _previousTime + dt * u;
                isStrike = StrikeZoneGeometry.ContainsBall(resultCrossing, _radius, _origin, _right,
                    _width, _bottom, _top);
                hasResult = true;
                tracking = false;
                ShowResult();
                NotifyResultListener();
            }
        }
        _previousTime = time;
        _previousPosition = position;
        _previousVelocity = velocity;
    }

    private void ShowResult()
    {
        if (phantom == null || !hasFrontCrossing) return;
        _ShowPhantom();
    }

    // Public and without locals: the calls into the phantom are not inlined into the sample path.
    public void _ShowPhantom()
    {
        phantom.Show(frontCrossing, _radius, isStrike);
        if (_resultKnown) phantom.ShowResult(_resultStrike, _resultSwing, _resultContact);
    }

    // The batter's pitch result colours the phantom on every client: the batter's client tells its
    // own, the others what they received of it. Until then the phantom shows this client's zone result.
    public void ApplyResult(bool strike, bool swing, bool contact)
    {
        _resultKnown = true;
        _resultStrike = strike;
        _resultSwing = swing;
        _resultContact = contact;
        if (hasResult && hasFrontCrossing && phantom != null) phantom.ShowResult(strike, swing, contact);
    }

    // Input is the pre-impact state, never the post-contact Rigidbody velocity. bounceVelocity is
    // the velocity the bounce left the ball with: the plate watch starts at the contact with it, so
    // a ball that bounces just before the plate's middle and passes it within the next physics step
    // is still told (a watch from the next sample would miss that crossing).
    public void NotifyGroundContact(double time, Vector3 position, Vector3 velocity, Vector3 spin, Vector3 bounceVelocity)
    {
        FlushSkipped();
        if (!tracking || hasResult) return;
        AcceptSample(time, position, velocity);
        if (hasResult) return;
        bounced = true;
        hasResult = true;
        isStrike = false;
        resultTime = time;
        tracking = false;
        if (!hasFrontCrossing) PredictCrossings(time, position, velocity, spin, true);
        if (hasFrontCrossing)
        {
            float x = Vector3.Dot(frontCrossing - _origin, _right);
            frontCrossing = _origin + _forward * _depth + _right * x + Vector3.up * _radius;
            ShowResult();
        }
        // The flight after the bounce starts at the contact, with the velocity the bounce gave it.
        _plateWatch = resultListener != null;
        _watchHasPrevious = true;
        _watchTime = time;
        _watchPosition = position;
        _watchVelocity = bounceVelocity;
        NotifyResultListener();
    }

    // Future contact callers provide the last state before the ball was hit.
    public void NotifyContact(double time, Vector3 position, Vector3 velocity, Vector3 spin)
    {
        FlushSkipped();
        if (_plateWatch)
        {
            // A bounced pitch hit before it reached the plate.
            contactEnded = true;
            NotifyPlateListener();
            return;
        }
        if (!tracking || hasResult) return;
        AcceptSample(time, position, velocity);
        if (hasResult) return;
        tracking = false;
        contactEnded = true;
        PredictCrossings(time, position, velocity, spin, false);
        if (hasResult) ShowResult();
        NotifyResultListener();
    }

    private void PredictCrossings(double time, Vector3 position, Vector3 velocity, Vector3 spin, bool frontOnly)
    {
        PredictCrossings(time, position, velocity, spin, frontOnly, Time.fixedDeltaTime, Physics.gravity);
    }

    // Steps the Ball's flight model from a state at fixed time `time`, which is at flight
    // time _wakeStartElapsed + (float)(time - _wakeStartTime) for the pitch's wake.
    private void PredictCrossings(double time, Vector3 position, Vector3 velocity, Vector3 spin, bool frontOnly,
        float dt, Vector3 gravity)
    {
        PredictCrossingsAt(time, _wakeStartElapsed + (float)(time - _wakeStartTime), position, velocity, spin, frontOnly, dt, gravity);
    }

    // Steps from a state at fixed time `time` that is at flight time `flightTime` of the pitch.
    private void PredictCrossingsAt(double time, float flightTime, Vector3 position, Vector3 velocity, Vector3 spin,
        bool frontOnly, float dt, Vector3 gravity)
    {
        if (flight == null) return;
        if (dt <= 0f) return;
        BallWake wake = BallAerodynamics.PrepareWake(_wakeProfile, spin);
        for (int i = 0; i < 500; i++)
        {
            BallFlightState state = new BallFlightState();
            state.position = position;
            state.velocity = velocity;
            state.time = flightTime + i * dt;
            state = BallFlightModel.Step(state, spin, gravity, flight.dragCoefficient, flight.magnusCoefficient, wake, dt);
            Vector3 nextVelocity = state.velocity;
            Vector3 nextPosition = state.position;
            if (!hasFrontCrossing)
            {
                float u = CrossingFraction(position, velocity, nextPosition, nextVelocity, dt,
                    _origin + _forward * _depth, _forward);
                if (u >= 0f)
                {
                    frontCrossing = Hermite(position, velocity, nextPosition, nextVelocity, dt, u);
                    hasFrontCrossing = true;
                }
            }
            if (frontOnly && hasFrontCrossing) return;
            if (!frontOnly && !hasResult)
            {
                float u = CrossingFraction(position, velocity, nextPosition, nextVelocity, dt,
                    _origin + _forward * (_depth * 0.5f), _forward);
                if (u >= 0f)
                {
                    resultCrossing = Hermite(position, velocity, nextPosition, nextVelocity, dt, u);
                    resultTime = time + dt * u;
                    isStrike = StrikeZoneGeometry.ContainsBall(resultCrossing, _radius, _origin, _right,
                        _width, _bottom, _top);
                    hasResult = true;
                    return;
                }
            }
            position = nextPosition;
            velocity = nextVelocity;
            time += dt;
        }
    }

    private Vector3 Hermite(Vector3 p0, Vector3 v0, Vector3 p1, Vector3 v1, float dt, float u)
    {
        return PitchPathMath.Hermite(p0, v0, p1, v1, dt, u);
    }

    // The first positive-to-negative crossing of the plane (PitchPathMath).
    private float CrossingFraction(Vector3 p0, Vector3 v0, Vector3 p1, Vector3 v1,
        float dt, Vector3 plane, Vector3 normal)
    {
        return PitchPathMath.CrossingFraction(p0, v0, p1, v1, dt, plane, normal);
    }
}
