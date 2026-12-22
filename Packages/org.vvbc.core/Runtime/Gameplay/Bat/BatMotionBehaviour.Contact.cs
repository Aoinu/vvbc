using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

public partial class BatMotionBehaviour
{
    private const int ContactHistoryCapacity = 32;
    private const int MeasuredHistoryCapacity = 128;
    [SerializeField] private float contactMaxLinearSpeed = 100f;
    [SerializeField] private float contactMaxAngularSpeed = 125f;
    [SerializeField] private float contactMaxSampleGap = 0.15f;
    // Local times are doubles (Time.timeAsDouble); durations are float differences of them
    // (docs/development/udon-pitfall-hardening.md, A1).
    private readonly double[] _contactTimes = new double[ContactHistoryCapacity];
    private readonly Vector3[] _contactPositions = new Vector3[ContactHistoryCapacity];
    private readonly Quaternion[] _contactRotations = new Quaternion[ContactHistoryCapacity];
    private readonly Vector3[] _contactVelocities = new Vector3[ContactHistoryCapacity];
    private readonly Vector3[] _contactAngularVelocities = new Vector3[ContactHistoryCapacity];
    private readonly Vector3[] _contactReferencePositions = new Vector3[ContactHistoryCapacity];
    private readonly Vector3[] _contactReferenceVelocities = new Vector3[ContactHistoryCapacity];
    private readonly Vector3[] _contactLeftPositions = new Vector3[ContactHistoryCapacity];
    private readonly Vector3[] _contactRightPositions = new Vector3[ContactHistoryCapacity];
    private readonly Quaternion[] _contactLeftRotations = new Quaternion[ContactHistoryCapacity];
    private readonly Quaternion[] _contactRightRotations = new Quaternion[ContactHistoryCapacity];
    private readonly bool[] _contactHandsValid = new bool[ContactHistoryCapacity];
    // World distance between the two hands for a two-hand free pose, else -1.
    private readonly float[] _contactHandDistances = new float[ContactHistoryCapacity];
    // Written by SolveOwnerPose for the pose it has just applied.
    private float _poseHandDistance = -1f;
    private float _poseLowerGripY;
    private int _contactNext, _contactCount;
    // Keep frame differences separate from the velocities used for Hermite
    // reconstruction: that history backfills its first velocity.
    private readonly double[] _measuredTimes = new double[MeasuredHistoryCapacity];
    private readonly float[] _measuredReferenceSpeeds = new float[MeasuredHistoryCapacity];
    private readonly float[] _measuredAngularSpeeds = new float[MeasuredHistoryCapacity];
    private int _measuredNext, _measuredCount;
    public double measuredOldestTime;
    public double measuredLatestTime;
    public float measuredPeakReferenceSpeed;
    public float measuredPeakAngularSpeed;
    private UdonBehaviour[] _contactListeners = new UdonBehaviour[0];
    private bool[] _contactListenerActive = new bool[0];
    public double contactLatestTime;
    public double contactPreviousTime;
    public double contactOldestTime;
    public int contactRevision;
    public int contactHistoryRevision;
    // Contact origin (Body root) and its velocity. The root field remains for
    // Feedback phantom placement and is the same point.
    public Vector3 contactSamplePosition;
    public Vector3 contactSampleRootPosition;
    public Quaternion contactSampleRotation;
    public Vector3 contactSampleVelocity;
    public Vector3 contactSampleAngularVelocity;
    public Vector3 contactSampleReferenceVelocity;
    public float invalidWindowSeconds = 0.12f;
    public float oneHandMovingDistance = 0.10f;
    public float oneHandStillDistance = 0.015f;
    public float wristStillDistance = 0.04f;
    public float wristRotationDegrees = 25f;
    public float pushDistance = 0.12f;
    public float pushMaximumRotation = 10f;
    public float handSpikeSpeed = 25f;
    public float wristMinimumPower = 0.55f;
    public float pushMinimumDirectionDot = 0.9f;
    public float oneHandPowerCap = 0.40f;
    public float wristPowerCap = 0.30f;
    public float pushPowerCap = 0.35f;
    public float spikePowerCap = 0.20f;
    // 0 None, 1 one-hand, 2 wrist, 3 push, 4 tracking spike.
    public int contactPowerCapReason;

