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
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "TagContactDetectorBehaviour", "none" };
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
    [Tooltip("Seconds between checks of the hold and the runners while live (a new hold of the local player is checked at once). Default 0.1.")]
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
        double vvbcStart = VvbcBegin(false);
        VvbcBody_Start();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_Start()
#else
    void Start()
#endif
    {
        enabled = false;
        UdonBehaviour self = (UdonBehaviour)(Component)this;
        if (match != null) match.AddChangeListener(self);
        if (ballQuery != null) ballQuery.RegisterBallListener(self);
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
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnMatchChanged();
        VvbcEnd(vvbcStart);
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
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_Poll();
        VvbcEnd(vvbcStart);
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
        _CheckHold();
    }

    // The ball changed state here: a hold of the local player just confirmed arms at once, so a tag
    // made right after the catch is not lost until the next poll. Everything else is the poll's.
#if VVBC_PROFILING
    public void _OnBallPresentationChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnBallPresentationChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnBallPresentationChanged()
#else
    public void _OnBallPresentationChanged()
#endif
    {
        if (!_polling || ballQuery == null || match == null) return;
        int holder = ballQuery.ConfirmedHolderId();
        if (holder <= 0) return;
        VRCPlayerApi local = Networking.LocalPlayer;
        if (!Utilities.IsValid(local) || local.playerId != holder || !match.AdjLive()) return;
        _CheckHold();
    }

    // Arms or disarms by the current hold, fielder and runners (live play only).
    public void _CheckHold()
    {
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
    public bool Arm(int localId, int roleSlot, int defenseTeam, int holdMode, int holdSeq)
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
        double vvbcStart = VvbcBegin(true);
        VvbcBody_PostLateUpdate();
        VvbcEnd(vvbcStart);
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

    private void SampleRunner(int slot)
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

    public void SetRunnerGeometry(int slot, Vector3 feet, float eyeHeight, Vector3[] spheres, bool[] valid)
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
    public void Step(Vector3 center, float radius)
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
    public int TouchParts(int slot, Vector3 from, Vector3 to, float radius, float margin)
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

    private void Contact(int slot, int parts, Vector3 position)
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

    private void RecordTag(PlayerEventCollectorBehaviour collector, int target, int parts, Vector3 position)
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
