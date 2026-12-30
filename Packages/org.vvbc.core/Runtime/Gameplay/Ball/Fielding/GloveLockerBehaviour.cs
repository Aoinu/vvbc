using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

// The switch in the VVBC Main Menu's header that puts the glove on, and the adjusting part of its
// Glove page. Buttons call these
// public events; every rule and the fitting itself live on the glove (GloveBehaviour), this only
// displays them and decides when an adjustment is saved (docs/development/fielding-system.md):
// Save, the autosave after a quiet wait, or the page being hidden. All three use the glove's one
// validation and commit (_ConfirmCalibration). The menu tells it when the page is shown (drawn
// once, the glove bound if it was not yet) or hidden (no drawing; adjusting ends).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class GloveLockerBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "GloveLockerBehaviour", "none" };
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
    [Header("Glove row")]
    [Tooltip("Why a row is off now, or a notice (Saved).")]
    public TextMeshProUGUI hintTmp;
    [Tooltip("Adjust: opens the adjust panel when adjusting can start.")]
    public Button adjustButton;
    [Tooltip("Catch area switch (sends _CatchVolumeToggled): shows the glove's catch volume to its owner only.")]
    public Toggle catchVolumeToggle;

    [Header("The menu's header: wear the glove (always drawn)")]
    [Tooltip("Sends ToggleEquip: not interactable while the roster equips automatically.")]
    public Button equipButton;
    public Image equipTrack;
    public Image equipKnob;
    public TextMeshProUGUI equipText;
    [Tooltip("The glove icon and word beside the switch, dimmed while the switch is off limits.")]
    public Graphic[] equipLabels = new Graphic[0];
    [Tooltip("How far the knob and the word move to the side when the glove is off.")]
    public float equipKnobX = 48f;
    public float equipTextX = 26f;
    public Color equipOnColor = new Color(0.067f, 0.318f, 0.361f, 1f);
    public Color equipOffColor = new Color(0.086f, 0.102f, 0.129f, 1f);
    public Color equipKnobOnColor = new Color(0.169f, 0.671f, 0.761f, 1f);
    public Color equipKnobOffColor = new Color(0.498f, 0.549f, 0.580f, 1f);
    public Color equipTextColor = new Color(0.929f, 0.949f, 0.957f, 1f);

    [Header("Adjust panel (shown only while adjusting)")]
    public GameObject adjustPanel;
    [Tooltip("Fills of the hand buttons: the draft's throwing hand is drawn selected.")]
    public Image leftHandImage;
    public Image rightHandImage;
    [Tooltip("Hand buttons: the hand belongs to the base glove (type 0), so they are not interactable while adjusting another type. The size buttons work with every type (one size shared by all types).")]
    public Button leftHandButton;
    public Button rightHandButton;
    public Button scaleDownButton;
    public Button scaleUpButton;
    public Color normalColor = new Color(0.16f, 0.22f, 0.28f, 1f);
    public Color selectedColor = new Color(0.12f, 0.55f, 0.85f, 1f);
    [Tooltip("The draft size (percent).")]
    public TextMeshProUGUI scaleTmp;
    [Tooltip("What to do now, or out of range.")]
    public TextMeshProUGUI adjustStatusTmp;
    [Tooltip("Save: interactable only with a fitting inside the limits.")]
    public Button saveButton;
    [Tooltip("The Save button's label: counts down to the autosave.")]
    public TextMeshProUGUI saveTmp;
    public Button cancelButton;

    [Header("Autosave")]
    [Tooltip("Seconds after the last change (with the glove released) before a valid fitting is saved.")]
    public float autosaveSeconds = 15f;
    [Tooltip("The last seconds of the wait are counted down on the panel.")]
    public float countdownSeconds = 5f;
    [Tooltip("Seconds the Saved notice stays.")]
    public float noticeSeconds = 3f;

    private GloveBehaviour _glove;
    private bool _visible = true;
    private bool _saveRejected;
    // Set while the switch is moved to the glove's state, so its notification is not a press.
    private bool _applying;
    // The switch position Refresh asks for (applied by ShowSwitches, away from Refresh's locals).
    private bool _catchVolumeOn;
    private int _searches;
    // Autosave: the time it saves (0 = not running) and the draft it was started for.
    private double _deadline;
    private bool _tickPending;
    // Set by a glove change (no clock read there); the wait starts at the next frame's _AutosaveStart.
    private bool _armed;
    private bool _restartPending;
    private bool _startPending;
    private int _countdown;
    private int _timedHand;
    private float _timedScale;
    // A save made while the page was hidden is announced when it is shown again.
    private bool _savedWhileHidden;
    private string _notice = "";
    private int _noticeShown;

    public bool IsVisible() { return _visible; }
    public double AutosaveDeadline() { return _deadline; }

    public void _OnPageShown()
    {
        _visible = true;
        if (_savedWhileHidden)
        {
            _savedWhileHidden = false;
            ShowNotice(texts[TextSaved]);
        }
        Refresh();
    }

    // Closing the menu or leaving the page ends adjusting: a valid change with the glove released
    // is saved; otherwise (held, out of range, nothing changed) the saved fitting is kept.
    public void _OnPageHidden()
    {
        _visible = false;
        StopAutosave();
        if (_glove == null || !_glove.IsCalibrating()) return;
        if (CanAutosave()) _savedWhileHidden = SaveDraft();
        else _glove._CancelCalibration();
    }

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
        Refresh();
        _FindGlove();
    }

