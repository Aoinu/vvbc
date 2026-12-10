using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

// Locker UI for the local player's glove. Buttons call these public events through
// UdonBehaviour.SendCustomEvent. All state lives on the glove; this only displays it.
//
// Also the Glove page of the VVBC Main Menu (the TextMeshPro outputs below): the menu tells it
// when the page is shown (drawn once, and the glove bound if it was not yet) or hidden (no
// drawing). The glove's own rules (automatic equipment, ball held, live play) are unchanged.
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
    [Tooltip("Status text showing the fitting and the calibration state.")]
    public Text statusText;
    [Tooltip("Label of the equip button. Empty when the locker has no equip button.")]
    public Text equipLabel;
    [Tooltip("Label of the catch volume button (ToggleCatchVolume). Empty when the locker has none.")]
    public Text catchVolumeLabel;

    [Header("Menu page (optional)")]
    public TextMeshProUGUI statusTmp;
    public TextMeshProUGUI equipTmp;
    public TextMeshProUGUI catchVolumeTmp;
    public TextMeshProUGUI handTmp;
    [Tooltip("Equip / Unequip: not interactable while the roster equips automatically.")]
    public Button equipButton;
    [Tooltip("Save: interactable only while adjusting with a fitting inside the limits.")]
    public Button saveButton;
    [Tooltip("Cancel: interactable only while adjusting.")]
    public Button cancelButton;

    private GloveBehaviour _glove;
    private bool _saveRejected;
    private bool _visible = true;

    public bool IsVisible() { return _visible; }

    public void _OnPageShown()
    {
        _visible = true;
        Refresh();
    }

    public void _OnPageHidden()
    {
        _visible = false;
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

    // Shows or hides the catch volume to the glove's owner (local display only; catching is unchanged).
#if VVBC_PROFILING
    public void ToggleCatchVolume()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_ToggleCatchVolume();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_ToggleCatchVolume()
#else
    public void ToggleCatchVolume()
#endif
    {
        if (!Bind()) return;
        _glove.SetCatchVolumeVisible(!_glove.showCatchVolume);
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
    public void ToggleThrowHand()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_ToggleThrowHand();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_ToggleThrowHand()
#else
    public void ToggleThrowHand()
#endif
    {
        if (!BeginIfNeeded()) return;
        _glove.SetDraftThrowHand(_glove.DraftThrowHand() == GloveBehaviour.HandLeft
            ? GloveBehaviour.HandRight : GloveBehaviour.HandLeft);
        Refresh();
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
        if (!BeginIfNeeded()) return;
        _glove.StepDraftScale(-1);
        Refresh();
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
        if (!BeginIfNeeded()) return;
        _glove.StepDraftScale(1);
        Refresh();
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
        if (!Bind()) return;
        _saveRejected = _glove.IsCalibrating() && !_glove._ConfirmCalibration();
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
        Refresh();
    }

    private bool BeginIfNeeded()
    {
        if (!Bind()) return false;
        _saveRejected = false;
        return _glove.IsCalibrating() || _glove._BeginCalibration();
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

    private static string ReasonName(int reason)
    {
        switch (reason)
        {
            case GloveBehaviour.AutoReasonDefense: return "Defense";
            case GloveBehaviour.AutoReasonOffense: return "Offense";
            case GloveBehaviour.AutoReasonDesignatedHitter: return "DH";
            case GloveBehaviour.AutoReasonNotRegistered: return "Not registered";
        }
        return "-";
    }

    private void Refresh()
    {
        if (!_visible) return;
        if (statusText == null && equipLabel == null && catchVolumeLabel == null && statusTmp == null) return;
        if (_glove == null && !Bind())
        {
            if (statusText != null) statusText.text = "Glove not available";
            if (statusTmp != null) statusTmp.text = "Glove not available: it appears once your player objects are ready.";
            SetInteractable(equipButton, false);
            SetInteractable(saveButton, false);
            SetInteractable(cancelButton, false);
            return;
        }
        bool calibrating = _glove.IsCalibrating();
        bool automatic = _glove.IsAutomaticEquipment();
        string equip = automatic ? "Automatic" : _glove.equipped ? "Unequip" : "Equip";
        string catchVolume = _glove.showCatchVolume ? "Catch area: On" : "Catch area: Off";
        if (equipLabel != null) equipLabel.text = equip;
        if (catchVolumeLabel != null) catchVolumeLabel.text = catchVolume;
        if (equipTmp != null) equipTmp.text = equip;
        if (catchVolumeTmp != null) catchVolumeTmp.text = catchVolume;
        SetInteractable(equipButton, !automatic && !calibrating);
        SetInteractable(saveButton, calibrating && _glove.DraftValid());
        SetInteractable(cancelButton, calibrating);
        int hand = calibrating ? _glove.DraftThrowHand() : _glove.throwHand;
        if (handTmp != null) handTmp.text = hand == GloveBehaviour.HandLeft ? "Throwing hand: Left" : "Throwing hand: Right";
        if (statusText == null && statusTmp == null) return;
        float scale = calibrating ? _glove.DraftScale() : _glove.gloveScale;
        float distance = calibrating ? _glove.DraftOffsetDistance() : _glove.offsetPosition.magnitude;
        string text = (_glove.equipped ? "Glove: Equipped" : "Glove: Not equipped") +
            "\nEquipment: " + (automatic ? "Automatic (" + ReasonName(_glove.AutomaticReason()) + ")" : "Manual") +
            "\nThrowing hand: " + (hand == GloveBehaviour.HandLeft ? "Left (glove on right)" : "Right (glove on left)") +
            "\nScale: " + scale.ToString("F2") +
            "\nOffset: " + distance.ToString("F2") + " m (max " + _glove.maxOffsetDistance.ToString("F2") + ")";
        if (calibrating)
        {
            text += _glove.IsHandleHeld()
                ? "\n\nAdjusting: release the glove where it fits."
                : "\n\nAdjusting: grab the glove with your throwing hand, then Save.";
            if (!_glove.DraftValid()) text += "\nOutside the limits; Save is disabled.";
        }
        if (_saveRejected) text += "\nNot saved: the fitting is outside the limits.";
        if (_glove.HoldsBall()) text += "\nRelease the ball to change the glove.";
        if (_glove.IsAutomaticPending()) text += "\n" + (_glove.AutomaticEquip() ? "Equipping" : "Unequipping") + " once the ball is released or adjusting ends.";
        if (automatic && !_glove.IsCalibrationAllowed()) text += "\nAdjusting: only for a fielder while the ball is dead.";
        if (statusText != null) statusText.text = text;
        if (statusTmp != null) statusTmp.text = text;
    }

    private static void SetInteractable(Button button, bool on)
    {
        if (button != null && button.interactable != on) button.interactable = on;
    }
}
