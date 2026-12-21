using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// Equips the local player's glove from the match roster (docs/development/roster-glove-equipment.md).
// It sits in Runtime/ because it is the only place that sees both Match/ and Ball/ (T# sees the own
// folder and below). One per scene; every client runs it for its own player only and changes only
// its own PlayerObject's glove (the glove's existing synced `equipped` reaches the others). Nobody
// takes the Ownership of anyone's glove.
//
// While a match is in progress (MatchRules.PhaseInProgress), the glove is worn exactly by the
// defense's fielders P, C, 1B .. RF; the DH, the offense and players not in the roster go without.
// The defense is MatchController.GetDefenseTeam(): the half changes only at the commit that changes
// sides, never at the third out alone. While live the role comes from the play's roster snapshot
// (GetSnapshotRoleSlot), while dead from the RosterManager's current registration. The batting
// order plays no part. Before the match and after it the locker's manual equipping is back; the
// glove is left as it is. Nothing is changed while the match state or the roster is not known yet
// (not received, recovering): it is decided again once it is.
//
// Unequipping waits while the ball is in the glove or calibration is open (the glove's own safety
// rules) and happens when they end; the ball is never dropped or taken. Calibration is allowed for
// a fielder of the defense while the ball is dead and refused otherwise during a match; saved
// fittings are never touched. Runs only on _OnMatchChanged / _OnRosterChanged (and a few retries
// while the PlayerObject is not there yet); nothing runs per frame. Tags still require the roster
// snapshot (TagContactDetector), never just a worn glove.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class RosterGloveEquipmentBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "RosterGloveEquipmentBehaviour", "none" };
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
    // Decisions (DecideAt).
    public const int DutyUnknown = 0;        // the state is not known yet: change nothing
    public const int DutyManual = 1;         // no match in progress: manual equipping
    public const int DutyDefense = 2;
    public const int DutyOffense = 3;
    public const int DutyDesignatedHitter = 4;
    public const int DutyNotRegistered = 5;

    [Tooltip("The scene's MatchController (MatchManager).")]
    public MatchControllerBehaviour match;
    [Tooltip("The scene's RosterManager. Empty = the controller's roster reference.")]
    public RosterManagerBehaviour roster;
    [Tooltip("Retries, one second apart, while the local PlayerObject's glove is not available yet. Default 30.")]
    public int gloveSearchRetries = 30;

    private GloveBehaviour _glove;
    private bool _registered;
    private int _retriesLeft;
    private bool _retryScheduled;
    private int _lastDuty = -1;
    // The fielding role of the last DecideAt that answered DutyDefense (its glove types), else NoRole.
    private int _decidedRole = GloveBehaviour.NoRole;
    private int _evaluations;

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
        _retriesLeft = gloveSearchRetries;
        Register();
        Evaluate();
    }

    private void Register()
    {
        if (_registered) return;
        if (roster == null && match != null) roster = match.roster;
        UdonBehaviour self = (UdonBehaviour)GetComponent(typeof(UdonBehaviour));
        if (match != null) match.AddDeferredChangeListener(self, true);
        if (roster != null) roster.AddChangeListener(self);
        _registered = true;
    }

