using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

// Local UI of the batting pitcher: the menu's Batting page and a local lane's panel
// (docs/development/batting-pitcher.md). The pitch chosen in the list is edited in place: its type
// and courses beside the list, its movement on the details page. A press is sent at once, a slider
// once it has settled; until the machine confirms it the page shows what was asked for. The
// choice, the drafts and the countdowns are local and never synced.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class PitchSettingsBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "PitchSettingsBehaviour", "none" };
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
    public BattingPitcherBehaviour pitcher;
    [Tooltip("Optional shared lane (HomePlateSet). START / STOP then go through the lane.")]
    public HomePlateSetBehaviour lane;
    [Tooltip("Optional LocalLane. START / STOP then go through the lane.")]
    public LocalLaneBehaviour localLane;

    [Header("State")]
    [Tooltip("Optional: START / STOP of a panel that has its own button.")]
    public TextMeshProUGUI startStopText;
    public Image startStopImage;
    [Tooltip("What the machine is doing, with the seconds left.")]
    public TextMeshProUGUI phaseText;
    [Tooltip("The phase is shown only while the machine runs (the menu shows something else there).")]
    public bool phaseOnlyRunning;

    [Header("Controls and the details page")]
    public GameObject controlsPage;
    public GameObject detailsPage;
    [Tooltip("The details in one line: \"2000 rpm ・ In turn ・ 3.0 s\".")]
    public TextMeshProUGUI detailsText;
    public Image randomImage;
    public Image sequenceImage;

    [Header("Playlist")]
    public GameObject emptyHint;
    public GameObject[] rows = new GameObject[0];
    public Image[] rowImages = new Image[0];
    public TextMeshProUGUI[] rowNumberTexts = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] rowTypeTexts = new TextMeshProUGUI[0];
    [Tooltip("Each row's small map of the courses: CourseCount squares per row.")]
    public Image[] rowCourseImages = new Image[0];
    public TextMeshProUGUI[] rowStatusTexts = new TextMeshProUGUI[0];
    [Tooltip("Each row's map with its status: beside the tools on the chosen row.")]
    public RectTransform[] rowMaps = new RectTransform[0];
    public float rowMapX, rowMapChosenX;
    [Tooltip("Up, down and remove of a row: only the chosen row shows them.")]
    public GameObject[] rowTools = new GameObject[0];
    public Button[] rowUpButtons = new Button[0];
    public Button[] rowDownButtons = new Button[0];
    [Tooltip("Adds a pitch; it stands below the last row.")]
    public Button addButton;
    public float rowPitch = 72f;
    [Tooltip("The list's frame, as high as its rows and the add button.")]
    public RectTransform listFrame;
    [Tooltip("Why a change was not made.")]
    public TextMeshProUGUI messageText;

    [Header("Controls")]
    public Slider speedSlider;
    public Slider spinSlider;
    public Slider resetSlider;
    public TextMeshProUGUI speedText;
    public TextMeshProUGUI spinText;
    public TextMeshProUGUI resetText;
    public Image onEventImage;
    public Image onTimerImage;
    [Tooltip("Quiet time after the last edit before the settings are committed, in seconds.")]
    public float commitDelaySeconds = 0.5f;

    [Header("Pitching form")]
    [Tooltip("The buttons of the forms, shown for a pitcher that has some.")]
    public GameObject formChoices;
    [Tooltip("One per form, in the pitcher's order.")]
    public Image[] formImages = new Image[0];
    [Tooltip("Shown in their place for a pitcher without forms (a machine).")]
    public GameObject formNote;

    [Header("The chosen pitch")]
    [Tooltip("One per course (PitchPlaylist: rows high to low, columns batter-left to batter-right).")]
    public Image[] courseImages = new Image[0];
    [Tooltip("One per pitch type (PitchType id order).")]
    public Image[] typeImages = new Image[0];
    [Tooltip("Names the pitch the movement sliders belong to.")]
    public TextMeshProUGUI pitchTitleText;
    [Tooltip("One row per parameter A, B, C. Rows a pitch type does not use are hidden.")]
    public GameObject[] parameterRows = new GameObject[0];
    public Slider[] parameterSliders = new Slider[0];
    public TextMeshProUGUI[] parameterNameTexts = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] parameterLowTexts = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] parameterHighTexts = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] parameterValueTexts = new TextMeshProUGUI[0];
    [Tooltip("Shown instead of the rows for a pitch type without parameters (4-Seam).")]
    public GameObject noParameterHint;

    [Header("Look")]
    [Tooltip("Seconds between countdown refreshes while the page is shown.")]
    public float displayInterval = 0.066f;
    public Color accentColor = new Color(0.169f, 0.671f, 0.761f, 1f);
    public Color idleColor = new Color(0.157f, 0.251f, 0.271f, 1f);
    [Tooltip("A course outside the strike zone, and the side of a pair that is not chosen.")]
    public Color outsideColor = new Color(0.086f, 0.102f, 0.129f, 1f);
    [Tooltip("The rows' small maps: a chosen course, one inside the zone and one outside.")]
    public Color mapColor = new Color(1f, 0.827f, 0.427f, 1f);
    public Color mapZoneColor = new Color(0.42f, 0.46f, 0.50f, 1f);
    public Color mapOutsideColor = new Color(0.27f, 0.31f, 0.35f, 1f);
    public Color startColor = new Color(0.169f, 0.671f, 0.761f, 1f);
    public Color stopColor = new Color(0.639f, 0.204f, 0.204f, 1f);
    public Color rowColor = new Color(0.145f, 0.165f, 0.188f, 1f);
    [Tooltip("The chosen row, type or side of a pair.")]
    public Color chosenColor = new Color(0.090f, 0.388f, 0.435f, 1f);

    private bool pageShown = true;
    private bool applying;
    private bool commitScheduled;
    private float lastEditTime;
    private bool draftTimer;
    // The pitcher's chosen form; -1 for a machine.
    private int shownForm = -1;
    // The chosen pitch: its item id (0 = none, an empty list) and what is shown and edited of it.
    private int chosenId;
    private int chosenIndex;
    private int draftType;
    private int draftMask = PitchPlaylist.CenterMask;
    private readonly float[] draftParameters = { 0.5f, 0.5f, 0.5f };
    // A save on its way, and an edit made while it was.
    private int saveToken;
    private bool saveAgain;
    private bool parametersEdited;
    // The courses each row's map shows (-1 = not drawn yet).
    private readonly int[] shownMasks = { -1, -1, -1, -1, -1, -1, -1, -1, -1, -1 };
    private float nextDisplay;
    private int shownPhase = -1;
    private int shownTenths = -1;
    // True while the shown phase counts down; the others wait for a notification.
    private bool animating;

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
        applying = true;
        if (speedSlider != null) { speedSlider.minValue = BattingPitcherBehaviour.MinSpeedKmh; speedSlider.maxValue = BattingPitcherBehaviour.MaxSpeedKmh; }
        if (spinSlider != null) { spinSlider.minValue = BattingPitcherBehaviour.MinSpinRpm; spinSlider.maxValue = BattingPitcherBehaviour.MaxSpinRpm; }
        if (resetSlider != null) { resetSlider.minValue = BattingPitcherBehaviour.MinResetSeconds; resetSlider.maxValue = BattingPitcherBehaviour.MaxResetSeconds; }
        for (int i = 0; i < parameterSliders.Length; i++)
            if (parameterSliders[i] != null) { parameterSliders[i].minValue = 0f; parameterSliders[i].maxValue = 1f; }
        applying = false;
        if (pitcher != null) pitcher.RegisterSettingsListener((UdonBehaviour)(Component)this);
        _ShowControls();
        _OnPitcherStateChanged();
    }

    // The menu's Batting page has a choice of places: from here on this page edits that place's
    // machine. A change waiting to be sent goes to the machine it was made for.
    public void ShowMachine(BattingPitcherBehaviour machine, HomePlateSetBehaviour set, LocalLaneBehaviour local)
    {
        if (machine == pitcher && set == lane && local == localLane) return;
        UdonBehaviour self = (UdonBehaviour)(Component)this;
        if (pitcher != null)
        {
            if (commitScheduled) SendEdits();
            pitcher.UnregisterSettingsListener(self);
        }
        pitcher = machine;
        lane = set;
        localLane = local;
        chosenId = 0;
        chosenIndex = 0;
        saveToken = 0;
        saveAgain = false;
        ShowMessage("");
        if (pitcher != null) pitcher.RegisterSettingsListener(self);
        _OnPitcherStateChanged();
    }

    public void _OnTextsChanged()
    {
        ShowMessage("");
        shownPhase = -1;
        _OnPitcherStateChanged();
    }

    // The lane's state changed (the field mode, the knock, a LocalLane's state).
    public void _OnLaneChanged()
    {
        if (!pageShown) return;
        shownPhase = -1;
        RefreshHeader();
        RefreshProgress();
    }

    // Synced state, Ownership or the cycle changed. A pending local draft is not overwritten.