    public int LocalHeldHands()
    {
        if (_mode != LocalHeld) return 0;
        int mask = 0;
        if (lowerHand == BatGripConstants.HandLeft || upperHand == BatGripConstants.HandLeft) mask |= 1;
        if (lowerHand == BatGripConstants.HandRight || upperHand == BatGripConstants.HandRight) mask |= 2;
        return mask;
    }

    public void RegisterContactListener(UdonBehaviour listener, bool active)
    {
        if (listener == null) return;
        bool wasActive = HasActiveContactListener();
        for (int i = 0; i < _contactListeners.Length; i++)
        {
            if (_contactListeners[i] != listener) continue;
            _contactListenerActive[i] = active;
            if (!wasActive && swingPoseListener == null && HasActiveContactListener()) ResetContactHistory();
            return;
        }
        UdonBehaviour[] listeners = new UdonBehaviour[_contactListeners.Length + 1];
        bool[] activeStates = new bool[listeners.Length];
        for (int i = 0; i < _contactListeners.Length; i++)
        {
            listeners[i] = _contactListeners[i];
            activeStates[i] = _contactListenerActive[i];
        }
        listeners[listeners.Length - 1] = listener;
        activeStates[activeStates.Length - 1] = active;
        _contactListeners = listeners;
        _contactListenerActive = activeStates;
        if (!wasActive && swingPoseListener == null && HasActiveContactListener()) ResetContactHistory();
    }

    // A listener that goes away (a LocalRig ending) is removed, together with destroyed ones.
    public void UnregisterContactListener(UdonBehaviour listener)
    {
        int keep = 0;
        for (int i = 0; i < _contactListeners.Length; i++)
            if (_contactListeners[i] != null && _contactListeners[i] != listener) keep++;
        if (keep == _contactListeners.Length) return;
        UdonBehaviour[] listeners = new UdonBehaviour[keep];
        bool[] activeStates = new bool[keep];
        int n = 0;
        for (int i = 0; i < _contactListeners.Length; i++)
        {
            if (_contactListeners[i] == null || _contactListeners[i] == listener) continue;
            listeners[n] = _contactListeners[i];
            activeStates[n] = _contactListenerActive[i];
            n++;
        }
        _contactListeners = listeners;
        _contactListenerActive = activeStates;
    }

    public int ContactListenerCount() { return _contactListeners.Length; }

    public void SetContactListenerActive(UdonBehaviour listener, bool active)
    {
        bool wasActive = HasActiveContactListener();
        for (int i = 0; i < _contactListeners.Length; i++)
            if (_contactListeners[i] == listener) _contactListenerActive[i] = active;
        if (!wasActive && swingPoseListener == null && HasActiveContactListener()) ResetContactHistory();
    }

    private bool HasActiveContactListener()
    {
        for (int i = 0; i < _contactListeners.Length; i++)
            if (_contactListenerActive[i] && _contactListeners[i] != null) return true;
        return false;
    }

    // The Bat's own colliders do not change at runtime; they are looked up once.
    private bool _ballIgnoreCollidersKnown;
    private Collider _ballIgnoreBody, _ballIgnoreGripA, _ballIgnoreGripB;

    public void IgnoreBallCollision(Collider ballCollider)
    {
        if (ballCollider == null) return;
        if (!_ballIgnoreCollidersKnown)
        {
            _ballIgnoreBody = body != null ? body.GetComponent<Collider>() : null;
            _ballIgnoreGripA = gripA != null ? gripA.GetComponent<Collider>() : null;
            _ballIgnoreGripB = gripB != null ? gripB.GetComponent<Collider>() : null;
            _ballIgnoreCollidersKnown = true;
        }
        if (_ballIgnoreBody != null) Physics.IgnoreCollision(ballCollider, _ballIgnoreBody, true);
        if (_ballIgnoreGripA != null) Physics.IgnoreCollision(ballCollider, _ballIgnoreGripA, true);
        if (_ballIgnoreGripB != null) Physics.IgnoreCollision(ballCollider, _ballIgnoreGripB, true);
    }

    private void ResetContactHistory()
    {
        contactHistoryRevision++;
        _contactSkipped = false;
        _contactTrackHands = 0;
        _contactNext = 0;
        _contactCount = 0;
        _measuredNext = 0;
        _measuredCount = 0;
        measuredOldestTime = 0f;
        measuredLatestTime = 0f;
        contactLatestTime = 0f;
        contactPreviousTime = 0f;
        contactOldestTime = 0f;
    }

