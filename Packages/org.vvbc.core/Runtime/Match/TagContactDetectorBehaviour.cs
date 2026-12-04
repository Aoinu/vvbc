using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// Tag contact of the local fielder (docs/development/player-event-collector.md). It records that
// the ball, held by a fielder of the defense, touched an active runner; it never decides an out.
//
// Armed only while: a play is live, the ball's confirmed hold (glove or hand, not a local catch or
// pickup still waiting for ownership) is the local player's, the local player is a fielder of the
// defense in the play's roster snapshot (not the DH, the offense or a spectator), and the play has
// an active runner. Then, every frame, the tag region of that hold (the glove's TagSensor for a
// glove hold, the ball for a hand hold: MatchBallQueryBehaviour) is swept from its previous to its
// current position and tested against each runner's five regions on this client: the standing
// capsule (feet to eye height, approximated from the player's position) and the hand and foot
// spheres at the remote player's Humanoid bones. Nothing relies on remote players' colliders.
//
// One continuous contact gives one TagContactEnter (several parts touching at once included); it
// counts as released only when no part is within the reach plus releaseMargin, so a new contact
// after a full release is a new event. No timer repeats it. The fielder sees the effect at once;
// everyone else when the MatchManager Owner has accepted the event.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class TagContactDetectorBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Detailed runtime profiling (docs/development/runtime-profiling.md). Same as the standard block,
    // except: every call is timed (no 1-in-16 sampling), helper methods from index _vvbcFirstSection are
    // measured as sections, and calls of 2 ms or more are kept as SPIKE records with their frame and depth.
    // _vvbcStats: [0] period start, [1] next flush, [2] requests, [3] serializations, [4] successes,
    // [5] failures, [6] bytes, [7] max bytes, then calls, samples, summed seconds and max seconds per event.
    private string[] _vvbcNames = { "TagContactDetectorBehaviour", "none", "Start", "_OnMatchChanged", "_Poll", "PostLateUpdate", "Arm", "SampleRunner", "SetRunnerGeometry", "Step", "TouchParts", "Contact", "RecordTag" };
    private double[] _vvbcStats = new double[8 + 4 * 11];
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
    [Header("References")]
    public MatchControllerBehaviour match;
    [Tooltip("MatchManager/BallQuery: confirmed hold and the local tag region.")]
    public MatchBallQueryBehaviour ballQuery;
    [Tooltip("Tag contact effect and sound (played here at once).")]
    public TagContactFeedbackBehaviour feedback;

    [Header("Runner regions")]
    [Tooltip("Radius of each runner hand and foot sphere, in metres. Default 0.05.")]
    public float runnerSphereRadius = 0.05f;
    [Tooltip("Radius of the runner's standing capsule, in metres. Default 0.2.")]
    public float runnerCapsuleRadius = 0.2f;
    [Tooltip("Capsule height above the avatar's eye height, in metres. Default 0.1.")]
    public float runnerCapsuleHeadMargin = 0.1f;

    [Header("Contact")]
    [Tooltip("A contact is released only once every part is this much farther than touching, in metres. Default 0.03.")]
    public float releaseMargin = 0.03f;
    [Tooltip("A tag region that moved farther than this in one frame (a teleport) is tested at its new position only, in metres. Default 1.5.")]
    public float maxSweepDistance = 1.5f;
    [Tooltip("Seconds between checks of the hold and the runners while live. Default 0.1.")]
    public float pollSeconds = 0.1f;

    public const int Targets = RunnerRules.SlotCount;
    public const int SpheresPerTarget = ContactRules.SphereCount;

    private readonly int[] _targets = new int[Targets];
    private readonly bool[] _inContact = new bool[Targets];
    private readonly bool[] _targetValid = new bool[Targets];
    private readonly Vector3[] _bottom = new Vector3[Targets];
    private readonly Vector3[] _top = new Vector3[Targets];
    private readonly Vector3[] _spheres = new Vector3[Targets * SpheresPerTarget];
    private readonly bool[] _sphereValid = new bool[Targets * SpheresPerTarget];
    private readonly VRCPlayerApi[] _players = new VRCPlayerApi[Targets];
    private readonly Vector3[] _scratchSpheres = new Vector3[SpheresPerTarget];
    private readonly bool[] _scratchValid = new bool[SpheresPerTarget];
    private Vector3 _sensorPrevious;
    private bool _sensorPreviousValid;
    private bool _armed;
    private bool _polling;
    private int _holdMode;
    private int _holdSeq;
    private int _holdPublisher;

    private const int MaxQueued = Targets;
    private readonly int[] _queuedTarget = new int[MaxQueued];
    private readonly int[] _queuedParts = new int[MaxQueued];
    private readonly Vector3[] _queuedPosition = new Vector3[MaxQueued];
    private int _queued;
    private PlayerEventCollectorBehaviour _collector;
    private float _nextCollectorSearch;

    // Diagnostics.
    private int _contacts;
    private int _releases;
    private int _unrecorded;
    private int _lastTarget;
    private int _lastParts;
    private Vector3 _lastPosition;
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
        enabled = false;
        if (match != null) match.AddChangeListener((UdonBehaviour)GetComponent(typeof(UdonBehaviour)));
        _OnMatchChanged();
    }

    public bool IsArmed() { return _armed; }
    public int GetTarget(int slot) { return slot >= 0 && slot < Targets ? _targets[slot] : 0; }
    public bool IsInContact(int slot) { return slot >= 0 && slot < Targets && _inContact[slot]; }
    public int GetContactCount() { return _contacts; }
    public int GetReleaseCount() { return _releases; }
    public int GetUnrecordedCount() { return _unrecorded; }
    public int GetLastTarget() { return _lastTarget; }
    public int GetLastParts() { return _lastParts; }
    public Vector3 GetLastPosition() { return _lastPosition; }
    public int GetQueuedCount() { return _queued; }
    public int GetSampleCount() { return _samples; }

    // ---- Arming (poll while live) ----

