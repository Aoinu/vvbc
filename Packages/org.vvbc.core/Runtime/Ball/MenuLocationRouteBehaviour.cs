using Tsukimi;
using UnityEngine;

// The main menu's location route (docs/development/menu.md#initial-page): when the menu is
// summoned it asks here, before the field mode, whether the local player is pitching on a mound
// (pitcher mode) or standing in a batter box. Local only; read only on a summon.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class MenuLocationRouteBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md). T# cannot share a helper type across
    // module folders, so every profiled Behaviour carries this same block; keep the copies identical.
    // _vvbcNames: component, sync mode, then the events by VvbcBegin index. _vvbcStats: [0] period start,
    // [1] next flush, [2] requests, [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes,
    // then calls, samples, summed seconds and max seconds per event.
    private string[] _vvbcNames = { "MenuLocationRouteBehaviour", "none", "_UpdateMenuRoute" };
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
    // Route kinds (VVBC.Menu.MenuMath; that folder is not visible from here).
    public const int RouteNone = 0;
    public const int RoutePitcher = 1;
    public const int RouteBatter = 2;

    [Tooltip("Every mound of the scene, field and bullpens (wired by the menu's Connect).")]
    public ManualPitchBehaviour[] mounds = new ManualPitchBehaviour[0];
    [Tooltip("Every lane of the scene, field and bullpens (wired by the menu's Connect).")]
    public HomePlateSetBehaviour[] lanes = new HomePlateSetBehaviour[0];

    [Header("Menu route (read by the menu)")]
    public int menuRouteKind;

#if VVBC_PROFILING
    public void _UpdateMenuRoute()
    {
        double vvbcStart = VvbcBegin(0, false);
        VvbcBodyU_UpdateMenuRoute();
        VvbcEnd(0, vvbcStart);
    }
    private void VvbcBodyU_UpdateMenuRoute()
#else
    public void _UpdateMenuRoute()
#endif
    {
        menuRouteKind = RouteNone;
        for (int i = 0; i < mounds.Length; i++)
            if (mounds[i] != null && mounds[i].state != ManualPitchBehaviour.StateInactive)
            {
                menuRouteKind = RoutePitcher;
                return;
            }
        for (int i = 0; i < lanes.Length; i++)
            if (lanes[i] != null && lanes[i].IsLocalInBatterBox())
            {
                menuRouteKind = RouteBatter;
                return;
            }
    }
}