    // The occupied plate is the sole consumer of this exact frame. Unlike the
    // interpolator scratch fields these are not changed by collision queries.
    [HideInInspector] public UdonBehaviour swingPoseListener;
    [HideInInspector] public Vector3 swingRoot, swingSweet, swingLeft, swingRight;
    [HideInInspector] public Quaternion swingRotation, swingLeftRotation, swingRightRotation;
    [HideInInspector] public int swingGrip, swingHands;
    // Local time of the published pose. It is contactLatestTime except for a pose left out of
    // the contact history, which the swing judgment still observes as before.
    [HideInInspector] public double swingTime;
    private void PublishSwingPose(double time, Vector3 root, Quaternion rotation, Vector3 sweet)
    {
        swingTime = time;
        swingRoot = root;
        swingRotation = rotation;
        swingSweet = sweet;
        swingGrip = gripState * 100 + lowerHand * 10 + upperHand;
        swingPoseListener.SendCustomEvent("_OnSwingPose");
    }

    // A held Bat follows the GripA/B pickups. On some frames the pickups have not moved yet
    // while hand tracking has (device logs 2026-12-17: about 4% of swing frames, never two in a
    // row), and the frame difference then reads a near-zero speed that becomes the raw Power at
    // a contact. Such a pose stays out of the contact history once, so the next sample's
    // difference spans both frames.
    private const float StaleHandMinimumDistance = 0.01f;
    private const float StaleBatDistanceRatio = 0.1f;
    private bool _contactSkipped;
    private int _contactTrackHands;
    private Vector3 _contactTrackLeft, _contactTrackRight;
    [HideInInspector] public int contactSkippedPoses;

    // reference is the sweet spot now; hands, left and right are this frame's hand tracking.
    private bool IsStaleProxyPose(Vector3 reference, int hands, Vector3 left, Vector3 right)
    {
        if (_contactSkipped || _contactCount == 0) return false;
        int both = hands & _contactTrackHands;
        float handMove = 0f;
        if ((both & 1) != 0) handMove = Vector3.Distance(left, _contactTrackLeft);
        if ((both & 2) != 0) handMove = Mathf.Max(handMove, Vector3.Distance(right, _contactTrackRight));
        if (handMove < StaleHandMinimumDistance) return false;
        int last = (_contactNext - 1 + ContactHistoryCapacity) % ContactHistoryCapacity;
        return Vector3.Distance(reference, _contactReferencePositions[last]) <= StaleBatDistanceRatio * handMove;
    }

