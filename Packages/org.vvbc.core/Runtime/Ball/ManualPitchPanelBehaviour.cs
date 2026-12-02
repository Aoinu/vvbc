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
// statusListener). The page also carries the mound's public timing cap (its
// ManualPitchControlSettingsBehaviour; the value and its sync are unchanged). While the page is
// hidden nothing is drawn; the mound itself never depends on the panel.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class ManualPitchPanelBehaviour : TsukimiBehaviour
{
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
    [Tooltip("The selected mound's timing cap (sends _CapChanged).")]
    public Slider capSlider;
    public TextMeshProUGUI capText;

    private int _selected = -1;
    private bool _visible = true;

    private void Start()
    {
        if (mounds.Length > 0 && pitcher == null) Select(PreferredMound());
        Refresh();
    }

    public int SelectedMound() { return _selected; }
    public bool IsVisible() { return _visible; }

    public void OnManualPitchChanged()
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
    public void _OnMenuClick()
    {
        if (pitcher != null) pitcher.CancelTriggerPress();
    }

    public void _NextMound() { if (Clicked()) Step(1); }
    public void _PrevMound() { if (Clicked()) Step(-1); }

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

    // The page follows this mound: it becomes the mound's listener (and its timing cap's).
    public void Select(int index)
    {
        if (index < 0 || index >= mounds.Length || mounds[index] == null) return;
        _selected = index;
        pitcher = mounds[index];
        UdonBehaviour self = (UdonBehaviour)(Component)this;
        pitcher.statusListener = self;
        if (pitcher.controlSettings != null) pitcher.controlSettings.changeListener = self;
    }

    // Timing cap slider (On Value Changed): published by the mound's own settings object.
    public void _CapChanged()
    {
        if (capSlider == null || pitcher == null || pitcher.controlSettings == null) return;
        pitcher.controlSettings.Submit(capSlider.value);
    }

    // ---- Buttons ----

    // Every click first cancels the trigger press that made it, so clicking a button never
    // records a calibration and undoes a course-lock toggle made by that press.
    public void StartCalibration() { if (Clicked()) pitcher.BeginCalibration(); }
    public void CancelCalibration() { if (Clicked()) pitcher.CancelCalibration(); }
    public void RecallBall() { if (Clicked()) pitcher.RecallBall(); }
    // Records the throwing hand's twist as the selected type's ideal after a short countdown.
    public void RecordPose() { if (Clicked()) pitcher.RecordIdealTwist(); }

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
        ManualPitchControlSettingsBehaviour settings = pitcher.controlSettings;
        if (capSlider != null)
        {
            capSlider.interactable = settings != null;
            if (settings != null) capSlider.SetValueWithoutNotify(settings.timingCap);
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
