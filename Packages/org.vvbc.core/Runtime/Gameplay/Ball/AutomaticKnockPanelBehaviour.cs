using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.Udon;

// The Fielding page of the main menu's Practice category and its details page (docs/development/menu.md,
// docs/development/automatic-knock.md): the position, the kind of ball, the minimum and maximum of
// the five shot parameters, the timing and the last shot. PracticeStartBehaviour starts and stops
// the knock. This page never writes the knock's synced fields; it calls the knock's request
// methods, so every change applies from the next shot. Slider edits are a local draft committed
// commitDelaySeconds after the last one (a parameter's minimum and maximum in one request).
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
    [Tooltip("What the knock is doing, with the seconds to the next ball.")]
    public TextMeshProUGUI statusText;
    [Tooltip("The last ball: speed and launch angle.")]
    public TextMeshProUGUI shotText;
    [Tooltip("Shown while the knock runs: the status and the last ball.")]
    public GameObject runningRoot;
    [Tooltip("The position and the kind of ball the details belong to.")]
    public TextMeshProUGUI titleText;
    [Tooltip("Shown while the values differ from the position's own.")]
    public GameObject changedMark;
    public Button resetButton;
    [Tooltip("One per setting (KnockMath order, 14).")]
    public Slider[] sliders;
    [Tooltip("One per setting (KnockMath order, 14).")]
    public TextMeshProUGUI[] valueTexts;
    [Tooltip("Position buttons P, C, 1B, 2B, 3B, SS, LF, CF, RF.")]
    public Image[] positionImages;
    [Tooltip("Type buttons Fly, Liner, Grounder.")]
    public Image[] typeImages;
    public Color normalColor = new Color(0.110f, 0.133f, 0.165f, 1f);
    public Color selectedColor = new Color(0.090f, 0.388f, 0.435f, 1f);
    [Tooltip("The kind of ball that is not chosen.")]
    public Color trackColor = new Color(0.086f, 0.102f, 0.129f, 1f);
    public Color statusColor = new Color(0.663f, 0.718f, 0.749f, 1f);
    [Tooltip("The status while the ball is held: the player has to let go of it.")]
    public Color heldColor = new Color(1f, 0.827f, 0.427f, 1f);

    // The chosen position (-1 until one is) and kind of ball.
    [HideInInspector] public int position = -1;
    [HideInInspector] public int type = KnockPresetTableBehaviour.Grounder;

    private bool _watching;
    private bool _pageShown = true;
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
    public void _OnTextsChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnTextsChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnTextsChanged()
#else
    public void _OnTextsChanged()
#endif
    {
        _shownStatus = "";
        Refresh();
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
            case ActPosition: SelectPreset(k, index, type); break;
            case ActType: SelectPreset(k, position < 0 ? KnockPresetTableBehaviour.Short : position, index); break;
        }
        Watch();
        Refresh();
    }

    // Before a start: grounders to the shortstop when nothing was ever chosen.
#if VVBC_PROFILING
    public void _EnsurePreset()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_EnsurePreset();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_EnsurePreset()
#else
    public void _EnsurePreset()
#endif
    {
        if (position < 0) Press(ActPosition, KnockPresetTableBehaviour.Short);
    }

    // The values of the position and the kind of ball, as they come with them.
#if VVBC_PROFILING
    public void _ResetValues() { double vvbcStart = VvbcBegin(false); VvbcBodyU_ResetValues(); VvbcEnd(vvbcStart); } private void VvbcBodyU_ResetValues() { Press(ActPosition, position < 0 ? KnockPresetTableBehaviour.Short : position); }
#else
    public void _ResetValues() { Press(ActPosition, position < 0 ? KnockPresetTableBehaviour.Short : position); }