    private void RecordContactPose(double time)
    {
        if (body == null) return;
        // The driven Transform has just moved in PostLateUpdate. Contact uses the
        // Body origin, fixed at the model root, as its geometric origin; it is
        // independent of Rigidbody.centerOfMass, which PhysX recomputes from the
        // collider state when the released Bat becomes dynamic.
        Vector3 core = body.transform.position;
        Quaternion rotation = body.transform.rotation;
        Vector3 reference = body.transform.TransformPoint(new Vector3(0f, SweetSpotLocalY(), 0f));
        if (!ContactFiniteTime(time) || !ContactFiniteVector(core) || !ContactFiniteVector(reference) ||
            !ContactFinite(rotation.x) || !ContactFinite(rotation.y) ||
            !ContactFinite(rotation.z) || !ContactFinite(rotation.w) || Quaternion.Dot(rotation, rotation) < 0.0001f)
        {
            ResetContactHistory();
            return;
        }
        int hands = 0;
        Vector3 leftPosition = Vector3.zero, rightPosition = Vector3.zero;
        Quaternion leftRotation = Quaternion.identity, rightRotation = Quaternion.identity;
        if (_owner != null)
        {
            VRCPlayerApi.TrackingData left = _owner.GetTrackingData(VRCPlayerApi.TrackingDataType.LeftHand);
            VRCPlayerApi.TrackingData right = _owner.GetTrackingData(VRCPlayerApi.TrackingDataType.RightHand);
            if (ContactFiniteVector(left.position) && ContactFinite(left.rotation.x) && ContactFinite(left.rotation.y) &&
                ContactFinite(left.rotation.z) && ContactFinite(left.rotation.w) && Quaternion.Dot(left.rotation, left.rotation) > 0.0001f)
            {
                hands = 1;
                leftPosition = left.position;
                leftRotation = left.rotation;
            }
            if (ContactFiniteVector(right.position) && ContactFinite(right.rotation.x) && ContactFinite(right.rotation.y) &&
                ContactFinite(right.rotation.z) && ContactFinite(right.rotation.w) && Quaternion.Dot(right.rotation, right.rotation) > 0.0001f)
            {
                hands |= 2;
                rightPosition = right.position;
                rightRotation = right.rotation;
            }
        }
        swingHands = hands;
        if ((hands & 1) != 0) { swingLeft = leftPosition; swingLeftRotation = leftRotation; }
        if ((hands & 2) != 0) { swingRight = rightPosition; swingRightRotation = rightRotation; }
        if (_contactCount > 0)
        {
            float gap = (float)(time - _contactTimes[(_contactNext - 1 + ContactHistoryCapacity) % ContactHistoryCapacity]);
            if (gap > 0f && gap <= contactMaxSampleGap && IsStaleProxyPose(reference, hands, leftPosition, rightPosition))
            {
                _contactSkipped = true;
                contactSkippedPoses++;
                if (swingPoseListener != null) PublishSwingPose(time, core, rotation, reference);
                return;
            }
        }
        _contactSkipped = false;
        Vector3 velocity = Vector3.zero;
        Vector3 angularVelocity = Vector3.zero;
        Vector3 referenceVelocity = Vector3.zero;
        bool measured = false;
        if (_contactCount > 0)
        {
            int last = (_contactNext - 1 + ContactHistoryCapacity) % ContactHistoryCapacity;
            float dt = (float)(time - _contactTimes[last]);
            if (dt <= 0f || dt > contactMaxSampleGap)
            {
                ResetContactHistory();
            }
            else
            {
                velocity = (core - _contactPositions[last]) / dt;
                angularVelocity = BatKinematics.AngularVelocity(_contactRotations[last], rotation, dt);
                referenceVelocity = (reference - _contactReferencePositions[last]) / dt;
                if (!ContactFiniteVector(velocity) || !ContactFiniteVector(angularVelocity) ||
                    !ContactFiniteVector(referenceVelocity) || velocity.magnitude > contactMaxLinearSpeed ||
                    referenceVelocity.magnitude > contactMaxLinearSpeed || angularVelocity.magnitude > contactMaxAngularSpeed)
                {
                    ResetContactHistory();
                    velocity = Vector3.zero;
                    angularVelocity = Vector3.zero;
                    referenceVelocity = Vector3.zero;
                }
                else if (_contactCount == 1)
                {
                    _contactVelocities[last] = velocity;
                    _contactAngularVelocities[last] = angularVelocity;
                    _contactReferenceVelocities[last] = referenceVelocity;
                }
                if (_contactCount > 0) measured = true;
            }
        }
        if (measured) RecordMeasuredSpeed(time, referenceVelocity.magnitude, angularVelocity.magnitude * Mathf.Rad2Deg);
        _contactTimes[_contactNext] = time;
        _contactPositions[_contactNext] = core;
        _contactRotations[_contactNext] = rotation;
        _contactVelocities[_contactNext] = velocity;
        _contactAngularVelocities[_contactNext] = angularVelocity;
        _contactReferencePositions[_contactNext] = reference;
        _contactReferenceVelocities[_contactNext] = referenceVelocity;
        _contactHandsValid[_contactNext] = hands == 3;
        _contactHandDistances[_contactNext] = _poseHandDistance;
        if (hands == 3)
        {
            _contactLeftPositions[_contactNext] = leftPosition;
            _contactRightPositions[_contactNext] = rightPosition;
            _contactLeftRotations[_contactNext] = leftRotation;
            _contactRightRotations[_contactNext] = rightRotation;
        }
        _contactTrackHands = hands;
        _contactTrackLeft = leftPosition;
        _contactTrackRight = rightPosition;
        contactPreviousTime = _contactCount > 0 ? _contactTimes[(_contactNext - 1 + ContactHistoryCapacity) % ContactHistoryCapacity] : time;
        contactLatestTime = time;
        _contactNext = (_contactNext + 1) % ContactHistoryCapacity;
        if (_contactCount < ContactHistoryCapacity) _contactCount++;
        contactOldestTime = _contactTimes[(_contactNext - _contactCount + ContactHistoryCapacity) % ContactHistoryCapacity];
        if (swingPoseListener != null) PublishSwingPose(time, core, rotation, reference);
        if (_contactCount >= 2)
            for (int i = 0; i < _contactListeners.Length; i++)
                if (_contactListenerActive[i] && _contactListeners[i] != null)
                    _contactListeners[i].SendCustomEvent("OnBatContactPose");
    }