#if VVBC_PROFILING
    public void _OnPitcherStateChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnPitcherStateChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnPitcherStateChanged()
#else
    public void _OnPitcherStateChanged()
#endif
    {
        if (pitcher == null) return;
        if (!commitScheduled)
        {
            applying = true;
            if (speedSlider != null) speedSlider.value = pitcher.speedKmh;
            if (spinSlider != null) spinSlider.value = pitcher.spinRpm;
            if (resetSlider != null) resetSlider.value = pitcher.resetSeconds;
            applying = false;
            draftTimer = pitcher.IsResetOnTimer();
        }
        CheckSave();
        if (!pageShown) return;
        RefreshHeader();
        _RefreshForm();
        RefreshControls();
        RefreshPlaylist();
        RefreshPitch();
        shownPhase = -1;
        RefreshProgress();
    }

    // ---- Menu page (UnifiedMenuNavigationBehaviour); a lane's panel is always shown ----

    public void _OnPageShown()
    {
        pageShown = true;
        shownPhase = -1;
        _OnPitcherStateChanged();
    }

    public void _OnPageHidden()
    {
        pageShown = false;
        animating = false;
        ShowMessage("");
        _ShowControls();
    }

    // Countdown only; runs while the page is shown and the phase moves by itself.
    // Stopped, Ball Held and Syncing change only through _OnPitcherStateChanged.
