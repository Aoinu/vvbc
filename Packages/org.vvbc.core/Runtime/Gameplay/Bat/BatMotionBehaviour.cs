using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class BatMotionBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "BatMotionBehaviour", "none" };
    private double[] _vvbcStats = new double[14];
    private int _vvbcDepth;
    private double _vvbcWeight;
    // Counts an outermost call; returns the start time when it is timed (sampled events: one call in 16), else -1.
    private double VvbcBegin(bool sampled)
    {
        _vvbcDepth++;
        if (_vvbcDepth > 1) return -1.0;
        _vvbcStats[8] += 1.0;
        _vvbcWeight = 1.0;
        if (sampled)
        {
            double count = _vvbcStats[13] + 1.0;
            _vvbcStats[13] = count;
            if (((int)count & 15) != 1) return -1.0;
            _vvbcWeight = 16.0;
        }
        return Time.realtimeSinceStartupAsDouble;
    }
    private void VvbcEnd(double start)
    {
        _vvbcDepth--;
        if (start < 0.0) return;
        double now = Time.realtimeSinceStartupAsDouble;
        double elapsed = now - start;
        _vvbcStats[9] += 1.0;
        _vvbcStats[10] += elapsed;
        _vvbcStats[11] += elapsed * _vvbcWeight;
        if (elapsed > _vvbcStats[12]) _vvbcStats[12] = elapsed;
        if (_vvbcStats[1] == 0.0)
        {
            // First period: spread the flushes of Behaviours that start in the same frame.
            _vvbcStats[0] = start;
            _vvbcStats[1] = now + 10.0 + (now * 100000.0) % 10.0;
        }
        else if (now >= _vvbcStats[1])
        {
            // Log one frame later, outside every measured interval.
            _vvbcStats[1] = now + 10.0;
            SendCustomEventDelayedFrames(nameof(_VvbcFlush), 1);
        }
    }
    // Writes one CPU line for the component (and one NET line), then starts the next period.
    public void _VvbcFlush()
    {
        double now = Time.realtimeSinceStartupAsDouble;
        string head = " t0=" + VvbcFixed(_vvbcStats[0], 3) + " t1=" + VvbcFixed(now, 3) + " component=" + _vvbcNames[0]
            + " obj=" + gameObject.name.Replace(' ', '_') + " id=" + gameObject.GetInstanceID();
        double calls = _vvbcStats[8];
        if (calls > 0.0)
        {
            Debug.Log("[VVBC-PROF] type=CPU" + head + " calls=" + (int)calls + " samples=" + (int)_vvbcStats[9]
                + " total_ms=" + VvbcFixed(_vvbcStats[11] * 1000.0, 3)
                + " avg_us=" + VvbcFixed(_vvbcStats[11] / calls * 1000000.0, 1)
                + " max_us=" + VvbcFixed(_vvbcStats[12] * 1000000.0, 1));
            for (int k = 8; k < 13; k++) _vvbcStats[k] = 0.0;
        }
        _vvbcStats[0] = now;
        _vvbcStats[1] = now + 10.0;
    }
    // Culture-independent fixed-point text (a client locale may use a decimal comma).
    private static string VvbcFixed(double value, int digits)
    {
        long scale = digits >= 3 ? 1000L : digits == 2 ? 100L : 10L;
        bool negative = value < 0.0;
        long scaled = (long)((negative ? -value : value) * scale + 0.5);
        long whole = scaled / scale;
        string fraction = ((int)(scaled - whole * scale)).ToString();
        while (fraction.Length < digits) fraction = "0" + fraction;
        return (negative ? "-" : "") + ((int)whole).ToString() + "." + fraction;
    }