    private void RecordMeasuredSpeed(double time, float referenceSpeed, float angularSpeedDegrees)
    {
        _measuredTimes[_measuredNext] = time;
        _measuredReferenceSpeeds[_measuredNext] = referenceSpeed;
        _measuredAngularSpeeds[_measuredNext] = angularSpeedDegrees;
        _measuredNext = (_measuredNext + 1) % MeasuredHistoryCapacity;
        if (_measuredCount < MeasuredHistoryCapacity) _measuredCount++;
        measuredOldestTime = _measuredTimes[(_measuredNext - _measuredCount + MeasuredHistoryCapacity) % MeasuredHistoryCapacity];
        measuredLatestTime = time;
    }

    // Samples are timestamped at the end of each measured frame interval.
    // Callers must accumulate before old samples leave this bounded history.
    public bool TryGetMeasuredPeaks(double start, double end)
    {
        measuredPeakReferenceSpeed = 0f;
        measuredPeakAngularSpeed = 0f;
        if (!ContactFiniteTime(start) || !ContactFiniteTime(end) || end < start) return false;
        bool found = false;
        int first = (_measuredNext - _measuredCount + MeasuredHistoryCapacity) % MeasuredHistoryCapacity;
        for (int i = 0; i < _measuredCount; i++)
        {
            int index = (first + i) % MeasuredHistoryCapacity;
            double time = _measuredTimes[index];
            if (time < start || time > end) continue;
            found = true;
            measuredPeakReferenceSpeed = Mathf.Max(measuredPeakReferenceSpeed, _measuredReferenceSpeeds[index]);
            measuredPeakAngularSpeed = Mathf.Max(measuredPeakAngularSpeed, _measuredAngularSpeeds[index]);
        }
        return found;
    }

    public double NextContactSampleTime(double time, double limit)
    {
        int first = (_contactNext - _contactCount + ContactHistoryCapacity) % ContactHistoryCapacity;
        double next = limit;
        for (int i = _contactCount - 1; i >= 0; i--)
        {
            double candidate = _contactTimes[(first + i) % ContactHistoryCapacity];
            if (candidate <= time) break;
            if (candidate < next) next = candidate;
        }
        return next;
    }

    public bool TrySampleContactPose(double time, float maxExtrapolation)
    {
        if (_contactCount < 2 || !ContactFiniteTime(time) || !ContactFinite(maxExtrapolation)) return false;
        int first = (_contactNext - _contactCount + ContactHistoryCapacity) % ContactHistoryCapacity;
        if (time < _contactTimes[first]) return false;
        for (int i = _contactCount - 1; i >= 0; i--)
        {
            int current = (first + i) % ContactHistoryCapacity;
            if (time > _contactTimes[current]) continue;
            int previous = i == 0 ? current : (current - 1 + ContactHistoryCapacity) % ContactHistoryCapacity;
            if (time < _contactTimes[previous]) continue;
            float dt = (float)(_contactTimes[current] - _contactTimes[previous]);
            if (dt <= 0f)
            {
                contactSamplePosition = _contactPositions[current];
                contactSampleRotation = _contactRotations[current];
                contactSampleRootPosition = contactSamplePosition;
                contactSampleVelocity = _contactVelocities[current];
                contactSampleAngularVelocity = _contactAngularVelocities[current];
                contactSampleReferenceVelocity = _contactReferenceVelocities[current];
                return true;
            }
            float u = (float)(time - _contactTimes[previous]) / dt;
            float u2 = u * u; float u3 = u2 * u;
            contactSamplePosition = (2f * u3 - 3f * u2 + 1f) * _contactPositions[previous] +
                (u3 - 2f * u2 + u) * dt * _contactVelocities[previous] +
                (-2f * u3 + 3f * u2) * _contactPositions[current] + (u3 - u2) * dt * _contactVelocities[current];
            contactSampleVelocity = ((6f * u2 - 6f * u) * _contactPositions[previous] +
                (3f * u2 - 4f * u + 1f) * dt * _contactVelocities[previous] +
                (-6f * u2 + 6f * u) * _contactPositions[current] +
                (3f * u2 - 2f * u) * dt * _contactVelocities[current]) / dt;
            contactSampleRotation = Quaternion.Slerp(_contactRotations[previous], _contactRotations[current], u);
            contactSampleRootPosition = contactSamplePosition;
            contactSampleAngularVelocity = Vector3.Lerp(_contactAngularVelocities[previous], _contactAngularVelocities[current], u);
            contactSampleReferenceVelocity = Vector3.Lerp(_contactReferenceVelocities[previous], _contactReferenceVelocities[current], u);
            return true;
        }
        int lastIndex = (_contactNext - 1 + ContactHistoryCapacity) % ContactHistoryCapacity;
        float elapsed = (float)(time - _contactTimes[lastIndex]);
        if (elapsed < 0f || elapsed > Mathf.Min(Mathf.Max(0f, maxExtrapolation), 0.03f)) return false;
        contactSampleVelocity = _contactVelocities[lastIndex];
        contactSampleAngularVelocity = _contactAngularVelocities[lastIndex];
        contactSampleReferenceVelocity = _contactReferenceVelocities[lastIndex];
        contactSamplePosition = _contactPositions[lastIndex] + contactSampleVelocity * elapsed;
        float speed = contactSampleAngularVelocity.magnitude;
        contactSampleRotation = speed > 0.00001f
            ? Quaternion.AngleAxis(speed * elapsed * Mathf.Rad2Deg, contactSampleAngularVelocity / speed) * _contactRotations[lastIndex]
            : _contactRotations[lastIndex];
        contactSampleRootPosition = contactSamplePosition;
        return true;
    }

