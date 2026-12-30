using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

// The pitching rows of the VVBC Main Menu's Pitch & throw page. Display, one button and the choice
// of where a pitch may be thrown from (ManualPitchPlayerSettingsBehaviour keeps it) only: every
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
    [Tooltip("The same on the Pitching practice page.")]
    public TextMeshProUGUI practiceReleaseText;
    [Tooltip("The Pitching practice page: the pitch types that can be thrown.")]
    public TextMeshProUGUI pitchListText;
    [Tooltip("Short guidance: how the plate is moved, or the mound's last message about it.")]
    public TextMeshProUGUI guideText;
    [Tooltip("The local player's pitching settings (the menu's PitcherSettings).")]
    public ManualPitchPlayerSettingsBehaviour settings;
    [Tooltip("Pitch from: anywhere on the mound, the pivot foot on the pitcher's plate (one ToggleGroup; both send _RubberContactToggled).")]
    public Toggle[] rubberToggles = new Toggle[0];
    [Tooltip("Why the choice does nothing for this avatar.")]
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

    public void _OnTextsChanged() { Refresh(); }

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

    // Where a pitch may be thrown from. The click, too, cancels the trigger press that made it.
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
        if (_applying || rubberToggles.Length < 2 || settings == null) return;
        ManualPitchBehaviour mound = PitchingMound();
        if (mound != null) mound.CancelTriggerPress();
        settings.SetRubberContact(rubberToggles[1].isOn);
        ShowRubberContact();
    }

    // ---- Drawing ----

    // On first: the group keeps one on. _applying keeps the notifications from coming back here as
    // presses.
    private void ShowRubberContact()
    {
        if (settings == null) return;
        bool on = settings.rubberContact;
        if (rubberToggles.Length > 1)
        {
            _applying = true;
            rubberToggles[on ? 1 : 0].isOn = true;
            rubberToggles[on ? 0 : 1].isOn = false;
            _applying = false;
        }
        if (rubberText != null) rubberText.text = on && !LocalFeetFound() ? texts[TextNoFeet] : "";
    }

    private static bool LocalFeetFound()
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        // Zero: the avatar has no such bone.
        return Utilities.IsValid(local) && (local.GetBonePosition(HumanBodyBones.LeftFoot) != Vector3.zero ||
            local.GetBonePosition(HumanBodyBones.RightFoot) != Vector3.zero);
    }

    public void Refresh()
    {
        if (!_visible) return;
        ShowRubberContact();
        ManualPitchBehaviour pitching = PitchingMound();
        ManualPitchBehaviour shown = ShownMound(pitching);
        string release = "—";
        if (shown != null && shown.ResolveReleasePlate()) release = ReleaseText(shown.releasePlateFromRubber);
        if (releaseText != null) releaseText.text = release;
        if (practiceReleaseText != null) practiceReleaseText.text = release;
        if (pitchListText != null) pitchListText.text = PitchList();
        if (guideText != null) guideText.text = GuideText(shown != null ? shown.statusText : "");
    }

    private static string PitchList()
    {
        PlayerPerkBehaviour perks = PerkLookup.Local();
        if (perks == null) return "";
        string types = "";
        int usable = perks.GetUsableRepertoireCount();
        for (int i = 0; i < usable; i++) types += (i > 0 ? " \u30fb " : "") + PitchRepertoire.ShortName(perks.GetRepertoireType(i));
        return types;
    }

    // "1.82 m high ・ 0.45 m right ・ 0.50 m forward", from the pitcher's plate.
    public string ReleaseText(Vector3 fromRubber)
    {
        return string.Format(texts[TextHeight], fromRubber.y.ToString("F2")) + " \u30fb " +
            string.Format(texts[fromRubber.x < 0f ? TextLeft : TextRight], Mathf.Abs(fromRubber.x).ToString("F2")) + " \u30fb " +
            string.Format(texts[fromRubber.z < 0f ? TextBack : TextForward], Mathf.Abs(fromRubber.z).ToString("F2"));
    }

    // Why the plate went back (the mound's message), else how it is moved.
    public string GuideText(string message)
    {
        if (message == "Release plate reset.") return texts[TextReset];
        if (message == "Left the mound: the release plate went back.") return texts[TextLeftMound];
        return texts[TextHowToMove];
    }
}