#endif

    // Choosing a position or a type loads the preset of the pair; it never launches anything. A
    // slider draft not sent yet is dropped: the preset replaces it.
    private void SelectPreset(AutomaticKnockBehaviour k, int nextPosition, int nextType)
    {
        if (nextType >= 0 && nextType < KnockPresetTableBehaviour.TypeCount) type = nextType;
        if (nextPosition >= 0 && nextPosition < KnockPresetTableBehaviour.PositionCount) position = nextPosition;
        int preset = KnockMath.PresetIndex(position, type);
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
        if (!_pageShown) return;
        AutomaticKnockBehaviour k = knock;
        bool changed = false;
        if (k != null)
        {
            // The page follows the knock unless a draft is waiting or still on its way.
            int preset = k.PresetId();
            if (!_commitScheduled && !k.HasPendingEdits())
            {
                if (preset >= 0)
                {
                    position = KnockMath.PresetPosition(preset);
                    type = KnockMath.PresetType(preset);
                }
                for (int i = 0; i < KnockMath.SettingCount; i++)
                {
                    _draft[i] = k.Setting(i);
                    ShowSlider(i, _draft[i]);
                }
            }
            changed = preset < 0 || k.PresetModified() || _commitScheduled;
            if (shotText != null) shotText.text = ShotLabel(k);
        }
        RefreshValues();
        if (titleText != null) titleText.text = (position < 0 ? "" : KnockMath.PositionName(position) + "  ") + texts[TextBall + type];
        if (changedMark != null) changedMark.SetActive(changed && position >= 0);
        if (resetButton != null) resetButton.interactable = changed && position >= 0;
        Highlight(positionImages, position, normalColor);
        Highlight(typeImages, type, trackColor);
        if (runningRoot != null) runningRoot.SetActive(k != null && k.IsRunning());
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
        if (k == null || !_pageShown) return;
        int phase = k.Phase();
        bool timed = phase == AutomaticKnockBehaviour.PhaseHolding || phase == AutomaticKnockBehaviour.PhaseCaught ||
            phase == AutomaticKnockBehaviour.PhaseBounced;
        string status = timed ? k.PhaseRemaining().ToString("F1") + " s" : PhaseLabel(phase);
        if (status != _shownStatus)
        {
            _shownStatus = status;
            if (statusText != null)
            {
                statusText.text = status;
                statusText.color = phase == AutomaticKnockBehaviour.PhaseBallHeld ? heldColor : statusColor;
            }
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

    public string PhaseLabel(int phase)
    {
        if (phase == AutomaticKnockBehaviour.PhaseSyncing) return texts[TextSyncing];
        if (phase == AutomaticKnockBehaviour.PhasePreparing) return texts[TextPreparing];
        if (phase == AutomaticKnockBehaviour.PhaseInFlight) return texts[TextInPlay];
        if (phase == AutomaticKnockBehaviour.PhaseBallHeld) return texts[TextHeld];
        if (phase == AutomaticKnockBehaviour.PhasePitchInFlight) return texts[TextPitch];
        return texts[TextStopped];
    }

    // A setting as shown beside its slider (minimums and maximums alike).
    public static string FormatSetting(int index, float value)
    {
        if (index >= 0 && index < KnockMath.ParameterCount * 2)
        {
            int parameter = index % KnockMath.ParameterCount;
            if (parameter == KnockMath.Speed) return value.ToString("F0") + " km/h";
            if (parameter == KnockMath.SpinRate) return value.ToString("F0") + " rpm";
            return Signed(value) + "\u00b0";
        }
        return value.ToString("F1") + " s";
    }

    private static string Signed(float value)
    {
        string text = Mathf.Abs(value).ToString("F0");
        return value > 0.5f ? "+" + text : value < -0.5f ? "\u2212" + text : text;
    }

    private string ShotLabel(AutomaticKnockBehaviour k)
    {
        if (k.ShotId() <= 0) return "\u2014";
        return FormatSetting(KnockMath.Speed, k.ShotParameter(KnockMath.Speed)) + "  \u30fb  " +
            FormatSetting(KnockMath.LaunchAngle, k.ShotParameter(KnockMath.LaunchAngle));
    }

    private void Highlight(Image[] images, int selected, Color idle)
    {
        if (images == null) return;
        for (int i = 0; i < images.Length; i++)
            if (images[i] != null) images[i].color = i == selected ? selectedColor : idle;
    }
}