    // Bunt Pattern B: upper hand position as a fraction of Bat length at the
    // given contact time, from the recorded grip of the bracketing samples.
    // NaN when either sample was not a two-hand free (non-Lock) pose.
    public float ContactUpperGripFraction(double time)
    {
        if (_contactCount < 1 || !ContactFiniteTime(time)) return float.NaN;
        int first = (_contactNext - _contactCount + ContactHistoryCapacity) % ContactHistoryCapacity;
        int last = (_contactNext - 1 + ContactHistoryCapacity) % ContactHistoryCapacity;
        if (time < _contactTimes[first]) return float.NaN;
        float distance = _contactHandDistances[last];
        if (time < _contactTimes[last])
        {
            distance = -1f;
            for (int i = _contactCount - 1; i >= 1; i--)
            {
                int current = (first + i) % ContactHistoryCapacity;
                int previous = (current - 1 + ContactHistoryCapacity) % ContactHistoryCapacity;
                if (time < _contactTimes[previous]) continue;
                float a = _contactHandDistances[previous];
                float b = _contactHandDistances[current];
                if (a < 0f || b < 0f) return float.NaN;
                float span = (float)(_contactTimes[current] - _contactTimes[previous]);
                distance = span > 0f ? Mathf.Lerp(a, b, (float)(time - _contactTimes[previous]) / span) : b;
                break;
            }
        }
        if (distance < 0f) return float.NaN;
        return BattingAssist.UpperGripFraction(_poseLowerGripY, ContactPlaneDistanceToLocalY(distance), batLength);
    }

    private bool ContactFinite(float x) { return !float.IsNaN(x) && x <= float.MaxValue && x >= -float.MaxValue; }
    private bool ContactFiniteTime(double x) { return !double.IsNaN(x) && x <= double.MaxValue && x >= -double.MaxValue; }
    private bool ContactFiniteVector(Vector3 v) { return ContactFinite(v.x) && ContactFinite(v.y) && ContactFinite(v.z); }

