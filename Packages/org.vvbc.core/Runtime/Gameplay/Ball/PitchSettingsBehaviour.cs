using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

// Local UI of the batting pitcher: the menu's Batting page and a local lane's panel
// (docs/development/batting-pitcher.md). Scroll, drafts and countdowns are local and never synced;
// only confirmed changes are sent to BattingPitcherBehaviour. The pitch editor takes the place of
// the controls while a pitch is edited.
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

    [Header("Controls and the pitch editor")]
    public GameObject controlsPage;
    public GameObject editorPage;
    public Image randomImage;
    public Image sequenceImage;

    [Header("Playlist")]
    public GameObject emptyHint;
    public GameObject[] rows = new GameObject[0];
    public Image[] rowImages = new Image[0];
    public TextMeshProUGUI[] rowNumberTexts = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] rowTypeTexts = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] rowCourseTexts = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] rowStatusTexts = new TextMeshProUGUI[0];
    public Button[] rowUpButtons = new Button[0];
    public Button[] rowDownButtons = new Button[0];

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

    [Header("Pitch editor")]
    public TextMeshProUGUI editorTitleText;
    public Image[] zoneImages = new Image[0];
    public TextMeshProUGUI zoneCountText;
    [Tooltip("One per pitch type (PitchType id order).")]
    public Image[] typeImages = new Image[0];
    public TextMeshProUGUI editorMessageText;

    [Header("Pitch builder")]
    [Tooltip("One row per parameter A, B, C, inside PitchBuilderSlot. Rows a pitch type does not use are hidden.")]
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
    public Color accentColor = new Color(0.157f, 0.808f, 0.894f, 1f);
    public Color idleColor = new Color(0.137f, 0.18f, 0.247f, 1f);
    public Color startColor = new Color(0.18f, 0.74f, 0.42f, 1f);
    public Color stopColor = new Color(0.86f, 0.3f, 0.32f, 1f);
    public Color rowColor = new Color(0.1f, 0.13f, 0.18f, 1f);
    public Color nextColor = new Color(0.157f, 0.808f, 0.894f, 0.35f);

    private bool pageShown = true;
    private bool applying;
    private bool commitScheduled;
    private float lastEditTime;
    private bool draftTimer;
    private bool editing;
    private int editItemId;
    private int draftType;
    private int draftMask = 16;
    // Local draft of parameters A, B and C; sent only when the pitch is saved.
    private readonly float[] draftParameters = { 0.5f, 0.5f, 0.5f };
    private int saveToken;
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
        ShowEditor(false);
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
            if (commitScheduled) SendSettings();
            pitcher.UnregisterSettingsListener(self);
        }
        pitcher = machine;
        lane = set;
        localLane = local;
        if (editing) _CancelEdit();
        if (pitcher != null) pitcher.RegisterSettingsListener(self);
        _OnPitcherStateChanged();
    }

    public void _OnTextsChanged()
    {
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
        RefreshControls();
        RefreshPlaylist();
        RefreshEditor();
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

    // ---- The editor in place of the controls, and the order ----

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

    private void ShowEditor(bool show)
    {
        if (controlsPage != null) controlsPage.SetActive(!show);
        if (editorPage != null) editorPage.SetActive(show);
    }

    // ---- Controls ----

    public void _SpeedChanged() { Edited(); }
    public void _SpinChanged() { Edited(); }
    public void _ResetChanged() { Edited(); }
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
        SendSettings();
    }

    private void SendSettings()
    {
        commitScheduled = false;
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
        if (onEventImage != null) onEventImage.color = draftTimer ? idleColor : accentColor;
        if (onTimerImage != null) onTimerImage.color = draftTimer ? accentColor : idleColor;
        bool sequence = pitcher.IsSequence();
        if (randomImage != null) randomImage.color = sequence ? idleColor : accentColor;
        if (sequenceImage != null) sequenceImage.color = sequence ? accentColor : idleColor;
    }

    // ---- Playlist ----

    public void _AddPitch() { BeginEdit(0, PitchType.FourSeam, PitchPlaylist.CenterMask, PitchPlaylist.DefaultBuild); }

    private void SelectRow(int index)
    {
        if (pitcher == null || index >= pitcher.PlaylistCount()) return;
        int item = pitcher.PlaylistItem(index);
        BeginEdit(PitchPlaylist.Id(item), PitchPlaylist.Type(item), PitchPlaylist.Mask(item), pitcher.PlaylistBuild(index));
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
        int count = pitcher.PlaylistCount();
        int next = pitcher.NextIndex();
        if (emptyHint != null) emptyHint.SetActive(count == 0);
        for (int i = 0; i < rows.Length; i++)
        {
            bool shown = i < count;
            if (rows[i] != null && rows[i].activeSelf != shown) rows[i].SetActive(shown);
            if (!shown) continue;
            int item = pitcher.PlaylistItem(i);
            bool isNext = i == next;
            if (i < rowNumberTexts.Length && rowNumberTexts[i] != null) rowNumberTexts[i].text = (i + 1).ToString();
            if (i < rowTypeTexts.Length && rowTypeTexts[i] != null) rowTypeTexts[i].text = BuildLabel(PitchPlaylist.Type(item), pitcher.PlaylistBuild(i));
            if (i < rowCourseTexts.Length && rowCourseTexts[i] != null) rowCourseTexts[i].text = CourseLabel(PitchPlaylist.Mask(item));
            if (i < rowStatusTexts.Length && rowStatusTexts[i] != null) rowStatusTexts[i].text = isNext ? texts[TextNext] : "";
            if (i < rowImages.Length && rowImages[i] != null) rowImages[i].color = isNext ? nextColor : rowColor;
            if (i < rowUpButtons.Length && rowUpButtons[i] != null) rowUpButtons[i].interactable = i > 0;
            if (i < rowDownButtons.Length && rowDownButtons[i] != null) rowDownButtons[i].interactable = i < count - 1;
        }
    }

    // "Slider 20 / 80 / 50": the type and its parameters in percent, so builds of one type differ.
    public string BuildLabel(int type, int build)
    {
        string label = texts[TextPitch + PitchType.Safe(type)];
        int count = PitchType.ParameterCount(type);
        for (int i = 0; i < count; i++)
            label += (i == 0 ? "  " : " / ") + Percent(PitchPlaylist.Parameter(build, i));
        return label;
    }

    private int Percent(float value)
    {
        return Mathf.RoundToInt(value * 100f);
    }

    // "Zone 5", "Zone 1 3 7", or "All zones"; no zone pitches to the centre.
    public string CourseLabel(int mask)
    {
        int count = PitchPlaylist.CountCourses(mask);
        if (count == 9) return texts[TextAllZones];
        string zones = "";
        for (int i = 0; i < 9; i++) if ((mask & (1 << i)) != 0) zones += (zones == "" ? "" : " ") + (i + 1);
        return string.Format(texts[TextZone], count == 0 ? (PitchPlaylist.CenterZone + 1).ToString() : zones);
    }

    // ---- Pitch editor ----

    private void BeginEdit(int itemId, int type, int mask, int build)
    {
        editing = true;
        editItemId = itemId;
        draftType = PitchType.Safe(type);
        draftMask = mask & PitchPlaylist.CourseBits;
        for (int i = 0; i < PitchType.MaxParameters; i++) draftParameters[i] = PitchPlaylist.Parameter(build, i);
        saveToken = 0;
        if (editorMessageText != null) editorMessageText.text = "";
        ShowEditor(true);
        RefreshEditor();
        RefreshPlaylist();
    }

    private void ToggleZone(int index)
    {
        if (!editing) return;
        draftMask ^= 1 << index;
        RefreshEditor();
    }

