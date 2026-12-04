using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class BatGripBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md). T# cannot share a helper type across
    // module folders, so every profiled Behaviour carries this same block; keep the copies identical.
    // _vvbcNames: component, sync mode, then the events by VvbcBegin index. _vvbcStats: [0] period start,
    // [1] next flush, [2] requests, [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes,
    // then calls, samples, summed seconds and max seconds per event.
    private string[] _vvbcNames = { "BatGripBehaviour", "none", "OnPickup", "ResolvePickup", "OnDrop" };
    private double[] _vvbcStats = new double[8 + 4 * 3];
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
    [SerializeField] private BatBehaviour bat;
    [SerializeField] private VRC_Pickup pickup;
    [SerializeField] private int proxy;
    private bool _pickupPending;
    private int _attempts;

#if VVBC_PROFILING
    public override void OnPickup()
    {
        double vvbcStart = VvbcBegin(0, false);
        VvbcBody_OnPickup();
        VvbcEnd(0, vvbcStart);
    }
    private void VvbcBody_OnPickup()
#else
    public override void OnPickup()
#endif
    {
        _pickupPending = true;
        _attempts = 0;
        ResolvePickup();
    }

    // Delayed retries only bridge the pickup callback and the SDK's hand update.
#if VVBC_PROFILING
    public void ResolvePickup()
    {
        double vvbcStart = VvbcBegin(1, false);
        VvbcBody_ResolvePickup();
        VvbcEnd(1, vvbcStart);
    }
    private void VvbcBody_ResolvePickup()
#else
    public void ResolvePickup()
#endif
    {
        if (!_pickupPending || bat == null || pickup == null) return;
        VRCPlayerApi player = Networking.LocalPlayer;
        int hand = BatGripConstants.HandNone;
        if (player != null)
        {
            if (player.GetPickupInHand(VRC_Pickup.PickupHand.Left) == pickup)
                hand = BatGripConstants.HandLeft;
            else if (player.GetPickupInHand(VRC_Pickup.PickupHand.Right) == pickup)
                hand = BatGripConstants.HandRight;
        }
        if (hand != BatGripConstants.HandNone)
        {
            _pickupPending = false;
            bat.GripChanged(proxy, hand);
            return;
        }
        _attempts++;
        if (_attempts < 8)
            SendCustomEventDelayedFrames(nameof(ResolvePickup), _attempts < 4 ? 1 : 10);
        else
            Debug.LogWarning("BatGripBehaviour: could not identify the pickup hand; retrying on use or ownership change.");
    }

#if VVBC_PROFILING
    public override void OnDrop()
    {
        double vvbcStart = VvbcBegin(2, false);
        VvbcBody_OnDrop();
        VvbcEnd(2, vvbcStart);
    }
    private void VvbcBody_OnDrop()
#else
    public override void OnDrop()
#endif
    {
        _pickupPending = false;
        if (bat != null) bat.GripChanged(proxy, BatGripConstants.HandNone);
    }

}