#endif
    private const float PoseEpsilon = 0.0001f;
    public const int Inactive = 0;
    public const int LocalFree = 1;
    public const int LocalHeld = 2;
    public const int RemoteHeld = 3;
    private const int RemoteRelease = 4;

    [SerializeField] private Transform lowerGrip;
    [SerializeField] private Transform upperGrip;
    [SerializeField] private Transform visualRoot;
    [SerializeField] private Rigidbody body;
    [SerializeField] private VRC_Pickup gripA;
    [SerializeField] private VRC_Pickup gripB;
    [Header("Grip Pose")]
    [Range(0.01f, 0.2f)]
    [SerializeField] private float minimumTwoHandSeparation = 0.04f;

    [Header("Remote Grip Pose")]
    [Tooltip("Seconds an observer's Visual takes to return to the ObjectSync Body after the last grip is released.")]
    [SerializeField] private float visualTransitionDuration = 0.15f;
    [Tooltip("Owner: resend the hand-relative grip pose when it moved farther than this (metres) since the last send.")]
    [SerializeField] private float gripPoseResyncDistance = 0.03f;
    [Tooltip("Owner: resend the hand-relative grip pose when it turned more than this (degrees) since the last send.")]
    [SerializeField] private float gripPoseResyncAngle = 10f;

    [Header("Diagnostics")]
    [SerializeField] private bool debugGripTransitions;


    private int _mode;
    // The local player holds this bat now (read-only; the umpire's pitch reporter: no bat in the
    // hands, no swing).
    public bool IsLocallyHeld() { return _mode == LocalHeld; }
    private int gripState;
    private int lowerHand;
    private int upperHand;
    private int stateRevision;
    private int _lowerProxy = BatGripConstants.ProxyA;
    private int _upperProxy = BatGripConstants.ProxyB;
    private int _leftProxy;
    private int _rightProxy;
    private VRCPlayerApi _owner;
    private BatBehaviour _bat;
    private Transform _gripATransform;
    private Transform _gripBTransform;
    // Body relative to the Lower proxy while Locked; Bat reads it after CaptureLock to save it.
    [HideInInspector] public Vector3 lockPositionOffset;
    [HideInInspector] public Quaternion lockRotationOffset = Quaternion.identity;
    private bool _hasLockOffset;
    private float _nextLockedPoseLogTime;
    private Vector3 _dropVelocity;
    private Vector3 _dropAngularVelocity;
    private Vector3 _previousDrivenPosition;
    private Quaternion _previousDrivenRotation = Quaternion.identity;
    private bool _hasPreviousDrivenPose;

    // Owner: what to do with the hand-relative grip pose after the next solved frame.
    private const int GripPoseNone = 0;
    private const int GripPoseCheck = 1;
    private const int GripPoseCapture = 2;
    private int _gripPoseRequest;
    private int _publishedPoseRevision = -1;
    private Vector3 _publishedLowerPosition;
    private Quaternion _publishedLowerRotation = Quaternion.identity;
    private Vector3 _publishedUpperPosition;

    // Observer: the owner's synchronized hand-relative grip pose (see BatBehaviour).
    private int _remotePoseRevision = -1;
    private Vector3 _remoteLowerPosition;
    private Quaternion _remoteLowerRotation = Quaternion.identity;
    private Vector3 _remoteUpperPosition;
    private bool _visualCorrected;
    private bool _transitioning;
    private float _transitionTime;
    private Vector3 _transitionPosition;
    private Quaternion _transitionRotation = Quaternion.identity;


    // Called only on state/authority changes, after the object is enabled.
    public void Configure(int mode, int state, int lower, int upper, int lowerProxy,
        int upperProxy, int leftProxy, int rightProxy, int revision, VRCPlayerApi owner,
        bool resetVelocity, bool solveNow, bool recaptureLock, BatBehaviour controller)
    {
        if (_mode != mode || stateRevision != revision || _lowerProxy != lowerProxy || _upperProxy != upperProxy)
        {
            ResetContactHistory();
            contactRevision++;
        }
        // Every new grip state, Lower role or (re)start of local holding takes a fresh pose:
        // an offset captured for another state is never reused.
        if (mode == LocalHeld && (_mode != LocalHeld || stateRevision != revision ||
            _lowerProxy != lowerProxy || _upperProxy != upperProxy))
            _gripPoseRequest = GripPoseCapture;
        else if (mode != LocalHeld)
            _gripPoseRequest = GripPoseNone;
        if (gripState == BatGripConstants.GripLocked && state != BatGripConstants.GripLocked)
            _hasLockOffset = false;
        // A regrip during the release return switches straight back to the hand bones.
        if (_mode == RemoteRelease && mode == RemoteHeld) _transitioning = false;
        _mode = mode;
        gripState = state;
        lowerHand = lower;
        upperHand = upper;
        _lowerProxy = lowerProxy;
        _upperProxy = upperProxy;
        _leftProxy = leftProxy;
        _rightProxy = rightProxy;
        stateRevision = revision;
        _owner = owner;
        _bat = controller;
        if (_gripATransform == null && gripA != null) _gripATransform = gripA.transform;
        if (_gripBTransform == null && gripB != null) _gripBTransform = gripB.transform;
        if (mode != RemoteHeld) ResetVisualRoot();
        if (recaptureLock && mode == LocalHeld && state == BatGripConstants.GripLocked)
            CaptureLockOffset();
        if (body != null && resetVelocity) ResetVelocityTracking();
        if (solveNow && mode == LocalHeld && SolveOwnerPose() && resetVelocity)
            ResetVelocityTracking();
    }

    public void StopMotion()
    {
        ResetContactHistory();
        _mode = Inactive;
        _hasPreviousDrivenPose = false;
        _dropVelocity = Vector3.zero;
        _dropAngularVelocity = Vector3.zero;
        _hasLockOffset = false;
        _gripPoseRequest = GripPoseNone;
        _publishedPoseRevision = -1;
        _remotePoseRevision = -1;
        ResetVisualRoot();
    }

    // Owner: capture and send the hand-relative grip pose after the next solved frame.
    public void RequestGripPoseCapture()
    {
        if (_mode == LocalHeld) _gripPoseRequest = GripPoseCapture;
    }

    // Owner: compare the current hand-relative pose with the sent one after the next solved frame.
    public void RequestGripPoseCheck()
    {
        if (_mode == LocalHeld && _gripPoseRequest == GripPoseNone) _gripPoseRequest = GripPoseCheck;
    }

    // Observer: the synchronized pose; it is used only while revision matches the grip state.
    public void SetRemoteGripPose(int revision, Vector3 lowerPosition, Quaternion lowerRotation, Vector3 upperPosition)
    {
        _remotePoseRevision = IsValidGripPose(lowerPosition, lowerRotation, upperPosition) ? revision : -1;
        _remoteLowerPosition = lowerPosition;
        _remoteLowerRotation = lowerRotation;
        _remoteUpperPosition = upperPosition;
    }

    private bool IsValidGripPose(Vector3 lowerPosition, Quaternion lowerRotation, Vector3 upperPosition)
    {
        if (!IsFiniteVector(lowerPosition) || !IsFiniteVector(upperPosition)) return false;
        if (!IsFiniteValue(lowerRotation.x) || !IsFiniteValue(lowerRotation.y) ||
            !IsFiniteValue(lowerRotation.z) || !IsFiniteValue(lowerRotation.w)) return false;
        float norm = lowerRotation.x * lowerRotation.x + lowerRotation.y * lowerRotation.y +
            lowerRotation.z * lowerRotation.z + lowerRotation.w * lowerRotation.w;
        return Mathf.Abs(norm - 1f) < 0.01f;
    }

    // Return the observer's Visual from the hand bones to the ObjectSync Body.
    public bool BeginRemoteRelease()
    {
        if (_mode == RemoteRelease) return true;
        if (body == null || visualRoot == null || !NeedsRemoteRelease(_mode, _visualCorrected,
            visualTransitionDuration)) return false;
        _mode = RemoteRelease;
        _transitionPosition = visualRoot.position;
        _transitionRotation = visualRoot.rotation;
        _transitionTime = 0f;
        _transitioning = true;
        return true;
    }

    private bool NeedsRemoteRelease(int mode, bool corrected, float duration)
    {
        return mode == RemoteHeld && duration > 0f && corrected;
    }

    public bool CaptureLock() { return CaptureLockOffset(); }

    // Owner: a saved lock offset, set before Bat commits the resumed Locked state.
    public void SetLockOffset(Vector3 position, Quaternion rotation)
    {
        lockPositionOffset = position;
        lockRotationOffset = rotation;
        _hasLockOffset = true;
    }

    public void ReleaseVelocity()
    {
        if (body == null) return;
        body.velocity = _dropVelocity;
        body.angularVelocity = _dropAngularVelocity;
        _hasPreviousDrivenPose = false;
    }

