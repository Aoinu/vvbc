using Tsukimi;
using UnityEngine;
using VRC.Udon;

// Hands the field mode of MatchControllerBehaviour to the main field's knock and batting pitcher
// (FieldModeSourceBehaviour). It sits in Runtime/ because it is the only place that sees both
// Match/ and Ball/; it only forwards the controller's answers and tells its listeners when they
// change. Unset controller = never practice, never match (the knock and the machine stay off).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class FieldModeAdapterBehaviour : FieldModeSourceBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "FieldModeAdapterBehaviour", "none" };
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
    public MatchControllerBehaviour match;

    // Registered at Start; each grows by one per new listener, with no limit (none is ever dropped).
    private UdonBehaviour[] _listeners = new UdonBehaviour[0];
    private UdonBehaviour[] _heldListeners = new UdonBehaviour[0];
    private bool _heldShown;
    private bool _listening;
    // -1 unknown, else MatchRules.FieldPractice / FieldMatch as last told.
    private int _shown = -1;

#if VVBC_PROFILING
    private void Start() { double vvbcStart = VvbcBegin(false); VvbcBody_Start(); VvbcEnd(vvbcStart); } private void VvbcBody_Start() { Listen(); }
#else
    private void Start() { Listen(); }
#endif

    public override bool IsPracticeMode() { return match != null && match.IsPracticeMode(); }
    public override bool IsMatchMode() { return match != null && match.IsMatchMode(); }
    public override bool IsPitchingHeld() { return match != null && match.IsBatterRunnerOpen(); }

    public override void RegisterPitchingHeldListener(UdonBehaviour listener)
    {
        Listen();
        if (listener == null) return;
        int count = _heldListeners.Length;
        for (int i = 0; i < count; i++) if (_heldListeners[i] == listener) return;
        UdonBehaviour[] next = new UdonBehaviour[count + 1];
        for (int i = 0; i < count; i++) next[i] = _heldListeners[i];
        next[count] = listener;
        _heldListeners = next;
    }

    public override void RegisterFieldModeListener(UdonBehaviour listener)
    {
        Listen();
        if (listener == null) return;
        int count = _listeners.Length;
        for (int i = 0; i < count; i++) if (_listeners[i] == listener) return;
        UdonBehaviour[] next = new UdonBehaviour[count + 1];
        for (int i = 0; i < count; i++) next[i] = _listeners[i];
        next[count] = listener;
        _listeners = next;
    }

    private void Listen()
    {
        if (_listening || match == null) return;
        _listening = true;
        match.AddChangeListener((UdonBehaviour)(Component)this);
    }

    // Every change of the controller reaches here; only a change of the mode, or of pitching
    // being held, is passed on.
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
        bool held = IsPitchingHeld();
        if (held != _heldShown)
        {
            _heldShown = held;
            for (int i = 0; i < _heldListeners.Length; i++)
                if (_heldListeners[i] != null) _heldListeners[i].SendCustomEvent(PitchingHeldChangedEventName);
        }
        int mode = CurrentMode();
        if (mode == _shown) return;
        _shown = mode;
        for (int i = 0; i < _listeners.Length; i++)
            if (_listeners[i] != null) _listeners[i].SendCustomEvent(FieldModeChangedEventName);
    }

    private int CurrentMode()
    {
        if (match == null || !match.IsMatchReady()) return -1;
        return match.GetFieldMode();
    }
}