#if VVBC_PROFILING
    public void ToggleEquip()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_ToggleEquip();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_ToggleEquip()
#else
    public void ToggleEquip()
#endif
    {
        if (!Bind()) return;
        // During a match the roster decides (the glove refuses manual equipping then).
        if (!_glove.IsCalibrating() && !_glove.IsAutomaticEquipment()) _glove.SetEquipped(!_glove.equipped);
        Refresh();
    }

    // Puts the glove on for a practice (PracticeStartBehaviour); a match decides for itself.
    public void _Wear()
    {
        if (!Bind() || _glove.equipped || _glove.IsCalibrating() || _glove.IsAutomaticEquipment()) return;
        _glove.SetEquipped(true);
        Refresh();
    }

    // The catch area switch: shows or hides the catch volume to the glove's owner (local display
    // only; catching is unchanged, and the setting is not saved). Without a glove the switch goes
    // back to the glove's state at the next drawing.
#if VVBC_PROFILING
    public void _CatchVolumeToggled()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_CatchVolumeToggled();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_CatchVolumeToggled()
#else
    public void _CatchVolumeToggled()
#endif
    {
        if (_applying || catchVolumeToggle == null) return;
        if (Bind()) _glove.SetCatchVolumeVisible(catchVolumeToggle.isOn);
        Refresh();
    }

#if VVBC_PROFILING
    public void BeginAdjust()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_BeginAdjust();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_BeginAdjust()
#else
    public void BeginAdjust()
#endif
    {
        if (!Bind()) return;
        _saveRejected = false;
        _glove._BeginCalibration();
        Refresh();
    }

#if VVBC_PROFILING
    public void SetLeftHand()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_SetLeftHand();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_SetLeftHand()
#else
    public void SetLeftHand()
#endif
    {
        if (Bind()) _glove.SetDraftThrowHand(GloveBehaviour.HandLeft);
    }

#if VVBC_PROFILING
    public void SetRightHand()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_SetRightHand();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_SetRightHand()
#else
    public void SetRightHand()
#endif
    {
        if (Bind()) _glove.SetDraftThrowHand(GloveBehaviour.HandRight);
    }

#if VVBC_PROFILING
    public void ScaleDown()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_ScaleDown();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_ScaleDown()
#else
    public void ScaleDown()
#endif
    {
        if (Bind()) _glove.StepDraftScale(-1);
    }

