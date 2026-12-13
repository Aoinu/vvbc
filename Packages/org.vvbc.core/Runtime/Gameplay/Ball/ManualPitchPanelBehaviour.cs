using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

// The Pitcher row of the VVBC Main Menu's Fielding page. Display and one button only: every
// decision, computation and save is in ManualPitchBehaviour, which calls OnManualPitchChanged.
//
// The calibration is the player's own, shared by every mound (ManualPitchPlayerSettingsBehaviour
// hands a saved one to the others), so the page has no mound selection: Start Calibration opens
// it on the mound the local player is pitching on (pitcher mode), Stop cancels it (the previous
// calibration is kept). The row shows where the release plate stands (P0 after the release range,
// not the raw calibration) on that mound, else the nearest. While the page is hidden nothing is
// drawn; the mounds never depend on the panel.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class ManualPitchPanelBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "ManualPitchPanelBehaviour", "none" };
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
    [Tooltip("Every mound of the scene (wired by the menu's Connect). They share one calibration.")]
    public ManualPitchBehaviour[] mounds = new ManualPitchBehaviour[0];
    [Tooltip("The release plate's position: height above the mound, side and extension from the pitcher's plate.")]
    public TextMeshProUGUI releaseText;
    [Tooltip("Short guidance: what is missing to start, or what to do while calibrating.")]
    public TextMeshProUGUI guideText;
    [Tooltip("Start Calibration / Stop Calibration.")]
    public Button calibrateButton;
    public TextMeshProUGUI calibrateText;

    private bool _visible = true;
    private bool _listening;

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
        Listen();
        Refresh();
    }

    public bool IsVisible() { return _visible; }

#if VVBC_PROFILING
    public void OnManualPitchChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnManualPitchChanged();
        VvbcEnd(vvbcStart);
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
        Listen();
        Refresh();
    }

    public void _OnPageHidden()
    {
        _visible = false;
    }

    // Any press on the menu (category, tab) is also a trigger press: like this panel's own
    // button, it must not record a calibration or toggle the course lock.
#if VVBC_PROFILING
    public void _OnMenuClick()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnMenuClick();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnMenuClick()
#else
    public void _OnMenuClick()
#endif
    {
        ManualPitchBehaviour mound = PitchingMound();
        if (mound != null) mound.CancelTriggerPress();
    }

    // Every mound tells this page when its state changes (pitcher mode, calibration).
    private void Listen()
    {
        if (_listening) return;
        _listening = true;
        UdonBehaviour self = (UdonBehaviour)(Component)this;
        for (int i = 0; i < mounds.Length; i++)
            if (mounds[i] != null) mounds[i].statusListener = self;
    }

    // The mound the local player is pitching on (pitcher mode), or null.
    public ManualPitchBehaviour PitchingMound()
    {
        for (int i = 0; i < mounds.Length; i++)
            if (mounds[i] != null && mounds[i].state != ManualPitchBehaviour.StateInactive) return mounds[i];
        return null;
    }

    // The mound whose release plate is shown: the pitching one, else the nearest, else the first.
    private ManualPitchBehaviour ShownMound(ManualPitchBehaviour pitching)
    {
        if (pitching != null) return pitching;
        VRCPlayerApi local = Networking.LocalPlayer;
        Vector3 at = Utilities.IsValid(local) ? local.GetPosition() : Vector3.zero;
        ManualPitchBehaviour best = null;
        float bestDistance = float.MaxValue;
        for (int i = 0; i < mounds.Length; i++)
        {
            ManualPitchBehaviour mound = mounds[i];
            if (mound == null) continue;
            float distance = (mound.transform.position - at).sqrMagnitude;
            if (distance < bestDistance) { bestDistance = distance; best = mound; }
        }
        return best;
    }

    // ---- Button ----

    // Start on the mound in pitcher mode, or Stop (cancel: the previous calibration is kept).
    // The click first cancels the trigger press that made it, so it never records a calibration
    // and undoes a course-lock toggle made by that press.
#if VVBC_PROFILING
    public void ToggleCalibration() { double vvbcStart = VvbcBegin(false); VvbcBody_ToggleCalibration(); VvbcEnd(vvbcStart); } private void VvbcBody_ToggleCalibration() { ToggleOn(PitchingMound()); }
#else
    public void ToggleCalibration() { ToggleOn(PitchingMound()); }
#endif

    private void ToggleOn(ManualPitchBehaviour mound)
    {
        if (mound == null)
        {
            Refresh();
            return;
        }
        mound.CancelTriggerPress();
        if (mound.Calibrating()) mound.CancelCalibration();
        else mound.BeginCalibration();
    }

    // ---- Drawing ----

    public void Refresh()
    {
        if (!_visible) return;
        ManualPitchBehaviour pitching = PitchingMound();
        bool calibrating = pitching != null && pitching.Calibrating();
        ManualPitchBehaviour shown = ShownMound(pitching);
        string release = "Release plate: —";
        if (shown != null && shown.ResolveReleasePlate()) release = ReleaseText(shown.releasePlateFromRubber);
        if (releaseText != null) releaseText.text = release;
        if (calibrateText != null) calibrateText.text = calibrating ? "Stop Calibration" : "Start Calibration";
        if (calibrateButton != null && calibrateButton.interactable != (pitching != null)) calibrateButton.interactable = pitching != null;
        if (guideText != null) guideText.text = GuideText(pitching != null, shown != null ? shown.statusText : "");
    }

    // "Height 1.62 m  ·  Right 0.31 m  ·  Forward 0.52 m": x side, y height, z extension.
    public static string ReleaseText(Vector3 fromRubber)
    {
        return "Height " + fromRubber.y.ToString("F2") + " m   " +
            (fromRubber.x < 0f ? "Left " : "Right ") + Mathf.Abs(fromRubber.x).ToString("F2") + " m   " +
            (fromRubber.z < 0f ? "Back " : "Forward ") + Mathf.Abs(fromRubber.z).ToString("F2") + " m";
    }

    // The first line of the mound's message; the start condition when nobody pitches here.
    public static string GuideText(bool pitching, string message)
    {
        if (!pitching && message != "Left the mound: calibration cancelled.") return "Stand on a mound in VR with the glove on to calibrate.";
        int end = message.IndexOf('\n');
        return end >= 0 ? message.Substring(0, end) : message;
    }
}
