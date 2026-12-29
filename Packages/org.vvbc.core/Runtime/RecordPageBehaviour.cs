using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

// The play record part of the main menu's match settings (docs/development/play-record.md): the
// umpire's button that collects the last play, how the last collection went, and the players whose
// swing judge stopped. It only shows and drives the local player's PlayRecordBehaviour, once a
// second while the page is shown.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class RecordPageBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "RecordPageBehaviour", "none" };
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
    public Button collectButton;
    [Tooltip("Why the button cannot be pressed.")]
    public TextMeshProUGUI reasonText;
    public TextMeshProUGUI statusText;
    public TextMeshProUGUI warningText;

    private PlayRecordBehaviour _record;
    private bool _shown;
    private bool _tickPending;

    // ---- Menu (UnifiedMenuNavigationBehaviour) ----

#if VVBC_PROFILING
    public void _OnPageShown()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnPageShown();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnPageShown()
#else
    public void _OnPageShown()
#endif
    {
        _shown = true;
        Draw();
        ScheduleTick();
    }

    public void _OnPageHidden()
    {
        _shown = false;
    }

    private void ScheduleTick()
    {
        if (_tickPending) return;
        _tickPending = true;
        SendCustomEventDelayedSeconds(nameof(_Tick), 1f);
    }

#if VVBC_PROFILING
    public void _Tick()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_Tick();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_Tick()
#else
    public void _Tick()
#endif
    {
        _tickPending = false;
        if (!_shown) return;
        Draw();
        ScheduleTick();
    }

    public void _CollectPressed()
    {
        if (_record == null) return;
        _record._CollectManually();
        Draw();
    }

    // ---- Drawing ----

    private void Draw()
    {
        if (_record == null) _record = PlayRecordRules.ForPlayer(Networking.LocalPlayer);
        bool umpire = _record != null && _record.IsLocalUmpire();
        bool collecting = _record != null && _record.collectState == PlayRecordBehaviour.StateCollecting;
        if (collectButton != null) collectButton.interactable = _record != null && umpire && !collecting;
        Show(reasonText, ReasonText(_record != null, umpire, collecting));
        if (_record == null)
        {
            Show(statusText, "");
            Show(warningText, "");
            return;
        }
        Show(statusText, StatusText(_record.collectState, _record.collectManual, _record.collectNumber,
            _record.collectTargets, _record.collectComplete, _record.collectRefused));
        Show(warningText, WarningText());
    }

    public void _OnTextsChanged() { if (_shown) Draw(); }

    private void Show(TextMeshProUGUI label, string text)
    {
        if (label != null && label.text != text) label.text = text;
    }

    private string ReasonText(bool ready, bool umpire, bool collecting)
    {
        if (!ready) return texts[TextNotReady];
        if (!umpire) return texts[TextUmpireOnly];
        return collecting ? texts[TextCollecting] : "";
    }

    private string StatusText(int state, bool manual, int pitch, int targets, int complete, int refused)
    {
        if (state == PlayRecordBehaviour.StateNone) return "";
        string how = manual ? texts[TextByHand] : texts[TextCorrected];
        string text = (pitch > 0 ? string.Format(texts[TextPitch], how, pitch) : string.Format(texts[TextNoPitch], how)) +
            "\n" + string.Format(texts[TextReceived], complete, targets);
        int missing = targets - complete - refused;
        if (refused > 0) text += ", " + string.Format(texts[TextRefused], refused);
        if (state == PlayRecordBehaviour.StateCollecting) return text + "\n" + texts[TextCollecting];
        if (missing > 0) text += ", " + string.Format(texts[TextMissing], missing);
        return text + "\n" + texts[TextWritten];
    }

    private string WarningText()
    {
        string names = "";
        int[] ids = _record.stoppedIds;
        for (int i = 0; i < _record.stoppedCount; i++)
        {
            VRCPlayerApi player = VRCPlayerApi.GetPlayerById(ids[i]);
            if (Utilities.IsValid(player)) names += "\n" + player.displayName;
        }
        string text = "";
        if (_record.judgeStopped) text = texts[TextOwnStopped];
        if (names.Length == 0) return text;
        return (text.Length > 0 ? text + "\n" : "") + string.Format(texts[TextOthersStopped], names);
    }
}
