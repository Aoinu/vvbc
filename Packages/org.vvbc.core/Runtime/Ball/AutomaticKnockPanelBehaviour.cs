using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

// The automatic knock panel (AutomaticKnockPanel.prefab, docs/development/automatic-knock.md):
// presets, the five parameters with their random widths, timing, START / STOP and Shared /
// Local. It never writes the knock's synced fields; it calls the knock's request methods, so
// every change applies from the next shot. Selection, countdowns and the confirmation are local.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class AutomaticKnockPanelBehaviour : TsukimiBehaviour
{
    public const int ActStart = 1;
    public const int ActStop = 2;
    public const int ActPosition = 3;
    public const int ActType = 4;
    // index = setting * 4 + step (0: -big, 1: -small, 2: +small, 3: +big).
    public const int ActStep = 5;
    public const int ActLocal = 6;
    public const int ActShared = 7;
    public const int ActConfirmShared = 8;
    public const int ActCancelShared = 9;
    public const int ActJoin = 10;
    public const int ActEnd = 11;

    [Header("Knock")]
    [Tooltip("The knock set (Shared / Local). When empty, knock is used directly in Shared Mode only.")]
    public AutomaticKnockSetBehaviour knockSet;
    public AutomaticKnockBehaviour knock;
    public KnockPresetTableBehaviour presets;

    [Header("Steps per setting (KnockMath order)")]
    public float[] smallSteps = { 1f, 1f, 1f, 50f, 5f, 1f, 1f, 1f, 50f, 5f, 0.5f, 0.5f, 1f, 5f };
    public float[] bigSteps = { 5f, 5f, 5f, 250f, 30f, 5f, 5f, 5f, 250f, 30f, 1f, 1f, 5f, 10f };
    [Tooltip("Seconds between countdown refreshes while a countdown is shown.")]
    public float tickSeconds = 0.2f;

    [Header("Display (wired by the builder)")]
    public TextMeshProUGUI statusText;
    public TextMeshProUGUI ownerText;
    public TextMeshProUGUI presetText;
    public TextMeshProUGUI shotText;
    public TextMeshProUGUI modeText;
    [Tooltip("One per setting (KnockMath order, 14).")]
    public TextMeshProUGUI[] valueTexts;
    [Tooltip("Position buttons P, C, 1B, 2B, 3B, SS, LF, CF, RF.")]
    public Image[] positionImages;
    [Tooltip("Type buttons Fly, Liner, Grounder.")]
    public Image[] typeImages;
    public Image startImage;
    public Image stopImage;
    public GameObject localButton;
    public GameObject sharedButton;
    public GameObject joinButton;
    public GameObject endButton;
    public GameObject confirmShared;
    [Tooltip("Shown over the controls while Local Mode has no practice of this player.")]
    public GameObject localOverlay;
    public Color normalColor = new Color(0.16f, 0.22f, 0.28f, 1f);
    public Color selectedColor = new Color(0.12f, 0.55f, 0.85f, 1f);
    public Color startColor = new Color(0.10f, 0.55f, 0.30f, 1f);
    public Color stopColor = new Color(0.70f, 0.20f, 0.20f, 1f);

    private AutomaticKnockBehaviour _watched;
    private int _position = -1;
    private int _type = KnockPresetTableBehaviour.Fly;
    private bool _ticking;
    private string _shownStatus = "";
    private readonly float[] _presetValues = new float[10];

    private void Start()
    {
        Rewatch();
        int preset = _watched != null ? _watched.PresetId() : -1;
        if (preset >= 0)
        {
            _position = KnockMath.PresetPosition(preset);
            _type = KnockMath.PresetType(preset);
        }
        Refresh();
    }

    private AutomaticKnockBehaviour Active()
    {
        return knockSet != null ? knockSet.ActiveKnock() : knock;
    }

    private bool LocalMode() { return knockSet != null && knockSet.IsLocalMode(); }

    // Follows the knock the panel edits (shared, or this client's LocalRig).
    private void Rewatch()
    {
        AutomaticKnockBehaviour active = Active();
        if (active == _watched) return;
        UdonBehaviour self = (UdonBehaviour)(Component)this;
        if (_watched != null) _watched.UnregisterStateListener(self);
        _watched = active;
        if (_watched != null) _watched.RegisterStateListener(self);
    }

    public void _OnLaneChanged()
    {
        Rewatch();
        if (!LocalMode() && confirmShared != null) confirmShared.SetActive(false);
        Refresh();
    }

    public void _OnKnockStateChanged()
    {
        Refresh();
    }

    // ---- Controls ----

    public void Press(int action, int index)
    {
        AutomaticKnockBehaviour k = Active();
        switch (action)
        {
            case ActStart: if (k != null) k.RequestRunning(true); break;
            case ActStop: if (k != null) k.RequestRunning(false); break;
            case ActPosition: SelectPreset(k, index, _type); break;
            case ActType: SelectPreset(k, _position, index); break;
            case ActStep: Step(k, index / 4, index % 4); break;
            case ActLocal: if (knockSet != null) knockSet.RequestLocalMode(); break;
            case ActShared: if (confirmShared != null) confirmShared.SetActive(true); else if (knockSet != null) knockSet.RequestSharedMode(); break;
            case ActConfirmShared:
                if (confirmShared != null) confirmShared.SetActive(false);
                if (knockSet != null) knockSet.RequestSharedMode();
                break;
            case ActCancelShared: if (confirmShared != null) confirmShared.SetActive(false); break;
            case ActJoin: if (knockSet != null) knockSet.JoinPractice(); break;
            case ActEnd: if (knockSet != null) knockSet.EndPractice(); break;
        }
        Rewatch();
        Refresh();
    }

    // Choosing a position or a type loads the preset of the pair; it never launches anything.
    private void SelectPreset(AutomaticKnockBehaviour k, int position, int type)
    {
        if (type >= 0 && type < KnockPresetTableBehaviour.TypeCount) _type = type;
        if (position >= 0 && position < KnockPresetTableBehaviour.PositionCount) _position = position;
        int preset = KnockMath.PresetIndex(_position, _type);
        if (k == null || presets == null || preset < 0 || !presets.Read(preset, _presetValues)) return;
        k.RequestPreset(preset, _presetValues);
    }

    // The value one step from what the knock holds now, limited to the setting's range.
    public float SteppedValue(float current, int setting, int step)
    {
        if (setting < 0 || setting >= KnockMath.SettingCount) return current;
        float small = smallSteps != null && setting < smallSteps.Length ? smallSteps[setting] : 1f;
        float big = bigSteps != null && setting < bigSteps.Length ? bigSteps[setting] : small;
        float delta = step == 0 ? -big : step == 1 ? -small : step == 2 ? small : big;
        return current + delta;
    }

    private void Step(AutomaticKnockBehaviour k, int setting, int step)
    {
        if (k == null || setting < 0 || setting >= KnockMath.SettingCount) return;
        k.RequestSetting(setting, k.LimitSetting(setting, SteppedValue(k.Setting(setting), setting, step)));
    }

    // ---- Display ----

    private void Refresh()
    {
        AutomaticKnockBehaviour k = Active();
        bool local = LocalMode();
        bool hasRig = knockSet != null && knockSet.HasLocalRig();
        bool switching = knockSet != null && knockSet.allowModeSwitching;
        SetActive(localButton, switching && !local);
        SetActive(sharedButton, switching && local);
        SetActive(joinButton, local && !hasRig);
        SetActive(endButton, local && hasRig);
        SetActive(localOverlay, local && !hasRig);
        if (modeText != null) modeText.text = !switching ? "" : local ? "LOCAL MODE" : "SHARED MODE";
        if (ownerText != null) ownerText.text = OwnerLabel(k, local);
        if (k != null)
        {
            if (valueTexts != null)
                for (int i = 0; i < valueTexts.Length && i < KnockMath.SettingCount; i++)
                    if (valueTexts[i] != null) valueTexts[i].text = FormatSetting(i, k.Setting(i));
            int preset = k.PresetId();
            if (presetText != null)
                presetText.text = preset < 0 ? "PRESET: CUSTOM"
                    : "PRESET: " + KnockMath.PositionName(KnockMath.PresetPosition(preset)) + " " +
                      KnockMath.TypeName(KnockMath.PresetType(preset)) + (k.PresetModified() ? " (EDITED)" : "");
            if (shotText != null) shotText.text = ShotLabel(k);
        }
        Highlight(positionImages, _position);
        Highlight(typeImages, _type);
        bool running = k != null && k.IsRunning();
        if (startImage != null) startImage.color = running ? startColor : normalColor;
        if (stopImage != null) stopImage.color = running ? normalColor : stopColor;
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        AutomaticKnockBehaviour k = Active();
        string status;
        bool timed = false;
        if (k == null) status = LocalMode() ? "LOCAL MODE - PRESS JOIN PRACTICE" : "NO KNOCK";
        else
        {
            int phase = k.Phase();
            float remaining = k.PhaseRemaining();
            timed = phase == AutomaticKnockBehaviour.PhaseHolding || phase == AutomaticKnockBehaviour.PhaseInFlight ||
                phase == AutomaticKnockBehaviour.PhaseCaught || phase == AutomaticKnockBehaviour.PhaseBounced ||
                phase == AutomaticKnockBehaviour.PhaseBallHeld || phase == AutomaticKnockBehaviour.PhasePreparing;
            status = PhaseLabel(phase, remaining);
            if (k.HasPendingEdits()) status += "  (SAVING...)";
        }
        if (status != _shownStatus)
        {
            _shownStatus = status;
            if (statusText != null) statusText.text = status;
        }
        if (timed && !_ticking)
        {
            _ticking = true;
            SendCustomEventDelayedSeconds(nameof(_Tick), Mathf.Max(0.05f, tickSeconds));
        }
    }

    // Countdown refresh: runs only while a timed phase is shown and the panel is visible.
    public void _Tick()
    {
        _ticking = false;
        if (!gameObject.activeInHierarchy) return;
        RefreshStatus();
    }

    public static string PhaseLabel(int phase, float remaining)
    {
        string seconds = remaining.ToString("F1") + " s";
        switch (phase)
        {
            case AutomaticKnockBehaviour.PhaseStopped: return "STOPPED";
            case AutomaticKnockBehaviour.PhaseSyncing: return "SYNCING...";
            case AutomaticKnockBehaviour.PhasePreparing: return "PREPARING";
            case AutomaticKnockBehaviour.PhaseHolding: return "READY - LAUNCH IN " + seconds;
            case AutomaticKnockBehaviour.PhaseInFlight: return "IN PLAY - RESET IN " + seconds;
            case AutomaticKnockBehaviour.PhaseCaught: return "CAUGHT - RESET IN " + seconds;
            case AutomaticKnockBehaviour.PhaseBounced: return "BOUNCED - RESET IN " + seconds;
            case AutomaticKnockBehaviour.PhaseBallHeld: return "BALL HELD - RELEASE IT TO CONTINUE";
            case AutomaticKnockBehaviour.PhaseSuspended: return "LOCAL MODE";
        }
        return "";
    }

    public static string FormatSetting(int index, float value)
    {
        switch (index)
        {
            case 0: return value.ToString("F0") + " km/h";
            case 1: return Signed(value) + " deg";
            case 2: return Signed(value) + " deg";
            case 3: return value.ToString("F0") + " rpm";
            case 4: return Signed(value) + " deg";
            case 5: return "+/- " + value.ToString("F0") + " km/h";
            case 6: return "+/- " + value.ToString("F0") + " deg";
            case 7: return "+/- " + value.ToString("F0") + " deg";
            case 8: return "+/- " + value.ToString("F0") + " rpm";
            case 9: return "+/- " + value.ToString("F0") + " deg";
        }
        return value.ToString("F1") + " s";
    }

    private static string Signed(float value)
    {
        string text = value.ToString("F0");
        return value > 0.5f ? "+" + text : text;
    }

    private string ShotLabel(AutomaticKnockBehaviour k)
    {
        if (k.ShotId() <= 0) return "LAST SHOT: -";
        return "LAST SHOT #" + k.ShotId() + "   " + k.ShotParameter(0).ToString("F0") + " km/h   " +
            Signed(k.ShotParameter(1)) + " deg   DIR " + Signed(k.ShotParameter(2)) + "   " +
            k.ShotParameter(3).ToString("F0") + " rpm   ROLL " + Signed(k.ShotParameter(4));
    }

    private string OwnerLabel(AutomaticKnockBehaviour k, bool local)
    {
        if (local) return "OWNER: LOCAL";
        if (k == null) return "";
        VRCPlayerApi owner = Networking.GetOwner(k.gameObject);
        if (!Utilities.IsValid(owner)) return "OWNER: CONNECTING...";
        return "OWNER: " + owner.displayName;
    }

    private void Highlight(Image[] images, int selected)
    {
        if (images == null) return;
        for (int i = 0; i < images.Length; i++)
            if (images[i] != null) images[i].color = i == selected ? selectedColor : normalColor;
    }

    private void SetActive(GameObject target, bool active)
    {
        if (target != null && target.activeSelf != active) target.SetActive(active);
    }
}
