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
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "BaseTouchDetectorBehaviour", "none" };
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
    [Header("Bases")]
    [Tooltip("Zones of Home, 1B, 2B, 3B (index = base).")]
    public BaseZoneBehaviour[] zones = new BaseZoneBehaviour[ContactRules.BaseCount];

    [Header("Hand and foot spheres")]
    [Tooltip("Radius of each hand and foot sphere, in metres (diameter 20 cm). Default 0.1.")]
    public float sphereRadius = 0.1f;
    [Tooltip("A hand or foot already touching a base leaves it only this much farther than touching, in metres, so resting at the edge is one touch. Default 0.03.")]
    public float sphereReleaseMargin = 0.03f;
    [Tooltip("Offset of each sphere from its bone, in the bone's space, in metres. Default zero.")]
    public Vector3 sphereOffset = Vector3.zero;

    [Header("Activation")]
    [Tooltip("Horizontal distance from a base within which the hands and feet are sampled every frame, in metres. Default 4.")]
    public float activationDistance = 4f;
    [Tooltip("Seconds between distance checks while away from every base. Default 0.2.")]
    public float pollSeconds = 0.2f;
    [Tooltip("A capsule still reported inside is cleared once the player is this far outside the box horizontally, in metres. Default 1.")]
    public float capsuleReleaseMargin = 1f;

    [Header("Touch haptics (VR)")]
    [Tooltip("Seconds the controllers vibrate at a touch. Default 0.15.")]
    public float hapticDuration = 0.15f;
    [Tooltip("Strength of the vibration, 0 to 1. Default 1.")]
    public float hapticAmplitude = 1f;
    [Tooltip("Frequency of the vibration, in hertz. Default 150.")]
    public float hapticFrequency = 150f;

    // An AudioSource on the TouchBox opts that base into local feedback, even with no clip.
    // The personal volume of the play sounds (crowd-audio.md#personal-volume-d6).
    private CrowdSoundSettingsBehaviour _soundSettings;
    private readonly AudioSource[] _touchAudio = new AudioSource[ContactRules.BaseCount];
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
        double vvbcStart = VvbcBegin(false);
        VvbcBody_Start();
        VvbcEnd(vvbcStart);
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
    public void CacheGeometry()
    {
        _geometryCached = true;
        GameObject settingsObject = GameObject.Find(CrowdBehaviour.SettingsName);
        if (settingsObject != null) _soundSettings = settingsObject.GetComponent<CrowdSoundSettingsBehaviour>();
        for (int b = 0; b < ContactRules.BaseCount; b++)
        {
            BaseZoneBehaviour zone = zones != null && b < zones.Length ? zones[b] : null;
            _touchAudio[b] = zone != null ? (AudioSource)zone.GetComponent(typeof(AudioSource)) : null;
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

    public void SetCapsule(int baseIndex, bool inside)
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
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnPlayerRespawn(player);
        VvbcEnd(vvbcStart);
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
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_Poll();
        VvbcEnd(vvbcStart);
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

    public bool ShouldTrack(Vector3 playerPosition)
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
        double vvbcStart = VvbcBegin(true);
        VvbcBody_PostLateUpdate();
        VvbcEnd(vvbcStart);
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
        Flush(local);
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
    public int Evaluate(Vector3 playerPosition)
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
                int held = _parts[b];
                for (int i = ContactRules.SphereCount - 1; i >= 0; i--)
                {
                    if (!_sphereValid[i]) continue;
                    int part = ContactRules.SpherePart(i);
                    // A hand or foot that touches this base already has the margin; any other has not.
                    float radius = (held & part) != 0 ? sphereRadius + sphereReleaseMargin : sphereRadius;
                    if (!SphereTouchesBase(b, _spheres[i], radius)) continue;
                    parts |= part;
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

    private bool SphereTouchesBase(int b, Vector3 sphere, float radius)
    {
        if (_cut[b] <= 0f) return ContactRules.SphereTouchesBox(sphere, radius, _center[b], _rotation[b], _half[b]);
        return SphereTouchesCutBox(sphere, radius, _center[b], _rotation[b], _half[b], _cut[b]);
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

    private void Transition(int type, int baseIndex, int parts, Vector3 position)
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

    private static int TouchHapticHands(int parts)
    {
        int hands = 0;
        if ((parts & (ContactRules.PartLeftHand | ContactRules.PartLeftFoot)) != 0) hands |= 1;
        if ((parts & (ContactRules.PartRightHand | ContactRules.PartRightFoot)) != 0) hands |= 2;
        return hands == 0 ? 3 : hands;
    }

    private void PlayTouchFeedback(VRCPlayerApi local, int baseIndex, int parts)
    {
        AudioSource source = _touchAudio[baseIndex];
        if (source == null) return;
        AudioClip clip = source.clip;
        if (clip != null) source.PlayOneShot(clip, _soundSettings != null ? _soundSettings.playVolume : 1f);

        if (!local.IsUserInVR()) return;
        int hands = TouchHapticHands(parts);
        if ((hands & 1) != 0) local.PlayHapticEventInHand(VRC_Pickup.PickupHand.Left, hapticDuration, hapticAmplitude, hapticFrequency);
        if ((hands & 2) != 0) local.PlayHapticEventInHand(VRC_Pickup.PickupHand.Right, hapticDuration, hapticAmplitude, hapticFrequency);
    }

    // ---- Collector (thin wrappers; the local PlayerObject) ----

    // The queued transitions in detection order, then the contact bits when they changed.
    private void Flush(VRCPlayerApi local)
    {
        if (_queued == 0 && _touchMask == _publishedMask) return;
        for (int i = 0; i < _queued; i++)
            if (_queuedType[i] == ContactRules.TypeBaseTouchEnter) PlayTouchFeedback(local, _queuedBase[i], _queuedParts[i]);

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
