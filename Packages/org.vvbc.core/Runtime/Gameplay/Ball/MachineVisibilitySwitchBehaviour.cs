using TMPro;
using Tsukimi;
using UnityEngine;

// The lane's SHOW / HIDE switch for the batting machine. Holds no state of its own: Interact asks
// the lane (HomePlateSet) to change, and the lane calls back whenever its synced state is applied.
// See docs/development/home-plate-set.md.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class MachineVisibilitySwitchBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "MachineVisibilitySwitchBehaviour", "none" };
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
    public HomePlateSetBehaviour lane;
    [Tooltip("Shows what the machine is doing now: HIDDEN, STOPPED, RUNNING or LOCAL MODE.")]
    public TextMeshPro stateText;
    [Tooltip("Shows what pressing does: SHOW or HIDE.")]
    public TextMeshPro actionText;
    [Tooltip("Coloured to match the state.")]
    public Renderer lamp;
    public Color hiddenColor = new Color(0.36f, 0.42f, 0.5f, 0.5f);
    public Color stoppedColor = new Color(0.157f, 0.808f, 0.894f, 0.5f);
    public Color runningColor = new Color(0.18f, 0.74f, 0.42f, 0.5f);

    private MaterialPropertyBlock _block;

#if VVBC_PROFILING
    private void Start()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_Start();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_Start()
#else
    private void Start()
#endif
    {
        _OnMachineStateChanged();
    }

#if VVBC_PROFILING
    public override void Interact()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_Interact();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_Interact()
#else
    public override void Interact()
#endif
    {
        if (lane != null) lane._ToggleMachineVisibility();
    }

    // Called by the lane after it applied its state on this client.
    public void _OnMachineStateChanged()
    {
        if (lane == null) return;
        int state = lane.MachineState();
        bool shown = state != HomePlateSetBehaviour.MachineHidden;
        bool running = state == HomePlateSetBehaviour.MachineOn;
        bool local = lane.IsLocalMode();
        if (stateText != null)
            stateText.text = !shown ? "HIDDEN" : local ? "LOCAL MODE" : running ? "RUNNING" : "STOPPED";
        if (actionText != null) actionText.text = shown ? "HIDE" : "SHOW";
        InteractionText = shown ? "Hide Batting Machine" : "Show Batting Machine";
        if (lamp != null)
        {
            if (_block == null) _block = new MaterialPropertyBlock();
            lamp.GetPropertyBlock(_block);
            _block.SetColor("_Color", !shown ? hiddenColor : running ? runningColor : stoppedColor);
            lamp.SetPropertyBlock(_block);
        }
    }
}
