using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

// Calibration panel of a mound. Display and buttons only: every decision, computation and save
// is in ManualPitchBehaviour, which calls OnManualPitchChanged.
//
// Two uses. The world-space panel beside one mound (`pitcher` set, legacy Text). The Manual
// Pitch page of the VVBC Main Menu, which serves every mound in `mounds`: when the page is shown
// it takes the mound the local player is pitching on (pitcher mode), else the nearest one, and
// the player can step through them; the selected mound notifies this panel (its
// statusListener). The page also carries the player's own timing cap
// (ManualPitchPlayerSettingsBehaviour, the same on every mound). While the page is hidden nothing
// is drawn; the mound itself never depends on the panel.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class ManualPitchPanelBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md). T# cannot share a helper type across
    // module folders, so every profiled Behaviour carries this same block; keep the copies identical.
    // _vvbcNames: component, sync mode, then the events by VvbcBegin index. _vvbcStats: [0] period start,
    // [1] next flush, [2] requests, [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes,
    // then calls, samples, summed seconds and max seconds per event.
    private string[] _vvbcNames = { "ManualPitchPanelBehaviour", "none", "Start", "OnManualPitchChanged", "_OnMenuClick", "_NextMound", "_PrevMound", "_CapChanged", "StartCalibration", "CancelCalibration", "RecallBall", "RecordPose" };
    private double[] _vvbcStats = new double[8 + 4 * 10];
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
    public ManualPitchBehaviour pitcher;
    public Text statusLabel;
    [Tooltip("Text showing the last release's result: pitch or throw, speed and course miss.")]
    public Text resultLabel;
    [Tooltip("Text showing the last release's analysis: arm motion and form, launch point, speed, spin and SSW, aim.")]
    public Text detailLabel;

    [Header("Menu page (optional)")]
    [Tooltip("Every mound the page serves. Empty for a panel beside one mound.")]
    public ManualPitchBehaviour[] mounds = new ManualPitchBehaviour[0];
    public TextMeshProUGUI statusText;
    public TextMeshProUGUI resultText;
    public TextMeshProUGUI detailText;
    [Tooltip("Name of the selected mound and its position in the list.")]
    public TextMeshProUGUI moundText;
    [Tooltip("The local player's pitching settings (timing cap).")]
    public ManualPitchPlayerSettingsBehaviour playerSettings;
    [Tooltip("The player's timing cap (sends _CapChanged).")]
    public Slider capSlider;
    public TextMeshProUGUI capText;

    private int _selected = -1;
    private bool _visible = true;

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
        if (playerSettings != null) playerSettings.changeListener = (UdonBehaviour)(Component)this;
        if (mounds.Length > 0 && pitcher == null) Select(PreferredMound());
        Refresh();
    }

    public int SelectedMound() { return _selected; }
    public bool IsVisible() { return _visible; }

#if VVBC_PROFILING
    public void OnManualPitchChanged()
    {
        double vvbcStart = VvbcBegin(1, false);
        VvbcBody_OnManualPitchChanged();
        VvbcEnd(1, vvbcStart);
    }
    private void VvbcBody_OnManualPitchChanged()
#else
    public void OnManualPitchChanged()
#endif
    {
        Refresh();
    }

    // ---- Menu page ----

    public void _OnPageShown()
    {
        _visible = true;
        if (mounds.Length > 0) Select(PreferredMound());
        Refresh();
    }

    public void _OnPageHidden()
    {
        _visible = false;
    }

    // Any press on the menu (category, tab) is also a trigger press: like this panel's own
    // buttons, it must not record a calibration or toggle the course lock.
#if VVBC_PROFILING
    public void _OnMenuClick()
    {
        double vvbcStart = VvbcBegin(2, false);
        VvbcBodyU_OnMenuClick();
        VvbcEnd(2, vvbcStart);
    }
    private void VvbcBodyU_OnMenuClick()
#else
    public void _OnMenuClick()
#endif
    {
        if (pitcher != null) pitcher.CancelTriggerPress();
    }

#if VVBC_PROFILING
    public void _NextMound() { double vvbcStart = VvbcBegin(3, false); VvbcBodyU_NextMound(); VvbcEnd(3, vvbcStart); } private void VvbcBodyU_NextMound() { if (Clicked()) Step(1); }
#else
    public void _NextMound() { if (Clicked()) Step(1); }
#endif
#if VVBC_PROFILING
    public void _PrevMound() { double vvbcStart = VvbcBegin(4, false); VvbcBodyU_PrevMound(); VvbcEnd(4, vvbcStart); } private void VvbcBodyU_PrevMound() { if (Clicked()) Step(-1); }
#else
    public void _PrevMound() { if (Clicked()) Step(-1); }
