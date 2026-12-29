using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

// The Pitcher section of the VVBC Main Menu's Fielding page. Display, one button and the
// PITCHER MODE switch (ManualPitchPlayerSettingsBehaviour keeps the setting) only: every
// decision, computation and save is in ManualPitchBehaviour, which calls OnManualPitchChanged.
//
// The release plate's position is the player's own, shared by every mound
// (ManualPitchPlayerSettingsBehaviour hands a plate set on one to the others), and it is moved on
// the mound itself by grabbing the plate, so the page has no mound selection and only one button for it:
// Reset puts the plate back on the default position. The row shows where the release plate stands
// (P0 after the release range) on the mound the local player is pitching on, else the nearest.
// While the page is hidden nothing is drawn; the mounds never depend on the panel.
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
    [Tooltip("Every mound of the scene (wired by the menu's Connect). They share one release plate position.")]
    public ManualPitchBehaviour[] mounds = new ManualPitchBehaviour[0];
    [Tooltip("The release plate's position: height above the mound, side and extension from the pitcher's plate.")]
    public TextMeshProUGUI releaseText;
    [Tooltip("Short guidance: how the plate is moved, or the mound's last message about it.")]
    public TextMeshProUGUI guideText;
    [Tooltip("The local player's pitching settings (the menu's PitcherSettings).")]
    public ManualPitchPlayerSettingsBehaviour settings;
    [Tooltip("PITCHER MODE: off = anywhere on the mound, on = a foot on the pitcher's plate (sends _RubberContactToggled).")]
    public Toggle rubberToggle;
    [Tooltip("The PITCHER MODE switch's description.")]
    public TextMeshProUGUI rubberText;

    private bool _visible = true;
    private bool _listening;
    private bool _applying;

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
    // button, it must not toggle the course lock.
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

    // Every mound tells this page when its state changes (pitcher mode, the release plate).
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

    // Reset: the release plate goes back to the default position, at once, on the mound the local
    // player is pitching on (else the nearest; every mound receives it). The click first cancels
    // the trigger press that made it, so a course-lock toggle made by that press is undone.
#if VVBC_PROFILING
    public void ResetReleasePlate() { double vvbcStart = VvbcBegin(false); VvbcBody_ResetReleasePlate(); VvbcEnd(vvbcStart); } private void VvbcBody_ResetReleasePlate() { ResetOn(ShownMound(PitchingMound())); }
#else
    public void ResetReleasePlate() { ResetOn(ShownMound(PitchingMound())); }
#endif

    private void ResetOn(ManualPitchBehaviour mound)
    {
        if (mound == null)
        {
            Refresh();
            return;
        }
        mound.CancelTriggerPress();
        mound.ResetReleasePlate();
    }

    // The PITCHER MODE switch. Its click, too, cancels the trigger press that made it.
#if VVBC_PROFILING
    public void _RubberContactToggled()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_RubberContactToggled();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_RubberContactToggled()
#else
    public void _RubberContactToggled()
#endif
    {
        if (_applying || rubberToggle == null || settings == null) return;
        ManualPitchBehaviour mound = PitchingMound();
        if (mound != null) mound.CancelTriggerPress();
        settings.SetRubberContact(rubberToggle.isOn);
        ShowRubberContact();
    }

    // ---- Drawing ----

    // The switch shows the setting (its notification moves the switch's own animation; _applying
    // keeps it from coming back here as a press), the text what it does for this avatar.
    private void ShowRubberContact()
    {
        if (settings == null) return;
        bool on = settings.rubberContact;
        if (rubberToggle != null && rubberToggle.isOn != on)
        {
            _applying = true;
            rubberToggle.isOn = on;
            _applying = false;
        }
        if (rubberText != null) rubberText.text = RubberContactText(on, !on || LocalFeetFound());
    }

    private static bool LocalFeetFound()
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        // Zero: the avatar has no such bone.
        return Utilities.IsValid(local) && (local.GetBonePosition(HumanBodyBones.LeftFoot) != Vector3.zero ||
            local.GetBonePosition(HumanBodyBones.RightFoot) != Vector3.zero);
    }

    public static string RubberContactText(bool on, bool feet)
    {
        if (!on) return "Mound: every release on the mound can be a pitch. For head and hand tracking only.";
        if (!feet) return "This avatar has no foot bones: pitcher mode works as with Mound.";
        return "Plate: a release is a pitch only with a foot on the pitcher's plate. For foot tracking.";
    }

    public void Refresh()
    {
        if (!_visible) return;
        ShowRubberContact();
        ManualPitchBehaviour pitching = PitchingMound();
        ManualPitchBehaviour shown = ShownMound(pitching);
        string release = "Release plate: —";
        if (shown != null && shown.ResolveReleasePlate()) release = ManualPitchMath.ReleaseText(shown.releasePlateFromRubber);
        if (releaseText != null) releaseText.text = release;
        if (guideText != null) guideText.text = GuideText(pitching != null, shown != null ? shown.statusText : "");
    }

    // The first line of the mound's message about the plate; how the plate is moved when there is
    // none. Off the mound only the messages that are made there are shown (a reset, a move ended
    // by leaving).
    public static string GuideText(bool pitching, string message)
    {
        if (!pitching && message != "Release plate reset." && message != "Left the mound: the release plate went back.")
            return "Stand on a mound in VR with the glove on, then grab the release plate to move it.";
        if (message == "") return "Grab the release plate to move it, then hold the trigger to set it.";
        int end = message.IndexOf('\n');
        return end >= 0 ? message.Substring(0, end) : message;
    }
}