#if VVBC_PROFILING
    public void _OnMatchChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnMatchChanged(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnMatchChanged() { Evaluate(); }
#else
    public void _OnMatchChanged() { Evaluate(); }
#endif
#if VVBC_PROFILING
    public void _OnRosterChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnRosterChanged(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnRosterChanged() { Evaluate(); }
#else
    public void _OnRosterChanged() { Evaluate(); }
#endif

#if VVBC_PROFILING
    public void _RetryGlove()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_RetryGlove();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_RetryGlove()
#else
    public void _RetryGlove()
#endif
    {
        _retryScheduled = false;
        Evaluate();
    }

    public int GetLastDuty() { return _lastDuty; }
    public int GetEvaluationCount() { return _evaluations; }

    // Reads the state, decides and hands the decision to the local glove.
    private void Evaluate()
    {
        _evaluations++;
        VRCPlayerApi local = Networking.LocalPlayer;
        int localId = Utilities.IsValid(local) ? local.playerId : 0;
        int duty = Decide(localId);
        _lastDuty = duty;
        GloveBehaviour glove = LocalGlove();
        if (glove == null)
        {
            if (!_retryScheduled && _retriesLeft-- > 0)
            {
                _retryScheduled = true;
                SendCustomEventDelayedSeconds(nameof(_RetryGlove), 1f);
            }
            return;
        }
        Apply(glove, duty, match != null && match.IsLive());
    }

    private int Decide(int localId)
    {
        if (match == null || localId <= 0) return DutyUnknown;
        bool ready = match.IsMatchReady();
        if (!ready) return DutyUnknown;
        int phase = match.GetPhase();
        bool live = match.IsLive();
        int defense = match.GetDefenseTeam();
        int snapshotSlot = live ? match.GetSnapshotRoleSlot(localId) : -1;
        bool rosterReady = roster != null && roster.IsRosterReady();
        int team = rosterReady ? roster.GetTeamOfPlayer(localId) : RosterRules.NotRegistered;
        int role = rosterReady ? roster.GetRoleOfPlayer(localId) : RosterRules.NotRegistered;
        // A role an AI always fields (docs/development/ai-fielders.md): its player does not field.
        // Live, the snapshot already holds the AI actor there, so the player has no role slot.
        if (!live && RosterRules.ValidTeam(team) && RosterRules.ValidRole(role)
            && match.GetAiFieldMode(team, role) == AiActorRules.FieldAlways) role = RosterRules.NotRegistered;
        return DecideAt(ready, phase, live, defense, snapshotSlot, rosterReady, team, role);
    }

    // The rule, with every answer passed in (tests call this).
    public int DecideAt(bool matchReady, int phase, bool live, int defenseTeam, int snapshotRoleSlot, bool rosterReady, int rosterTeam, int rosterRole)
    {
        _decidedRole = GloveBehaviour.NoRole;
        if (!matchReady) return DutyUnknown;
        if (phase != MatchRules.PhaseInProgress) return DutyManual;
        if (!RosterRules.ValidTeam(defenseTeam)) return DutyUnknown;
        int team;
        int role;
        if (live)
        {
            if (snapshotRoleSlot < 0) return DutyNotRegistered;
            team = snapshotRoleSlot / RosterRules.RoleCount;
            role = snapshotRoleSlot % RosterRules.RoleCount;
        }
        else
        {
            if (!rosterReady) return DutyUnknown;
            if (!RosterRules.ValidTeam(rosterTeam) || !RosterRules.ValidRole(rosterRole)) return DutyNotRegistered;
            team = rosterTeam;
            role = rosterRole;
        }
        if (team != defenseTeam) return DutyOffense;
        if (role == RosterRules.RoleDH) return DutyDesignatedHitter;
        _decidedRole = role;
        return DutyDefense;
    }

    public int DecidedRole() { return _decidedRole; }

    // Calibration is allowed during a match only for a fielder while the ball is dead.
    public static bool CalibrationAllowed(int duty, bool live) { return duty == DutyDefense && !live; }

    public static int ReasonOf(int duty)
    {
        switch (duty)
        {
            case DutyDefense: return GloveBehaviour.AutoReasonDefense;
            case DutyOffense: return GloveBehaviour.AutoReasonOffense;
            case DutyDesignatedHitter: return GloveBehaviour.AutoReasonDesignatedHitter;
            case DutyNotRegistered: return GloveBehaviour.AutoReasonNotRegistered;
        }
        return GloveBehaviour.AutoReasonNone;
    }

    private void Apply(GloveBehaviour glove, int duty, bool live)
    {
        if (duty == DutyUnknown) return;
        if (duty == DutyManual)
        {
            if (glove.IsAutomaticEquipment()) glove.SetAutomaticEquipment(false, false, true, GloveBehaviour.AutoReasonNone, GloveBehaviour.NoRole);
            return;
        }
        int role = duty == DutyDefense ? _decidedRole : GloveBehaviour.NoRole;
        glove.SetAutomaticEquipment(true, duty == DutyDefense, CalibrationAllowed(duty, live), ReasonOf(duty), role);
    }

    // Exactly one locally owned GloveBehaviour among the local player's PlayerObjects.
    private GloveBehaviour LocalGlove()
    {
        if (_glove != null) return _glove;
        VRCPlayerApi local = Networking.LocalPlayer;
        if (!Utilities.IsValid(local)) return null;
        GameObject[] objects = Networking.GetPlayerObjects(local);
        if (objects == null) return null;
        GloveBehaviour found = null;
        for (int i = 0; i < objects.Length; i++)
        {
            if (objects[i] == null) continue;
            GloveBehaviour candidate = objects[i].GetComponentInChildren<GloveBehaviour>(true);
            if (candidate == null) continue;
            if (found != null) return null;
            found = candidate;
        }
        if (found == null || !found.IsLocalOwner()) return null;
        _glove = found;
        return found;
    }
}
