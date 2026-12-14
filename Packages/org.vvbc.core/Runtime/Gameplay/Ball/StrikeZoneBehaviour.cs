using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// The origin is the rear tip of the plate; forward points toward the pitcher.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public partial class StrikeZoneBehaviour : TsukimiBehaviour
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
    private string[] _vvbcNames = { "StrikeZoneBehaviour", "manual" };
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
    // Legacy standalone prefabs can retain their original origin; HomePlate uses its root.
    [HideInInspector] public Transform plateOrigin;
    [Header("Home Plate")]
    [Tooltip("The physical Ball assigned to this HomePlate.")]
    public BallBehaviour ball;
    [Tooltip("Optional strike zone outline refreshed when the effective zone may change.")]
    public StrikeZoneFrameBehaviour frame;
    [Tooltip("Plate depth in metres, from the rear tip toward the pitcher.")]
    public float plateDepth = 0.4318f;
    [Header("Strike Zone")]
    [Tooltip("Zone width in metres.")]
    public float width = 0.4318f;
    // MLB's 2026 ABS proportions for a 1.80 m batter: 27% to 53.5% of height.
    [Tooltip("Height of the bottom edge above the plate origin, in metres.")] public float bottom = 0.486f;
    [Tooltip("Height of the top edge above the plate origin, in metres.")] public float top = 0.963f;
    [Tooltip("Horizontal and vertical offset in metres, in HomePlate coordinates.")]
    public Vector2 zoneCenterOffset;

    [Header("Batter Occupancy")]
    public bool useBatterOccupancy;
    [Tooltip("Local practice copy (LocalRig): standing in a box is enough; nothing is claimed or serialized.")]
    public bool localOnly;
    public UdonBehaviour contactListener;
    [Tooltip("Told (_OnBoxOccupantChanged) when the synced occupant changes on this client (the main field's batter box status).")]
    public UdonBehaviour occupantListener;
    [Header("Occupant Only Objects")]
    public GameObject[] occupantOnlyObjects;
    [Header("Batter Height")]
    public float eyeToHeightOffset = 0.10f;
    public float bottomHeightRatio = 0.270f;
    public float topHeightRatio = 0.535f;
    public float defaultBatterHeight = 1.80f;
    [Tooltip("The batter's eye height is held to this range before the zone is sized, so avatar scaling cannot shrink or grow the zone past a human range. Max at or below min: no limit.")]
    public float minBatterEyeHeight = 1.20f;
    public float maxBatterEyeHeight = 1.90f;
    [UdonSynced] public int occupantPlayerId = -1;
    [UdonSynced] public float syncedZoneBottom;
    [UdonSynced] public float syncedZoneTop;

    // These values are copied at release, so a later adjustment does not change a pitch.
    public Vector3 snapshotOrigin;
    public Vector3 snapshotForward;
    public Vector3 snapshotRight;
    public float snapshotDepth;
    public float snapshotWidth;
    public float snapshotBottom;
    public float snapshotTop;

    // Local only. The reporter also listens between pitches for practice swings.
    [HideInInspector] public UdonBehaviour swingListener;
    public int LocalSwingSide()
    {
        if (!IsLocalOccupant() || _insideLeft == _insideRight) return 0;
        return _insideLeft ? 1 : -1;
    }

    private bool _insideLeft;
    private bool _insideRight;
    private bool _claimPending;
    private bool _ownershipLost;
    private bool _confirmedLocal;
    // Set by the lane while this client practises on a LocalRig: the occupant-only objects
    // (the bat switches) stay available without claiming the shared plate.
    private bool _occupantObjectsForced;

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
        UpdateLocalAccess();
    }

    public bool IsLocalOccupant()
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        if (localOnly) return useBatterOccupancy && Utilities.IsValid(local) && (_insideLeft || _insideRight);
        return useBatterOccupancy && !_ownershipLost && Utilities.IsValid(local) && (_insideLeft || _insideRight) &&
            occupantPlayerId == local.playerId && Networking.IsOwner(gameObject);
    }

    // Called only for the local player's trigger events by the two boxes.
    public void SetBatterBoxInside(bool left, bool inside)
    {
        if (left) _insideLeft = inside; else _insideRight = inside;
        VRCPlayerApi local = Networking.LocalPlayer;
        if (!Utilities.IsValid(local)) return;
        if (localOnly)
        {
            bool occupied = _insideLeft || _insideRight;
            occupantPlayerId = occupied ? local.playerId : -1;
            if (!(occupied ? SetEyeHeight(local.GetAvatarEyeHeightAsMeters()) || SetHeight(defaultBatterHeight)
                : SetHeight(defaultBatterHeight))) { syncedZoneBottom = 0f; syncedZoneTop = 0f; }
            UpdateLocalAccess();
            return;
        }
        if (inside)
        {
            if (occupantPlayerId < 0)
            {
                _claimPending = true;
                if (!Networking.IsOwner(gameObject)) Networking.SetOwner(local, gameObject);
                if (Networking.IsOwner(gameObject)) CompleteClaim();
            }
        }
        else if (!_insideLeft && !_insideRight)
        {
            _claimPending = false;
            if (Networking.IsOwner(gameObject) && occupantPlayerId == local.playerId) ClearOccupant();
        }
        UpdateLocalAccess();
    }

    private void CompleteClaim()
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        if (!_claimPending || _ownershipLost || !Utilities.IsValid(local) ||
            !Networking.IsOwner(gameObject) || !(_insideLeft || _insideRight)) return;
        _claimPending = false;
        _confirmedLocal = true;
        occupantPlayerId = local.playerId;
        if (!SetEyeHeight(local.GetAvatarEyeHeightAsMeters()) && !SetHeight(defaultBatterHeight))
        { syncedZoneBottom = 0f; syncedZoneTop = 0f; }
        RequestSerialization();
        UpdateLocalAccess();
    }

    private void ClearOccupant()
    {
        if (_ownershipLost || !Networking.IsOwner(gameObject)) return;
        _confirmedLocal = false;
        occupantPlayerId = -1;
        if (!SetHeight(defaultBatterHeight)) { syncedZoneBottom = 0f; syncedZoneTop = 0f; }
        RequestSerialization();
        UpdateLocalAccess();
    }

