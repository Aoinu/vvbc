using Tsukimi;
using UnityEngine;
using VRC.Udon;

// The automatic knock on the main field (docs/development/automatic-knock.md#main-field-knock-and-batting-pitcher).
// It keeps no synced state: it holds the references (the knock, the main HomePlateSet and the
// field-mode source), hands them to the knock and the lane, and applies the knocker's
// presentation on this client: while the main field's batting pitcher runs, the batter model, the
// display ball and the knock panel are hidden.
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
    [Tooltip("The knock panel(s) told about field changes.")]
    public AutomaticKnockPanelBehaviour panel;
    [Header("Main field (wired by Place In Open Scene)")]
    [Tooltip("The main HomePlateSet: its batting pitcher and the knock never run together. Empty: no pitcher to yield to.")]
    public HomePlateSetBehaviour lane;
    [Tooltip("The field-mode source (the MatchManager's adapter): the knock runs in practice mode only. Empty: always practice.")]
    public FieldModeSourceBehaviour fieldMode;

    private bool _started;
    private bool _knockRunning;
    private bool _hidden;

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
            _knockRunning = knock.IsRunning();
        }
        if (fieldMode != null) fieldMode.RegisterFieldModeListener(self);
        RefreshPresentation();
    }

    // ---- Queries ----

    public bool KnockRunning() { return knock != null && knock.IsRunning(); }
    public double KnockRunningSince() { return knock != null ? knock.RunningSince() : 0.0; }
    public bool IsMatchMode() { return fieldMode != null && fieldMode.IsMatchMode(); }
    // The batting pitcher runs: the knocker is hidden on this client.
    public bool IsKnockerHidden() { return _hidden; }

    // ---- Notifications ----

    // The knock's state changed (any client): the lane hears only a change of Running.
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
        bool running = KnockRunning();
        if (running == _knockRunning) return;
        _knockRunning = running;
        if (lane != null) lane._OnKnockRunningChanged();
    }

    // The main lane applied its state (HomePlateSetBehaviour.ApplyMode).
    public void _OnLaneStateChanged()
    {
        if (!_started) return;
        if (knock != null) knock.EnforceFieldGate();
        RefreshPresentation();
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
        RefreshPanel();
    }

    // ---- Presentation (this client only) ----

    private void RefreshPresentation()
    {
        bool hide = lane != null && lane.MachineState() == HomePlateSetBehaviour.MachineOn;
        if (hide != _hidden)
        {
            _hidden = hide;
            if (knock != null)
            {
                if (knock.batterModel != null) knock.batterModel.SetActive(!hide);
                if (hide && knock.displayBall != null) knock.displayBall.SetActive(false);
            }
            if (panel != null) panel.gameObject.SetActive(!hide);
        }
        RefreshPanel();
    }

    private void RefreshPanel()
    {
        if (panel != null && panel.gameObject.activeInHierarchy) panel._OnLaneChanged();
    }
}
