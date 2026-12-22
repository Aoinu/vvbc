using Tsukimi;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon.Common;
using VRC.Udon.Common.Interfaces;
using VRC.Udon;

[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public partial class BatBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    // Manual Sync Behaviours also write each send into the send history of the scene's FrameRateProfilerBehaviour
    // (its sendLog and sendObjects arrays, read once; no call crosses Behaviours per send) for the CLOG lines.
    private string[] _vvbcNames = { "BatBehaviour", "manual" };
    private double[] _vvbcStats = new double[14];
    private int _vvbcDepth;
    private double _vvbcWeight;
    private VRC.Udon.UdonBehaviour _vvbcSink;
    private bool _vvbcSinkSought;
    private double[] _vvbcSendLog;
    private int _vvbcSendSource;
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
    private void VvbcSerialized(bool success, int bytes)
    {
        _vvbcStats[3] += 1.0;
        if (success) _vvbcStats[4] += 1.0; else _vvbcStats[5] += 1.0;
        _vvbcStats[6] += bytes;
        if (bytes > _vvbcStats[7]) _vvbcStats[7] = bytes;
        if (!_vvbcSinkSought) VvbcFindSink();
        if (_vvbcSendLog == null || bytes <= 0) return;
        VvbcLogSend(Time.realtimeSinceStartupAsDouble, bytes);
        if (VRC.SDKBase.Networking.IsClogged) _vvbcSink.SendCustomEventDelayedFrames("_VvbcClogged", 0);
    }
    // Looks the profiler up once (it is absent outside development scenes) and registers this GameObject as a sender.
    private void VvbcFindSink()
    {
        _vvbcSinkSought = true;
        GameObject vvbcSink = GameObject.Find("VVBC Frame Rate Profiler");
        if (vvbcSink == null) return;
        _vvbcSink = (VRC.Udon.UdonBehaviour)vvbcSink.GetComponent(typeof(VRC.Udon.UdonBehaviour));
        if (_vvbcSink == null) return;
        double[] vvbcLog = (double[])_vvbcSink.GetProgramVariable("sendLog");
        GameObject[] vvbcSenders = (GameObject[])_vvbcSink.GetProgramVariable("sendObjects");
        if (vvbcLog == null || vvbcSenders == null) return;
        int vvbcCount = (int)vvbcLog[2];
        int vvbcSource = 0;
        while (vvbcSource < vvbcCount && vvbcSenders[vvbcSource] != gameObject) vvbcSource++;
        if (vvbcSource == vvbcCount)
        {
            if (vvbcCount < vvbcSenders.Length)
            {
                vvbcSenders[vvbcCount] = gameObject;
                vvbcLog[2] = vvbcCount + 1;
            }
            else vvbcSource = vvbcSenders.Length - 1;
        }
        _vvbcSendSource = vvbcSource;
        _vvbcSendLog = vvbcLog;
    }
    // sendLog: [0] next slot, [1] sends written, [2] senders registered, then per slot: time, bytes, sender index.
    private void VvbcLogSend(double now, int bytes)
    {
        int vvbcAt = 3 + 3 * (int)_vvbcSendLog[0];
        _vvbcSendLog[vvbcAt] = now;
        _vvbcSendLog[vvbcAt + 1] = bytes;
        _vvbcSendLog[vvbcAt + 2] = _vvbcSendSource;
        _vvbcSendLog[0] = vvbcAt + 3 < _vvbcSendLog.Length ? vvbcAt / 3 : 0;
        _vvbcSendLog[1] += 1.0;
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
        if (_vvbcStats[2] > 0.0 || _vvbcStats[3] > 0.0)
        {
            Debug.Log("[VVBC-PROF] type=NET" + head + " sync=" + _vvbcNames[1] + " requests=" + (int)_vvbcStats[2]
                + " serializations=" + (int)_vvbcStats[3] + " successes=" + (int)_vvbcStats[4]
                + " failures=" + (int)_vvbcStats[5] + " bytes=" + (int)_vvbcStats[6]
                + " avg_bytes=" + (_vvbcStats[3] > 0.0 ? VvbcFixed(_vvbcStats[6] / _vvbcStats[3], 1) : "0.0")
                + " max_bytes=" + (int)_vvbcStats[7]);
            for (int k = 2; k < 8; k++) _vvbcStats[k] = 0.0;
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
    private new void RequestSerialization()
    {
        _vvbcStats[2] += 1.0;
        base.RequestSerialization();
    }
    public override void OnPostSerialization(VRC.Udon.Common.SerializationResult result)
    {
        VvbcSerialized(result.success, result.byteCount);
    }
#endif
    [Header("Scene References")]
    [SerializeField] private Transform lowerGrip;
    [SerializeField] private Transform upperGrip;
    [SerializeField] private Transform visualRoot;
    [SerializeField] private Rigidbody body;
    [SerializeField] private VRCObjectSync objectSync;
    [SerializeField] private VRC_Pickup gripA;
    [SerializeField] private VRC_Pickup gripB;

    [SerializeField] private BatMotionBehaviour motion;

    // Cross-folder Udon interface for resolving this player's contact effects.
    [HideInInspector] public UdonBehaviour vvbcBatContactEffects;

    [Header("Automatic Stow")]
    [Tooltip("Seconds a spawned Bat may stay unheld before it is stowed, when it was never picked up.")]
    [SerializeField] private float unheldStowSeconds = 30f;
    [Tooltip("Seconds after the last grip is released before the Bat is stowed.")]
    [SerializeField] private float releasedStowSeconds = 10f;

    [Header("Diagnostics")]
    [SerializeField] private bool debugGripTransitions;

    [Header("Synchronized Grip State")]
    [UdonSynced]
    private bool isSpawned;
    [UdonSynced]
    private int gripState;
    [UdonSynced]
    private int lowerHand;
    [UdonSynced]
    private int upperHand;
    [UdonSynced]
    private int stateRevision;
    // The owner's grip pose relative to its own hand bones, valid only for gripPoseRevision
    // == stateRevision. LowerHeld/Locked: Body relative to the lower hand bone.
    // TwoHandHeld: lower Pickup relative to the lower hand bone, and the upper Pickup position
    // relative to the upper hand bone.
    [UdonSynced]
    private int gripPoseRevision = -1;
    [UdonSynced]
    private Vector3 gripLowerOffsetPosition;
    [UdonSynced]
    private Quaternion gripLowerOffsetRotation = Quaternion.identity;
    [UdonSynced]
    private Vector3 gripUpperOffsetPosition;

    // Owner-local stow reservation. The deadline identifies the newest reservation: an older
    // delayed event that fires before it finds the deadline still ahead and does nothing.
    private const float StowTimeTolerance = 0.05f;
    private bool _stowPending;
    private float _stowDeadline;

    private int _lowerProxy = BatGripConstants.ProxyA;
    private int _upperProxy = BatGripConstants.ProxyB;
    private int _lastLeftProxy = BatGripConstants.ProxyNone;
    private int _lastRightProxy = BatGripConstants.ProxyNone;
    private Renderer _gripARenderer;
    private Renderer _gripBRenderer;
    private Collider _gripACollider;
    private Collider _gripBCollider;

    private Collider _bodyCollider;
    private Renderer[] _visualRenderers;
    private bool _ownershipMismatchReported;
    private bool _leftUseDown;
    private bool _rightUseDown;
    private bool _hadBodyControl;
    private bool _deferMotionUpdates;
    private bool _deferredResetVelocity;
    private bool _deferredSolvePose;
    private bool _deferredDiscontinuity;
    private bool _pickupRecoveryScheduled;
    private bool _gripSettlementScheduled;
    private int _gripEventVersion;
    private int _settlementVersion;
    private int _recentlyDroppedProxies;

#if VVBC_PROFILING
    public void Start()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_Start();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_Start()
#else
    public void Start()
#endif
    {
        if (!ReferencesReady())
        {
            Debug.LogError("BatBehaviour: assign body, objectSync, lowerGrip, upperGrip, visualRoot, gripA and gripB in the Inspector.");
            return;
        }

        if (gripA != null)
        {
            _gripARenderer = gripA.GetComponent<Renderer>();
            _gripACollider = gripA.GetComponent<Collider>();
        }
        if (gripB != null)
        {
            _gripBRenderer = gripB.GetComponent<Renderer>();
            _gripBCollider = gripB.GetComponent<Collider>();
        }

        _bodyCollider = body.GetComponent<Collider>();
        _visualRenderers = visualRoot.GetComponentsInChildren<Renderer>(true);
        ApplySpawnPresentation();
        ApplyBodyCollider();
        UpdateProxyPresentation(BatGripConstants.ProxyNone, BatGripConstants.ProxyNone);


        CheckBodyOwnership();
        _hadBodyControl = CanControlBody();
        if (_hadBodyControl && gripState != BatGripConstants.GripIdle)
            SetBodyHeld(true);
        RefreshHeldPickups();
        UpdateMotion(true, false, _hadBodyControl && gripState == BatGripConstants.GripLocked);
    }

#if VVBC_PROFILING
    public override void InputUse(bool value, UdonInputEventArgs args)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_InputUse(value, args);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_InputUse(bool value, UdonInputEventArgs args)
#else
    public override void InputUse(bool value, UdonInputEventArgs args)
#endif
    {
        int hand = ToGripHand(args.handType);
        if (!value) { EndUse(hand); return; }
        if (!isSpawned || !CanControlBody()) return;
        RefreshHeldPickups();
        int proxy = hand == BatGripConstants.HandLeft ? _lastLeftProxy :
            hand == BatGripConstants.HandRight ? _lastRightProxy : BatGripConstants.ProxyNone;
        GripUse(proxy);
    }



#if VVBC_PROFILING
    public override void OnDeserialization()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnDeserialization();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnDeserialization()
#else
    public override void OnDeserialization()
#endif
    {
        ApplySpawnPresentation();
        UpdateProxyPresentation(_lastLeftProxy, _lastRightProxy);
        UpdateMotion(false, false, false);
    }

#if VVBC_PROFILING
    public override void OnOwnershipTransferred(VRCPlayerApi player)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnOwnershipTransferred(player);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnOwnershipTransferred(VRCPlayerApi player)
#else
    public override void OnOwnershipTransferred(VRCPlayerApi player)
#endif
    {
        _BodyOwnershipChanged();
    }

    // The owner's new avatar has other hand bones: capture the grip pose again. Observers keep
    // the synchronized offset and simply follow the bones they see.
#if VVBC_PROFILING
    public override void OnAvatarChanged(VRCPlayerApi player)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnAvatarChanged(player);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnAvatarChanged(VRCPlayerApi player)
#else
    public override void OnAvatarChanged(VRCPlayerApi player)
#endif
    {
        if (player == null || !player.isLocal || motion == null || !motion.gameObject.activeSelf) return;
        if (gripState != BatGripConstants.GripIdle && CanControlBody()) motion.RequestGripPoseCapture();
    }

    // The proxy identifies the callback; hand == None is authoritative even if
    // the SDK still reports that pickup as held while OnDrop is executing.
    public void GripChanged(int proxy, int hand)
    {
        if (proxy != BatGripConstants.ProxyA && proxy != BatGripConstants.ProxyB) return;
        int proxyMask = proxy == BatGripConstants.ProxyA ? 1 : 2;
        if (hand == BatGripConstants.HandNone) _recentlyDroppedProxies |= proxyMask;
        else _recentlyDroppedProxies &= ~proxyMask;
        _gripEventVersion++;
        if (!_gripSettlementScheduled)
        {
            _gripSettlementScheduled = true;
            _settlementVersion = _gripEventVersion;
            SendCustomEventDelayedFrames(nameof(_GripEventsSettled), 2);
        }
        if (hand == BatGripConstants.HandNone)
            EndUse(HandHoldingProxy(proxy, _lastLeftProxy, _lastRightProxy));
        if (_lastLeftProxy == proxy) _lastLeftProxy = BatGripConstants.ProxyNone;
        if (_lastRightProxy == proxy) _lastRightProxy = BatGripConstants.ProxyNone;
        if (hand == BatGripConstants.HandLeft) _lastLeftProxy = proxy;
        else if (hand == BatGripConstants.HandRight) _lastRightProxy = proxy;
        int previousRevision = stateRevision;
        ReconcilePickups(_lastLeftProxy, _lastRightProxy);
        UpdateProxyPresentation(_lastLeftProxy, _lastRightProxy);
        if (previousRevision == stateRevision) UpdateMotion(false, false, false);
    }

    // InputUse is the sole use-input source on both desktop and VR.
    private void GripUse(int proxy)
    {
        if (!isSpawned || !CanControlBody()) return;
        if (proxy != BatGripConstants.ProxyA && proxy != BatGripConstants.ProxyB) return;
        int hand = HandHoldingProxy(proxy, _lastLeftProxy, _lastRightProxy);
        if (hand == BatGripConstants.HandNone ||
            (hand == BatGripConstants.HandLeft && _leftUseDown) ||
            (hand == BatGripConstants.HandRight && _rightUseDown)) return;
        int nextState; int nextLower; int nextUpper;
        if (!ResolveUse(hand, out nextState, out nextLower, out nextUpper)) return;
        if (nextState == BatGripConstants.GripLocked &&
            (motion == null || !motion.gameObject.activeSelf || !motion.CaptureLock())) return;
        if (hand == BatGripConstants.HandLeft) _leftUseDown = true;
        else _rightUseDown = true;
        int previousState = gripState;
        CommitGripState(nextState, nextLower, nextUpper, false);
        if (gripState != nextState) return;
        if (nextState == BatGripConstants.GripLocked)
            RememberLock(nextLower, motion.lockPositionOffset, motion.lockRotationOffset);
        else if (previousState == BatGripConstants.GripLocked)
            ForgetLockResume();
    }

    private void EndUse(int hand)
    {
        if (hand == BatGripConstants.HandLeft) _leftUseDown = false;
        else if (hand == BatGripConstants.HandRight) _rightUseDown = false;
    }

    // Called by the relay on Body, and by Bat's own ownership callback.
    public void _BodyOwnershipChanged()
    {
        CheckBodyOwnership();
        bool canControl = CanControlBody();
        bool recovered = canControl && !_hadBodyControl;
        _hadBodyControl = canControl;
        if (!canControl)
        {
            _leftUseDown = false;
            _rightUseDown = false;
        }
        if (recovered)
        {
            bool wasHeld = gripState != BatGripConstants.GripIdle;
            _deferMotionUpdates = true;
            RefreshHeldPickups();
            _deferMotionUpdates = false;
            if (wasHeld && gripState != BatGripConstants.GripIdle) SetBodyHeld(true);
        }
        UpdateProxyPresentation(_lastLeftProxy, _lastRightProxy);
        UpdateMotion(recovered || _deferredResetVelocity, _deferredSolvePose,
            recovered && gripState == BatGripConstants.GripLocked);
        if (_deferredDiscontinuity && objectSync != null && canControl) objectSync.FlagDiscontinuity();
        _deferredResetVelocity = false;
        _deferredSolvePose = false;
        _deferredDiscontinuity = false;
    }

    // A remote release finishes its existing visual interpolation before stopping.
#if VVBC_PROFILING
    public void _MotionReleaseFinished()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_MotionReleaseFinished();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_MotionReleaseFinished()
#else
    public void _MotionReleaseFinished()
#endif
    {
        UpdateMotion(false, false, false);
    }

    private void RefreshHeldPickups()
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        int left = FilterRecentlyDropped(GetHeldProxy(player, BatGripConstants.HandLeft));
        int right = FilterRecentlyDropped(GetHeldProxy(player, BatGripConstants.HandRight));
        ReconcilePickups(left, right);
    }

    private int FilterRecentlyDropped(int proxy)
    {
        if (proxy == BatGripConstants.ProxyA && (_recentlyDroppedProxies & 1) != 0) return BatGripConstants.ProxyNone;
        if (proxy == BatGripConstants.ProxyB && (_recentlyDroppedProxies & 2) != 0) return BatGripConstants.ProxyNone;
        return proxy;
    }

    // Recovery for a missed SDK callback; normal Pickup/Drop transitions are immediate.
#if VVBC_PROFILING
    public void _RecoverPickups()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_RecoverPickups();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_RecoverPickups()
#else
    public void _RecoverPickups()
#endif
    {
        _pickupRecoveryScheduled = false;
        if (!isSpawned || !CanControlBody()) return;
        if (!_gripSettlementScheduled) RefreshHeldPickups();
        // The same tick recovers a stow whose delayed event was refused, and lets Motion
        // notice a held Pickup offset that changed without a grip event (desktop, IK).
        if (_stowPending && TryStowAt(Time.time)) return;
        if (gripState != BatGripConstants.GripIdle && motion != null && motion.gameObject.activeSelf)
            motion.RequestGripPoseCheck();
        SchedulePickupRecovery();
    }

#if VVBC_PROFILING
    public void _GripEventsSettled()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_GripEventsSettled();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_GripEventsSettled()
#else
    public void _GripEventsSettled()
#endif
    {
        if (_settlementVersion != _gripEventVersion)
        {
            _settlementVersion = _gripEventVersion;
            SendCustomEventDelayedFrames(nameof(_GripEventsSettled), 2);
            return;
        }
        _gripSettlementScheduled = false;
        _recentlyDroppedProxies = 0;
    }

    private void SchedulePickupRecovery()
    {
        if (_pickupRecoveryScheduled || !isSpawned || !CanControlBody()) return;
        _pickupRecoveryScheduled = true;
        SendCustomEventDelayedFrames(nameof(_RecoverPickups), 60);
    }

    private int SelectMotionMode(bool spawned, bool localOwner, bool canControl, bool ownersMatch, int state)
    {
        if (!spawned || !ownersMatch) return BatMotionBehaviour.Inactive;
        if (localOwner)
        {
            if (!canControl) return BatMotionBehaviour.Inactive;
            return state == BatGripConstants.GripIdle ? BatMotionBehaviour.LocalFree : BatMotionBehaviour.LocalHeld;
        }
        return state == BatGripConstants.GripIdle ? BatMotionBehaviour.Inactive : BatMotionBehaviour.RemoteHeld;
    }

    private void UpdateMotion(bool resetVelocity, bool solveNow, bool recaptureLock)
    {
        if (_deferMotionUpdates) return;
        SchedulePickupRecovery();
        if (motion == null) return;
        VRCPlayerApi owner = Networking.GetOwner(gameObject);
        VRCPlayerApi bodyOwner = objectSync != null ? Networking.GetOwner(objectSync.gameObject) : null;
        bool localOwner = owner != null && owner.isLocal;
        bool ownersMatch = owner != null && bodyOwner != null && owner.playerId == bodyOwner.playerId;
        bool canControl = localOwner && ownersMatch && body != null && objectSync.gameObject == body.gameObject;
        int mode = SelectMotionMode(isSpawned, localOwner, canControl, ownersMatch, gripState);
        GameObject target = motion.gameObject;
        if (mode == BatMotionBehaviour.Inactive)
        {
            if (target.activeSelf)
            {
                if (isSpawned && ownersMatch && owner != null && !owner.isLocal &&
                    gripState == BatGripConstants.GripIdle && motion.BeginRemoteRelease()) return;
                motion.StopMotion();
                target.SetActive(false);
            }
            return;
        }
        if (!target.activeSelf) target.SetActive(true);
        if (mode == BatMotionBehaviour.RemoteHeld)
            motion.SetRemoteGripPose(gripPoseRevision, gripLowerOffsetPosition, gripLowerOffsetRotation, gripUpperOffsetPosition);
        motion.Configure(mode, gripState, lowerHand, upperHand, _lowerProxy, _upperProxy,
            _lastLeftProxy, _lastRightProxy, stateRevision, owner, resetVelocity, solveNow, recaptureLock, this);
    }

    private int GetHeldProxy(VRCPlayerApi player, int hand)
    {
        if (player == null || hand == BatGripConstants.HandNone) return BatGripConstants.ProxyNone;
        VRC_Pickup pickup = player.GetPickupInHand(hand == BatGripConstants.HandLeft
            ? VRC_Pickup.PickupHand.Left : VRC_Pickup.PickupHand.Right);
        if (pickup == null) return BatGripConstants.ProxyNone;
        if (pickup == gripA) return BatGripConstants.ProxyA;
        if (pickup == gripB) return BatGripConstants.ProxyB;
        return BatGripConstants.ProxyOther;
    }

    private string ProxyName(int proxy)
    {
        if (proxy == BatGripConstants.ProxyA) return "GripA";
        if (proxy == BatGripConstants.ProxyB) return "GripB";
        if (proxy == BatGripConstants.ProxyOther) return "Other";
        return "None";
    }

    private int HandHoldingProxy(int proxy, int leftProxy, int rightProxy)
    {
        return BatGripLogic.HandHoldingProxy(proxy, leftProxy, rightProxy);
    }

    private void ReconcilePickups(int leftProxy, int rightProxy)
    {
        if (debugGripTransitions && (leftProxy != _lastLeftProxy || rightProxy != _lastRightProxy))
            Debug.Log("Bat pickups: left=" + ProxyName(leftProxy) + " right=" + ProxyName(rightProxy) +
                " state=" + gripState + " lowerProxy=" + ProxyName(_lowerProxy) + " upperProxy=" + ProxyName(_upperProxy) +
                " localOwner=" + IsLocalOwner());
        if ((_lastLeftProxy == BatGripConstants.ProxyA || _lastLeftProxy == BatGripConstants.ProxyB) &&
            leftProxy != _lastLeftProxy) EndUse(BatGripConstants.HandLeft);
        if ((_lastRightProxy == BatGripConstants.ProxyA || _lastRightProxy == BatGripConstants.ProxyB) &&
            rightProxy != _lastRightProxy) EndUse(BatGripConstants.HandRight);
        _lastLeftProxy = leftProxy;
        _lastRightProxy = rightProxy;

        int lowerHeldHand = HandHoldingProxy(_lowerProxy, leftProxy, rightProxy);
        int upperHeldHand = HandHoldingProxy(_upperProxy, leftProxy, rightProxy);
        int nextState;
        int nextLower;
        int nextUpper;
        bool promoted;
        if (!ResolvePickupState(lowerHeldHand, upperHeldHand,
                out nextState, out nextLower, out nextUpper, out promoted)) return;
        if (!isSpawned || !CanControlBody()) return;
        // A Bat released while Locked resumes its saved lock when the Lower proxy is picked up again.
        if (gripState == BatGripConstants.GripIdle && nextState == BatGripConstants.GripLowerHeld &&
            !promoted && TryResumeLock(nextLower))
            nextState = BatGripConstants.GripLocked;

        CommitGripState(nextState, nextLower, nextUpper, promoted);
    }

    private void SwapProxyRoles()
    {
        int previousLower = _lowerProxy;
        _lowerProxy = _upperProxy;
        _upperProxy = previousLower;
    }

    private void CommitGripState(int nextState, int nextLower,
        int nextUpper, bool promoted)
    {
        if (!CanControlBody()) return;
        CommitAuthorizedGripState(nextState, nextLower, nextUpper, promoted);
    }

    private void CommitAuthorizedGripState(int nextState, int nextLower,
        int nextUpper, bool promoted)
    {
        bool wasHeld = gripState != BatGripConstants.GripIdle;
        bool willBeHeld = nextState != BatGripConstants.GripIdle;
        if (gripState == nextState && lowerHand == nextLower && upperHand == nextUpper) return;

        if (promoted) SwapProxyRoles();
        gripState = nextState;
        lowerHand = nextLower;
        upperHand = nextUpper;
        stateRevision = stateRevision + 1;
        if (debugGripTransitions)
            Debug.Log("Bat state=" + gripState + " lowerHand=" + lowerHand + " upperHand=" + upperHand +
                " lowerProxy=" + ProxyName(_lowerProxy) + " upperProxy=" + ProxyName(_upperProxy) + " localOwner=" + IsLocalOwner());

        if (CanControlBody())
        {
            if (!wasHeld && willBeHeld)
            {
                SetBodyHeld(true);
            }
            else if (wasHeld && !willBeHeld)
            {
                SetBodyHeld(false);
                if (body != null)
                {
                    if (motion != null && motion.gameObject.activeSelf) motion.ReleaseVelocity();
                }
                // Only the last release starts the timer; changing hands or Lock does not.
                ScheduleStow(_stowOnRelease ? 0f : releasedStowSeconds);
            }
        }
        if (willBeHeld) _stowPending = false;

        RequestSerialization();

        ApplyBodyCollider();
        UpdateProxyPresentation(_lastLeftProxy, _lastRightProxy);
        bool resetVelocity = willBeHeld && (promoted || !wasHeld);
        bool solveNow = resetVelocity || (willBeHeld && gripState == BatGripConstants.GripLocked);
        // Promotion and a resumed saved lock (Idle straight to Locked) make Body jump.
        bool jump = promoted || (!wasHeld && gripState == BatGripConstants.GripLocked);
        if (_deferMotionUpdates)
        {
            _deferredResetVelocity = _deferredResetVelocity || resetVelocity;
            _deferredSolvePose = _deferredSolvePose || solveNow;
            _deferredDiscontinuity = _deferredDiscontinuity || jump;
        }
        else
        {
            UpdateMotion(resetVelocity, solveNow, false);
            if (jump && objectSync != null && CanControlBody()) objectSync.FlagDiscontinuity();
        }
    }

    private bool ResolvePickupState(int lowerHeldHand, int upperHeldHand,
        out int nextState, out int nextLower, out int nextUpper, out bool promoted)
    {
        BatGripTransition result = BatGripLogic.ResolvePickup(gripState, lowerHand, upperHand,
            lowerHeldHand, upperHeldHand);
        nextState = result.state;
        nextLower = result.lowerHand;
        nextUpper = result.upperHand;
        promoted = result.promoted;
        return result.changed;
    }

    private bool ResolveUse(int hand, out int nextState, out int nextLower, out int nextUpper)
    {
        BatGripTransition result = BatGripLogic.ResolveUse(gripState, lowerHand, upperHand, hand);
        nextState = result.state;
        nextLower = result.lowerHand;
        nextUpper = result.upperHand;
        return result.changed;
    }

    private int ToGripHand(HandType hand)
    {
        if (hand == HandType.LEFT) return BatGripConstants.HandLeft;
        if (hand == HandType.RIGHT) return BatGripConstants.HandRight;
        return BatGripConstants.HandNone;
    }

    private bool ReferencesReady()
    {
        return lowerGrip != null && upperGrip != null && visualRoot != null &&
            body != null && objectSync != null && gripA != null && gripB != null;
    }

    private bool IsLocalOwner()
    {
        VRCPlayerApi localPlayer = Networking.LocalPlayer;
        return localPlayer != null && Networking.IsOwner(localPlayer, gameObject);
    }

    private bool CanControlBody()
    {
        VRCPlayerApi localPlayer = Networking.LocalPlayer;
        return localPlayer != null && body != null && objectSync != null &&
            objectSync.gameObject == body.gameObject && Networking.IsOwner(localPlayer, gameObject) &&
            Networking.IsOwner(localPlayer, objectSync.gameObject);
    }

    private void CheckBodyOwnership()
    {
        if (objectSync == null) return;
        VRCPlayerApi batOwner = Networking.GetOwner(gameObject);
        VRCPlayerApi bodyOwner = Networking.GetOwner(objectSync.gameObject);
        if (batOwner == null || bodyOwner == null) return;
        if (batOwner.playerId == bodyOwner.playerId)
        {
            _ownershipMismatchReported = false;
            return;
        }
        if (_ownershipMismatchReported) return;
        _ownershipMismatchReported = true;
        Debug.LogError("BatBehaviour: Bat and Body owners differ; Body control and pickup are disabled until ownership matches.");
    }

    private Transform GetProxyTransform(int proxy)
    {
        if (proxy == BatGripConstants.ProxyA && gripA != null) return gripA.transform;
        if (proxy == BatGripConstants.ProxyB && gripB != null) return gripB.transform;
        return null;
    }

    private void SetBodyHeld(bool held)
    {
        if (!CanControlBody()) return;
        if (body != null && held && !body.isKinematic)
        {
            body.velocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
        }
        if (objectSync != null)
        {
            objectSync.SetKinematic(held);
            objectSync.SetGravity(!held);
        }
        if (body == null) return;

        body.isKinematic = held;
        body.useGravity = !held;
    }

    private void ApplyBodyCollider()
    {
        if (_bodyCollider == null && body != null) _bodyCollider = body.GetComponent<Collider>();
        if (_bodyCollider != null) _bodyCollider.enabled = isSpawned && gripState == BatGripConstants.GripIdle;
    }

    private void ApplySpawnPresentation()
    {
        if (_visualRenderers == null && visualRoot != null)
            _visualRenderers = visualRoot.GetComponentsInChildren<Renderer>(true);
        if (_visualRenderers != null)
            for (int i = 0; i < _visualRenderers.Length; i++)
                if (_visualRenderers[i] != null) _visualRenderers[i].enabled = isSpawned;
        ApplyBodyCollider();
    }

    // Bat resolution belongs to the switch; all state and physics changes stay here.
    public bool Respawn(Vector3 position, Quaternion rotation)
    {
        if (!ReferencesReady() || !CanControlBody() || gripState != BatGripConstants.GripIdle || gripA.IsHeld || gripB.IsHeld)
            return false;
        return RespawnOwned(position, rotation);
    }

    private bool RespawnOwned(Vector3 position, Quaternion rotation)
    {
        if (!ReferencesReady() || !CanControlBody() || gripState != BatGripConstants.GripIdle || gripA.IsHeld || gripB.IsHeld)
            return false;
        if (!body.isKinematic)
        {
            body.velocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
        }
        objectSync.SetKinematic(true);
        objectSync.SetGravity(false);
        body.isKinematic = true;
        body.useGravity = false;
        body.transform.SetPositionAndRotation(position, rotation);
        objectSync.FlagDiscontinuity();
        MarkSpawned();
        ScheduleStow(unheldStowSeconds);
        ApplySpawnPresentation();
        UpdateMotion(true, false, false);
        ApplyBodyCollider();
        Transform lowerProxy = GetProxyTransform(_lowerProxy);
        Transform upperProxy = GetProxyTransform(_upperProxy);
        if (lowerProxy != null) lowerProxy.SetPositionAndRotation(lowerGrip.position, lowerGrip.rotation);
        if (upperProxy != null) upperProxy.SetPositionAndRotation(upperGrip.position, upperGrip.rotation);
        UpdateProxyPresentation(BatGripConstants.ProxyNone, BatGripConstants.ProxyNone);
        return true;
    }

    private void MarkSpawned()
    {
        _stowOnRelease = false;
        if (!IsLocalOwner() || isSpawned) return;
        isSpawned = true;
        RequestSerialization();
    }

    public Quaternion DefaultSpawnRotation()
    {
        // Body has identity local rotation in the Bat prefab; its parent stays fixed under ObjectSync.
        return transform.rotation;
    }

    private void UpdateProxyPresentation(int leftProxy, int rightProxy)
    {
        bool allowed = CanControlBody();
        UpdateProxy(gripA, _gripARenderer, _gripACollider, BatGripConstants.ProxyA, leftProxy, rightProxy, allowed);
        UpdateProxy(gripB, _gripBRenderer, _gripBCollider, BatGripConstants.ProxyB, leftProxy, rightProxy, allowed);
    }

    private void UpdateProxy(VRC_Pickup pickup, Renderer guide, Collider collider, int proxy,
        int leftProxy, int rightProxy, bool allowed)
    {
        if (pickup == null) return;
        bool available = CanPickupProxy(allowed, proxy);
        if (guide != null && guide.enabled != available) guide.enabled = available;
        if (collider != null && collider.enabled != available) collider.enabled = available;
        if (pickup.pickupable != available) pickup.pickupable = available;

        if (!available || proxy == leftProxy || proxy == rightProxy || pickup.IsHeld) return;
        Transform anchor = proxy == _lowerProxy ? lowerGrip : upperGrip;
        if (anchor != null) pickup.transform.SetPositionAndRotation(anchor.position, anchor.rotation);
    }

    private bool CanPickupProxy(bool allowed, int proxy)
    {
        return isSpawned && allowed && (proxy == _lowerProxy ||
            (gripState != BatGripConstants.GripIdle && proxy == _upperProxy));
    }

    // ---- Automatic stow (owner-local timer, synchronized through isSpawned) ----

    private void ScheduleStow(float delay)
    {
        if (!(delay > 0f)) delay = 0f;
        ReserveStowAt(Time.time, delay);
        SendCustomEventDelayedSeconds(nameof(_StowTimerElapsed), delay);
    }

    private void ReserveStowAt(float now, float delay)
    {
        _stowPending = true;
        _stowDeadline = now + delay;
    }

#if VVBC_PROFILING
    public void _StowTimerElapsed()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_StowTimerElapsed();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_StowTimerElapsed()
#else
    public void _StowTimerElapsed()
#endif
    {
        if (_stowPending) TryStowAt(Time.time);
    }

    // A refused stow keeps its reservation; the pickup-recovery tick retries it.
    private bool TryStowAt(float now)
    {
        if (!StowDueAt(now) || !ReferencesReady() || !CanControlBody() || gripA.IsHeld || gripB.IsHeld) return false;
        _stowPending = false;
        StowOwned();
        return true;
    }

    private bool StowDueAt(float now)
    {
        if (!_stowPending) return false;
        if (!isSpawned || gripState != BatGripConstants.GripIdle)
        {
            _stowPending = false;
            return false;
        }
        return now + StowTimeTolerance >= _stowDeadline;
    }

    private void StowOwned()
    {
        if (!body.isKinematic)
        {
            body.velocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
        }
        objectSync.SetKinematic(true);
        objectSync.SetGravity(false);
        body.isKinematic = true;
        body.useGravity = false;
        MarkStowed();
        ApplySpawnPresentation();
        UpdateProxyPresentation(BatGripConstants.ProxyNone, BatGripConstants.ProxyNone);
        UpdateMotion(false, false, false);
    }

    // The match took the bat away from this player (not on the offense): stowed now, or as soon
    // as it is let go. Spawning it again is the spawn switches' to allow.
    private bool _stowOnRelease;

    public void _StowNow()
    {
        if (!IsLocalOwner() || !isSpawned) return;
        _stowOnRelease = true;
        ScheduleStow(0f);
    }

    private void MarkStowed()
    {
        _stowOnRelease = false;
        if (!IsLocalOwner() || !isSpawned) return;
        isSpawned = false;
        RequestSerialization();
    }

    // ---- Grip pose relative to the owner's hand bones (Manual Sync) ----

    // Motion calls this after the owner's Body pose was solved for this revision.
    public bool PublishGripPose(int revision, Vector3 lowerPosition, Quaternion lowerRotation, Vector3 upperPosition)
    {
        if (!CanControlBody()) return false;
        return StoreGripPose(revision, lowerPosition, lowerRotation, upperPosition);
    }

    private bool StoreGripPose(int revision, Vector3 lowerPosition, Quaternion lowerRotation, Vector3 upperPosition)
    {
        if (!IsLocalOwner() || revision != stateRevision || gripState == BatGripConstants.GripIdle) return false;
        gripPoseRevision = revision;
        gripLowerOffsetPosition = lowerPosition;
        gripLowerOffsetRotation = lowerRotation;
        gripUpperOffsetPosition = upperPosition;
        RequestSerialization();
        return true;
    }

    // ---- Drop/collision sound relayed to the other players ----

    // Body's impact audio calls this after it played the owner's own sound.
    public void SendImpact(Vector3 position, float volume)
    {
        if (!isSpawned || !IsLocalOwner()) return;
        SendCustomNetworkEvent(NetworkEventTarget.Others, nameof(ReceiveImpact), position, volume);
    }

    [NetworkCallable(maxEventsPerSecond: 10)]
#if VVBC_PROFILING
    public void ReceiveImpact(Vector3 position, float volume)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_ReceiveImpact(position, volume);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_ReceiveImpact(Vector3 position, float volume)
#else
    public void ReceiveImpact(Vector3 position, float volume)
#endif
    {
        if (!ImpactAccepted(NetworkCalling.CallingPlayer, position, volume)) return;
        PlayRemoteImpact(position, Mathf.Clamp01(volume));
    }

    private bool ImpactAccepted(VRCPlayerApi caller, Vector3 position, float volume)
    {
        if (!isSpawned || caller == null || caller.isLocal || !Networking.IsOwner(caller, gameObject)) return false;
        return IsFinite(position.x) && IsFinite(position.y) && IsFinite(position.z) && IsFinite(volume);
    }

#if VVBC_PROFILING
    private void PlayRemoteImpact(Vector3 position, float volume)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_PlayRemoteImpact(position, volume);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_PlayRemoteImpact(Vector3 position, float volume)
#else
    private void PlayRemoteImpact(Vector3 position, float volume)
#endif
    {
        UdonBehaviour effects = vvbcBatContactEffects;
        if (effects == null) return;
        effects.SetProgramVariable("remoteImpactPosition", position);
        effects.SetProgramVariable("remoteImpactVolume", volume);
        effects.SendCustomEvent("PlayRemoteImpact");
    }

    private bool IsFinite(float value)
    {
        return !float.IsNaN(value) && value <= float.MaxValue && value >= -float.MaxValue;
    }
}
