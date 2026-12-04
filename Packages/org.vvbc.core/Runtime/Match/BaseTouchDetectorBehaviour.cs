using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

// Base contact of the local player (docs/development/player-event-collector.md). Each client
// detects only its own player; nobody scans other players' bones for bases.
//
// Five regions, combined with OR per base: the VRChat player capsule (the base zones' player
// trigger events) and a sphere on each hand and foot (Humanoid bone positions in PostLateUpdate,
// one fixed radius for everyone, no avatar scaling, tested against the base's oriented box with
// math, no extra colliders). A base is touched while any region touches it; BaseTouchEnter when
// the first region touches, BaseTouchExit when the last one leaves. Regions changing while the
// base stays touched send nothing. Each base is independent. A missing bone disables only its
// sphere. A capsule left inside after a missed exit (respawn, teleport) is cleared when the
// player is clearly away from the box, or at a respawn; a capsule inside whose enter was missed is
// filled in by the zone's trigger stay.
//
// Cost: nothing per frame while the player is away from every base. A poll every pollSeconds
// checks the distance and enables the per-frame sampling near a base (or while touching one).
// Events and the contact bits go to the local PlayerObject's collector; touching never moves a
// runner's awarded base or changes the match.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class BaseTouchDetectorBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Detailed runtime profiling (docs/development/runtime-profiling.md). Same as the standard block,
    // except: every call is timed (no 1-in-16 sampling), helper methods from index _vvbcFirstSection are
    // measured as sections, and calls of 2 ms or more are kept as SPIKE records with their frame and depth.
    // _vvbcStats: [0] period start, [1] next flush, [2] requests, [3] serializations, [4] successes,
    // [5] failures, [6] bytes, [7] max bytes, then calls, samples, summed seconds and max seconds per event.
    private string[] _vvbcNames = { "BaseTouchDetectorBehaviour", "none", "Start", "OnPlayerRespawn", "_Poll", "PostLateUpdate", "CacheGeometry", "SetCapsule", "ShouldTrack", "Evaluate", "Transition", "Flush" };
    private double[] _vvbcStats = new double[8 + 4 * 10];
    private int _vvbcFirstSection = 4;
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
    [Header("Bases")]
    [Tooltip("Zones of Home, 1B, 2B, 3B (index = base).")]
    public BaseZoneBehaviour[] zones = new BaseZoneBehaviour[ContactRules.BaseCount];

    [Header("Hand and foot spheres")]
    [Tooltip("Radius of each hand and foot sphere, in metres (diameter 10 cm). Default 0.05.")]
    public float sphereRadius = 0.05f;
    [Tooltip("Offset of each sphere from its bone, in the bone's space, in metres. Default zero.")]
    public Vector3 sphereOffset = Vector3.zero;

    [Header("Activation")]
    [Tooltip("Horizontal distance from a base within which the hands and feet are sampled every frame, in metres. Default 4.")]
    public float activationDistance = 4f;
    [Tooltip("Seconds between distance checks while away from every base. Default 0.2.")]
    public float pollSeconds = 0.2f;
    [Tooltip("A capsule still reported inside is cleared once the player is this far outside the box horizontally, in metres. Default 1.")]
    public float capsuleReleaseMargin = 1f;

    private readonly Vector3[] _center = new Vector3[ContactRules.BaseCount];
    private readonly Quaternion[] _rotation = new Quaternion[ContactRules.BaseCount];
    private readonly Vector3[] _half = new Vector3[ContactRules.BaseCount];
    private readonly float[] _cut = new float[ContactRules.BaseCount];
    private readonly bool[] _hasBase = new bool[ContactRules.BaseCount];
    private readonly bool[] _capsule = new bool[ContactRules.BaseCount];
    private readonly int[] _parts = new int[ContactRules.BaseCount];
    private readonly Vector3[] _spheres = new Vector3[ContactRules.SphereCount];
    private readonly bool[] _sphereValid = new bool[ContactRules.SphereCount];
    private int _touchMask;
    private int _publishedMask;
    // Transitions of the last Evaluate, handed to the collector after it (Flush).
    private const int MaxQueued = ContactRules.BaseCount * 2;
    private readonly int[] _queuedType = new int[MaxQueued];
    private readonly int[] _queuedBase = new int[MaxQueued];
    private readonly int[] _queuedParts = new int[MaxQueued];
    private readonly Vector3[] _queuedPosition = new Vector3[MaxQueued];
    private int _queued;
    private PlayerEventCollectorBehaviour _collector;
    private float _nextCollectorSearch;
    private bool _geometryCached;

    // Diagnostics.
    private readonly int[] _enters = new int[ContactRules.BaseCount];
    private readonly int[] _exits = new int[ContactRules.BaseCount];
    private int _lastEventType;
    private int _lastEventBase = ContactRules.NoBase;
    private int _lastEventParts;
    private Vector3 _lastEventPosition;
    private int _unrecorded;
    private int _missedCapsuleExits;
    private int _samples;

