using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.Udon;

// The display ON / OFF switches of the main menu's batting pitcher and knock tabs
// (docs/development/menu.md#practice). Local only: a switch asks AutomaticKnockSetBehaviour,
// which turns the other one OFF; the switches follow the synced displays when they change.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class PracticeEquipmentToggleBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md). T# cannot share a helper type across
    // module folders, so every profiled Behaviour carries this same block; keep the copies identical.
    // _vvbcNames: component, sync mode, then the events by VvbcBegin index. _vvbcStats: [0] period start,
    // [1] next flush, [2] requests, [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes,
    // then calls, samples, summed seconds and max seconds per event.
    private string[] _vvbcNames = { "PracticeEquipmentToggleBehaviour", "none", "Start", "_OnPracticeDisplayChanged", "_PitcherToggled", "_KnockToggled", "_Refresh" };
    private double[] _vvbcStats = new double[8 + 4 * 5];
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
    public AutomaticKnockSetBehaviour knockSet;
    [Tooltip("The batting pitcher tab's display switch (sends _PitcherToggled).")]
    public Toggle pitcherToggle;
    [Tooltip("The knock tab's display switch (sends _KnockToggled).")]
    public Toggle knockToggle;
    [Tooltip("Seconds after a press before the switches are drawn from the synced state again (a request that was never applied).")]
    public float settleSeconds = 3f;

    private bool _applying;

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
        if (knockSet != null) knockSet.RegisterDisplayListener((UdonBehaviour)(Component)this);
        Refresh();
    }

#if VVBC_PROFILING
    public void _OnPracticeDisplayChanged() { double vvbcStart = VvbcBegin(1, false); VvbcBodyU_OnPracticeDisplayChanged(); VvbcEnd(1, vvbcStart); } private void VvbcBodyU_OnPracticeDisplayChanged() { Refresh(); }
#else
    public void _OnPracticeDisplayChanged() { Refresh(); }
#endif
    public void _OnPageShown() { Refresh(); }
    public void _OnPageHidden() { }

#if VVBC_PROFILING
    public void _PitcherToggled()
    {
        double vvbcStart = VvbcBegin(2, false);
        VvbcBodyU_PitcherToggled();
        VvbcEnd(2, vvbcStart);
    }
    private void VvbcBodyU_PitcherToggled()
#else
    public void _PitcherToggled()
#endif
    {
        if (_applying || knockSet == null || pitcherToggle == null) return;
        knockSet.RequestPitcherShown(pitcherToggle.isOn);
        Pressed();
    }

#if VVBC_PROFILING
    public void _KnockToggled()
    {
        double vvbcStart = VvbcBegin(3, false);
        VvbcBodyU_KnockToggled();
        VvbcEnd(3, vvbcStart);
    }
    private void VvbcBodyU_KnockToggled()
#else
    public void _KnockToggled()
#endif
    {
        if (_applying || knockSet == null || knockToggle == null) return;
        knockSet.RequestKnockShown(knockToggle.isOn);
        Pressed();
    }

    // A refused request (match mode) changes nothing: the switch goes back at once; any other is
    // drawn again when the display changes, or after settleSeconds at the latest.
    private void Pressed()
    {
        if (knockSet.IsMatchMode()) Refresh();
        SendCustomEventDelayedSeconds(nameof(_Refresh), Mathf.Max(0.5f, settleSeconds));
    }

#if VVBC_PROFILING
    public void _Refresh() { double vvbcStart = VvbcBegin(4, false); VvbcBodyU_Refresh(); VvbcEnd(4, vvbcStart); } private void VvbcBodyU_Refresh() { Refresh(); }
#else
    public void _Refresh() { Refresh(); }
#endif

    private void Refresh()
    {
        if (knockSet == null) return;
        _applying = true;
        SetOn(pitcherToggle, knockSet.PitcherShown());
        SetOn(knockToggle, knockSet.KnockShown());
        _applying = false;
    }

    // Set with its notification, so the switch's own animation follows; _applying keeps the
    // notification from coming back here as a press.
    private static void SetOn(Toggle toggle, bool on)
    {
        if (toggle != null && toggle.isOn != on) toggle.isOn = on;
    }
}