#endif

    private void Step(int direction)
    {
        if (mounds.Length == 0) return;
        Select(NextIndex(_selected, direction, mounds.Length));
        Refresh();
    }

    public static int NextIndex(int current, int direction, int count)
    {
        if (count <= 0) return -1;
        if (current < 0) return 0;
        return ((current + direction) % count + count) % count;
    }

    // The mound in pitcher mode for the local player, else the nearest, else the first.
    private int PreferredMound()
    {
        for (int i = 0; i < mounds.Length; i++)
            if (mounds[i] != null && mounds[i].state != ManualPitchBehaviour.StateInactive) return i;
        VRCPlayerApi local = Networking.LocalPlayer;
        if (!Utilities.IsValid(local)) return _selected >= 0 ? _selected : 0;
        Vector3 at = local.GetPosition();
        int best = -1;
        float bestDistance = float.MaxValue;
        for (int i = 0; i < mounds.Length; i++)
        {
            if (mounds[i] == null) continue;
            float distance = (mounds[i].transform.position - at).sqrMagnitude;
            if (distance < bestDistance) { bestDistance = distance; best = i; }
        }
        return best >= 0 ? best : 0;
    }

    // The page follows this mound: it becomes the mound's listener.
    public void Select(int index)
    {
        if (index < 0 || index >= mounds.Length || mounds[index] == null) return;
        _selected = index;
        pitcher = mounds[index];
        pitcher.statusListener = (UdonBehaviour)(Component)this;
    }

    // Timing cap slider (On Value Changed): the player's own, for every mound.
#if VVBC_PROFILING
    public void _CapChanged()
    {
        double vvbcStart = VvbcBegin(5, false);
        VvbcBodyU_CapChanged();
        VvbcEnd(5, vvbcStart);
    }
    private void VvbcBodyU_CapChanged()
#else
    public void _CapChanged()
#endif
    {
        if (capSlider == null || playerSettings == null) return;
        playerSettings.SetTimingCap(capSlider.value);
        Refresh();
    }

    // ---- Buttons ----

    // Every click first cancels the trigger press that made it, so clicking a button never
    // records a calibration and undoes a course-lock toggle made by that press.
#if VVBC_PROFILING
    public void StartCalibration() { double vvbcStart = VvbcBegin(6, false); VvbcBody_StartCalibration(); VvbcEnd(6, vvbcStart); } private void VvbcBody_StartCalibration() { if (Clicked()) pitcher.BeginCalibration(); }
#else
    public void StartCalibration() { if (Clicked()) pitcher.BeginCalibration(); }
#endif
#if VVBC_PROFILING
    public void CancelCalibration() { double vvbcStart = VvbcBegin(7, false); VvbcBody_CancelCalibration(); VvbcEnd(7, vvbcStart); } private void VvbcBody_CancelCalibration() { if (Clicked()) pitcher.CancelCalibration(); }
#else
    public void CancelCalibration() { if (Clicked()) pitcher.CancelCalibration(); }
#endif
#if VVBC_PROFILING
    public void RecallBall() { double vvbcStart = VvbcBegin(8, false); VvbcBody_RecallBall(); VvbcEnd(8, vvbcStart); } private void VvbcBody_RecallBall() { if (Clicked()) pitcher.RecallBall(); }
#else
    public void RecallBall() { if (Clicked()) pitcher.RecallBall(); }
#endif
    // Records the throwing hand's twist as the selected type's ideal after a short countdown.
#if VVBC_PROFILING
    public void RecordPose() { double vvbcStart = VvbcBegin(9, false); VvbcBody_RecordPose(); VvbcEnd(9, vvbcStart); } private void VvbcBody_RecordPose() { if (Clicked()) pitcher.RecordIdealTwist(); }
#else
    public void RecordPose() { if (Clicked()) pitcher.RecordIdealTwist(); }
#endif

    private bool Clicked()
    {
        if (pitcher == null) return false;
        pitcher.CancelTriggerPress();
        return true;
    }

    public void Refresh()
    {
        if (!_visible) return;
        if (pitcher == null)
        {
            if (statusText != null) statusText.text = "No mound connected.";
            return;
        }
        string status = StatusText();
        if (statusLabel != null) statusLabel.text = status;
        if (resultLabel != null) resultLabel.text = pitcher.releaseResultText;
        if (detailLabel != null) detailLabel.text = pitcher.releaseDetailText;
        if (statusText != null) statusText.text = status;
        if (resultText != null) resultText.text = pitcher.releaseResultText.Length > 0 ? pitcher.releaseResultText : "—";
        if (detailText != null) detailText.text = pitcher.releaseDetailText;
        if (moundText != null)
            moundText.text = pitcher.gameObject.name + (mounds.Length > 1 ? "  (" + (_selected + 1) + " / " + mounds.Length + ")" : "");
        ManualPitchPlayerSettingsBehaviour settings = playerSettings;
        if (capSlider != null)
        {
            capSlider.interactable = settings != null;
            if (settings != null) capSlider.SetValueWithoutNotify(settings.TimingCap());
        }
        if (capText != null) capText.text = settings != null ? settings.CapLabel() : "Timing cap: —";
    }

    public string StatusText()
    {
        string calibration = pitcher.HasCalibration()
            ? (pitcher.CalibratedHand() == GloveBehaviour.HandLeft ? "saved (left hand)" : "saved (right hand)")
            : "none";
        string text = pitcher.SelectedPitchTypeName() + "  |  " + ManualPitchMath.StateName(pitcher.state) + "  |  Calibration: " + calibration;
        if (pitcher.Calibrating()) text += "\nCALIBRATING";
        if (pitcher.statusText.Length > 0) text += "\n" + pitcher.statusText;
        return text;
    }
}