#if VVBC_PROFILING
    private void Update()
    {
        double vvbcStart = VvbcBegin(true);
        VvbcBody_Update();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_Update()
#else
    private void Update()
#endif
    {
        if (pitcher == null || !animating || Time.time < nextDisplay) return;
        nextDisplay = Time.time + Mathf.Max(0.02f, displayInterval);
        RefreshProgress();
    }

    // ---- Header ----

    // A lane page goes through the lane, which keeps its machine state and the pitcher together;
    // a page placed on its own drives its pitcher directly.
#if VVBC_PROFILING
    public void _ToggleRunning()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_ToggleRunning();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_ToggleRunning()
#else
    public void _ToggleRunning()
#endif
    {
        if (pitcher == null) return;
        if (localLane != null) localLane.RequestMachineRunning(!pitcher.IsRunning());
        else if (lane != null) lane.RequestMachineRunning(!pitcher.IsRunning());
        else pitcher.RequestRunning(!pitcher.IsRunning());
    }

    private void RefreshHeader()
    {
        if (pitcher == null) return;
        bool running = pitcher.IsRunning();
        if (startStopText != null) startStopText.text = texts[running ? TextStop : TextStart];
        if (startStopImage != null) startStopImage.color = running ? stopColor : startColor;
    }

    // ---- Next pitch progress ----

    private void RefreshProgress()
    {
        if (pitcher == null) return;
        int phase = pitcher.CyclePhase();
        bool counting = HasCountdown(phase);
        animating = counting;
        int tenths = counting ? Mathf.CeilToInt(pitcher.PhaseRemaining() * 10f) : -2;
        if (phase == shownPhase && tenths == shownTenths) return;
        shownPhase = phase;
        shownTenths = tenths;
        if (phaseText == null) return;
        if (phaseOnlyRunning && !pitcher.IsRunning())
        {
            phaseText.text = "";
            return;
        }
        string title = PhaseTitle(phase);
        phaseText.text = counting ? title + "  " + (tenths / 10f).ToString("F1") + " s" : title;
    }

    private bool HasCountdown(int phase)
    {
        return phase == BattingPitcherBehaviour.PhaseScheduled || phase == BattingPitcherBehaviour.PhaseAwaitingContact ||
            phase == BattingPitcherBehaviour.PhaseResetting;
    }

    private string PhaseTitle(int phase)
    {
        if (phase == BattingPitcherBehaviour.PhaseAwaitingContact) return texts[TextAwaiting];
        if (phase == BattingPitcherBehaviour.PhaseResetting) return texts[TextResetting];
        if (phase == BattingPitcherBehaviour.PhaseBallHeld) return texts[TextHeld];
        if (phase == BattingPitcherBehaviour.PhasePreparing) return texts[TextPreparing];
        if (phase == BattingPitcherBehaviour.PhaseScheduled) return texts[TextScheduled];
        if (phase == BattingPitcherBehaviour.PhaseSyncing) return texts[TextSyncing];
        return texts[lane != null && lane.IsFieldMatchMode() ? TextMatch : TextStopped];
    }

    // ---- The details page in place of the controls, and the order ----

#if VVBC_PROFILING
    public void _SetRandom() { double vvbcStart = VvbcBegin(false); VvbcBodyU_SetRandom(); VvbcEnd(vvbcStart); } private void VvbcBodyU_SetRandom() { if (pitcher != null) pitcher.RequestSequence(false); }
#else
    public void _SetRandom() { if (pitcher != null) pitcher.RequestSequence(false); }
#endif
#if VVBC_PROFILING
    public void _SetSequence() { double vvbcStart = VvbcBegin(false); VvbcBodyU_SetSequence(); VvbcEnd(vvbcStart); } private void VvbcBodyU_SetSequence() { if (pitcher != null) pitcher.RequestSequence(true); }
#else
    public void _SetSequence() { if (pitcher != null) pitcher.RequestSequence(true); }
#endif

#if VVBC_PROFILING
    public void _ShowDetails() { double vvbcStart = VvbcBegin(false); VvbcBodyU_ShowDetails(); VvbcEnd(vvbcStart); } private void VvbcBodyU_ShowDetails() { ShowDetails(true); }
#else
    public void _ShowDetails() { ShowDetails(true); }
#endif
#if VVBC_PROFILING
    public void _ShowControls() { double vvbcStart = VvbcBegin(false); VvbcBodyU_ShowControls(); VvbcEnd(vvbcStart); } private void VvbcBodyU_ShowControls() { ShowDetails(false); }
#else
    public void _ShowControls() { ShowDetails(false); }
#endif

    private void ShowDetails(bool show)
    {
        if (controlsPage != null && controlsPage.activeSelf == show) controlsPage.SetActive(!show);
        if (detailsPage != null && detailsPage.activeSelf != show) detailsPage.SetActive(show);
    }

    // ---- Controls ----

    public void _SpeedChanged() { Edited(); }
    public void _SpinChanged() { Edited(); }
    public void _ResetChanged() { Edited(); }
#if VVBC_PROFILING
    public void _SpeedDown() { double vvbcStart = VvbcBegin(false); VvbcBodyU_SpeedDown(); VvbcEnd(vvbcStart); } private void VvbcBodyU_SpeedDown() { StepSpeed(-1f); }
#else
    public void _SpeedDown() { StepSpeed(-1f); }
#endif
#if VVBC_PROFILING
    public void _SpeedUp() { double vvbcStart = VvbcBegin(false); VvbcBodyU_SpeedUp(); VvbcEnd(vvbcStart); } private void VvbcBodyU_SpeedUp() { StepSpeed(1f); }
#else
    public void _SpeedUp() { StepSpeed(1f); }
#endif

    // One km/h; the slider's own change event sends it.
    private void StepSpeed(float step)
    {
        if (speedSlider != null) speedSlider.value = Mathf.Round(speedSlider.value) + step;
    }

#if VVBC_PROFILING
    public void _SetOnEvent() { double vvbcStart = VvbcBegin(false); VvbcBodyU_SetOnEvent(); VvbcEnd(vvbcStart); } private void VvbcBodyU_SetOnEvent() { draftTimer = false; Edited(); }
#else
    public void _SetOnEvent() { draftTimer = false; Edited(); }
#endif
#if VVBC_PROFILING
    public void _SetOnTimer() { double vvbcStart = VvbcBegin(false); VvbcBodyU_SetOnTimer(); VvbcEnd(vvbcStart); } private void VvbcBodyU_SetOnTimer() { draftTimer = true; Edited(); }
#else
    public void _SetOnTimer() { draftTimer = true; Edited(); }
#endif

    // Slider changes come from drag, click and keyboard alike; the commit waits for the edits to settle.
    private void Edited()
    {
        if (applying) return;
        RefreshControls();
        ScheduleCommit();
    }

    private void ScheduleCommit()
    {
        lastEditTime = Time.time;
        if (commitScheduled) return;
        commitScheduled = true;
        SendCustomEventDelayedSeconds(nameof(_Commit), Mathf.Max(0.05f, commitDelaySeconds));
    }

    // Seconds still to wait so that the commit comes commitDelaySeconds after the last edit.
    private float CommitRemaining(float now)
    {
        return Mathf.Max(0.05f, commitDelaySeconds) - (now - lastEditTime);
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
        if (!commitScheduled) return;
        float remaining = CommitRemaining(Time.time);
        if (remaining > 0.01f)
        {
            SendCustomEventDelayedSeconds(nameof(_Commit), remaining);
            return;
        }
        SendEdits();
    }

    private void SendEdits()
    {
        commitScheduled = false;
        if (parametersEdited)
        {
            parametersEdited = false;
            SavePitch();
        }
        if (pitcher == null) return;
        pitcher.SubmitSettings(speedSlider != null ? speedSlider.value : pitcher.speedKmh,
            spinSlider != null ? spinSlider.value : pitcher.spinRpm,
            resetSlider != null ? resetSlider.value : pitcher.resetSeconds, draftTimer);
    }

    private void RefreshControls()
    {
        if (pitcher == null) return;
        if (speedText != null && speedSlider != null) speedText.text = Mathf.RoundToInt(speedSlider.value) + " km/h";
        if (spinText != null && spinSlider != null) spinText.text = Mathf.RoundToInt(spinSlider.value) + " rpm";
        if (resetText != null && resetSlider != null) resetText.text = resetSlider.value.ToString("F1") + " s";
        if (onEventImage != null) onEventImage.color = draftTimer ? outsideColor : chosenColor;
        if (onTimerImage != null) onTimerImage.color = draftTimer ? chosenColor : outsideColor;
        bool sequence = pitcher.IsSequence();
        if (detailsText != null && spinSlider != null && resetSlider != null)
            detailsText.text = (shownForm >= 0 ? texts[TextForm + shownForm] + "  \u30fb  " : "") +
                Mathf.RoundToInt(spinSlider.value) + " rpm  \u30fb  " + texts[sequence ? TextInOrder : TextRandom] + "  \u30fb  " +
                string.Format(texts[draftTimer ? TextOnTimer : TextAfterCatch], resetSlider.value.ToString("F1"));
        if (randomImage != null) randomImage.color = sequence ? outsideColor : chosenColor;
        if (sequenceImage != null) sequenceImage.color = sequence ? chosenColor : outsideColor;
    }

    // ---- Pitching form ----

    public void _Form0() { SelectForm(0); } public void _Form1() { SelectForm(1); } public void _Form2() { SelectForm(2); }
    public void _Form3() { SelectForm(3); } public void _Form4() { SelectForm(4); } public void _Form5() { SelectForm(5); }
    public void _Form6() { SelectForm(6); } public void _Form7() { SelectForm(7); } public void _Form8() { SelectForm(8); }
    public void _Form9() { SelectForm(9); } public void _Form10() { SelectForm(10); } public void _Form11() { SelectForm(11); }
    public void _Form12() { SelectForm(12); } public void _Form13() { SelectForm(13); } public void _Form14() { SelectForm(14); }

    private void SelectForm(int form)
    {
        if (pitcher != null) pitcher.RequestForm(form);
    }

    // Public to stay a method of its own: its calls would save every local of the refresh around it.
    public void _RefreshForm()
    {
        if (pitcher == null) return;
        bool forms = pitcher.formStates.Length > 0;
        shownForm = forms ? pitcher.SelectedForm() : -1;
        for (int i = 0; i < formImages.Length; i++)
            if (formImages[i] != null) formImages[i].color = i == shownForm ? chosenColor : outsideColor;
        if (formChoices != null && formChoices.activeSelf != forms) formChoices.SetActive(forms);
        if (formNote != null && formNote.activeSelf == forms) formNote.SetActive(!forms);
    }

    // ---- Playlist ----

    // A new pitch goes to the end of the list and is chosen: a 4-Seam down the middle.
    public void _AddPitch()
    {
        FlushParameters();
        chosenId = 0;
        SetDraft(PitchPlaylist.CenterMask, PitchPlaylist.DefaultBuild);
        SavePitch();
    }

    private void SelectRow(int index)
    {
        if (pitcher == null || index >= pitcher.PlaylistCount()) return;
        FlushParameters();
        saveToken = 0;
        saveAgain = false;
        chosenId = PitchPlaylist.Id(pitcher.PlaylistItem(index));
        ShowMessage("");
        RefreshPlaylist();
        RefreshPitch();
    }

    private void MoveRow(int index, int direction)
    {
        if (pitcher == null || index >= pitcher.PlaylistCount()) return;
        pitcher.RequestMoveItem(PitchPlaylist.Id(pitcher.PlaylistItem(index)), direction);
    }

    private void DeleteRow(int index)
    {
        if (pitcher == null || index >= pitcher.PlaylistCount()) return;
        pitcher.RequestDeleteItem(PitchPlaylist.Id(pitcher.PlaylistItem(index)));
    }

#if VVBC_PROFILING
    public void _Row0() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Row0(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Row0() { SelectRow(0); } public void _Row1() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Row1(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Row1() { SelectRow(1); } public void _Row2() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Row2(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Row2() { SelectRow(2); }
#else
    public void _Row0() { SelectRow(0); } public void _Row1() { SelectRow(1); } public void _Row2() { SelectRow(2); }
#endif
#if VVBC_PROFILING
    public void _Row3() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Row3(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Row3() { SelectRow(3); } public void _Row4() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Row4(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Row4() { SelectRow(4); } public void _Row5() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Row5(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Row5() { SelectRow(5); }
#else
    public void _Row3() { SelectRow(3); } public void _Row4() { SelectRow(4); } public void _Row5() { SelectRow(5); }
#endif
#if VVBC_PROFILING
    public void _Row6() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Row6(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Row6() { SelectRow(6); } public void _Row7() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Row7(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Row7() { SelectRow(7); } public void _Row8() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Row8(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Row8() { SelectRow(8); }
#else
    public void _Row6() { SelectRow(6); } public void _Row7() { SelectRow(7); } public void _Row8() { SelectRow(8); }
#endif
#if VVBC_PROFILING
    public void _Row9() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Row9(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Row9() { SelectRow(9); }
#else
    public void _Row9() { SelectRow(9); }
#endif
#if VVBC_PROFILING
    public void _Up0() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Up0(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Up0() { MoveRow(0, -1); } public void _Up1() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Up1(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Up1() { MoveRow(1, -1); } public void _Up2() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Up2(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Up2() { MoveRow(2, -1); }
#else
    public void _Up0() { MoveRow(0, -1); } public void _Up1() { MoveRow(1, -1); } public void _Up2() { MoveRow(2, -1); }
#endif
#if VVBC_PROFILING
    public void _Up3() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Up3(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Up3() { MoveRow(3, -1); } public void _Up4() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Up4(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Up4() { MoveRow(4, -1); } public void _Up5() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Up5(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Up5() { MoveRow(5, -1); }
#else
    public void _Up3() { MoveRow(3, -1); } public void _Up4() { MoveRow(4, -1); } public void _Up5() { MoveRow(5, -1); }
#endif
#if VVBC_PROFILING
    public void _Up6() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Up6(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Up6() { MoveRow(6, -1); } public void _Up7() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Up7(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Up7() { MoveRow(7, -1); } public void _Up8() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Up8(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Up8() { MoveRow(8, -1); }
#else
    public void _Up6() { MoveRow(6, -1); } public void _Up7() { MoveRow(7, -1); } public void _Up8() { MoveRow(8, -1); }
#endif
    public void _Up9() { MoveRow(9, -1); }
#if VVBC_PROFILING
    public void _Down0() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Down0(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Down0() { MoveRow(0, 1); } public void _Down1() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Down1(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Down1() { MoveRow(1, 1); } public void _Down2() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Down2(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Down2() { MoveRow(2, 1); }
#else
    public void _Down0() { MoveRow(0, 1); } public void _Down1() { MoveRow(1, 1); } public void _Down2() { MoveRow(2, 1); }
#endif
#if VVBC_PROFILING
    public void _Down3() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Down3(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Down3() { MoveRow(3, 1); } public void _Down4() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Down4(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Down4() { MoveRow(4, 1); } public void _Down5() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Down5(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Down5() { MoveRow(5, 1); }
#else
    public void _Down3() { MoveRow(3, 1); } public void _Down4() { MoveRow(4, 1); } public void _Down5() { MoveRow(5, 1); }
#endif
#if VVBC_PROFILING
    public void _Down6() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Down6(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Down6() { MoveRow(6, 1); } public void _Down7() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Down7(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Down7() { MoveRow(7, 1); } public void _Down8() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Down8(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Down8() { MoveRow(8, 1); }
#else
    public void _Down6() { MoveRow(6, 1); } public void _Down7() { MoveRow(7, 1); } public void _Down8() { MoveRow(8, 1); }
#endif
    public void _Down9() { MoveRow(9, 1); }
    public void _Delete0() { DeleteRow(0); } public void _Delete1() { DeleteRow(1); } public void _Delete2() { DeleteRow(2); }
    public void _Delete3() { DeleteRow(3); } public void _Delete4() { DeleteRow(4); } public void _Delete5() { DeleteRow(5); }
    public void _Delete6() { DeleteRow(6); } public void _Delete7() { DeleteRow(7); } public void _Delete8() { DeleteRow(8); }
    public void _Delete9() { DeleteRow(9); }

    private void RefreshPlaylist()
    {
        if (pitcher == null) return;
        FollowChosen();
        int count = pitcher.PlaylistCount();
        int next = pitcher.NextIndex();
        if (emptyHint != null) emptyHint.SetActive(count == 0);
        for (int i = 0; i < rows.Length; i++)
        {
            bool shown = i < count;
            if (rows[i] != null && rows[i].activeSelf != shown) rows[i].SetActive(shown);
            if (!shown) continue;
            bool chosen = chosenId != 0 && i == chosenIndex;
            if (i < rowNumberTexts.Length && rowNumberTexts[i] != null) rowNumberTexts[i].text = (i + 1).ToString();
            if (i < rowTypeTexts.Length && rowTypeTexts[i] != null)
                rowTypeTexts[i].text = texts[TextPitch + PitchType.Safe(PitchPlaylist.Type(pitcher.PlaylistBuild(i)))];
            if (i < shownMasks.Length) ShowRowCourses(i, PitchPlaylist.Mask(pitcher.PlaylistItem(i)));
            if (i < rowStatusTexts.Length && rowStatusTexts[i] != null) rowStatusTexts[i].text = i == next && pitcher.IsRunning() ? texts[TextNext] : "";
            if (i < rowImages.Length && rowImages[i] != null) rowImages[i].color = chosen ? chosenColor : rowColor;
            if (i < rowMaps.Length && rowMaps[i] != null)
                rowMaps[i].anchoredPosition = new Vector2(chosen ? rowMapChosenX : rowMapX, rowMaps[i].anchoredPosition.y);
            if (i < rowTools.Length && rowTools[i] != null && rowTools[i].activeSelf != chosen) rowTools[i].SetActive(chosen);
            if (i < rowUpButtons.Length && rowUpButtons[i] != null) rowUpButtons[i].interactable = i > 0;
            if (i < rowDownButtons.Length && rowDownButtons[i] != null) rowDownButtons[i].interactable = i < count - 1;
        }
        PlaceAddButton(count);
    }

    // The add button follows the last row; a full list hides it.
    private void PlaceAddButton(int count)
    {
        if (addButton == null) return;
        bool shown = count < PitchPlaylist.MaxItems;
        if (listFrame != null) listFrame.sizeDelta = new Vector2(listFrame.sizeDelta.x, (shown ? count + 1 : count) * rowPitch);
        if (addButton.gameObject.activeSelf != shown) addButton.gameObject.SetActive(shown);
        if (!shown || rows.Length == 0 || rows[0] == null) return;
        RectTransform button = addButton.GetComponent<RectTransform>();
        Vector2 at = button.anchoredPosition;
        at.y = rows[0].GetComponent<RectTransform>().anchoredPosition.y - count * rowPitch;
        button.anchoredPosition = at;
    }

    private void ShowRowCourses(int row, int mask)
    {
        if (shownMasks[row] == mask) return;
        shownMasks[row] = mask;
        int first = row * PitchPlaylist.CourseCount;
        int shown = mask == 0 ? PitchPlaylist.CenterMask : mask;
        for (int i = 0; i < PitchPlaylist.CourseCount && first + i < rowCourseImages.Length; i++)
            if (rowCourseImages[first + i] != null)
                rowCourseImages[first + i].color = (shown & (1 << i)) != 0 ? mapColor : InZone(i) ? mapZoneColor : mapOutsideColor;
    }

    private Color CourseColor(int mask, int course)
    {
        if ((mask & (1 << course)) != 0) return accentColor;
        return InZone(course) ? idleColor : outsideColor;
    }

    // The inner 3 x 3 of the courses is the strike zone.
    public static bool InZone(int course)
    {
        int column = course % PitchPlaylist.CourseSide, row = course / PitchPlaylist.CourseSide;
        return column > 0 && column < PitchPlaylist.CourseSide - 1 && row > 0 && row < PitchPlaylist.CourseSide - 1;
    }

    // ---- The chosen pitch ----

    // Finds the chosen pitch again after the list changed. A removed one hands over to the pitch
    // that took its place. The draft follows the machine unless an edit is still on its way.
    private void FollowChosen()
    {
        int count = pitcher.PlaylistCount();
        int index = pitcher.IndexOfItem(chosenId);
        bool waiting = saveToken != 0 || parametersEdited;
        if (index < 0)
        {
            if (waiting && chosenId == 0) return;
            parametersEdited = false;
            if (count == 0)
            {
                chosenId = 0;
                chosenIndex = 0;
                SetDraft(PitchPlaylist.CenterMask, PitchPlaylist.DefaultBuild);
                return;
            }
            index = Mathf.Clamp(chosenIndex, 0, count - 1);
            chosenId = PitchPlaylist.Id(pitcher.PlaylistItem(index));
            waiting = false;
        }
        chosenIndex = index;
        if (!waiting) SetDraft(PitchPlaylist.Mask(pitcher.PlaylistItem(index)), pitcher.PlaylistBuild(index));
    }

    private void SetDraft(int mask, int build)
    {
        draftType = PitchType.Safe(PitchPlaylist.Type(build));
        draftMask = mask == 0 ? PitchPlaylist.CenterMask : mask;
        for (int i = 0; i < PitchType.MaxParameters; i++) draftParameters[i] = PitchPlaylist.Parameter(build, i);
    }

    // Switches one course of the chosen pitch. The last one stays: a pitch goes somewhere.
    private void ToggleCourse(int index)
    {
        int next = draftMask ^ (1 << index);
        if (next == 0) return;
        draftMask = next;
        SavePitch();
    }

#if VVBC_PROFILING
    public void _Course0() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Course0(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Course0() { ToggleCourse(0); } public void _Course1() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Course1(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Course1() { ToggleCourse(1); } public void _Course2() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Course2(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Course2() { ToggleCourse(2); }
#else
    public void _Course0() { ToggleCourse(0); } public void _Course1() { ToggleCourse(1); } public void _Course2() { ToggleCourse(2); }
#endif
#if VVBC_PROFILING
    public void _Course3() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Course3(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Course3() { ToggleCourse(3); } public void _Course4() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Course4(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Course4() { ToggleCourse(4); } public void _Course5() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Course5(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Course5() { ToggleCourse(5); }
#else
    public void _Course3() { ToggleCourse(3); } public void _Course4() { ToggleCourse(4); } public void _Course5() { ToggleCourse(5); }
#endif
#if VVBC_PROFILING
    public void _Course6() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Course6(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Course6() { ToggleCourse(6); } public void _Course7() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Course7(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Course7() { ToggleCourse(7); } public void _Course8() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Course8(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Course8() { ToggleCourse(8); }
#else
    public void _Course6() { ToggleCourse(6); } public void _Course7() { ToggleCourse(7); } public void _Course8() { ToggleCourse(8); }
#endif
#if VVBC_PROFILING
    public void _Course9() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Course9(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Course9() { ToggleCourse(9); } public void _Course10() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Course10(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Course10() { ToggleCourse(10); } public void _Course11() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Course11(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Course11() { ToggleCourse(11); }
#else
    public void _Course9() { ToggleCourse(9); } public void _Course10() { ToggleCourse(10); } public void _Course11() { ToggleCourse(11); }
#endif
#if VVBC_PROFILING
    public void _Course12() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Course12(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Course12() { ToggleCourse(12); } public void _Course13() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Course13(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Course13() { ToggleCourse(13); } public void _Course14() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Course14(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Course14() { ToggleCourse(14); }
#else
    public void _Course12() { ToggleCourse(12); } public void _Course13() { ToggleCourse(13); } public void _Course14() { ToggleCourse(14); }
#endif
#if VVBC_PROFILING
    public void _Course15() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Course15(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Course15() { ToggleCourse(15); } public void _Course16() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Course16(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Course16() { ToggleCourse(16); } public void _Course17() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Course17(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Course17() { ToggleCourse(17); }
#else
    public void _Course15() { ToggleCourse(15); } public void _Course16() { ToggleCourse(16); } public void _Course17() { ToggleCourse(17); }
#endif
#if VVBC_PROFILING
    public void _Course18() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Course18(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Course18() { ToggleCourse(18); } public void _Course19() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Course19(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Course19() { ToggleCourse(19); } public void _Course20() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Course20(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Course20() { ToggleCourse(20); }
#else
    public void _Course18() { ToggleCourse(18); } public void _Course19() { ToggleCourse(19); } public void _Course20() { ToggleCourse(20); }
#endif
#if VVBC_PROFILING
    public void _Course21() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Course21(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Course21() { ToggleCourse(21); } public void _Course22() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Course22(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Course22() { ToggleCourse(22); } public void _Course23() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Course23(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Course23() { ToggleCourse(23); }
#else
    public void _Course21() { ToggleCourse(21); } public void _Course22() { ToggleCourse(22); } public void _Course23() { ToggleCourse(23); }
#endif
#if VVBC_PROFILING
    public void _Course24() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Course24(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Course24() { ToggleCourse(24); }
#else
    public void _Course24() { ToggleCourse(24); }
#endif

    public void _Type0() { SelectType(0); } public void _Type1() { SelectType(1); } public void _Type2() { SelectType(2); }
    public void _Type3() { SelectType(3); } public void _Type4() { SelectType(4); } public void _Type5() { SelectType(5); }
    public void _Type6() { SelectType(6); } public void _Type7() { SelectType(7); } public void _Type8() { SelectType(8); }
    public void _Type9() { SelectType(9); }

    // Another type starts from its standard build.
    private void SelectType(int type)
    {
        if (!PitchType.IsValid(type) || type == draftType) return;
        draftType = type;
        for (int i = 0; i < PitchType.MaxParameters; i++) draftParameters[i] = PitchBuild.DefaultParameter;
        SavePitch();
    }

    // A movement slider: sent with the other sliders once it has settled.
    public void _ParameterChanged()
    {
        if (applying) return;
        for (int i = 0; i < PitchType.MaxParameters && i < parameterSliders.Length; i++)
            if (parameterSliders[i] != null && PitchType.UsesParameter(draftType, i))
                draftParameters[i] = Mathf.Clamp01(parameterSliders[i].value);
        parametersEdited = true;
        RefreshParameterValues();
        ScheduleCommit();
    }

    private void FlushParameters()
    {
        if (!parametersEdited) return;
        parametersEdited = false;
        SavePitch();
    }

    private int DraftBuild()
    {
        return PitchPlaylist.PackBuild(draftType, draftParameters[0], draftParameters[1], draftParameters[2]);
    }

    // Sends the chosen pitch as it is shown; with none chosen (an empty list) it is added. An edit
    // made while the last one is on its way goes out after it.
    private void SavePitch()
    {
        if (pitcher == null) return;
        parametersEdited = false;
        ShowMessage("");
        if (saveToken != 0)
        {
            saveAgain = true;
            RefreshPitch();
            return;
        }
        if (chosenId == 0 && pitcher.PlaylistCount() >= PitchPlaylist.MaxItems)
        {
            ShowMessage(texts[TextFull]);
            return;
        }
        saveToken = pitcher.RequestSaveItem(chosenId, draftMask, DraftBuild());
        CheckSave();
        RefreshPlaylist();
        RefreshPitch();
    }

    // The machine answered: the saved pitch stays chosen, a refused one goes back to what it was.
    private void CheckSave()
    {
        if (saveToken == 0 || pitcher == null) return;
        int result = pitcher.SaveResult(saveToken);
        if (result == BattingPitcherBehaviour.SavePending) return;
        saveToken = 0;
        if (result == BattingPitcherBehaviour.SaveDone)
        {
            chosenId = pitcher.SavedItemId();
            if (!saveAgain) return;
            saveAgain = false;
            saveToken = pitcher.RequestSaveItem(chosenId, draftMask, DraftBuild());
            return;
        }
        saveAgain = false;
        ShowMessage(texts[result == BattingPitcherBehaviour.SaveFull ? TextFull :
            result == BattingPitcherBehaviour.SaveUnavailable ? TextUnavailable : TextConflict]);
    }

    private void ShowMessage(string message)
    {
        if (messageText != null) messageText.text = message;
    }

    private void RefreshPitch()
    {
        if (!pageShown) return;
        for (int i = 0; i < courseImages.Length && i < PitchPlaylist.CourseCount; i++)
            if (courseImages[i] != null) courseImages[i].color = CourseColor(draftMask, i);
        for (int i = 0; i < typeImages.Length; i++)
            if (typeImages[i] != null) typeImages[i].color = i == draftType ? chosenColor : idleColor;
        if (pitchTitleText != null)
            pitchTitleText.text = string.Format(texts[TextPitchTitle], chosenIndex + 1) + "  \u30fb  " + texts[TextPitch + draftType];
        applying = true;
        int count = PitchType.ParameterCount(draftType);
        int first = FirstParameter(draftType);
        if (noParameterHint != null) noParameterHint.SetActive(count == 0);
        for (int i = 0; i < parameterRows.Length; i++)
        {
            bool shown = i < count;
            if (parameterRows[i] != null && parameterRows[i].activeSelf != shown) parameterRows[i].SetActive(shown);
            if (!shown) continue;
            if (i < parameterNameTexts.Length && parameterNameTexts[i] != null) parameterNameTexts[i].text = texts[TextParameter + first + i];
            if (i < parameterLowTexts.Length && parameterLowTexts[i] != null) parameterLowTexts[i].text = texts[TextLow + first + i];
            if (i < parameterHighTexts.Length && parameterHighTexts[i] != null) parameterHighTexts[i].text = texts[TextHigh + first + i];
            if (i < parameterSliders.Length && parameterSliders[i] != null) parameterSliders[i].value = draftParameters[i];
        }
        applying = false;
        RefreshParameterValues();
    }

    // Where a type's parameters start in the texts, which list them type by type.
    public static int FirstParameter(int type)
    {
        int first = 0;
        for (int i = 0; i < type; i++) first += PitchType.ParameterCount(i);
        return first;
    }

    private void RefreshParameterValues()
    {
        for (int i = 0; i < parameterValueTexts.Length && i < PitchType.MaxParameters; i++)
            if (parameterValueTexts[i] != null) parameterValueTexts[i].text = Mathf.RoundToInt(draftParameters[i] * 100f) + "%";
    }
}
