using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

// The Knock tab of the main menu's Practice category (docs/development/menu.md,
// docs/development/automatic-knock.md): START / STOP, presets, the minimum and maximum of the five
// shot parameters, timing and the last shot. It never writes the knock's synced fields; it calls
// the knock's request methods, so every change applies from the next shot. Slider edits are a
// local draft committed commitDelaySeconds after the last one (a parameter's minimum and maximum
// in one request). Selection, drafts and countdowns are local.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class AutomaticKnockPanelBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "AutomaticKnockPanelBehaviour", "none" };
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
    public const int ActStart = 1;
    public const int ActStop = 2;
    public const int ActPosition = 3;
    public const int ActType = 4;

    [Header("Knock")]
    public AutomaticKnockBehaviour knock;
    public KnockPresetTableBehaviour presets;

    [Header("Sliders")]
    [Tooltip("Slider step per setting (KnockMath order: five minimums, five maximums, four timings).")]
    public float[] steps = { 1f, 1f, 1f, 50f, 5f, 1f, 1f, 1f, 50f, 5f, 0.5f, 0.5f, 1f, 5f };
    [Tooltip("Seconds after the last slider edit before the draft is sent.")]
    public float commitDelaySeconds = 0.5f;
    [Tooltip("Seconds between countdown refreshes while a countdown is shown.")]
    public float tickSeconds = 0.2f;

    [Header("Display (wired by the builder)")]
    public TextMeshProUGUI statusText;
    public TextMeshProUGUI ownerText;
    public TextMeshProUGUI presetText;
    public TextMeshProUGUI shotText;
    [Tooltip("One per setting (KnockMath order, 14).")]
    public Slider[] sliders;
    [Tooltip("One per setting (KnockMath order, 14).")]
    public TextMeshProUGUI[] valueTexts;
    [Tooltip("Position buttons P, C, 1B, 2B, 3B, SS, LF, CF, RF.")]
    public Image[] positionImages;
    [Tooltip("Type buttons Fly, Liner, Grounder.")]
    public Image[] typeImages;
    public Button startButton;
    public Button stopButton;
    public Image startImage;
    public Image stopImage;
    public Color normalColor = new Color(0.16f, 0.22f, 0.28f, 1f);
    public Color selectedColor = new Color(0.12f, 0.55f, 0.85f, 1f);
    public Color startColor = new Color(0.10f, 0.55f, 0.30f, 1f);
    public Color stopColor = new Color(0.70f, 0.20f, 0.20f, 1f);

    private bool _watching;
    private bool _pageShown = true;
    private int _position = -1;
    private int _type = KnockPresetTableBehaviour.Fly;
    private bool _ticking;
    private string _shownStatus = "";
    private readonly float[] _presetValues = new float[10];
    // The values the sliders show, and which of them wait to be sent.
    private readonly float[] _draft = new float[KnockMath.SettingCount];
    private readonly bool[] _edited = new bool[KnockMath.SettingCount];
    private bool _applying, _commitScheduled;
    private float _lastEditTime;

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
        Watch();
        int preset = knock != null ? knock.PresetId() : -1;
        if (preset >= 0)
        {
            _position = KnockMath.PresetPosition(preset);
            _type = KnockMath.PresetType(preset);
        }
        Refresh();
    }

    private void Watch()
    {
        if (_watching || knock == null) return;
        _watching = true;
        knock.RegisterStateListener((UdonBehaviour)(Component)this);
    }

    // ---- Menu page (UnifiedMenuNavigationBehaviour) ----

    public void _OnPageShown()
    {
        _pageShown = true;
        Watch();
        Refresh();
    }

    public void _OnPageHidden()
    {
        _pageShown = false;
    }

#if VVBC_PROFILING
    public void _OnKnockStateChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnKnockStateChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnKnockStateChanged()
#else
    public void _OnKnockStateChanged()
#endif
    {
        if (_pageShown) Refresh();
    }

    // ---- Controls ----