#if VVBC_PROFILING
    public void ScaleUp()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_ScaleUp();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_ScaleUp()
#else
    public void ScaleUp()
#endif
    {
        if (Bind()) _glove.StepDraftScale(1);
    }

#if VVBC_PROFILING
    public void ConfirmAdjust()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_ConfirmAdjust();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_ConfirmAdjust()
#else
    public void ConfirmAdjust()
#endif
    {
        if (!Bind() || !_glove.IsCalibrating()) return;
        _saveRejected = !SaveDraft();
        if (!_saveRejected) ShowNotice(texts[TextSaved]);
        Refresh();
    }

#if VVBC_PROFILING
    public void CancelAdjust()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_CancelAdjust();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_CancelAdjust()
#else
    public void CancelAdjust()
#endif
    {
        if (!Bind()) return;
        _saveRejected = false;
        _glove._CancelCalibration();
        Refresh();
    }

    // Called by the glove when its state changes while this locker is its listener.
    public void OnGloveChanged()
    {
        if (_glove != null && CanAutosave()) ArmAutosave();
        else StopAutosave();
        Refresh();
    }

    // ---- Saving ----

    // The one save of every path (Save, autosave, page hidden): the glove validates and commits
    // the draft and leaves adjusting, so a second save of the same adjustment finds nothing.
    private bool SaveDraft()
    {
        _deadline = 0.0;
        return _glove._ConfirmCalibration();
    }

    // A valid change with the glove released.
    private bool CanAutosave()
    {
        return _glove.IsCalibrating() && !_glove.IsHandleHeld() && _glove.DraftChanged() && _glove.DraftValid();
    }

    // Arms the autosave wait while a valid change waits with the glove released. Grabbing the
    // glove (or anything that makes the draft unsavable) stops it; releasing it, or changing the
    // size or the hand, starts it again (from the next frame, which reads the clock).
    private void ArmAutosave()
    {
        int hand = _glove.DraftThrowHand();
        float scale = _glove.DraftScale();
        if (AutosaveRestarts(_armed, hand, scale, _timedHand, _timedScale))
        {
            _restartPending = true;
            if (!_startPending)
            {
                _startPending = true;
                SendCustomEventDelayedFrames(nameof(_AutosaveStart), 1);
            }
        }
        _armed = true;
        _timedHand = hand;
        _timedScale = scale;
    }

    private void StopAutosave()
    {
        _armed = false;
        _restartPending = false;
        _deadline = 0.0;
        _countdown = 0;
        _timedHand = 0;
        _timedScale = 0f;
    }

    // The wait starts again when it was not running or the draft's size or hand changed.
    public static bool AutosaveRestarts(bool armed, int hand, float scale, int lastHand, float lastScale)
    {
        return !armed || hand != lastHand || scale != lastScale;
    }

    public void _AutosaveStart()
    {
        _startPending = false;
        if (!_armed || !_restartPending) return;
        _restartPending = false;
        double now = Time.timeAsDouble;
        _deadline = now + autosaveSeconds;
        _countdown = 0;
        ScheduleTick(now);
    }

    // Seconds until the next tick: the start of the countdown, then each whole second, then the save.
    public static float TickDelay(double deadline, double now, float countdown)
    {
        double left = deadline - now;
        if (left <= 0.0) return 0f;
        if (left > countdown) return (float)(left - countdown);
        double step = left - (Mathf.Ceil((float)left) - 1.0);
        return (float)(step < 0.05 ? 0.05 : step);
    }

    // The seconds left during the countdown, else 0.
    public static int CountdownSeconds(double deadline, double now, float countdown)
    {
        double left = deadline - now;
        if (deadline <= 0.0 || left <= 0.0 || left > countdown) return 0;
        return Mathf.CeilToInt((float)left);
    }

    // One pending tick at a time; the wait only moves later, so a pending tick is never late.
    private void ScheduleTick(double now)
    {
        if (_tickPending) return;
        _tickPending = true;
        SendCustomEventDelayedSeconds(nameof(_AutosaveTick), TickDelay(_deadline, now, countdownSeconds));
    }