    // A short hand-history window only caps clear cases. Missing history does
    // not classify a normal swing as invalid.
    public float ContactPowerCap(double time, Vector3 centerDirection, float rawPower)
    {
        contactPowerCapReason = 0;
        if (_contactCount < 2 || invalidWindowSeconds <= 0f) return 1f;
        int first = (_contactNext - _contactCount + ContactHistoryCapacity) % ContactHistoryCapacity;
        int end = -1; int next = -1; int start = -1;
        for (int i = 0; i < _contactCount; i++)
        {
            int index = (first + i) % ContactHistoryCapacity;
            if (_contactTimes[index] <= time) end = index;
            else if (next < 0) next = index;
            if (_contactTimes[index] <= time - invalidWindowSeconds) start = index;
        }
        if (start < 0 || end < 0 || start == end || !_contactHandsValid[start] || !_contactHandsValid[end]) return 1f;
        int check = start;
        while (check != end)
        {
            check = (check + 1) % ContactHistoryCapacity;
            if (!_contactHandsValid[check]) return 1f;
        }
        float dt = (float)(time - _contactTimes[start]);
        if (dt <= 0f) return 1f;
        Vector3 leftPosition = _contactLeftPositions[end];
        Vector3 rightPosition = _contactRightPositions[end];
        Quaternion leftRotation = _contactLeftRotations[end];
        Quaternion rightRotation = _contactRightRotations[end];
        Quaternion batRotation = _contactRotations[end];
        int spikeStart = (end - 1 + ContactHistoryCapacity) % ContactHistoryCapacity;
        int spikeEnd = end;
        if (next >= 0)
        {
            if (!_contactHandsValid[next]) return 1f;
            float span = (float)(_contactTimes[next] - _contactTimes[end]);
            if (span <= 0f) return 1f;
            float fraction = Mathf.Clamp01((float)(time - _contactTimes[end]) / span);
            leftPosition = Vector3.Lerp(leftPosition, _contactLeftPositions[next], fraction);
            rightPosition = Vector3.Lerp(rightPosition, _contactRightPositions[next], fraction);
            leftRotation = Quaternion.Slerp(leftRotation, _contactLeftRotations[next], fraction);
            rightRotation = Quaternion.Slerp(rightRotation, _contactRightRotations[next], fraction);
            batRotation = Quaternion.Slerp(batRotation, _contactRotations[next], fraction);
            spikeStart = end;
            spikeEnd = next;
        }
        else if (time > _contactTimes[end]) return 1f;
        Vector3 dl = leftPosition - _contactLeftPositions[start];
        Vector3 dr = rightPosition - _contactRightPositions[start];
        float l = dl.magnitude; float r = dr.magnitude;
        float lr = BatVisualCorrection.RotationAngleDegrees(_contactLeftRotations[start], leftRotation);
        float rr = BatVisualCorrection.RotationAngleDegrees(_contactRightRotations[start], rightRotation);
        float cap = 1f;
        if ((l >= oneHandMovingDistance && r <= oneHandStillDistance) ||
            (r >= oneHandMovingDistance && l <= oneHandStillDistance)) { cap = oneHandPowerCap; contactPowerCapReason = 1; }
        if (l <= wristStillDistance && r <= wristStillDistance && lr >= wristRotationDegrees &&
            rr >= wristRotationDegrees && rawPower >= wristMinimumPower)
        { if (cap > wristPowerCap) contactPowerCapReason = 2; cap = Mathf.Min(cap, wristPowerCap); }
        Vector3 forward = centerDirection - Vector3.Dot(centerDirection, Vector3.up) * Vector3.up;
        if (forward.sqrMagnitude > 0.0001f && l >= pushDistance && r >= pushDistance &&
            lr <= pushMaximumRotation && rr <= pushMaximumRotation &&
            BatVisualCorrection.RotationAngleDegrees(_contactRotations[start], batRotation) <= pushMaximumRotation &&
            Vector3.Dot(dl.normalized, forward.normalized) > pushMinimumDirectionDot && Vector3.Dot(dr.normalized, forward.normalized) > pushMinimumDirectionDot)
        { if (cap > pushPowerCap) contactPowerCapReason = 3; cap = Mathf.Min(cap, pushPowerCap); }
        if (spikeEnd != first && _contactHandsValid[spikeStart] && _contactHandsValid[spikeEnd])
        {
            float spikeDt = (float)(_contactTimes[spikeEnd] - _contactTimes[spikeStart]);
            if (spikeDt > 0f && (Vector3.Distance(_contactLeftPositions[spikeEnd], _contactLeftPositions[spikeStart]) / spikeDt > handSpikeSpeed ||
                Vector3.Distance(_contactRightPositions[spikeEnd], _contactRightPositions[spikeStart]) / spikeDt > handSpikeSpeed))
            { if (cap > spikePowerCap) contactPowerCapReason = 4; cap = Mathf.Min(cap, spikePowerCap); }
        }
        return cap;
    }
}