#if VVBC_PROFILING
    public void _Start() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Start(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Start() { Press(ActStart, 0); }
#else
    public void _Start() { Press(ActStart, 0); }
#endif
#if VVBC_PROFILING
    public void _Stop() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Stop(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Stop() { Press(ActStop, 0); }
#else
    public void _Stop() { Press(ActStop, 0); }
#endif
    public void _Position0() { Press(ActPosition, 0); }
    public void _Position1() { Press(ActPosition, 1); }
    public void _Position2() { Press(ActPosition, 2); }
    public void _Position3() { Press(ActPosition, 3); }
    public void _Position4() { Press(ActPosition, 4); }
    public void _Position5() { Press(ActPosition, 5); }
    public void _Position6() { Press(ActPosition, 6); }
    public void _Position7() { Press(ActPosition, 7); }
    public void _Position8() { Press(ActPosition, 8); }
#if VVBC_PROFILING
    public void _Fly() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Fly(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Fly() { Press(ActType, KnockPresetTableBehaviour.Fly); }
#else
    public void _Fly() { Press(ActType, KnockPresetTableBehaviour.Fly); }
#endif
#if VVBC_PROFILING
    public void _Liner() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Liner(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Liner() { Press(ActType, KnockPresetTableBehaviour.Liner); }
#else
    public void _Liner() { Press(ActType, KnockPresetTableBehaviour.Liner); }
#endif
#if VVBC_PROFILING
    public void _Grounder() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Grounder(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Grounder() { Press(ActType, KnockPresetTableBehaviour.Grounder); }
#else
    public void _Grounder() { Press(ActType, KnockPresetTableBehaviour.Grounder); }
#endif

    public void Press(int action, int index)
    {
        AutomaticKnockBehaviour k = knock;
        switch (action)
        {
            // The knock's Owner refuses a START the field does not allow; asking here saves the send.
            case ActStart: if (k != null && k.FieldAllowsStart()) k.RequestRunning(true); break;
            case ActStop: if (k != null) k.RequestRunning(false); break;
            case ActPosition: SelectPreset(k, index, _type); break;
            case ActType: SelectPreset(k, _position, index); break;
        }
        Watch();
        Refresh();
    }

    // Choosing a position or a type loads the preset of the pair; it never launches anything. A
    // slider draft not sent yet is dropped: the preset replaces it.
    private void SelectPreset(AutomaticKnockBehaviour k, int position, int type)
    {
        if (type >= 0 && type < KnockPresetTableBehaviour.TypeCount) _type = type;
        if (position >= 0 && position < KnockPresetTableBehaviour.PositionCount) _position = position;
        int preset = KnockMath.PresetIndex(_position, _type);
        if (k == null || presets == null || preset < 0 || !presets.Read(preset, _presetValues)) return;
        ClearDraft();
        k.RequestPreset(preset, _presetValues);
    }

    // Any slider moved (drag, click or keyboard): the one whose value left its draft is the edit.
#if VVBC_PROFILING
    public void _SliderChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_SliderChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_SliderChanged()
#else
    public void _SliderChanged()
#endif
    {
        if (_applying || sliders == null || knock == null) return;
        int n = Mathf.Min(sliders.Length, KnockMath.SettingCount);
        for (int i = 0; i < n; i++)
        {
            Slider slider = sliders[i];
            if (slider == null || slider.value == _draft[i]) continue;
            EditDraft(i, slider.value);
        }
        RefreshValues();
        _lastEditTime = Time.time;
        if (_commitScheduled) return;
        _commitScheduled = true;
        SendCustomEventDelayedSeconds(nameof(_Commit), Mathf.Max(0.05f, commitDelaySeconds));
    }

    // One draft value, on its step and inside its range. A minimum moved past its maximum pushes
    // the maximum along (and the other way round); the spin roll range may pass through 180.
    public void EditDraft(int index, float value)
    {
        if (index < 0 || index >= KnockMath.SettingCount) return;
        float v = Quantize(index, value);
        _draft[index] = v;
        _edited[index] = true;
        ShowSlider(index, v);
        if (index >= KnockMath.ParameterCount * 2) return;
        int parameter = index % KnockMath.ParameterCount;
        if (KnockMath.Wraps(parameter)) return;
        int min = KnockMath.MinIndex(parameter), max = KnockMath.MaxIndex(parameter);
        int other = index == min ? max : min;
        bool crossed = index == min ? v > _draft[max] : v < _draft[min];
        if (!crossed) return;
        _draft[other] = v;
        _edited[other] = true;
        ShowSlider(other, v);
    }

    // The value on the setting's step, limited to its range.
    public float Quantize(int index, float value)
    {
        float step = steps != null && index < steps.Length ? steps[index] : 0f;
        float v = value;
        if (step > 0f) v = Mathf.Round(v / step) * step;
        return knock != null ? knock.LimitSetting(index, v) : v;
    }

#if VVBC_PROFILING
    public void _Commit()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_Commit();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_Commit()
#else
    public void _Commit()
#endif
    {
        if (!_commitScheduled) return;
        float remaining = Mathf.Max(0.05f, commitDelaySeconds) - (Time.time - _lastEditTime);
        if (remaining > 0.01f)
        {
            SendCustomEventDelayedSeconds(nameof(_Commit), remaining);
            return;
        }
        _commitScheduled = false;
        if (knock == null) return;
        for (int p = 0; p < KnockMath.ParameterCount; p++)
        {
            int min = KnockMath.MinIndex(p), max = KnockMath.MaxIndex(p);
            if (!_edited[min] && !_edited[max]) continue;
            knock.RequestRange(p, _draft[min], _draft[max]);
        }
        for (int i = KnockMath.ParameterCount * 2; i < KnockMath.SettingCount; i++)
            if (_edited[i]) knock.RequestSetting(i, _draft[i]);
        ClearDraft();
        Refresh();
    }

    private void ClearDraft()
    {
        _commitScheduled = false;
        for (int i = 0; i < KnockMath.SettingCount; i++) _edited[i] = false;
    }

    // ---- Display ----

    private void Refresh()
    {
        AutomaticKnockBehaviour k = knock;
        if (ownerText != null) ownerText.text = OwnerLabel(k);
        if (k != null)
        {
            // The sliders follow the knock unless a draft is waiting or still on its way.
            if (!_commitScheduled && !k.HasPendingEdits())
                for (int i = 0; i < KnockMath.SettingCount; i++)
                {
                    _draft[i] = k.Setting(i);
                    ShowSlider(i, _draft[i]);
                }
            int preset = k.PresetId();
            if (presetText != null)
                presetText.text = preset < 0 ? "PRESET: CUSTOM"
                    : "PRESET: " + KnockMath.PositionName(KnockMath.PresetPosition(preset)) + " " +
                      KnockMath.TypeName(KnockMath.PresetType(preset)) + (k.PresetModified() ? " (EDITED)" : "");
            if (shotText != null) shotText.text = ShotLabel(k);
        }
        RefreshValues();
        Highlight(positionImages, _position);
        Highlight(typeImages, _type);
        bool running = k != null && k.IsRunning();
        if (startImage != null) startImage.color = running ? startColor : normalColor;
        if (stopImage != null) stopImage.color = running ? normalColor : stopColor;
        if (startButton != null) startButton.interactable = k != null && !running && k.FieldAllowsStart();
        if (stopButton != null) stopButton.interactable = running;
        RefreshStatus();
    }

    private void RefreshValues()
    {
        if (valueTexts == null) return;
        for (int i = 0; i < valueTexts.Length && i < KnockMath.SettingCount; i++)
            if (valueTexts[i] != null) valueTexts[i].text = FormatSetting(i, _draft[i]);
    }

    private void ShowSlider(int index, float value)
    {
        if (sliders == null || index >= sliders.Length || sliders[index] == null) return;
        Slider slider = sliders[index];
        if (slider.value == value) return;
        _applying = true;
        slider.SetValueWithoutNotify(value);
        _applying = false;
    }

    private void RefreshStatus()
    {
        AutomaticKnockBehaviour k = knock;
        string status;
        bool timed = false;
        if (k == null) status = "NO KNOCK";
        else if (!k.IsRunning() && k.Phase() == AutomaticKnockBehaviour.PhaseStopped && k.FieldIsMatchMode()) status = "MATCH MODE";
        else if (!k.IsRunning() && k.Phase() == AutomaticKnockBehaviour.PhaseStopped && !k.IsShown()) status = "DISPLAY OFF";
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
        if (timed && !_ticking && _pageShown)
        {
            _ticking = true;
            SendCustomEventDelayedSeconds(nameof(_Tick), Mathf.Max(0.05f, tickSeconds));
        }
    }

    // Countdown refresh: runs only while a timed phase is shown and the page is visible.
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
        _ticking = false;
        if (!_pageShown || !gameObject.activeInHierarchy) return;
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
            case AutomaticKnockBehaviour.PhasePitchInFlight: return "PITCH IN FLIGHT - WAITING";
        }
        return "";
    }

    // A setting as shown beside its slider (minimums and maximums alike).
    public static string FormatSetting(int index, float value)
    {
        if (index >= 0 && index < KnockMath.ParameterCount * 2)
        {
            int parameter = index % KnockMath.ParameterCount;
            if (parameter == KnockMath.Speed) return value.ToString("F0") + " km/h";
            if (parameter == KnockMath.SpinRate) return value.ToString("F0") + " rpm";
            return Signed(value) + " deg";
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

    private string OwnerLabel(AutomaticKnockBehaviour k)
    {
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
}
