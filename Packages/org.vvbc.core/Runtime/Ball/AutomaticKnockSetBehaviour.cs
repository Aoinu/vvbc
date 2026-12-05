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
    // Runtime profiling (docs/development/runtime-profiling.md). T# cannot share a helper type across
    // module folders, so every profiled Behaviour carries this same block; keep the copies identical.
    // _vvbcNames: component, sync mode, then the events by VvbcBegin index. _vvbcStats: [0] period start,
    // [1] next flush, [2] requests, [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes,
    // then calls, samples, summed seconds and max seconds per event.
    private string[] _vvbcNames = { "AutomaticKnockSetBehaviour", "none", "Start", "_OnKnockStateChanged", "_OnFieldModeChanged" };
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
        double vvbcStart = VvbcBegin(0, false);
        VvbcBody_Start();
        VvbcEnd(0, vvbcStart);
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
        double vvbcStart = VvbcBegin(1, false);
        VvbcBodyU_OnKnockStateChanged();
        VvbcEnd(1, vvbcStart);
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
        if (knock != null) knock.EnforceFieldGate();
        bool shown = PitcherShown();
        if (shown == _pitcherShown) return;
        _pitcherShown = shown;
        NotifyListeners();
    }

#if VVBC_PROFILING
    public void _OnFieldModeChanged()
    {
        double vvbcStart = VvbcBegin(2, false);
        VvbcBodyU_OnFieldModeChanged();
        VvbcEnd(2, vvbcStart);
    }
    private void VvbcBodyU_OnFieldModeChanged()
#else
    public void _OnFieldModeChanged()
#endif
    {
        if (knock != null) knock.EnforceFieldGate();
        NotifyListeners();
    }
}