#if VVBC_PROFILING
    public void _Zone0() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Zone0(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Zone0() { ToggleZone(0); } public void _Zone1() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Zone1(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Zone1() { ToggleZone(1); } public void _Zone2() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Zone2(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Zone2() { ToggleZone(2); }
#else
    public void _Zone0() { ToggleZone(0); } public void _Zone1() { ToggleZone(1); } public void _Zone2() { ToggleZone(2); }
#endif
#if VVBC_PROFILING
    public void _Zone3() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Zone3(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Zone3() { ToggleZone(3); } public void _Zone4() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Zone4(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Zone4() { ToggleZone(4); } public void _Zone5() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Zone5(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Zone5() { ToggleZone(5); }
#else
    public void _Zone3() { ToggleZone(3); } public void _Zone4() { ToggleZone(4); } public void _Zone5() { ToggleZone(5); }
#endif
#if VVBC_PROFILING
    public void _Zone6() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Zone6(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Zone6() { ToggleZone(6); } public void _Zone7() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Zone7(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Zone7() { ToggleZone(7); } public void _Zone8() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Zone8(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Zone8() { ToggleZone(8); }
#else
    public void _Zone6() { ToggleZone(6); } public void _Zone7() { ToggleZone(7); } public void _Zone8() { ToggleZone(8); }
#endif

    public void _ClearZones()
    {
        draftMask = 0;
        RefreshEditor();
    }

    public void _Type0() { SelectType(0); } public void _Type1() { SelectType(1); } public void _Type2() { SelectType(2); }
    public void _Type3() { SelectType(3); } public void _Type4() { SelectType(4); } public void _Type5() { SelectType(5); }
    public void _Type6() { SelectType(6); } public void _Type7() { SelectType(7); } public void _Type8() { SelectType(8); }
    public void _Type9() { SelectType(9); }

    // Another type starts from its standard build.
    private void SelectType(int type)
    {
        if (!editing || !PitchType.IsValid(type) || type == draftType) return;
        draftType = type;
        for (int i = 0; i < PitchType.MaxParameters; i++) draftParameters[i] = PitchBuild.DefaultParameter;
        RefreshEditor();
    }

    // A slider moved: only the local draft changes; nothing is sent until it is saved.
    public void _ParameterChanged()
    {
        if (applying || !editing) return;
        for (int i = 0; i < PitchType.MaxParameters && i < parameterSliders.Length; i++)
            if (parameterSliders[i] != null && PitchType.UsesParameter(draftType, i))
                draftParameters[i] = Mathf.Clamp01(parameterSliders[i].value);
        RefreshParameterValues();
    }

    private int DraftBuild()
    {
        return PitchPlaylist.PackBuild(draftType, draftParameters[0], draftParameters[1], draftParameters[2]);
    }

    public void _CancelEdit()
    {
        editing = false;
        saveToken = 0;
        ShowEditorMessage("");
        ShowEditor(false);
        RefreshPlaylist();
    }

    // The draft stays open until the Owner confirms the save; a full list keeps it for another try.
#if VVBC_PROFILING
    public void _SaveEdit()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_SaveEdit();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_SaveEdit()
#else
    public void _SaveEdit()
#endif
    {
        if (!editing || pitcher == null || saveToken != 0) return;
        bool exists = editItemId != 0 && pitcher.IndexOfItem(editItemId) >= 0;
        if (!exists && pitcher.PlaylistCount() >= PitchPlaylist.MaxItems)
        {
            ShowEditorMessage(texts[TextFull]);
            return;
        }
        ShowEditorMessage(texts[TextSaving]);
        saveToken = pitcher.RequestSaveItem(editItemId, draftType, draftMask, DraftBuild());
        CheckSave();
    }

    private void CheckSave()
    {
        if (saveToken == 0 || pitcher == null) return;
        int result = pitcher.SaveResult(saveToken);
        if (result == BattingPitcherBehaviour.SavePending) return;
        saveToken = 0;
        if (result == BattingPitcherBehaviour.SaveDone)
        {
            ShowEditorMessage("");
            editing = false;
            ShowEditor(false);
            return;
        }
        ShowEditorMessage(result == BattingPitcherBehaviour.SaveFull
            ? texts[TextFull]
            : result == BattingPitcherBehaviour.SaveUnavailable
            ? texts[TextUnavailable]
            : texts[TextConflict]);
    }

    private void ShowEditorMessage(string message)
    {
        if (editorMessageText != null) editorMessageText.text = message;
    }

    private void RefreshEditor()
    {
        if (!editing) return;
        if (editorTitleText != null)
        {
            int index = editItemId == 0 || pitcher == null ? -1 : pitcher.IndexOfItem(editItemId);
            editorTitleText.text = editItemId == 0 ? texts[TextNew] : index >= 0 ? string.Format(texts[TextEdit], index + 1) : texts[TextRemoved];
        }
        for (int i = 0; i < zoneImages.Length && i < 9; i++)
            if (zoneImages[i] != null) zoneImages[i].color = (draftMask & (1 << i)) != 0 ? accentColor : idleColor;
        if (zoneCountText != null) zoneCountText.text = draftMask == 0 ? texts[TextNoZone] : "";
        for (int i = 0; i < typeImages.Length; i++)
            if (typeImages[i] != null) typeImages[i].color = i == draftType ? accentColor : idleColor;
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
            if (parameterValueTexts[i] != null) parameterValueTexts[i].text = Percent(draftParameters[i]) + "%";
    }
}
