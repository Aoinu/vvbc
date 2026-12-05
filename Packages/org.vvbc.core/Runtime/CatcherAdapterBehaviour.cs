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
    // Runtime profiling (docs/development/runtime-profiling.md). T# cannot share a helper type across
    // module folders, so every profiled Behaviour carries this same block; keep the copies identical.
    // _vvbcNames: component, sync mode, then the events by VvbcBegin index. _vvbcStats: [0] period start,
    // [1] next flush, [2] requests, [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes,
    // then calls, samples, summed seconds and max seconds per event.
    private string[] _vvbcNames = { "CatcherAdapterBehaviour", "none", "Start" };
    private double[] _vvbcStats = new double[8 + 4 * 1];
    // Counts the call; returns the start time when it is timed (sampled events: one call in 16), else -1.
    private double VvbcBegin(int index, bool sampled)
    {
        int k = 8 + 4 * index;
        double calls = _vvbcStats[k] + 1.0;
        _vvbcStats[k] = calls;
        if (sampled && ((int)calls & 15) != 1) return -1.0;
        return Time.realtimeSinceStartupAsDouble;
    }
    private void VvbcEnd(int index, double start)
    {
        if (start < 0.0) return;
        double now = Time.realtimeSinceStartupAsDouble;
        double elapsed = now - start;
        int k = 8 + 4 * index;
        _vvbcStats[k + 1] += 1.0;
        _vvbcStats[k + 2] += elapsed;
        if (elapsed > _vvbcStats[k + 3]) _vvbcStats[k + 3] = elapsed;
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
    // Writes one CPU line per event called in the period (and one NET line), then starts the next period.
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
            Debug.Log("[VVBC-PROF] type=CPU" + head + " event=" + _vvbcNames[i] + " calls=" + (int)calls
                + " samples=" + (int)samples
                + " avg_us=" + (samples > 0.0 ? VvbcFixed(_vvbcStats[k + 2] / samples * 1000000.0, 1) : "0.0")
                + " max_us=" + VvbcFixed(_vvbcStats[k + 3] * 1000000.0, 1));
            _vvbcStats[k] = 0.0; _vvbcStats[k + 1] = 0.0; _vvbcStats[k + 2] = 0.0; _vvbcStats[k + 3] = 0.0;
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
    private void Start() { double vvbcStart = VvbcBegin(0, false); VvbcBody_Start(); VvbcEnd(0, vvbcStart); } private void VvbcBody_Start() { Register(); }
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
