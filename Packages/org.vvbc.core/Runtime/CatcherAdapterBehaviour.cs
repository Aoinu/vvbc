using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

// Hands the defense's catcher to ThrowAim (CatcherSourceBehaviour) for player throw targets: a throw
// from the mound in pitcher mode does not offer the catcher
// (docs/development/fielding-system.md#player-targets). It sits in Runtime/ because it is the only
// place that sees Match/ and Ball/Fielding/. It answers when asked (ThrowAim asks once each time
// player mode starts) and holds no state of its own; at Start it registers itself on ThrowAim.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class CatcherAdapterBehaviour : CatcherSourceBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "CatcherAdapterBehaviour", "none" };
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
    [Tooltip("The scene's MatchController (MatchManager).")]
    public MatchControllerBehaviour match;
    [Tooltip("The scene's RosterManager. Empty = the controller's roster reference.")]
    public RosterManagerBehaviour roster;
    [Tooltip("The scene's ThrowAim (its Tracker). Empty = the active object named ThrowAim, as the Ball finds it.")]
    public ThrowAimBehaviour throwAim;

    private const string ThrowAimRootName = "ThrowAim";

#if VVBC_PROFILING
    private void Start() { double vvbcStart = VvbcBegin(false); VvbcBody_Start(); VvbcEnd(vvbcStart); } private void VvbcBody_Start() { Register(); }
#else
    private void Start() { Register(); }
#endif

    private void Register()
    {
        if (roster == null && match != null) roster = match.roster;
        if (throwAim == null)
        {
            GameObject root = GameObject.Find(ThrowAimRootName);
            if (root != null) throwAim = root.GetComponentInChildren<ThrowAimBehaviour>(true);
        }
        if (throwAim != null) throwAim.catcherSource = this;
    }

    public override int CatcherPlayerId()
    {
        if (match == null || !match.AdjReady()) return 0;
        int defense = match.AdjDefenseTeam();
        if (!RosterRules.ValidTeam(defense)) return 0;
        bool live = match.AdjLive();
        int snapshot = live ? match.AdjSnapshotRolePlayer(defense * RosterRules.RoleCount + RosterRules.RoleC) : 0;
        bool rosterReady = !live && roster != null && roster.IsRosterReady();
        int registered = rosterReady ? roster.GetPlayerAtRole(defense, RosterRules.RoleC) : 0;
        return CatcherAt(true, defense, live, snapshot, rosterReady, registered);
    }

    // The same rule as the glove's automatic equipment (RosterGloveEquipmentBehaviour): while a
    // play is live, the play's roster snapshot; while dead, the current roster. Unknown: 0.
    public static int CatcherAt(bool matchReady, int defenseTeam, bool live, int snapshotPlayer, bool rosterReady, int rosterPlayer)
    {
        if (!matchReady || !RosterRules.ValidTeam(defenseTeam)) return 0;
        int player = live ? snapshotPlayer : rosterReady ? rosterPlayer : 0;
        return player > 0 ? player : 0;
    }
}