#if VVBC_PROFILING
    public void _OnMatchChanged()
    {
        double vvbcStart = VvbcBegin(1, false);
        VvbcBodyU_OnMatchChanged();
        VvbcEnd(1, vvbcStart);
    }
    private void VvbcBodyU_OnMatchChanged()
#else
    public void _OnMatchChanged()
#endif
    {
        if (_polling || match == null || !match.AdjLive()) return;
        _polling = true;
        SendCustomEventDelayedSeconds(nameof(_Poll), 0.05f);
    }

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
        if (match == null || !match.AdjLive())
        {
            _polling = false;
            Disarm();
            return;
        }
        SendCustomEventDelayedSeconds(nameof(_Poll), Mathf.Max(0.05f, pollSeconds));
        VRCPlayerApi local = Networking.LocalPlayer;
        int localId = Utilities.IsValid(local) ? local.playerId : 0;
        bool holding = ballQuery != null && ballQuery.HasConfirmedHold() && ballQuery.ConfirmedHolderId() == localId;
        // A fielder of the play: the roster's (official) or anyone not batting or running (practice),
        // as one role slot of the defense for the arming rule.
        int defense = match.AdjDefenseTeam();
        int roleSlot = match.AdjIsFielder(localId) ? defense * RosterRules.RoleCount + RosterRules.RoleC : -1;
        for (int s = 0; s < Targets; s++)
            SetTarget(s, match.AdjRunnerStatus(s) == RunnerRules.StatusActive ? match.AdjRunnerPlayer(s) : 0, localId);
        int mode = holding ? ballQuery.ConfirmedHoldMode() : ContactRules.HoldFree;
        int seq = holding ? ballQuery.ConfirmedHoldSequence() : 0;
        _holdPublisher = holding ? ballQuery.ConfirmedHoldPublisher() : 0;
        if (Arm(localId, roleSlot, defense, mode, seq)) enabled = true;
        else Disarm();
    }

    // The arming rule (tests call it with the answers passed in). True when armed.
