using Tsukimi;
using UnityEngine;
using VRC.Udon;

// The automatic knock on the main field (docs/development/automatic-knock.md#main-field-knock-and-batting-pitcher).
// It keeps no synced state: it holds the references (the knock, the main HomePlateSet and the
// field-mode source), hands them to the knock and the lane, and is the one place the menu's
// display toggles go through: showing one of the knock and the batting pitcher asks the other to
// hide. Display listeners hear "_OnPracticeDisplayChanged" when either one is shown or hidden.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class AutomaticKnockSetBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "AutomaticKnockSetBehaviour", "none" };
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
    [Header("Knock (wired inside the prefab)")]
    public AutomaticKnockBehaviour knock;
    [Header("Main field (wired by Place In Open Scene)")]
    [Tooltip("The main HomePlateSet: its batting pitcher and the knock are never shown together. Empty: no pitcher to yield to.")]
    public HomePlateSetBehaviour lane;
    [Tooltip("The field-mode source (the MatchManager's adapter): the knock is shown in practice mode only. Empty: always practice.")]
    public FieldModeSourceBehaviour fieldMode;

    private bool _started;
    private bool _knockShown, _pitcherShown;
    private UdonBehaviour[] _listeners = new UdonBehaviour[0];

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
        _started = true;
        UdonBehaviour self = (UdonBehaviour)(Component)this;
        if (knock != null)
        {
            knock.ConnectField(lane, fieldMode);
            knock.RegisterStateListener(self);
            _knockShown = knock.IsShown();
        }
        _pitcherShown = PitcherShown();
        if (fieldMode != null) fieldMode.RegisterFieldModeListener(self);
    }

    // ---- Queries ----

    public bool KnockShown() { return knock != null && knock.IsShown(); }
    public double KnockShownSince() { return knock != null ? knock.ShownSince() : 0.0; }
    public bool PitcherShown() { return lane != null && lane.IsMachineShown(); }
    public bool IsMatchMode() { return fieldMode != null && fieldMode.IsMatchMode(); }

    // ---- Requests (the menu's display toggles, any player) ----

    // ON is refused in match mode; ON hides the batting pitcher.
    public void RequestKnockShown(bool shown)
    {
        if (knock == null || (shown && IsMatchMode())) return;
        knock.RequestShown(shown);
        if (shown && lane != null) lane.RequestMachineShown(false);
    }

    // ON is refused in match mode; ON hides the knock.
    public void RequestPitcherShown(bool shown)
    {
        if (lane == null || (shown && IsMatchMode())) return;
        lane.RequestMachineShown(shown);
        if (shown && knock != null) knock.RequestShown(false);
    }

    // ---- Listeners ----

    public void RegisterDisplayListener(UdonBehaviour listener)
    {
        if (listener == null) return;
        for (int i = 0; i < _listeners.Length; i++) if (_listeners[i] == listener) return;
        UdonBehaviour[] next = new UdonBehaviour[_listeners.Length + 1];
        for (int i = 0; i < _listeners.Length; i++) next[i] = _listeners[i];
        next[next.Length - 1] = listener;
        _listeners = next;
    }

    private void NotifyListeners()
    {
        for (int i = 0; i < _listeners.Length; i++)
            if (_listeners[i] != null) _listeners[i].SendCustomEvent("_OnPracticeDisplayChanged");
    }

    // ---- Notifications ----

    // The knock's state changed (any client): the lane and the listeners hear only a display change.
#if VVBC_PROFILING
    public void _OnKnockStateChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnKnockStateChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnKnockStateChanged()
#else
    public void _OnKnockStateChanged()
#endif
    {
        bool shown = KnockShown();
        if (shown == _knockShown) return;
        _knockShown = shown;
        if (lane != null) lane._OnKnockShownChanged();
        NotifyListeners();
    }

    // The main lane applied its state (HomePlateSetBehaviour.ApplyMode).
    public void _OnLaneStateChanged()
    {
        if (!_started) return;
        if (knock != null) knock._EnforceFieldGate();
        bool shown = PitcherShown();
        if (shown == _pitcherShown) return;
        _pitcherShown = shown;
        NotifyListeners();
    }

#if VVBC_PROFILING
    public void _OnFieldModeChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnFieldModeChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnFieldModeChanged()
#else
    public void _OnFieldModeChanged()
#endif
    {
        if (knock != null) knock._EnforceFieldGate();
        NotifyListeners();
    }
}