#if VVBC_PROFILING
    public void _AutosaveTick()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_AutosaveTick();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_AutosaveTick()
#else
    public void _AutosaveTick()
#endif
    {
        _tickPending = false;
        if (!_armed || _deadline <= 0.0) return;
        double now = Time.timeAsDouble;
        if (now < _deadline)
        {
            _countdown = CountdownSeconds(_deadline, now, countdownSeconds);
            ScheduleTick(now);
            Refresh();
            return;
        }
        _deadline = 0.0;
        _countdown = 0;
        if (_glove == null || !CanAutosave()) return;
        if (SaveDraft()) ShowNotice(texts[TextSaved]);
        Refresh();
    }

    private void ShowNotice(string text)
    {
        _notice = text;
        _noticeShown++;
        SendCustomEventDelayedSeconds(nameof(_ClearNotice), noticeSeconds);
    }

    public void _ClearNotice()
    {
        _noticeShown--;
        if (_noticeShown > 0) return;
        _noticeShown = 0;
        _notice = "";
        Refresh();
    }

    // The local player's glove: exactly one locally owned GloveBehaviour among the
    // local PlayerObjects.
    private bool Bind()
    {
        if (_glove != null) return true;
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return false;
        GameObject[] objects = Networking.GetPlayerObjects(player);
        if (objects == null) return false;
        GloveBehaviour found = null;
        for (int i = 0; i < objects.Length; i++)
        {
            if (objects[i] == null) continue;
            GloveBehaviour candidate = objects[i].GetComponentInChildren<GloveBehaviour>(true);
            if (candidate == null) continue;
            if (found != null) return false;
            found = candidate;
        }
        if (found == null || !found.IsLocalOwner()) return false;
        _glove = found;
        _glove.SetListener(this);
        return true;
    }

    // ---- Drawing ----

    private void Refresh()
    {
        DrawEquip();
        if (!_visible) return;
        if (_glove == null && !Bind())
        {
            SetText(hintTmp, _notice.Length > 0 ? _notice : texts[TextPreparing]);
            SetInteractable(adjustButton, false);
            SetInteractable(catchVolumeToggle, false);
            _catchVolumeOn = false;
            ShowSwitches();
            ShowAdjustPanel(false);
            return;
        }
        bool calibrating = _glove.IsCalibrating();
        bool automatic = _glove.IsAutomaticEquipment();
        bool holdsBall = _glove.HoldsBall();
        bool allowed = _glove.IsCalibrationAllowed();
        SetInteractable(adjustButton, !calibrating && !holdsBall && allowed);
        string hint = _notice;
        if (hint.Length == 0)
        {
            if (_glove.IsAutomaticPending()) hint = texts[_glove.AutomaticEquip() ? TextEquipLater : TextUnequipLater];
            else if (holdsBall) hint = texts[TextHoldsBall];
            else if (!allowed) hint = texts[TextNotNow];
            else if (automatic) hint = texts[TextAutomatic];
        }
        SetText(hintTmp, hint);
        SetInteractable(catchVolumeToggle, true);
        _catchVolumeOn = _glove.showCatchVolume;
        ShowSwitches();
        ShowAdjustPanel(calibrating);
        if (!calibrating) return;

        int hand = _glove.DraftThrowHand();
        bool held = _glove.IsHandleHeld();
        bool valid = _glove.DraftValid();
        bool baseGlove = _glove.wornType == 0;
        SetColor(leftHandImage, hand == GloveBehaviour.HandLeft ? selectedColor : normalColor);
        SetColor(rightHandImage, hand == GloveBehaviour.HandRight ? selectedColor : normalColor);
        SetText(scaleTmp, Mathf.RoundToInt(_glove.DraftScale() * 100f) + "%");
        _baseButtonsOn = baseGlove;
        _ApplyBaseButtons();
        SetInteractable(saveButton, valid);
        SetInteractable(cancelButton, true);
        string status;
        if (held) status = texts[TextRelease];
        else if (!valid && !baseGlove) status = string.Format(texts[TextTooFarFine], _glove.maxTypeOffsetDistance.ToString("F2"), Mathf.RoundToInt(_glove.maxTypeOffsetAngle));
        else if (!valid) status = string.Format(texts[TextTooFar], _glove.maxOffsetDistance.ToString("F2"));
        else if (_saveRejected) status = texts[TextRejected];
        else status = texts[baseGlove ? TextGrab : TextGrabFine];
        SetText(saveTmp, _countdown > 0 ? string.Format(texts[TextSaveIn], _countdown) : texts[TextSave]);
        SetText(adjustStatusTmp, status);
    }

    // The header's switch: its state, or that the match decides it.
    public void DrawEquip()
    {
        if (equipButton == null) return;
        bool worn = _glove != null && _glove.equipped;
        bool automatic = _glove != null && _glove.IsAutomaticEquipment();
        bool usable = _glove != null && !automatic && !_glove.IsCalibrating() && !(worn && _glove.HoldsBall());
        SetInteractable(equipButton, usable);
        equipTrack.color = worn && !automatic ? equipOnColor : equipOffColor;
        equipKnob.color = worn && !automatic ? equipKnobOnColor : equipKnobOffColor;
        equipKnob.rectTransform.anchoredPosition = new Vector2(worn || automatic ? equipKnobX : -equipKnobX, 0f);
        equipText.text = automatic ? texts[TextAuto] : worn ? "ON" : "OFF";
        ((RectTransform)equipText.transform).anchoredPosition = new Vector2(worn || automatic ? -equipTextX : equipTextX, 0f);
        equipText.color = automatic ? equipKnobOffColor : equipTextColor;
        for (int i = 0; i < equipLabels.Length; i++)
            if (equipLabels[i] != null) equipLabels[i].color = automatic ? equipKnobOffColor : i == 0 ? equipKnobOnColor : equipTextColor;
    }

    // The glove (a PlayerObject) can appear after the menu starts: retry once a second for a while.
    public void _FindGlove()
    {
        if (_glove != null) return;
        if (Bind()) { Refresh(); return; }
        if (_searches++ < 60) SendCustomEventDelayedSeconds(nameof(_FindGlove), 1f);
    }

    // A small method for the side effect (SetActive), away from Refresh's locals.
    public void ShowAdjustPanel(bool on)
    {
        if (adjustPanel != null && adjustPanel.activeSelf != on) adjustPanel.SetActive(on);
    }

    // Moves the switch to the glove's state. Set with their notifications, so their own
    // animations follow; _applying keeps the notifications from coming back as presses.
    public void ShowSwitches()
    {
        _applying = true;
        if (catchVolumeToggle != null && catchVolumeToggle.isOn != _catchVolumeOn) catchVolumeToggle.isOn = _catchVolumeOn;
        _applying = false;
    }

    public void _OnTextsChanged() { Refresh(); }

    // The hand buttons (base glove only) and the size buttons in one small method: the refresh above holds many locals, and each
    // interactable write there would save and restore all of them.
    private bool _baseButtonsOn;
    public void _ApplyBaseButtons()
    {
        SetInteractable(leftHandButton, _baseButtonsOn);
        SetInteractable(rightHandButton, _baseButtonsOn);
        SetInteractable(scaleDownButton, true);
        SetInteractable(scaleUpButton, true);
    }

    private static void SetText(TextMeshProUGUI text, string value)
    {
        if (text != null) text.text = value;
    }

    private static void SetColor(Image image, Color color)
    {
        if (image != null) image.color = color;
    }

    private static void SetInteractable(Button button, bool on)
    {
        if (button != null && button.interactable != on) button.interactable = on;
    }

    private static void SetInteractable(Toggle toggle, bool on)
    {
        if (toggle != null && toggle.interactable != on) toggle.interactable = on;
    }
}