#if VVBC_PROFILING
    void Start()
    {
        double vvbcStart = VvbcBegin(0, false);
        VvbcBody_Start();
        VvbcEnd(0, vvbcStart);
    }
    private void VvbcBody_Start()
#else
    void Start()
#endif
    {
        CacheGeometry();
        enabled = false;
        SendCustomEventDelayedSeconds(nameof(_Poll), Mathf.Max(0.05f, pollSeconds));
    }

    public int GetTouchMask() { return _touchMask; }
    public int GetParts(int baseIndex) { return ContactRules.ValidBase(baseIndex) ? _parts[baseIndex] : 0; }
    public bool GetCapsule(int baseIndex) { return ContactRules.ValidBase(baseIndex) && _capsule[baseIndex]; }
    public int GetEnterCount(int baseIndex) { return ContactRules.ValidBase(baseIndex) ? _enters[baseIndex] : 0; }
    public int GetExitCount(int baseIndex) { return ContactRules.ValidBase(baseIndex) ? _exits[baseIndex] : 0; }
    public int GetLastEventType() { return _lastEventType; }
    public int GetLastEventBase() { return _lastEventBase; }
    public int GetLastEventParts() { return _lastEventParts; }
    public Vector3 GetLastEventPosition() { return _lastEventPosition; }
    public int GetUnrecordedCount() { return _unrecorded; }
    public int GetMissedCapsuleExitCount() { return _missedCapsuleExits; }
    public int GetSampleCount() { return _samples; }

    // Bases do not move during a match: their boxes are read once (and again on request).
#if VVBC_PROFILING
    public void CacheGeometry()
    {
        double vvbcStart = VvbcBegin(4, false);
        VvbcBody_CacheGeometry();
        VvbcEnd(4, vvbcStart);
    }
    private void VvbcBody_CacheGeometry()
#else
    public void CacheGeometry()
#endif
    {
        _geometryCached = true;
        for (int b = 0; b < ContactRules.BaseCount; b++)
        {
            BaseZoneBehaviour zone = zones != null && b < zones.Length ? zones[b] : null;
            if (zone == null)
            {
                _hasBase[b] = false;
                continue;
            }
            SetBaseGeometry(b, zone.GetBoxCenter(), zone.GetBoxRotation(), zone.GetBoxHalfExtents());
            SetBaseCornerCut(b, zone.cornerCut);
        }
    }

    public void SetBaseGeometry(int baseIndex, Vector3 center, Quaternion rotation, Vector3 halfExtents)
    {
        if (!ContactRules.ValidBase(baseIndex)) return;
        _center[baseIndex] = center;
        _rotation[baseIndex] = rotation;
        _half[baseIndex] = halfExtents;
        _hasBase[baseIndex] = halfExtents.x > 0f && halfExtents.y > 0f && halfExtents.z > 0f;
    }

    // The two +Z corners of the base's box cut at 45 degrees, this far along each side (0 = none).
    public void SetBaseCornerCut(int baseIndex, float cut)
    {
        if (!ContactRules.ValidBase(baseIndex)) return;
        _cut[baseIndex] = Mathf.Max(0f, cut);
    }

    // ---- Capsule (base zones; local player only) ----

#if VVBC_PROFILING
    public void SetCapsule(int baseIndex, bool inside)
    {
        double vvbcStart = VvbcBegin(5, false);
        VvbcBody_SetCapsule(baseIndex, inside);
        VvbcEnd(5, vvbcStart);
    }
    private void VvbcBody_SetCapsule(int baseIndex, bool inside)
#else
    public void SetCapsule(int baseIndex, bool inside)
#endif
    {
        if (SetCapsuleFlag(baseIndex, inside) && inside) enabled = true;
    }

    public bool SetCapsuleFlag(int baseIndex, bool inside)
    {
        if (!ContactRules.ValidBase(baseIndex)) return false;
        _capsule[baseIndex] = inside;
        return true;
    }

#if VVBC_PROFILING
    public override void OnPlayerRespawn(VRCPlayerApi player)
    {
        double vvbcStart = VvbcBegin(1, false);
        VvbcBody_OnPlayerRespawn(player);
        VvbcEnd(1, vvbcStart);
    }
    private void VvbcBody_OnPlayerRespawn(VRCPlayerApi player)
#else
    public override void OnPlayerRespawn(VRCPlayerApi player)
