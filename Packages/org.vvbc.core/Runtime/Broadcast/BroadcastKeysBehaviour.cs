using Tsukimi;
using UnityEngine;

// Desktop keys of the broadcast camera (docs/development/broadcast-camera.md#manual-mode): 1-8 C1-C8,
// 9 C11, keypad 1-6 C1W, C9, C10, C12, C13, C14, 0 back to Auto, keypad . desktop full screen on /
// off. Its object sits under the rig and is active only while the broadcast is started on desktop,
// so Update runs only then.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class BroadcastKeysBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "BroadcastKeysBehaviour", "none" };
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
    public BroadcastControllerBehaviour controller;
    public BroadcastDirectorBehaviour director;

#if VVBC_PROFILING
    private void Update() { double vvbcStart = VvbcBegin(true); VvbcBody_Update(); VvbcEnd(vvbcStart); }
    private void VvbcBody_Update()
#else
    private void Update()
#endif
    {
        if (!Input.anyKeyDown) return;
        int camera = -1;
        if (Input.GetKeyDown(KeyCode.Alpha0)) camera = BroadcastDirectorBehaviour.CameraAuto;
        else if (Input.GetKeyDown(KeyCode.Alpha1)) camera = BroadcastDirectorBehaviour.CameraC1;
        else if (Input.GetKeyDown(KeyCode.Alpha2)) camera = BroadcastDirectorBehaviour.CameraC2;
        else if (Input.GetKeyDown(KeyCode.Alpha3)) camera = BroadcastDirectorBehaviour.CameraC3;
        else if (Input.GetKeyDown(KeyCode.Alpha4)) camera = BroadcastDirectorBehaviour.CameraC4;
        else if (Input.GetKeyDown(KeyCode.Alpha5)) camera = BroadcastDirectorBehaviour.CameraC5;
        else if (Input.GetKeyDown(KeyCode.Alpha6)) camera = BroadcastDirectorBehaviour.CameraC6;
        else if (Input.GetKeyDown(KeyCode.Alpha7)) camera = BroadcastDirectorBehaviour.CameraC7;
        else if (Input.GetKeyDown(KeyCode.Alpha8)) camera = BroadcastDirectorBehaviour.CameraC8;
        else if (Input.GetKeyDown(KeyCode.Alpha9)) camera = BroadcastDirectorBehaviour.CameraC11;
        else if (Input.GetKeyDown(KeyCode.Keypad1)) camera = BroadcastDirectorBehaviour.CameraC1W;
        else if (Input.GetKeyDown(KeyCode.Keypad2)) camera = BroadcastDirectorBehaviour.CameraC9;
        else if (Input.GetKeyDown(KeyCode.Keypad3)) camera = BroadcastDirectorBehaviour.CameraC10;
        else if (Input.GetKeyDown(KeyCode.Keypad4)) camera = BroadcastDirectorBehaviour.CameraC12;
        else if (Input.GetKeyDown(KeyCode.Keypad5)) camera = BroadcastDirectorBehaviour.CameraC13;
        else if (Input.GetKeyDown(KeyCode.Keypad6)) camera = BroadcastDirectorBehaviour.CameraC14;
        else if (Input.GetKeyDown(KeyCode.KeypadPeriod))
        {
            if (controller != null) controller.ToggleDesktopFullScreen();
            return;
        }
        if (camera >= 0) Select(camera);
    }

    public void Select(int camera)
    {
        if (director != null) director.SelectCamera(camera);
    }
}
