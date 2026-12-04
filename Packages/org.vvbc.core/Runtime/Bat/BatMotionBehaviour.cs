using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class BatMotionBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Detailed runtime profiling (docs/development/runtime-profiling.md). Same as the standard block,
    // except: every call is timed (no 1-in-16 sampling), helper methods from index _vvbcFirstSection are
    // measured as sections, and calls of 2 ms or more are kept as SPIKE records with their frame and depth.
    // _vvbcStats: [0] period start, [1] next flush, [2] requests, [3] serializations, [4] successes,
    // [5] failures, [6] bytes, [7] max bytes, then calls, samples, summed seconds and max seconds per event.
    private string[] _vvbcNames = { "BatMotionBehaviour", "none", "Start", "PostLateUpdate", "EffectiveHomingRate", "SetHoming", "SetBuntEnabled", "SetBattedBallSpeed", "SetSpeedQualityGamma", "SetContactWidthOffset", "SetTimingTolerance", "ContactPlaneDistanceToLocalY", "PlaneDistanceFromLocalY", "NormalizedContactXAtLocalY", "ContactWidthAtLocalY", "PrepareFeedbackGeometry", "FeedbackSampleWidth", "FeedbackOutlineWidth", "IsInsideContactRange", "ContactQualityAtLocalY", "EvaluateRawPower", "CreateDefaultPowerCurve", "CaptureBattingDefaults", "SetBatGeometry", "ApplyBattingCapSetting", "ResetBattingSettings", "LocalHeldHands", "RegisterContactListener", "UnregisterContactListener", "SetContactListenerActive", "IgnoreBallCollision", "ResetContactHistory", "RecordContactPose", "TryGetMeasuredPeaks", "NextContactSampleTime", "TrySampleContactPose", "ContactUpperGripFraction", "ContactPowerCap", "Configure", "StopMotion", "RequestGripPoseCapture", "RequestGripPoseCheck", "SetRemoteGripPose", "BeginRemoteRelease", "ReleaseVelocity", "SolveOwnerPose", "TryGetHandBonePose", "CaptureLockOffset", "UpdateDropVelocity", "UpdatePublishedGripPose", "TryCaptureGripPose", "UpdateRemoteGripVisual", "TrySolveRemoteGripPose", "StepReleaseTransition" };
    private double[] _vvbcStats = new double[8 + 4 * 52];
    private int _vvbcFirstSection = 2;
    private int _vvbcDepth;
    // SPIKE records: index, start, elapsed, frame, depth.
    private double[] _vvbcSpikes = new double[5 * 64];
    private int _vvbcSpikeCount;
    private int _vvbcSpikeDropped;
    private bool _vvbcSpikeFlushScheduled;
    private double VvbcBegin(int index, bool sampled)
    {
        _vvbcStats[8 + 4 * index] += 1.0;
        _vvbcDepth++;
        return Time.realtimeSinceStartupAsDouble;
    }
    private void VvbcEnd(int index, double start)
    {
        double now = Time.realtimeSinceStartupAsDouble;
        double elapsed = now - start;
        _vvbcDepth--;
        int k = 8 + 4 * index;
        _vvbcStats[k + 1] += 1.0;
        _vvbcStats[k + 2] += elapsed;
        if (elapsed > _vvbcStats[k + 3]) _vvbcStats[k + 3] = elapsed;
        if (elapsed >= 0.002) VvbcSpike(index, start, elapsed);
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
    private void VvbcSpike(int index, double start, double elapsed)
    {
        if (_vvbcSpikeCount >= 64)
        {
            _vvbcSpikeDropped++;
            return;
        }
        int s = 5 * _vvbcSpikeCount;
        _vvbcSpikeCount++;
        _vvbcSpikes[s] = index;
        _vvbcSpikes[s + 1] = start;
        _vvbcSpikes[s + 2] = elapsed;
        _vvbcSpikes[s + 3] = Time.frameCount;
        _vvbcSpikes[s + 4] = _vvbcDepth;
        if (_vvbcSpikeFlushScheduled) return;
        // Log a second later, so a burst of spikes is written together and away from the slow frames.
        _vvbcSpikeFlushScheduled = true;
        SendCustomEventDelayedSeconds(nameof(_VvbcFlushSpikes), 1.0f);
    }
    // Writes one CPU line per event or section called in the period (and one NET line), then starts the next period.
    public void _VvbcFlush()
    {
        double now = Time.realtimeSinceStartupAsDouble;
        string head = " t0=" + VvbcFixed(_vvbcStats[0], 3) + " t1=" + VvbcFixed(now, 3) + " component=" + _vvbcNames[0]
            + " obj=" + gameObject.name.Replace(' ', '_') + " id=" + gameObject.GetInstanceID();
        for (int k = 8, i = 2; k < _vvbcStats.Length; k += 4, i++)
        {
            double calls = _vvbcStats[k];
            if (calls <= 0.0) continue;
            double samples = _vvbcStats[k + 1];
            Debug.Log("[VVBC-PROF] type=CPU" + head + " event=" + _vvbcNames[i]
                + " kind=" + (i - 2 >= _vvbcFirstSection ? "section" : "event") + " calls=" + (int)calls
                + " samples=" + (int)samples
                + " avg_us=" + (samples > 0.0 ? VvbcFixed(_vvbcStats[k + 2] / samples * 1000000.0, 1) : "0.0")
                + " max_us=" + VvbcFixed(_vvbcStats[k + 3] * 1000000.0, 1));
            _vvbcStats[k] = 0.0; _vvbcStats[k + 1] = 0.0; _vvbcStats[k + 2] = 0.0; _vvbcStats[k + 3] = 0.0;
        }
        _vvbcStats[0] = now;
        _vvbcStats[1] = now + 10.0;
    }
    // Writes the SPIKE records kept since the last call: start_ms is realtimeSinceStartup in ms,
    // depth counts the measured calls of this Behaviour that enclose it (0 = called from outside).
    public void _VvbcFlushSpikes()
    {
        _vvbcSpikeFlushScheduled = false;
        string head = " component=" + _vvbcNames[0] + " obj=" + gameObject.name.Replace(' ', '_')
            + " id=" + gameObject.GetInstanceID();
        for (int s = 0; s < 5 * _vvbcSpikeCount; s += 5)
        {
            int i = (int)_vvbcSpikes[s];
            Debug.Log("[VVBC-PROF] type=SPIKE" + head + " event=" + _vvbcNames[i + 2]
                + " kind=" + (i >= _vvbcFirstSection ? "section" : "event") + " depth=" + (int)_vvbcSpikes[s + 4]
                + " frame=" + (int)_vvbcSpikes[s + 3] + " start_ms=" + VvbcFixed(_vvbcSpikes[s + 1] * 1000.0, 3)
                + " ms=" + VvbcFixed(_vvbcSpikes[s + 2] * 1000.0, 3));
        }
        if (_vvbcSpikeDropped > 0) Debug.Log("[VVBC-PROF] type=SPIKE" + head + " dropped=" + _vvbcSpikeDropped);
        _vvbcSpikeCount = 0;
        _vvbcSpikeDropped = 0;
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
    private Vector3 _lockPositionOffset;
    private Quaternion _lockRotationOffset = Quaternion.identity;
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
#if VVBC_PROFILING
    public void Configure(int mode, int state, int lower, int upper, int lowerProxy, int upperProxy, int leftProxy, int rightProxy, int revision, VRCPlayerApi owner, bool resetVelocity, bool solveNow, bool recaptureLock, BatBehaviour controller)
    {
        double vvbcStart = VvbcBegin(36, false);
        VvbcBody_Configure(mode, state, lower, upper, lowerProxy, upperProxy, leftProxy, rightProxy, revision, owner, resetVelocity, solveNow, recaptureLock, controller);
        VvbcEnd(36, vvbcStart);
    }
    private void VvbcBody_Configure(int mode, int state, int lower, int upper, int lowerProxy, int upperProxy, int leftProxy, int rightProxy, int revision, VRCPlayerApi owner, bool resetVelocity, bool solveNow, bool recaptureLock, BatBehaviour controller)
#else
    public void Configure(int mode, int state, int lower, int upper, int lowerProxy,
        int upperProxy, int leftProxy, int rightProxy, int revision, VRCPlayerApi owner,
        bool resetVelocity, bool solveNow, bool recaptureLock, BatBehaviour controller)
#endif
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

#if VVBC_PROFILING
    public void StopMotion()
    {
        double vvbcStart = VvbcBegin(37, false);
        VvbcBody_StopMotion();
        VvbcEnd(37, vvbcStart);
    }
    private void VvbcBody_StopMotion()
#else
    public void StopMotion()
#endif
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
#if VVBC_PROFILING
    public void RequestGripPoseCapture()
    {
        double vvbcStart = VvbcBegin(38, false);
        VvbcBody_RequestGripPoseCapture();
        VvbcEnd(38, vvbcStart);
    }
    private void VvbcBody_RequestGripPoseCapture()
#else
    public void RequestGripPoseCapture()
#endif
    {
        if (_mode == LocalHeld) _gripPoseRequest = GripPoseCapture;
    }

    // Owner: compare the current hand-relative pose with the sent one after the next solved frame.
#if VVBC_PROFILING
    public void RequestGripPoseCheck()
    {
        double vvbcStart = VvbcBegin(39, false);
        VvbcBody_RequestGripPoseCheck();
        VvbcEnd(39, vvbcStart);
    }
    private void VvbcBody_RequestGripPoseCheck()
#else
    public void RequestGripPoseCheck()
#endif
    {
        if (_mode == LocalHeld && _gripPoseRequest == GripPoseNone) _gripPoseRequest = GripPoseCheck;
    }

    // Observer: the synchronized pose; it is used only while revision matches the grip state.
#if VVBC_PROFILING
    public void SetRemoteGripPose(int revision, Vector3 lowerPosition, Quaternion lowerRotation, Vector3 upperPosition)
    {
        double vvbcStart = VvbcBegin(40, false);
        VvbcBody_SetRemoteGripPose(revision, lowerPosition, lowerRotation, upperPosition);
        VvbcEnd(40, vvbcStart);
    }
    private void VvbcBody_SetRemoteGripPose(int revision, Vector3 lowerPosition, Quaternion lowerRotation, Vector3 upperPosition)
#else
    public void SetRemoteGripPose(int revision, Vector3 lowerPosition, Quaternion lowerRotation, Vector3 upperPosition)
#endif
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
#if VVBC_PROFILING
    public bool BeginRemoteRelease()
    {
        double vvbcStart = VvbcBegin(41, false);
        bool vvbcResult = VvbcBody_BeginRemoteRelease();
        VvbcEnd(41, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_BeginRemoteRelease()
#else
    public bool BeginRemoteRelease()
#endif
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

#if VVBC_PROFILING
    public void ReleaseVelocity()
    {
        double vvbcStart = VvbcBegin(42, false);
        VvbcBody_ReleaseVelocity();
        VvbcEnd(42, vvbcStart);
    }
    private void VvbcBody_ReleaseVelocity()
#else
    public void ReleaseVelocity()
#endif
    {
        if (body == null) return;
        body.velocity = _dropVelocity;
        body.angularVelocity = _dropAngularVelocity;
        _hasPreviousDrivenPose = false;
    }

#if VVBC_PROFILING
    public override void PostLateUpdate()
    {
        double vvbcStart = VvbcBegin(1, true);
        VvbcBody_PostLateUpdate();
        VvbcEnd(1, vvbcStart);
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
                    _bat.SendCustomEventDelayedFrames(nameof(BatBehaviour.MotionReleaseFinished), 1);
            }
            return;
        }
        if (_mode == RemoteHeld) { UpdateRemoteGripVisual(); return; }
        if (_mode == LocalHeld)
        {
            if (SolveOwnerPose())
            {
                UpdateDropVelocity(Time.deltaTime);
                if (HasActiveContactListener()) RecordContactPose(Time.time);
                if (_gripPoseRequest != GripPoseNone) UpdatePublishedGripPose();
            }
            else if (HasActiveContactListener()) ResetContactHistory();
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

#if VVBC_PROFILING
    private bool SolveOwnerPose()
    {
        double vvbcStart = VvbcBegin(43, false);
        bool vvbcResult = VvbcBody_SolveOwnerPose();
        VvbcEnd(43, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_SolveOwnerPose()
#else
    private bool SolveOwnerPose()
#endif
    {
        _poseHandDistance = -1f;
        if (lowerHand == BatGripConstants.HandNone)
        {
            if (debugGripTransitions && gripState == BatGripConstants.GripLocked && Time.time >= _nextLockedPoseLogTime)
            {
                Debug.Log("Bat Locked pose skipped: references, ownership or lower hand unavailable");
                _nextLockedPoseLogTime = Time.time + 1f;
            }
            return false;
        }
        Transform lowerProxyTransform = GetProxyTransform(_lowerProxy);
        if (lowerProxyTransform == null || (gripState == BatGripConstants.GripLocked && !_hasLockOffset))
        {
            if (debugGripTransitions && gripState == BatGripConstants.GripLocked && Time.time >= _nextLockedPoseLogTime)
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
            ApplyLockOffset(lowerPosition, lowerRotation, _lockPositionOffset, _lockRotationOffset,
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
        if (debugGripTransitions && gripState == BatGripConstants.GripLocked && Time.time >= _nextLockedPoseLogTime)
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

#if VVBC_PROFILING
    private bool TryGetHandBonePose(VRCPlayerApi player, int hand, out Vector3 position, out Quaternion rotation)
    {
        double vvbcStart = VvbcBegin(44, false);
        bool vvbcResult = VvbcBody_TryGetHandBonePose(player, hand, out position, out rotation);
        VvbcEnd(44, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_TryGetHandBonePose(VRCPlayerApi player, int hand, out Vector3 position, out Quaternion rotation)
#else
    private bool TryGetHandBonePose(VRCPlayerApi player, int hand,
        out Vector3 position, out Quaternion rotation)
#endif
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

#if VVBC_PROFILING
    private bool CaptureLockOffset()
    {
        double vvbcStart = VvbcBegin(45, false);
        bool vvbcResult = VvbcBody_CaptureLockOffset();
        VvbcEnd(45, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_CaptureLockOffset()
#else
    private bool CaptureLockOffset()
#endif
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
            out _lockPositionOffset, out _lockRotationOffset);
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

#if VVBC_PROFILING
    private void UpdateDropVelocity(float deltaTime)
    {
        double vvbcStart = VvbcBegin(46, false);
        VvbcBody_UpdateDropVelocity(deltaTime);
        VvbcEnd(46, vvbcStart);
    }
    private void VvbcBody_UpdateDropVelocity(float deltaTime)
#else
    private void UpdateDropVelocity(float deltaTime)
#endif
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
#if VVBC_PROFILING
    private void UpdatePublishedGripPose()
    {
        double vvbcStart = VvbcBegin(47, false);
        VvbcBody_UpdatePublishedGripPose();
        VvbcEnd(47, vvbcStart);
    }
    private void VvbcBody_UpdatePublishedGripPose()
#else
    private void UpdatePublishedGripPose()
#endif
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

#if VVBC_PROFILING
    private bool TryCaptureGripPose(VRCPlayerApi player, out Vector3 lowerPosition, out Quaternion lowerRotation, out Vector3 upperPosition)
    {
        double vvbcStart = VvbcBegin(48, false);
        bool vvbcResult = VvbcBody_TryCaptureGripPose(player, out lowerPosition, out lowerRotation, out upperPosition);
        VvbcEnd(48, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_TryCaptureGripPose(VRCPlayerApi player, out Vector3 lowerPosition, out Quaternion lowerRotation, out Vector3 upperPosition)
#else
    private bool TryCaptureGripPose(VRCPlayerApi player, out Vector3 lowerPosition,
        out Quaternion lowerRotation, out Vector3 upperPosition)
#endif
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

#if VVBC_PROFILING
    private void UpdateRemoteGripVisual()
    {
        double vvbcStart = VvbcBegin(49, false);
        VvbcBody_UpdateRemoteGripVisual();
        VvbcEnd(49, vvbcStart);
    }
    private void VvbcBody_UpdateRemoteGripVisual()
#else
    private void UpdateRemoteGripVisual()
#endif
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

#if VVBC_PROFILING
    private bool TrySolveRemoteGripPose(VRCPlayerApi owner, out Vector3 position, out Quaternion rotation)
    {
        double vvbcStart = VvbcBegin(50, false);
        bool vvbcResult = VvbcBody_TrySolveRemoteGripPose(owner, out position, out rotation);
        VvbcEnd(50, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_TrySolveRemoteGripPose(VRCPlayerApi owner, out Vector3 position, out Quaternion rotation)
#else
    private bool TrySolveRemoteGripPose(VRCPlayerApi owner, out Vector3 position, out Quaternion rotation)
#endif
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
#if VVBC_PROFILING
    private bool StepReleaseTransition(float deltaTime)
    {
        double vvbcStart = VvbcBegin(51, false);
        bool vvbcResult = VvbcBody_StepReleaseTransition(deltaTime);
        VvbcEnd(51, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_StepReleaseTransition(float deltaTime)
#else
    private bool StepReleaseTransition(float deltaTime)
#endif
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