#if VVBC_PROFILING
    public override void PostLateUpdate()
    {
        double vvbcStart = VvbcBegin(true);
        VvbcBody_PostLateUpdate();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_PostLateUpdate()
#else
    public override void PostLateUpdate()
#endif
    {
        if (_mode == Inactive || body == null) return;
        if (_mode == RemoteRelease)
        {
            if (StepReleaseTransition(Time.deltaTime))
            {
                _mode = Inactive;
                if (_bat != null)
                    _bat.SendCustomEventDelayedFrames(nameof(BatBehaviour._MotionReleaseFinished), 1);
            }
            return;
        }
        if (_mode == RemoteHeld) { UpdateRemoteGripVisual(); return; }
        if (_mode == LocalHeld)
        {
            if (SolveOwnerPose())
            {
                UpdateDropVelocity(Time.deltaTime);
                if (swingPoseListener != null || HasActiveContactListener()) RecordContactPose(Time.timeAsDouble);
                if (_gripPoseRequest != GripPoseNone) UpdatePublishedGripPose();
            }
            else if (swingPoseListener != null || HasActiveContactListener()) ResetContactHistory();
        }
        FollowAvailableProxy(_lowerProxy, lowerGrip);
        if (_mode == LocalHeld) FollowAvailableProxy(_upperProxy, upperGrip);
    }

    private void FollowAvailableProxy(int proxy, Transform anchor)
    {
        if (anchor == null || proxy == _leftProxy || proxy == _rightProxy) return;
        Transform target = GetProxyTransform(proxy);
        if (target != null) target.SetPositionAndRotation(anchor.position, anchor.rotation);
    }

    private string ProxyName(int proxy)
    {
        if (proxy == BatGripConstants.ProxyA) return "GripA";
        if (proxy == BatGripConstants.ProxyB) return "GripB";
        if (proxy == BatGripConstants.ProxyOther) return "Other";
        return "None";
    }

    private bool SolveOwnerPose()
    {
        _poseHandDistance = -1f;
        if (lowerHand == BatGripConstants.HandNone)
        {
            if (debugGripTransitions && gripState == BatGripConstants.GripLocked && Time.timeAsDouble >= _nextLockedPoseLogTime)
            {
                Debug.Log("Bat Locked pose skipped: references, ownership or lower hand unavailable");
                _nextLockedPoseLogTime = Time.time + 1f;
            }
            return false;
        }
        Transform lowerProxyTransform = GetProxyTransform(_lowerProxy);
        if (lowerProxyTransform == null || (gripState == BatGripConstants.GripLocked && !_hasLockOffset))
        {
            if (debugGripTransitions && gripState == BatGripConstants.GripLocked && Time.timeAsDouble >= _nextLockedPoseLogTime)
            {
                Debug.Log("Bat Locked pose skipped: lower proxy or lock offset unavailable");
                _nextLockedPoseLogTime = Time.time + 1f;
            }
            return false;
        }
        Vector3 lowerPosition = lowerProxyTransform.position;
        Quaternion lowerRotation = lowerProxyTransform.rotation;

        Vector3 rootPosition;
        Quaternion rootRotation;
        if (gripState == BatGripConstants.GripLocked && _hasLockOffset)
        {
            ApplyLockOffset(lowerPosition, lowerRotation, lockPositionOffset, lockRotationOffset,
                out rootPosition, out rootRotation);
        }
        else if (gripState == BatGripConstants.GripTwoHandHeld && upperHand != BatGripConstants.HandNone)
        {
            Transform upperProxyTransform = GetProxyTransform(_upperProxy);
            Vector3 upperPosition = upperProxyTransform != null ? upperProxyTransform.position : lowerPosition;
            if (upperProxyTransform != null &&
                (upperPosition - lowerPosition).sqrMagnitude >= minimumTwoHandSeparation * minimumTwoHandSeparation)
            {
                Vector3 lowerAnchor = lowerGrip.localPosition;
                Quaternion baseRotation = lowerRotation * BatPoseSolver.InvertRotation(lowerGrip.localRotation);
                rootRotation = BatPoseSolver.AlignLocalYToAxis(baseRotation, upperPosition - lowerPosition);
                rootPosition = lowerPosition - rootRotation * lowerAnchor;
                // Two-hand free pose: the upper hand lies on the Bat axis (Bunt Pattern B).
                _poseHandDistance = (upperPosition - lowerPosition).magnitude;
                _poseLowerGripY = lowerAnchor.y;
            }
            else
                CalculateLowerPose(lowerPosition, lowerRotation, lowerGrip.localPosition,
                    lowerGrip.localRotation, out rootPosition, out rootRotation);
        }
        else
            CalculateLowerPose(lowerPosition, lowerRotation, lowerGrip.localPosition,
                lowerGrip.localRotation, out rootPosition, out rootRotation);

        body.transform.position = rootPosition;
        body.transform.rotation = rootRotation;
        if (debugGripTransitions && gripState == BatGripConstants.GripLocked && Time.timeAsDouble >= _nextLockedPoseLogTime)
        {
            Debug.Log("Bat Locked pose applied: lowerProxy=" + ProxyName(_lowerProxy) +
                " position=" + rootPosition + " rotation=" + rootRotation);
            _nextLockedPoseLogTime = Time.time + 1f;
        }
        return true;
    }

    private Transform GetProxyTransform(int proxy)
    {
        if (proxy == BatGripConstants.ProxyA) return _gripATransform;
        if (proxy == BatGripConstants.ProxyB) return _gripBTransform;
        return null;
    }

    private bool TryGetHandBonePose(VRCPlayerApi player, int hand,
        out Vector3 position, out Quaternion rotation)
    {
        position = Vector3.zero;
        rotation = Quaternion.identity;
        if (player == null || hand == BatGripConstants.HandNone) return false;

        HumanBodyBones bone = hand == BatGripConstants.HandLeft
            ? HumanBodyBones.LeftHand
            : HumanBodyBones.RightHand;
        position = player.GetBonePosition(bone);
        rotation = player.GetBoneRotation(bone);
        if (position.sqrMagnitude < PoseEpsilon) return false;
        if (!IsFiniteValue(position.x) || !IsFiniteValue(position.y) || !IsFiniteValue(position.z)) return false;
        if (!IsFiniteValue(rotation.x) || !IsFiniteValue(rotation.y) ||
            !IsFiniteValue(rotation.z) || !IsFiniteValue(rotation.w)) return false;
        return Quaternion.Dot(rotation, rotation) > PoseEpsilon;
    }

    private void CalculateLowerPose(Vector3 handPosition, Quaternion handRotation,
        Vector3 anchorLocalPosition, Quaternion anchorLocalRotation,
        out Vector3 rootPosition, out Quaternion rootRotation)
    {
        BatPose pose = BatPoseSolver.Lower(handPosition, handRotation, anchorLocalPosition, anchorLocalRotation);
        rootPosition = pose.position;
        rootRotation = pose.rotation;
    }

    private bool CaptureLockOffset()
    {
        Transform lowerProxyTransform = GetProxyTransform(_lowerProxy);
        if (lowerProxyTransform == null || body == null)
        {
            _hasLockOffset = false;
            if (debugGripTransitions) Debug.Log("Bat CaptureLockOffset failed: lower proxy or Body missing");
            return false;
        }
        Vector3 handPosition = lowerProxyTransform.position;
        Quaternion handRotation = lowerProxyTransform.rotation;

        CaptureLockPose(handPosition, handRotation, body.transform.position, body.transform.rotation,
            out lockPositionOffset, out lockRotationOffset);
        _hasLockOffset = true;
        if (debugGripTransitions) Debug.Log("Bat CaptureLockOffset succeeded: lowerProxy=" + ProxyName(_lowerProxy));
        return true;
    }

    private void CaptureLockPose(Vector3 handPosition, Quaternion handRotation,
        Vector3 rootPosition, Quaternion rootRotation,
        out Vector3 positionOffset, out Quaternion rotationOffset)
    {
        BatPose pose = BatPoseSolver.CaptureLock(handPosition, handRotation, rootPosition, rootRotation);
        positionOffset = pose.position;
        rotationOffset = pose.rotation;
    }

    private void ApplyLockOffset(Vector3 handPosition, Quaternion handRotation,
        Vector3 positionOffset, Quaternion rotationOffset,
        out Vector3 rootPosition, out Quaternion rootRotation)
    {
        BatPose pose = BatPoseSolver.ApplyLock(handPosition, handRotation, positionOffset, rotationOffset);
        rootPosition = pose.position;
        rootRotation = pose.rotation;
    }

    private void ResetVelocityTracking()
    {
        _dropVelocity = Vector3.zero;
        _dropAngularVelocity = Vector3.zero;
        _previousDrivenPosition = body.transform.position;
        _previousDrivenRotation = body.transform.rotation;
        _hasPreviousDrivenPose = true;
    }

    private void UpdateDropVelocity(float deltaTime)
    {
        if (deltaTime <= PoseEpsilon) return;
        Vector3 currentPosition = body.transform.position;
        Quaternion currentRotation = body.transform.rotation;
        if (!_hasPreviousDrivenPose)
        {
            _previousDrivenPosition = currentPosition;
            _previousDrivenRotation = currentRotation;
            _hasPreviousDrivenPose = true;
            return;
        }

        _dropVelocity = BatKinematics.LinearVelocity(_previousDrivenPosition, currentPosition, deltaTime);
        _dropAngularVelocity = BatKinematics.AngularVelocity(_previousDrivenRotation, currentRotation, deltaTime);

        _previousDrivenPosition = currentPosition;
        _previousDrivenRotation = currentRotation;
    }

    // ---- Owner: hand-relative grip pose ----

    // Runs right after SolveOwnerPose, so Body and the Pickups are this frame's local pose.
    private void UpdatePublishedGripPose()
    {
        bool force = _gripPoseRequest == GripPoseCapture || _publishedPoseRevision != stateRevision;
        _gripPoseRequest = GripPoseNone;
        Vector3 lowerPosition;
        Quaternion lowerRotation;
        Vector3 upperPosition;
        // A failed capture (no humanoid bones yet) is retried by the next periodic check.
        if (!TryCaptureGripPose(Networking.LocalPlayer, out lowerPosition, out lowerRotation, out upperPosition)) return;
        if (!force && !GripPoseDrifted(lowerPosition, lowerRotation, upperPosition)) return;
        _publishedLowerPosition = lowerPosition;
        _publishedLowerRotation = lowerRotation;
        _publishedUpperPosition = upperPosition;
        _publishedPoseRevision = SendGripPose(lowerPosition, lowerRotation, upperPosition) ? stateRevision : -1;
    }

    private bool SendGripPose(Vector3 lowerPosition, Quaternion lowerRotation, Vector3 upperPosition)
    {
        return _bat != null && _bat.PublishGripPose(stateRevision, lowerPosition, lowerRotation, upperPosition);
    }

    private bool TryCaptureGripPose(VRCPlayerApi player, out Vector3 lowerPosition,
        out Quaternion lowerRotation, out Vector3 upperPosition)
    {
        lowerPosition = Vector3.zero;
        lowerRotation = Quaternion.identity;
        upperPosition = Vector3.zero;
        Vector3 lowerBonePosition;
        Quaternion lowerBoneRotation;
        if (body == null || !TryGetHandBonePose(player, lowerHand, out lowerBonePosition, out lowerBoneRotation))
            return false;
        if (gripState == BatGripConstants.GripTwoHandHeld && upperHand != BatGripConstants.HandNone)
        {
            Transform lowerProxy = GetProxyTransform(_lowerProxy);
            Transform upperProxy = GetProxyTransform(_upperProxy);
            Vector3 upperBonePosition;
            Quaternion upperBoneRotation;
            if (lowerProxy == null || upperProxy == null ||
                !TryGetHandBonePose(player, upperHand, out upperBonePosition, out upperBoneRotation)) return false;
            BatPose lower = BatPoseSolver.CaptureLock(lowerBonePosition, lowerBoneRotation,
                lowerProxy.position, lowerProxy.rotation);
            lowerPosition = lower.position;
            lowerRotation = lower.rotation;
            upperPosition = BatPoseSolver.ToHandLocal(upperBonePosition, upperBoneRotation, upperProxy.position);
            return true;
        }
        // LowerHeld and Locked: Body is rigid to the Lower Pickup, so one offset covers both.
        BatPose offset = BatPoseSolver.CaptureLock(lowerBonePosition, lowerBoneRotation,
            body.transform.position, body.transform.rotation);
        lowerPosition = offset.position;
        lowerRotation = offset.rotation;
        return true;
    }

    private bool GripPoseDrifted(Vector3 lowerPosition, Quaternion lowerRotation, Vector3 upperPosition)
    {
        return Vector3.Distance(lowerPosition, _publishedLowerPosition) > gripPoseResyncDistance ||
            Vector3.Distance(upperPosition, _publishedUpperPosition) > gripPoseResyncDistance ||
            BatVisualCorrection.RotationAngleDegrees(lowerRotation, _publishedLowerRotation) > gripPoseResyncAngle;
    }

    // ---- Observer: Visual from the owner's hand bones ----

    private void UpdateRemoteGripVisual()
    {
        Vector3 position;
        Quaternion rotation;
        if (TrySolveRemoteGripPose(_owner, out position, out rotation))
        {
            visualRoot.SetPositionAndRotation(position, rotation);
            _visualCorrected = true;
        }
        else if (_visualCorrected) ResetVisualRoot();
    }

    private bool TrySolveRemoteGripPose(VRCPlayerApi owner, out Vector3 position, out Quaternion rotation)
    {
        position = Vector3.zero;
        rotation = Quaternion.identity;
        if (visualRoot == null || lowerGrip == null || !Utilities.IsValid(owner) || owner.isLocal ||
            !RemoteGripPoseCurrent()) return false;
        Vector3 lowerBonePosition;
        Quaternion lowerBoneRotation;
        if (!TryGetHandBonePose(owner, lowerHand, out lowerBonePosition, out lowerBoneRotation)) return false;
        if (gripState == BatGripConstants.GripTwoHandHeld && upperHand != BatGripConstants.HandNone)
        {
            Vector3 upperBonePosition;
            Quaternion upperBoneRotation;
            if (!TryGetHandBonePose(owner, upperHand, out upperBonePosition, out upperBoneRotation)) return false;
            BatPose twoHand = RemoteTwoHandPose(lowerBonePosition, lowerBoneRotation, upperBonePosition, upperBoneRotation,
                lowerGrip.localPosition, lowerGrip.localRotation);
            position = twoHand.position;
            rotation = twoHand.rotation;
            return true;
        }
        BatPose oneHand = BatPoseSolver.ApplyLock(lowerBonePosition, lowerBoneRotation, _remoteLowerPosition, _remoteLowerRotation);
        position = oneHand.position;
        rotation = oneHand.rotation;
        return true;
    }

    private bool RemoteGripPoseCurrent()
    {
        return gripState != BatGripConstants.GripIdle && _remotePoseRevision >= 0 && _remotePoseRevision == stateRevision;
    }

    // Rebuild both Pickups on the observed bones, then use the owner's two-hand geometry.
    private BatPose RemoteTwoHandPose(Vector3 lowerBonePosition, Quaternion lowerBoneRotation,
        Vector3 upperBonePosition, Quaternion upperBoneRotation, Vector3 anchorPosition, Quaternion anchorRotation)
    {
        BatPose lower = BatPoseSolver.ApplyLock(lowerBonePosition, lowerBoneRotation,
            _remoteLowerPosition, _remoteLowerRotation);
        Vector3 upper = BatPoseSolver.FromHandLocal(upperBonePosition, upperBoneRotation, _remoteUpperPosition);
        return BatPoseSolver.TwoHand(lower.position, lower.rotation, upper,
            anchorPosition, anchorRotation, minimumTwoHandSeparation);
    }

    // Returns true when the Visual is back on Body.
    private bool StepReleaseTransition(float deltaTime)
    {
        if (!_transitioning || visualRoot == null || body == null)
        {
            ResetVisualRoot();
            return true;
        }
        _transitionTime += deltaTime;
        float t = visualTransitionDuration > 0f ? Mathf.Clamp01(_transitionTime / visualTransitionDuration) : 1f;
        if (t >= 1f)
        {
            ResetVisualRoot();
            return true;
        }
        visualRoot.SetPositionAndRotation(Vector3.Lerp(_transitionPosition, body.transform.position, t),
            Quaternion.Slerp(_transitionRotation, body.transform.rotation, t));
        return false;
    }

    private bool IsFiniteVector(Vector3 value)
    {
        return IsFiniteValue(value.x) && IsFiniteValue(value.y) && IsFiniteValue(value.z);
    }

    private bool IsFiniteValue(float value)
    {
        return !float.IsNaN(value) && value <= float.MaxValue && value >= -float.MaxValue;
    }

    private void ResetVisualRoot()
    {
        _visualCorrected = false;
        _transitioning = false;
        if (visualRoot == null) return;
        visualRoot.localPosition = Vector3.zero;
        visualRoot.localRotation = Quaternion.identity;
    }
}
