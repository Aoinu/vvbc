using Tsukimi;
using UnityEngine;

// The grip of a mound's release plate (docs/development/manual-pitching.md#moving-the-release-plate):
// a VRCPickup at the plate centre. Pickup events reach only the Behaviours on the pickup's own
// object, so this one hands them to the mound, which decides everything (ManualPitchBehaviour,
// Calibration part). Local only, nothing synced.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class ReleasePlateGripBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "ReleasePlateGripBehaviour", "none" };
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
    [Tooltip("The mound whose release plate this grip moves. Empty = the ManualPitchBehaviour above this object (the ManualPitchMound prefab's root).")]
    public ManualPitchBehaviour mound;

    private bool _moundSearched;

#if VVBC_PROFILING
    public override void OnPickup()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnPickup();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnPickup()
#else
    public override void OnPickup()
#endif
    {
        ManualPitchBehaviour target = ResolveMound();
        if (target != null) target._OnPlateGrabbed();
    }

#if VVBC_PROFILING
    public override void OnDrop()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnDrop();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnDrop()
#else
    public override void OnDrop()
#endif
    {
        ManualPitchBehaviour target = ResolveMound();
        if (target != null) target._OnPlateDropped();
    }

#if VVBC_PROFILING
    public override void OnPickupUseDown()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnPickupUseDown();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnPickupUseDown()
#else
    public override void OnPickupUseDown()
#endif
    {
        ManualPitchBehaviour target = ResolveMound();
        if (target != null) target._OnPlateUseDown();
    }

#if VVBC_PROFILING
    public override void OnPickupUseUp()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnPickupUseUp();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnPickupUseUp()
#else
    public override void OnPickupUseUp()
#endif
    {
        ManualPitchBehaviour target = ResolveMound();
        if (target != null) target._OnPlateUseUp();
    }

    // An assigned mound is kept; otherwise it is searched once, at the first event.
    public ManualPitchBehaviour ResolveMound()
    {
        if (mound == null && !_moundSearched)
        {
            _moundSearched = true;
            mound = GetComponentInParent<ManualPitchBehaviour>();
        }
        return mound;
    }
}