#if VVBC_PROFILING
    public override bool OnOwnershipRequest(VRCPlayerApi requestingPlayer, VRCPlayerApi requestedOwner)
    {
        double vvbcStart = VvbcBegin(false);
        bool vvbcResult = VvbcBody_OnOwnershipRequest(requestingPlayer, requestedOwner);
        VvbcEnd(vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_OnOwnershipRequest(VRCPlayerApi requestingPlayer, VRCPlayerApi requestedOwner)
#else
    public override bool OnOwnershipRequest(VRCPlayerApi requestingPlayer, VRCPlayerApi requestedOwner)
#endif
    {
        return occupantPlayerId < 0 || (Utilities.IsValid(requestingPlayer) && Utilities.IsValid(requestedOwner) &&
            requestingPlayer.playerId == occupantPlayerId && requestedOwner.playerId == occupantPlayerId);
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
        _ownershipLost = !Utilities.IsValid(player) || !player.isLocal;
        // Keep an entry request until the player exits. Competing ownership
        // callbacks and occupant updates can report another contender before
        // reporting this client as the final owner. Players who entered an
        // already occupied plate never make a request in the first place.
        if (_ownershipLost)
        {
            if (_confirmedLocal && (_insideLeft || _insideRight)) _claimPending = true;
            _confirmedLocal = false;
        }
        UpdateLocalAccess();
        if (!_ownershipLost) SendCustomEventDelayedFrames(nameof(_RepairOwnership), 1);
        _RepairOwnership();
    }

#if VVBC_PROFILING
    public void _RepairOwnership()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_RepairOwnership();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_RepairOwnership()
#else
    public void _RepairOwnership()
#endif
    {
        if (_ownershipLost) return;
        if (!Networking.IsOwner(gameObject)) return;
        if (_claimPending && (_insideLeft || _insideRight)) CompleteClaim();
        else if (occupantPlayerId >= 0 && !IsLocalOccupant()) ClearOccupant();
    }

#if VVBC_PROFILING
    public override void OnPlayerLeft(VRCPlayerApi player)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnPlayerLeft(player);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnPlayerLeft(VRCPlayerApi player)
#else
    public override void OnPlayerLeft(VRCPlayerApi player)
#endif
    {
        // The departing player's API may already be invalid. Recheck the
        // synchronized ID after the player list settles as well as now.
        _RepairDepartedOccupant();
        SendCustomEventDelayedFrames(nameof(_RepairDepartedOccupant), 1);
    }

#if VVBC_PROFILING
    public void _RepairDepartedOccupant()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_RepairDepartedOccupant();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_RepairDepartedOccupant()
#else
    public void _RepairDepartedOccupant()
#endif
    {
        if (localOnly) return;
        if (occupantPlayerId >= 0 && Networking.IsOwner(gameObject) &&
            !Utilities.IsValid(VRCPlayerApi.GetPlayerById(occupantPlayerId))) ClearOccupant();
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
        VRCPlayerApi local = Networking.LocalPlayer;
        if (Utilities.IsValid(local) && Networking.IsOwner(gameObject) && !_ownershipLost && _confirmedLocal &&
            (_insideLeft || _insideRight) && occupantPlayerId != local.playerId)
        {
            _claimPending = true;
            CompleteClaim();
            return;
        }
        UpdateLocalAccess();
        if (Networking.IsOwner(gameObject)) _RepairOwnership();
    }

#if VVBC_PROFILING
    public override void OnAvatarChanged(VRCPlayerApi player) { double vvbcStart = VvbcBegin(false); VvbcBody_OnAvatarChanged(player); VvbcEnd(vvbcStart); } private void VvbcBody_OnAvatarChanged(VRCPlayerApi player) { RefreshLocalHeight(player); }
#else
    public override void OnAvatarChanged(VRCPlayerApi player) { RefreshLocalHeight(player); }
#endif
#if VVBC_PROFILING
    public override void OnAvatarEyeHeightChanged(VRCPlayerApi player, float previousHeight) { double vvbcStart = VvbcBegin(false); VvbcBody_OnAvatarEyeHeightChanged(player, previousHeight); VvbcEnd(vvbcStart); } private void VvbcBody_OnAvatarEyeHeightChanged(VRCPlayerApi player, float previousHeight) { RefreshLocalHeight(player); }
#else
    public override void OnAvatarEyeHeightChanged(VRCPlayerApi player, float previousHeight) { RefreshLocalHeight(player); }
#endif

    private void RefreshLocalHeight(VRCPlayerApi player)
    {
        if (!Utilities.IsValid(player) || !player.isLocal || !IsLocalOccupant()) return;
        float oldBottom = syncedZoneBottom;
        float oldTop = syncedZoneTop;
        if (!SetEyeHeight(player.GetAvatarEyeHeightAsMeters())) return;
        if (oldBottom != syncedZoneBottom || oldTop != syncedZoneTop)
        {
            if (!localOnly) RequestSerialization();
            if (frame != null) frame.Refresh();
        }
    }

    private bool SetHeight(float height)
    {
        if (float.IsNaN(height) || height <= 0f || height > float.MaxValue) return false;
        float lower = height * bottomHeightRatio;
        float upper = height * topHeightRatio;
        if (!ValidHeight(lower, upper)) return false;
        syncedZoneBottom = lower;
        syncedZoneTop = upper;
        return true;
    }

    private bool SetEyeHeight(float eyeHeight)
    {
        if (float.IsNaN(eyeHeight) || eyeHeight <= 0f || eyeHeight > float.MaxValue) return false;
        return SetHeight(PlayEyeHeight(eyeHeight, minBatterEyeHeight, maxBatterEyeHeight) + eyeToHeightOffset);
    }

    // The eye height the zone is sized from: players choose their avatar scale (0.2 to 5 m and
    // beyond), the zone stays within a human range.
    public static float PlayEyeHeight(float eyeHeight, float minimum, float maximum)
    {
        if (!(maximum > minimum) || !(minimum > 0f)) return eyeHeight;
        return Mathf.Clamp(eyeHeight, minimum, maximum);
    }

    private bool ValidHeight(float lower, float upper)
    {
        return !float.IsNaN(lower) && !float.IsNaN(upper) && lower >= 0f &&
            upper <= float.MaxValue && upper > lower;
    }

    public float EffectiveBottom()
    {
        if (!useBatterOccupancy) return bottom;
        if (occupantPlayerId >= 0 && ValidHeight(syncedZoneBottom, syncedZoneTop)) return syncedZoneBottom;
        float lower = defaultBatterHeight * bottomHeightRatio;
        float upper = defaultBatterHeight * topHeightRatio;
        return ValidHeight(lower, upper) ? lower : 0.486f;
    }

    public float EffectiveTop()
    {
        if (!useBatterOccupancy) return top;
        if (occupantPlayerId >= 0 && ValidHeight(syncedZoneBottom, syncedZoneTop)) return syncedZoneTop;
        float lower = defaultBatterHeight * bottomHeightRatio;
        float upper = defaultBatterHeight * topHeightRatio;
        return ValidHeight(lower, upper) ? upper : 0.963f;
    }

    private void UpdateLocalAccess()
    {
        bool active = _occupantObjectsForced || IsLocalOccupant();
        if (occupantOnlyObjects != null)
            for (int i = 0; i < occupantOnlyObjects.Length; i++)
                if (occupantOnlyObjects[i] != null) occupantOnlyObjects[i].SetActive(active);
        if (contactListener != null) contactListener.SendCustomEvent("OnOccupancyChanged");
        if (swingListener != null) swingListener.SendCustomEvent("_OnSwingAccess");
        if (frame != null) frame.Refresh();
        if (occupantListener != null && occupantPlayerId != _occupantTold)
        {
            _occupantTold = occupantPlayerId;
            occupantListener.SendCustomEvent("_OnBoxOccupantChanged");
        }
    }

    // The occupant occupantListener was last told about.
    private int _occupantTold = -1;

    public void SetOccupantObjectsForced(bool forced)
    {
        if (_occupantObjectsForced == forced) return;
        _occupantObjectsForced = forced;
        UpdateLocalAccess();
    }

    public void _Snapshot()
    {
        Transform plate = PlateTransform();
        snapshotForward = StrikeZoneGeometry.Forward(plate.forward);
        snapshotRight = StrikeZoneGeometry.Right(snapshotForward);
        snapshotOrigin = plate.position + snapshotRight * zoneCenterOffset.x;
        snapshotDepth = plateDepth;
        snapshotWidth = width;
        snapshotBottom = EffectiveBottom() + zoneCenterOffset.y;
        snapshotTop = EffectiveTop() + zoneCenterOffset.y;
    }

    public Vector3 AimPoint(int column, int row)
    {
        Transform plate = PlateTransform();
        return StrikeZoneGeometry.AimPoint(plate.position, plate.forward, plateDepth,
            width, EffectiveBottom(), EffectiveTop(), zoneCenterOffset, column, row);
    }

    public Transform PlateTransform()
    {
        return plateOrigin != null ? plateOrigin : transform;
    }

    public bool ContainsBall(Vector3 position, float radius)
    {
        return StrikeZoneGeometry.ContainsBall(position, radius, snapshotOrigin, snapshotRight,
            snapshotWidth, snapshotBottom, snapshotTop);
    }
}