#if VVBC_PROFILING
    public bool Arm(int localId, int roleSlot, int defenseTeam, int holdMode, int holdSeq)
    {
        double vvbcStart = VvbcBegin(4, false);
        bool vvbcResult = VvbcBody_Arm(localId, roleSlot, defenseTeam, holdMode, holdSeq);
        VvbcEnd(4, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_Arm(int localId, int roleSlot, int defenseTeam, int holdMode, int holdSeq)
#else
    public bool Arm(int localId, int roleSlot, int defenseTeam, int holdMode, int holdSeq)
#endif
    {
        bool fielder = roleSlot >= 0 && roleSlot / RosterRules.RoleCount == defenseTeam && roleSlot % RosterRules.RoleCount != RosterRules.RoleDH;
        bool hold = (holdMode == ContactRules.HoldGlove || holdMode == ContactRules.HoldHand) && holdSeq > 0;
        bool anyTarget = false;
        for (int s = 0; s < Targets; s++) if (_targets[s] > 0) anyTarget = true;
        if (localId <= 0 || !fielder || !hold || !anyTarget) return false;
        if (_armed && (holdMode != _holdMode || holdSeq != _holdSeq)) _sensorPreviousValid = false;
        _armed = true;
        _holdMode = holdMode;
        _holdSeq = holdSeq;
        return true;
    }

    public void Disarm()
    {
        ResetContacts();
        enabled = false;
    }

    // Not armed: every contact ends (a new hold starts from no contact).
    public void ResetContacts()
    {
        _armed = false;
        _sensorPreviousValid = false;
        for (int s = 0; s < Targets; s++) _inContact[s] = false;
    }

    // A runner slot's player (0 = none; the local player is never a target). A new player in the
    // slot starts out of contact.
    public void SetTarget(int slot, int playerId, int localId)
    {
        if (slot < 0 || slot >= Targets) return;
        if (playerId == localId) playerId = 0;
        if (_targets[slot] == playerId) return;
        _targets[slot] = playerId;
        _inContact[slot] = false;
        _targetValid[slot] = false;
        _players[slot] = null;
    }

    // ---- Per frame while armed ----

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
        if (!_armed || ballQuery == null) return;
        if (!ballQuery.LocalTagSensorReady())
        {
            _sensorPreviousValid = false;
            return;
        }
        Vector3 center = ballQuery.LocalTagSensorCenter();
        float radius = ballQuery.LocalTagSensorRadius();
        _samples++;
        for (int s = 0; s < Targets; s++) SampleRunner(s);
        Step(center, radius);
        Flush();
    }

#if VVBC_PROFILING
    private void SampleRunner(int slot)
    {
        double vvbcStart = VvbcBegin(5, false);
        VvbcBody_SampleRunner(slot);
        VvbcEnd(5, vvbcStart);
    }
    private void VvbcBody_SampleRunner(int slot)
#else
    private void SampleRunner(int slot)
#endif
    {
        _targetValid[slot] = false;
        if (_targets[slot] <= 0) return;
        VRCPlayerApi player = _players[slot];
        if (!Utilities.IsValid(player))
        {
            player = VRCPlayerApi.GetPlayerById(_targets[slot]);
            _players[slot] = player;
            if (!Utilities.IsValid(player)) return;
        }
        Vector3 feet = player.GetPosition();
        if (!ContactRules.ValidPoint(feet)) return;
        float eye = player.GetAvatarEyeHeightAsMeters();
        for (int i = 0; i < SpheresPerTarget; i++)
        {
            _scratchSpheres[i] = player.GetBonePosition(ContactRules.SphereBone(i));
            _scratchValid[i] = ContactRules.ValidPoint(_scratchSpheres[i]);
        }
        SetRunnerGeometry(slot, feet, eye, _scratchSpheres, _scratchValid);
    }

#if VVBC_PROFILING
    public void SetRunnerGeometry(int slot, Vector3 feet, float eyeHeight, Vector3[] spheres, bool[] valid)
    {
        double vvbcStart = VvbcBegin(6, false);
        VvbcBody_SetRunnerGeometry(slot, feet, eyeHeight, spheres, valid);
        VvbcEnd(6, vvbcStart);
    }
    private void VvbcBody_SetRunnerGeometry(int slot, Vector3 feet, float eyeHeight, Vector3[] spheres, bool[] valid)
#else
    public void SetRunnerGeometry(int slot, Vector3 feet, float eyeHeight, Vector3[] spheres, bool[] valid)
#endif
    {
        if (slot < 0 || slot >= Targets) return;
        _bottom[slot] = ContactRules.CapsuleBottom(feet, runnerCapsuleRadius);
        _top[slot] = ContactRules.CapsuleTop(feet, eyeHeight, runnerCapsuleHeadMargin, runnerCapsuleRadius);
        for (int i = 0; i < SpheresPerTarget; i++)
        {
            _spheres[slot * SpheresPerTarget + i] = spheres[i];
            _sphereValid[slot * SpheresPerTarget + i] = valid[i];
        }
        _targetValid[slot] = true;
    }

    // The swept region against every target: a new contact is queued, a full release clears it.
#if VVBC_PROFILING
    public void Step(Vector3 center, float radius)
    {
        double vvbcStart = VvbcBegin(7, false);
        VvbcBody_Step(center, radius);
        VvbcEnd(7, vvbcStart);
    }
    private void VvbcBody_Step(Vector3 center, float radius)
#else
    public void Step(Vector3 center, float radius)
#endif
    {
        Vector3 from = _sensorPreviousValid ? _sensorPrevious : center;
        for (int s = 0; s < Targets; s++)
        {
            if (_targets[s] <= 0 || !_targetValid[s]) continue;
            if (!_inContact[s])
            {
                int parts = TouchParts(s, from, center, radius, 0f);
                if (parts == 0) continue;
                _inContact[s] = true;
                Contact(s, parts, center);
            }
            else if (TouchParts(s, center, center, radius, releaseMargin) == 0)
            {
                _inContact[s] = false;
                _releases++;
            }
        }
        _sensorPrevious = center;
        _sensorPreviousValid = true;
    }

    // Parts of target slot within reach of the region swept from 'from' to 'to'.
#if VVBC_PROFILING
    public int TouchParts(int slot, Vector3 from, Vector3 to, float radius, float margin)
    {
        double vvbcStart = VvbcBegin(8, false);
        int vvbcResult = VvbcBody_TouchParts(slot, from, to, radius, margin);
        VvbcEnd(8, vvbcStart);
        return vvbcResult;
    }
    private int VvbcBody_TouchParts(int slot, Vector3 from, Vector3 to, float radius, float margin)
#else
    public int TouchParts(int slot, Vector3 from, Vector3 to, float radius, float margin)
#endif
    {
        float r = radius + margin;
        int parts = 0;
        if (ContactRules.SweptSphereTouchesCapsule(from, to, r, _bottom[slot], _top[slot], runnerCapsuleRadius, maxSweepDistance))
            parts |= ContactRules.PartCapsule;
        for (int i = 0; i < SpheresPerTarget; i++)
        {
            int at = slot * SpheresPerTarget + i;
            if (!_sphereValid[at]) continue;
            if (ContactRules.SweptSphereTouchesSphere(from, to, r, _spheres[at], runnerSphereRadius, maxSweepDistance))
                parts |= ContactRules.SpherePart(i);
        }
        return parts;
    }

#if VVBC_PROFILING
    private void Contact(int slot, int parts, Vector3 position)
    {
        double vvbcStart = VvbcBegin(9, false);
        VvbcBody_Contact(slot, parts, position);
        VvbcEnd(9, vvbcStart);
    }
    private void VvbcBody_Contact(int slot, int parts, Vector3 position)
#else
    private void Contact(int slot, int parts, Vector3 position)
#endif
    {
        _contacts++;
        _lastTarget = _targets[slot];
        _lastParts = parts;
        _lastPosition = position;
        if (_queued >= MaxQueued) return;
        _queuedTarget[_queued] = _targets[slot];
        _queuedParts[_queued] = parts;
        _queuedPosition[_queued] = position;
        _queued++;
    }

    // ---- Collector and the local effect (thin wrappers) ----

    private void Flush()
    {
        if (_queued == 0) return;
        PlayerEventCollectorBehaviour collector = LocalCollector();
        for (int i = 0; i < _queued; i++) RecordTag(collector, _queuedTarget[i], _queuedParts[i], _queuedPosition[i]);
        _queued = 0;
    }

#if VVBC_PROFILING
    private void RecordTag(PlayerEventCollectorBehaviour collector, int target, int parts, Vector3 position)
    {
        double vvbcStart = VvbcBegin(10, false);
        VvbcBody_RecordTag(collector, target, parts, position);
        VvbcEnd(10, vvbcStart);
    }
    private void VvbcBody_RecordTag(PlayerEventCollectorBehaviour collector, int target, int parts, Vector3 position)
#else
    private void RecordTag(PlayerEventCollectorBehaviour collector, int target, int parts, Vector3 position)
#endif
    {
        int slot = collector != null
            ? collector.RecordWithArg(ContactRules.TypeTagContactEnter, target, ContactRules.NoBase, parts, position, _holdMode, _holdSeq, _holdPublisher,
                RunnerDisplayDelayMs(target), Networking.GetServerTimeInSeconds())
            : -1;
        if (slot < 0)
        {
            _unrecorded++;
            return;
        }
        if (feedback != null)
            feedback.PlayLocal(collector.GetRecordField(slot, ContactRules.RecPlay), collector.GetSourceId(), collector.GetRecordField(slot, ContactRules.RecSeq), position);
    }

    // How late this client shows the tagged runner (VRChat: realtimeSinceStartup - SimulationTime),
    // in ms, -1 when unknown. Sent with the tag for the umpire engine's optional timing correction;
    // the contact position is never moved by it.
    private int RunnerDisplayDelayMs(int target)
    {
        VRCPlayerApi player = VRCPlayerApi.GetPlayerById(target);
        if (!Utilities.IsValid(player)) return -1;
        float delay = Time.realtimeSinceStartup - Networking.SimulationTime(player);
        if (!(delay >= 0f) || delay > 2f) return -1;
        return Mathf.RoundToInt(delay * 1000f);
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