#endif
    {
        if (!Utilities.IsValid(player) || !player.isLocal) return;
        for (int b = 0; b < ContactRules.BaseCount; b++) _capsule[b] = false;
        enabled = true;
    }

    // ---- Activation ----

#if VVBC_PROFILING
    public void _Poll()
    {
        double vvbcStart = VvbcBegin(2, false);
        VvbcBodyU_Poll();
        VvbcEnd(2, vvbcStart);
    }
    private void VvbcBodyU_Poll()
#else
    public void _Poll()
#endif
    {
        SendCustomEventDelayedSeconds(nameof(_Poll), Mathf.Max(0.05f, pollSeconds));
        if (enabled) return;
        VRCPlayerApi local = Networking.LocalPlayer;
        if (!Utilities.IsValid(local)) return;
        if (ShouldTrack(local.GetPosition())) enabled = true;
    }

#if VVBC_PROFILING
    public bool ShouldTrack(Vector3 playerPosition)
    {
        double vvbcStart = VvbcBegin(6, false);
        bool vvbcResult = VvbcBody_ShouldTrack(playerPosition);
        VvbcEnd(6, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_ShouldTrack(Vector3 playerPosition)
#else
    public bool ShouldTrack(Vector3 playerPosition)
#endif
    {
        if (_touchMask != 0) return true;
        for (int b = 0; b < ContactRules.BaseCount; b++)
        {
            if (_capsule[b]) return true;
            if (!_hasBase[b]) continue;
            float dx = playerPosition.x - _center[b].x;
            float dz = playerPosition.z - _center[b].z;
            if (dx * dx + dz * dz <= activationDistance * activationDistance) return true;
        }
        return false;
    }

    // ---- Per frame while near a base ----

#if VVBC_PROFILING
    public override void PostLateUpdate()
    {
        double vvbcStart = VvbcBegin(3, true);
        VvbcBody_PostLateUpdate();
        VvbcEnd(3, vvbcStart);
    }
    private void VvbcBody_PostLateUpdate()
#else
    public override void PostLateUpdate()
#endif
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        if (!Utilities.IsValid(local)) return;
        if (!_geometryCached) CacheGeometry();
        _samples++;
        for (int i = 0; i < ContactRules.SphereCount; i++)
        {
            HumanBodyBones bone = ContactRules.SphereBone(i);
            Vector3 p = local.GetBonePosition(bone);
            bool valid = ContactRules.ValidPoint(p);
            if (valid && sphereOffset != Vector3.zero) p += local.GetBoneRotation(bone) * sphereOffset;
            _spheres[i] = p;
            _sphereValid[i] = valid;
        }
        Vector3 position = local.GetPosition();
        Evaluate(position);
        Flush();
        if (_touchMask == 0 && !ShouldTrack(position)) enabled = false;
    }

    public void SetSphere(int sphere, Vector3 position, bool valid)
    {
        if (sphere < 0 || sphere >= ContactRules.SphereCount) return;
        _spheres[sphere] = position;
        _sphereValid[sphere] = valid;
    }

    // Region masks of every base from the current spheres and capsule flags; enter and exit on the
    // OR of them. Returns the new contact bits.
#if VVBC_PROFILING
    public int Evaluate(Vector3 playerPosition)
    {
        double vvbcStart = VvbcBegin(7, false);
        int vvbcResult = VvbcBody_Evaluate(playerPosition);
        VvbcEnd(7, vvbcStart);
        return vvbcResult;
    }
    private int VvbcBody_Evaluate(Vector3 playerPosition)
#else
    public int Evaluate(Vector3 playerPosition)
#endif
    {
        int mask = 0;
        for (int b = 0; b < ContactRules.BaseCount; b++)
        {
            int parts = 0;
            Vector3 cause = playerPosition;
            if (_hasBase[b])
            {
                if (_capsule[b] && AwayFromBox(b, playerPosition))
                {
                    _capsule[b] = false;
                    _missedCapsuleExits++;
                }
                if (_capsule[b]) parts |= ContactRules.PartCapsule;
                for (int i = ContactRules.SphereCount - 1; i >= 0; i--)
                {
                    if (!_sphereValid[i]) continue;
                    if (!SphereTouchesBase(b, _spheres[i])) continue;
                    parts |= ContactRules.SpherePart(i);
                    cause = _spheres[i];
                }
            }
            bool was = _parts[b] != 0;
            _parts[b] = parts;
            if (parts != 0) mask |= 1 << b;
            if (!was && parts != 0) Transition(ContactRules.TypeBaseTouchEnter, b, parts, cause);
            else if (was && parts == 0) Transition(ContactRules.TypeBaseTouchExit, b, 0, playerPosition);
        }
        _touchMask = mask;
        return mask;
    }

    private bool SphereTouchesBase(int b, Vector3 sphere)
    {
        if (_cut[b] <= 0f) return ContactRules.SphereTouchesBox(sphere, sphereRadius, _center[b], _rotation[b], _half[b]);
        return SphereTouchesCutBox(sphere, sphereRadius, _center[b], _rotation[b], _half[b], _cut[b]);
    }

    // A box whose two +Z corners are cut at 45 degrees, `cut` along each side (Home plate: half its
    // width, the pentagon with its point toward +Z). Closest point in the box's own frame, as for a
    // plain box: the box-clamped point when it lies inside the cut shape, else the nearest point of
    // the cut edge (its ends included). Touching the surface counts.
    public static bool SphereTouchesCutBox(Vector3 sphere, float radius, Vector3 boxCenter, Quaternion boxRotation, Vector3 halfExtents, float cut)
    {
        Quaternion inverse = new Quaternion(-boxRotation.x, -boxRotation.y, -boxRotation.z, boxRotation.w);
        Vector3 local = inverse * (sphere - boxCenter);
        float c = Mathf.Min(cut, Mathf.Min(halfExtents.x, halfExtents.z));
        float u = Mathf.Abs(local.x);   // the shape is symmetric about x = 0
        float cu = Mathf.Min(u, halfExtents.x);
        float cz = Mathf.Clamp(local.z, -halfExtents.z, halfExtents.z);
        // The cut edge runs from (half.x, half.z - c) to (half.x - c, half.z): inside, u + z <= limit.
        float limit = halfExtents.x + halfExtents.z - c;
        if (cu + cz > limit)
        {
            cu = Mathf.Clamp((u - local.z + limit) * 0.5f, halfExtents.x - c, halfExtents.x);
            cz = limit - cu;
        }
        float dx = u - cu;
        float dy = Mathf.Max(Mathf.Abs(local.y) - halfExtents.y, 0f);
        float dz = local.z - cz;
        return dx * dx + dy * dy + dz * dz <= radius * radius;
    }

    private bool AwayFromBox(int b, Vector3 playerPosition)
    {
        Vector3 half = _half[b];
        float reach = Mathf.Sqrt(half.x * half.x + half.z * half.z) + capsuleReleaseMargin;
        float dx = playerPosition.x - _center[b].x;
        float dz = playerPosition.z - _center[b].z;
        return dx * dx + dz * dz > reach * reach;
    }

#if VVBC_PROFILING
    private void Transition(int type, int baseIndex, int parts, Vector3 position)
    {
        double vvbcStart = VvbcBegin(8, false);
        VvbcBody_Transition(type, baseIndex, parts, position);
        VvbcEnd(8, vvbcStart);
    }
    private void VvbcBody_Transition(int type, int baseIndex, int parts, Vector3 position)
#else
    private void Transition(int type, int baseIndex, int parts, Vector3 position)
#endif
    {
        if (type == ContactRules.TypeBaseTouchEnter) _enters[baseIndex]++;
        else _exits[baseIndex]++;
        _lastEventType = type;
        _lastEventBase = baseIndex;
        _lastEventParts = parts;
        _lastEventPosition = position;
        if (_queued >= MaxQueued) return;
        _queuedType[_queued] = type;
        _queuedBase[_queued] = baseIndex;
        _queuedParts[_queued] = parts;
        _queuedPosition[_queued] = position;
        _queued++;
    }

    public int GetQueuedCount() { return _queued; }

    // ---- Collector (thin wrappers; the local PlayerObject) ----

    // The queued transitions in detection order, then the contact bits when they changed.
#if VVBC_PROFILING
    private void Flush()
    {
        double vvbcStart = VvbcBegin(9, false);
        VvbcBody_Flush();
        VvbcEnd(9, vvbcStart);
    }
    private void VvbcBody_Flush()
#else
    private void Flush()
#endif
    {
        if (_queued == 0 && _touchMask == _publishedMask) return;
        PlayerEventCollectorBehaviour collector = LocalCollector();
        if (collector == null)
        {
            _unrecorded += _queued;
            _queued = 0;
            return;
        }
        for (int i = 0; i < _queued; i++)
            if (collector.Record(_queuedType[i], 0, _queuedBase[i], _queuedParts[i], _queuedPosition[i], ContactRules.HoldFree, 0, 0) < 0) _unrecorded++;
        _queued = 0;
        if (_touchMask != _publishedMask)
        {
            _publishedMask = _touchMask;
            collector.SetTouchMask(_touchMask);
        }
    }

    private PlayerEventCollectorBehaviour LocalCollector()
    {
        if (_collector != null) return _collector;
        if (Time.time < _nextCollectorSearch) return null;
        _nextCollectorSearch = Time.time + 2f;
        _collector = ContactLookup.LocalCollector();
        return _collector;
    }
}
